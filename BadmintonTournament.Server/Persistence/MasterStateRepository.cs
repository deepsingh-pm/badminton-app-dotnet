using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;

namespace BadmintonTournament.Server.Persistence;

// Single in-process owner of the master JSON file. All writes must go through
// WithLockAsync so concurrent saves never clobber each other. Mirrors the
// `withLock` write queue + `readMaster`/`writeMaster` pair in server.js.
public sealed class MasterStateRepository
{
    private readonly PersistenceOptions _options;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Func<long> _nowMs;
    private readonly string _resolvedOutputDir;

    public MasterStateRepository(IOptions<PersistenceOptions> options, IHostEnvironment env, Func<long>? nowMs = null)
        : this(options.Value, env.ContentRootPath, nowMs) { }

    // Test seam — accepts the resolved content root + an injectable clock so
    // migrations and timestamp generation are deterministic in unit tests.
    public MasterStateRepository(PersistenceOptions options, string contentRootPath, Func<long>? nowMs = null)
    {
        _options = options;
        _resolvedOutputDir = options.ResolveOutputDirectory(contentRootPath);
        _jsonOptions = JsonOptionsFactory.Create(options.PrettyPrint);
        _nowMs = nowMs ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        Directory.CreateDirectory(_resolvedOutputDir);
    }

    public string MasterFilePath => Path.Combine(_resolvedOutputDir, _options.MasterFilename);

    public string SqliteExportPath => Path.Combine(_resolvedOutputDir, _options.SqliteExportFilename);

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

    // Read the master file, parse, run migrations, return the v3 state.
    // If the file is missing, return an empty state (matches Node's ENOENT handling).
    public async Task<MasterState> ReadAsync(CancellationToken ct = default)
    {
        var path = MasterFilePath;
        if (!File.Exists(path)) return EmptyState();
        var text = await File.ReadAllTextAsync(path, ct);
        var node = JsonNode.Parse(text);
        if (node is null) return EmptyState();

        var version = node["meta"]?["version"]?.GetValue<int?>()
                     ?? node["version"]?.GetValue<int?>()
                     ?? 1;

        MasterState state = version switch
        {
            < 2 => Migrations.MigrateV1ToV3(node, _jsonOptions, _nowMs),
            < 3 => Migrations.MigrateV2ToV3(node, _jsonOptions, _nowMs),
            _ => DeserializeV3(node, text)
        };

        return NormalizePlayers(state);
    }

    private MasterState DeserializeV3(JsonNode node, string text)
    {
        // Defensive — meta.defaults is supposed to exist in v3 but null-coalesce
        // to the canonical defaults if the file was hand-edited.
        var state = JsonSerializer.Deserialize<MasterState>(text, _jsonOptions) ?? EmptyState();
        var defaults = MatchPrecompute.ValidRulesOr(state.Meta?.Defaults, MatchPrecompute.DefaultRules);
        return state with
        {
            Meta = (state.Meta ?? new Meta(3, null, defaults)) with { Version = 3, Defaults = defaults },
            Live = state.Live ?? new Live(null, null),
            Players = state.Players ?? new Dictionary<string, Player>(),
            Tournaments = state.Tournaments ?? new Dictionary<string, Tournament>(),
            Groups = state.Groups ?? new Dictionary<string, Group>(),
            Matches = state.Matches ?? new Dictionary<string, Match>()
        };
    }

    // Atomically write the file. Stamps meta.version=3 + meta.updatedAt, runs
    // NormalizePlayers and ComputeLive so the file on disk is always
    // canonically shaped — callers don't have to remember to do this.
    public async Task WriteAsync(MasterState state, CancellationToken ct = default)
    {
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
        var text = JsonSerializer.Serialize(stamped, _jsonOptions);
        await AtomicWriteAsync(MasterFilePath, text, ct);

        // Best-effort SQLite export — JSON is authoritative. A failed
        // export is logged but does not propagate; the master file on
        // disk is already current. The export rebuilds the entire DB
        // from `stamped`, so the next successful write closes any
        // intermediate gap left by an earlier failure.
        if (_options.EnableSqliteExport)
        {
            try
            {
                await SqliteExporter.ExportAsync(stamped, SqliteExportPath, ct);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[SqliteExporter] export failed (JSON write was OK): {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    // The serialized read-mutate-write pipeline. Concurrent callers queue on
    // _gate so two simultaneous WithLockAsync calls cannot interleave their
    // file writes. The mutator returns (next state, result) — result is the
    // value handed back to the caller.
    public async Task<T> WithLockAsync<T>(Func<MasterState, Task<(MasterState NextState, T Result)>> mutator, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var current = await ReadAsync(ct);
            var (next, result) = await mutator(current);
            await WriteAsync(next, ct);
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
    // { code, name } object form. Bare-string codes (legacy) are upgraded via
    // the Countries lookup. Empty / missing country becomes null.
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

    public static Live ComputeLive(MasterState state) => Migrations.ComputeLive(state);

    private static async Task AtomicWriteAsync(string filePath, string data, CancellationToken ct)
    {
        var tmp = $"{filePath}.tmp.{Environment.ProcessId}.{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";
        await File.WriteAllTextAsync(tmp, data, ct);
        // File.Move with overwrite=true is atomic on Windows (MoveFileEx +
        // REPLACE_EXISTING) and atomic on POSIX (rename(2)). Matches the Node
        // `fs.rename(tmp, filePath)` semantics.
        File.Move(tmp, filePath, overwrite: true);
    }
}
