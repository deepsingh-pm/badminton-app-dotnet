using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BadmintonTournament.Server.Persistence;

// Single in-process owner of the master state. v2 backing store is SQLite
// via EF Core; the v1 JSON file becomes a derived best-effort export.
//
// Architecture (mirrors the team's Soccer Scoring Engine):
//   * On construction: ensure the database exists (run EF migrations);
//     opportunistically import a v1 JSON file the first time we see one;
//     hydrate the entire MasterState into memory.
//   * Reads return the in-memory snapshot — zero DB round-trips.
//   * Writes serialize on a SemaphoreSlim, mutate the in-memory snapshot,
//     persist via PersistenceMapper inside one transaction, then write
//     the derived JSON export.
//
// Public surface (ReadAsync, WriteAsync, WithLockAsync, NormalizePlayers,
// ComputeLive, EmptyState, MasterFilePath, ResolvedOutputDirectory,
// HttpJsonOptions, JsonOptions, Options, Clock, SqliteExportPath) matches
// v1 byte-for-byte — every callsite under StateApiEndpoints / WaspViews /
// the SignalR hub binds against this surface and must keep working.
public sealed class MasterStateRepository : IDisposable
{
    private readonly PersistenceOptions _options;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Func<long> _nowMs;
    private readonly string _resolvedOutputDir;
    private readonly string _connectionString;
    private readonly DbContextOptions<BadmintonDbContext> _dbOptions;
    private readonly object _cacheLock = new();
    private MasterState _cache;
    private bool _initialized;
    private readonly SemaphoreSlim _initGate = new(1, 1);

    public MasterStateRepository(IOptions<PersistenceOptions> options, IHostEnvironment env, Func<long>? nowMs = null)
        : this(options.Value, env.ContentRootPath, nowMs) { }

    // Test seam — accepts the resolved content root + an injectable clock so
    // database paths and timestamp generation are deterministic in unit
    // tests.
    public MasterStateRepository(PersistenceOptions options, string contentRootPath, Func<long>? nowMs = null)
    {
        _options = options;
        _resolvedOutputDir = options.ResolveOutputDirectory(contentRootPath);
        _jsonOptions = JsonOptionsFactory.Create(options.PrettyPrint);
        _nowMs = nowMs ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        Directory.CreateDirectory(_resolvedOutputDir);

        _connectionString = options.ResolveConnectionString(contentRootPath);
        _dbOptions = new DbContextOptionsBuilder<BadmintonDbContext>()
            .UseSqlite(_connectionString)
            .Options;
        _cache = EmptyState();
    }

    // ---------- public surface ----------

    public string MasterFilePath => Path.Combine(_resolvedOutputDir, _options.MasterFilename);

    // Path to the JSON export file. Kept as `SqliteExportPath` would be
    // semantically wrong now — use the new name for clarity.
    public string JsonExportPath => Path.Combine(_resolvedOutputDir, _options.JsonExportFilename);

    public string DatabasePath => _options.ResolveDatabasePath(_resolvedOutputDir);

    public string ResolvedOutputDirectory => _resolvedOutputDir;

    public PersistenceOptions Options => _options;

    public Func<long> Clock => _nowMs;

    public JsonSerializerOptions JsonOptions => _jsonOptions;

    public JsonSerializerOptions HttpJsonOptions { get; } = JsonOptionsFactory.CreateForHttp();

    public static MasterState EmptyState() => new(
        Meta: new Meta(3, null, MatchPrecompute.DefaultRules),
        Live: new Live(null, null),
        Players: new Dictionary<string, Player>(),
        Tournaments: new Dictionary<string, Tournament>(),
        Groups: new Dictionary<string, Group>(),
        Matches: new Dictionary<string, Match>()
    );

    public async Task<MasterState> ReadAsync(CancellationToken ct = default)
    {
        await EnsureInitializedAsync(ct);
        lock (_cacheLock) return _cache;
    }

