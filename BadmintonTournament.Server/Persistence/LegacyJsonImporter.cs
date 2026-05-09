using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;

namespace BadmintonTournament.Server.Persistence;

// One-shot upgrade path for v1 deployments. Detection is binary:
//
//   * The SQLite database file is missing.
//   * A legacy <output>/<MasterFilename> JSON file is present.
//
// When both are true, we parse the JSON via the existing v1/v2/v3 migration
// pipeline (StateBuilder.cs handles the legacy schema versions), seed the
// database, and rename the JSON file to <name>.v1.bak so a subsequent run
// won't re-import it. If the rename fails (open file handle, permission),
// the import is treated as failed and the database is dropped — we'd rather
// crash on first start than silently double-import.
//
// "v1" here refers to the JSON-primary persistence story this rewrite
// replaces, not the JSON file's own meta.version (which can be 1, 2, or 3).
internal static class LegacyJsonImporter
{
    public sealed record Result(bool Imported, string? BackupPath);

    // Returns Imported=true when a legacy file existed and got imported.
    // Returns Imported=false (no exception) when there was nothing to do.
    public static async Task<Result> TryImportAsync(
        BadmintonDbContext db,
        string outputDir,
        string masterFilename,
        JsonSerializerOptions jsonOptions,
        Func<long> nowMs,
        CancellationToken ct = default)
    {
        var legacyPath = Path.Combine(outputDir, masterFilename);
        if (!File.Exists(legacyPath))
            return new Result(false, null);

        // Check whether the database is empty — if it has data, the v1 file
        // is presumed to be a stale leftover and we do NOT touch it.
        var anyData = await db.Tournaments.AsNoTracking().AnyAsync(ct)
                   || await db.Players.AsNoTracking().AnyAsync(ct)
                   || await db.Meta.AsNoTracking().AnyAsync(ct);
        if (anyData) return new Result(false, null);

        // ---- Parse the legacy JSON via the v1/v2/v3 migration framework. ----
        var text = await File.ReadAllTextAsync(legacyPath, ct);
        var node = JsonNode.Parse(text);
        if (node is null) return new Result(false, null);

        var version = node["meta"]?["version"]?.GetValue<int?>()
                   ?? node["version"]?.GetValue<int?>()
                   ?? 1;

        MasterState state = version switch
        {
            < 2 => StateBuilder.MigrateV1ToV3(node, jsonOptions, nowMs),
            < 3 => StateBuilder.MigrateV2ToV3(node, jsonOptions, nowMs),
            _ => DeserializeV3(node, text, jsonOptions),
        };
        state = MasterStateRepository.NormalizePlayers(state);
        state = state with { Live = MasterStateRepository.ComputeLive(state) };

        // ---- Persist into the empty DB. ----
        await PersistenceMapper.PersistAsync(db, state, ct);

        // ---- Rename so we never import twice. ----
        var backupPath = legacyPath + ".v1.bak";
        // If a previous failed import already produced a .v1.bak, push it
        // aside with a unique suffix so we never overwrite older data.
        if (File.Exists(backupPath))
        {
            var unique = $"{backupPath}.{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";
            File.Move(backupPath, unique);
        }
        File.Move(legacyPath, backupPath);

        return new Result(true, backupPath);
    }

    private static MasterState DeserializeV3(JsonNode node, string text, JsonSerializerOptions jsonOptions)
    {
        var state = JsonSerializer.Deserialize<MasterState>(text, jsonOptions)
                  ?? MasterStateRepository.EmptyState();
        var defaults = MatchPrecompute.ValidRulesOr(state.Meta?.Defaults, MatchPrecompute.DefaultRules);
        return state with
        {
            Meta = (state.Meta ?? new Meta(3, null, defaults)) with { Version = 3, Defaults = defaults },
            Live = state.Live ?? new Live(null, null),
            Players = state.Players ?? new Dictionary<string, Player>(),
            Tournaments = state.Tournaments ?? new Dictionary<string, Tournament>(),
            Groups = state.Groups ?? new Dictionary<string, Group>(),
            Matches = state.Matches ?? new Dictionary<string, Match>(),
        };
    }
}