    public async Task WriteAsync(MasterState state, CancellationToken ct = default)
    {
        await EnsureInitializedAsync(ct);
        await PersistInternalAsync(state, ct);
    }

    public async Task<T> WithLockAsync<T>(Func<MasterState, Task<(MasterState NextState, T Result)>> mutator, CancellationToken ct = default)
    {
        await EnsureInitializedAsync(ct);
        await _gate.WaitAsync(ct);
        try
        {
            MasterState current;
            lock (_cacheLock) current = _cache;
            var (next, result) = await mutator(current);
            await PersistInternalAsync(next, ct);
            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task WithLockAsync(Func<MasterState, Task<MasterState>> mutator, CancellationToken ct = default)
        => WithLockAsync<object?>(async s => (await mutator(s), null), ct);

    // Walk state.players and replace each entry's Country with the canonical
    // { code, name } object form. Identical to v1 — same call sites depend
    // on it.
    public static MasterState NormalizePlayers(MasterState state)
    {
        if (state.Players.Count == 0) return state;
        var next = new Dictionary<string, Player>(state.Players.Count);
        foreach (var (id, p) in state.Players)
        {
            if (p is null) continue;
            Country? normalized = p.Country switch
            {
                null => null,
                { Code: var code } when string.IsNullOrEmpty(code) => null,
                _ => Countries.ExpandFromObject(p.Country.Code, p.Country.Name)
            };
            next[id] = p with { Country = normalized };
        }
        return state with { Players = next };
    }

    public static Live ComputeLive(MasterState state) => StateBuilder.ComputeLive(state);

    public void Dispose()
    {
        _gate.Dispose();
        _initGate.Dispose();
    }

    // ---------- internals ----------

    private async Task EnsureInitializedAsync(CancellationToken ct)
    {
        if (_initialized) return;
        await _initGate.WaitAsync(ct);
        try
        {
            if (_initialized) return;

            await using (var db = NewDbContext())
            {
                // Apply EF migrations — creates the schema on a fresh deploy
                // and handles forward-rolling upgrades cleanly. v1 (JSON-
                // primary) data still arrives via LegacyJsonImporter; the
                // EF migration story is for v2-and-onwards schema evolution.
                await db.Database.MigrateAsync(ct);

                // First-startup-after-upgrade: import legacy JSON if present.
                await LegacyJsonImporter.TryImportAsync(
                    db,
                    _resolvedOutputDir,
                    _options.MasterFilename,
                    _jsonOptions,
                    _nowMs,
                    ct);

                var hydrated = await PersistenceMapper.HydrateAsync(db, _nowMs, ct);
                lock (_cacheLock) _cache = hydrated;
            }

            _initialized = true;
        }
        finally
        {
            _initGate.Release();
        }
    }

    private async Task PersistInternalAsync(MasterState state, CancellationToken ct)
    {
        // Same shape stamping the v1 repo did — every WriteAsync produces a
        // canonical state. Callers don't have to remember to NormalizePlayers
        // or run ComputeLive themselves.
        var normalized = NormalizePlayers(state);
        var withLive = normalized with { Live = ComputeLive(normalized) };
        var stamped = withLive with
        {
            Meta = (withLive.Meta ?? new Meta(3, null, MatchPrecompute.DefaultRules)) with
            {
                Version = 3,
                UpdatedAt = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture),
            }
        };

        await using (var db = NewDbContext())
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await PersistenceMapper.PersistAsync(db, stamped, ct);
            await tx.CommitAsync(ct);
        }

        lock (_cacheLock) _cache = stamped;

        // Best-effort JSON export — SQLite is authoritative. A failed export
        // is logged but does not propagate; the database is already current.
        // The next successful write closes any gap left by an earlier failure
        // (the export rebuilds the file from scratch).
        if (_options.EnableJsonExport)
        {
            try
            {
                await JsonExporter.ExportAsync(stamped, JsonExportPath, _jsonOptions, ct);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[JsonExporter] export failed (SQL write was OK): {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    private BadmintonDbContext NewDbContext() => new(_dbOptions);
}
