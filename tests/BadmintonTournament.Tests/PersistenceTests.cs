using System.Text.Json;
using System.Text.Json.Nodes;
using BadmintonTournament.Server.Persistence;
using BadmintonTournament.Server.Persistence.Entities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace BadmintonTournament.Tests;

// EF Core / SQLite integration tests for the v2 persistence layer. The repo
// surface is unchanged from v1 (ReadAsync / WriteAsync / WithLockAsync /
// NormalizePlayers / ComputeLive); these tests pin the contract and verify
// that the SQLite primary + JSON-export-on-the-side architecture preserves
// the v1 round-trip semantics, concurrency guarantees, and on-disk file
// hygiene that downstream Wasp / ODBC consumers rely on.
public class PersistenceTests
{
    private const string NodeFixturePath = @"c:\Users\mandeep\source\repos\Badminton App\scoring-output\badminton.json";

    private static string TestDataDir =>
        Path.Combine(AppContext.BaseDirectory, "TestData");

    private static MasterStateRepository BuildRepo(string outputDir, bool prettyPrint = true, bool enableJsonExport = true, long fixedNow = 1778100000000L)
    {
        var options = new PersistenceOptions
        {
            OutputDirectory = outputDir,
            MasterFilename = "badminton.json",
            PrettyPrint = prettyPrint,
            EnableJsonExport = enableJsonExport,
            JsonExportFilename = "badminton-export.json",
        };
        return new MasterStateRepository(options, contentRootPath: outputDir, nowMs: () => fixedNow);
    }

    private static string MakeTempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "BadmintonTournament.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    // Smallest viable end-to-end state: one tournament, two teams, one match
    // between them. Touches every table — Tournament, Team, TeamPlayer (via
    // PlayerIds), Group (none), Match, Game.
    private static MasterState BuildSimpleState()
    {
        var teamA = new Team("tm_a", 1, "Alpha", new List<string> { "p_a" }, new List<string> { "Alpha" });
        var teamB = new Team("tm_b", 2, "Beta",  new List<string> { "p_b" }, new List<string> { "Beta"  });
        var match = new Match
        {
            Id = "m_x",
            TournamentId = "trn_x",
            TournamentName = "Tournament X",
            Stage = "dayMatch",
            StageLabel = "Quick Match",
            TeamA = new MatchTeam("tm_a", "Alpha", 1, new() { new TeamPlayer("p_a", "Alpha", new Country("IN", "India"), "") }),
            TeamB = new MatchTeam("tm_b", "Beta",  2, new() { new TeamPlayer("p_b", "Beta",  new Country("CN", "China"), "") }),
            Games = new() { new Game(11, 7, null) { Servers = new() { "p_a", "p_a", "p_b" } } },
            CurrentGame = new CurrentGame(0, 11, 7),
            GamesWonA = 0, GamesWonB = 0, Complete = false,
            WinnerTeamId = null, WinnerLabel = null,
            ServingPlayerId = "p_a",
            CreatedAt = 1700000000000L,
            UpdatedAt = 1700000000050L,
        };
        return MasterStateRepository.EmptyState() with
        {
            Players = new Dictionary<string, Player>
            {
                ["p_a"] = new Player("p_a", "Alpha", new Country("IN", "India"), "", "2026-01-01T00:00:00.000Z"),
                ["p_b"] = new Player("p_b", "Beta",  new Country("CN", "China"), "", "2026-01-01T00:00:00.000Z"),
            },
            Tournaments = new Dictionary<string, Tournament>
            {
                ["trn_x"] = new Tournament
                {
                    Id = "trn_x", Name = "Tournament X",
                    Type = "dayMatch", Format = "singles", Status = "live",
                    Rules = new Rules(21, 30, 2),
                    Teams = new() { teamA, teamB },
                    MatchIds = new() { "m_x" },
                    CreatedAt = 1700000000000L,
                    UpdatedAt = 1700000000050L,
                },
            },
            Matches = new Dictionary<string, Match> { ["m_x"] = match },
        };
    }

    // ============================================================
    // Round-trip: state -> SQLite -> state
    // ============================================================

    [Fact]
    public async Task Empty_state_is_used_when_database_is_missing()
    {
        var dir = MakeTempDir();
        var repo = BuildRepo(dir);
        var state = await repo.ReadAsync();
        Assert.Equal(3, state.Meta.Version);
        Assert.Empty(state.Players);
        Assert.Empty(state.Tournaments);
        Assert.Empty(state.Matches);
    }

    [Fact]
    public async Task Write_then_read_via_fresh_repo_returns_equivalent_state()
    {
        // The cache in a single repo instance could mask a real persistence
        // bug. Spinning up a second repo against the same SQLite file
        // exercises the full hydrate path off disk.
        var dir = MakeTempDir();
        var seeded = BuildSimpleState();

        var first = BuildRepo(dir);
        await first.WriteAsync(seeded);

        var second = BuildRepo(dir);
        var read = await second.ReadAsync();

        Assert.Equal(2, read.Players.Count);
        Assert.Single(read.Tournaments);
        Assert.Single(read.Matches);

        var t = read.Tournaments["trn_x"];
        Assert.Equal("Tournament X", t.Name);
        Assert.Equal(2, t.Teams.Count);
        Assert.Equal(new Rules(21, 30, 2), t.Rules);

        var m = read.Matches["m_x"];
        Assert.Equal("p_a", m.ServingPlayerId);
        Assert.Equal(new[] { "p_a", "p_a", "p_b" }, m.Games[0].Servers);
        Assert.NotNull(m.TeamA);
        Assert.Equal("Alpha", m.TeamA!.Label);
        Assert.Equal("IN", m.TeamA!.Players[0].Country?.Code);
    }

    [Fact]
    public async Task Match_round_trip_preserves_servingPlayerId_and_per_game_servers()
    {
        var dir = MakeTempDir();
        var repo = BuildRepo(dir);

        var seeded = BuildSimpleState();
        // Override the match to exercise the multi-server log we care about.
        var m = seeded.Matches["m_x"] with
        {
            Games = new() { new Game(2, 1, null) { Servers = new() { "p_a", "p_a", "p_b" } } },
            CurrentGame = new CurrentGame(0, 2, 1),
            ServingPlayerId = "p_a",
        };
        await repo.WriteAsync(seeded with { Matches = new Dictionary<string, Match> { ["m_x"] = m } });

        // Read back through a brand new repo so the assertion exercises the
        // full SQLite hydrate path, not just the in-memory cache.
        var fresh = BuildRepo(dir);
        var readBack = await fresh.ReadAsync();
        var rm = readBack.Matches["m_x"];

        Assert.Equal("p_a", rm.ServingPlayerId);
        Assert.Equal(3, rm.Games[0].Servers.Count);
        Assert.Equal(new[] { "p_a", "p_a", "p_b" }, rm.Games[0].Servers);
    }

    [Fact]
    public async Task Match_round_trip_preserves_per_rally_scorers()
    {
        // Pin that the per-rally scoring side survives the SQL persist + JSON
        // export + SQL hydrate cycle. Without this the client-side undo fix
        // would lose its source of truth on every save/reload and silently
        // fall back to deriving from the service log — equivalent in
        // happy-path cases but defensive coverage matters for service-flip
        // edge cases the derivation has to reconstruct.
        var dir = MakeTempDir();
        var repo = BuildRepo(dir);

        var seeded = BuildSimpleState();
        var m = seeded.Matches["m_x"] with
        {
            Games = new() { new Game(2, 1, null)
            {
                Servers = new() { "p_a", "p_a", "p_b" },
                Scorers = new() { "A", "A", "B" },
            } },
            CurrentGame = new CurrentGame(0, 2, 1),
            ServingPlayerId = "p_a",
        };
        await repo.WriteAsync(seeded with { Matches = new Dictionary<string, Match> { ["m_x"] = m } });

        var fresh = BuildRepo(dir);
        var readBack = await fresh.ReadAsync();
        var rm = readBack.Matches["m_x"];

        Assert.Equal(new[] { "A", "A", "B" }, rm.Games[0].Scorers);
    }

    [Fact]
    public async Task Match_with_no_serving_metadata_round_trips_to_null_and_empty_servers()
    {
        var dir = MakeTempDir();
        var repo = BuildRepo(dir);

        var seeded = BuildSimpleState();
        var m = seeded.Matches["m_x"] with
        {
            Games = new() { new Game(5, 3, null) { Servers = new List<string>() } },
            CurrentGame = new CurrentGame(0, 5, 3),
            ServingPlayerId = null,
        };
        await repo.WriteAsync(seeded with { Matches = new Dictionary<string, Match> { ["m_x"] = m } });

        var fresh = BuildRepo(dir);
        var readBack = await fresh.ReadAsync();
        var rm = readBack.Matches["m_x"];

        Assert.Null(rm.ServingPlayerId);
        Assert.Empty(rm.Games[0].Servers);
    }

    [Fact]
    public async Task Tournament_round_trip_preserves_bracket_rounds_and_match_ids()
    {
        // Bracket lives in a JSON column; this guards against accidentally
        // dropping the field during entity refactors.
        var dir = MakeTempDir();
        var repo = BuildRepo(dir);

        var seeded = BuildSimpleState();
        var t = seeded.Tournaments["trn_x"] with
        {
            Type = "tournament",
            Bracket = new Bracket(
                new List<string> { "QF", "SF", "F" },
                new Dictionary<string, List<string>>
                {
                    ["QF"] = new() { "m_qf1", "m_qf2" },
                    ["SF"] = new() { "m_sf1" },
                    ["F"]  = new() { "m_f1" },
                }
            ),
        };
        await repo.WriteAsync(seeded with { Tournaments = new Dictionary<string, Tournament> { ["trn_x"] = t } });

        var fresh = BuildRepo(dir);
        var read = await fresh.ReadAsync();
        var rt = read.Tournaments["trn_x"];
        Assert.NotNull(rt.Bracket);
        Assert.Equal(new[] { "QF", "SF", "F" }, rt.Bracket!.Rounds);
        Assert.Equal(new[] { "m_qf1", "m_qf2" }, rt.Bracket.MatchIdsByRound["QF"]);
    }

    // ============================================================
    // Concurrency
    // ============================================================

    [Fact]
    public async Task WithLockAsync_serializes_concurrent_writers()
    {
        var dir = MakeTempDir();
        var repo = BuildRepo(dir);
        await repo.WriteAsync(MasterStateRepository.EmptyState());

        var tasks = Enumerable.Range(0, 25).Select(i => repo.WithLockAsync(async state =>
        {
            await Task.Yield();
            var players = new Dictionary<string, Player>(state.Players)
            {
                [$"p_{i}"] = new Player($"p_{i}", $"Player {i}", new Country("IN", "India"), "", "2026-01-01T00:00:00.000Z")
            };
            return (state with { Players = players }, (object?)null);
        })).ToArray();

        await Task.WhenAll(tasks);

        var final = await repo.ReadAsync();
        Assert.Equal(25, final.Players.Count);
    }

    // ============================================================
    // Database file + schema layout
    // ============================================================

    [Fact]
    public async Task Sqlite_database_file_is_created_in_output_directory_after_first_write()
    {
        var dir = MakeTempDir();
        var repo = BuildRepo(dir);
        await repo.WriteAsync(BuildSimpleState());
        Assert.True(File.Exists(repo.DatabasePath), $"missing: {repo.DatabasePath}");
    }

    [Fact]
    public async Task Sqlite_schema_has_the_expected_indexes_and_tables()
    {
        var dir = MakeTempDir();
        var repo = BuildRepo(dir);
        await repo.WriteAsync(BuildSimpleState());

        await using var conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = repo.DatabasePath,
            Mode = SqliteOpenMode.ReadOnly,
        }.ToString());
        await conn.OpenAsync();

        var tables = ReadStringColumn(conn, "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' ORDER BY name");
        foreach (var expected in new[]
        {
            "Games", "GroupTeams", "Groups", "Live", "Matches", "Meta",
            "Players", "TeamPlayers", "Teams", "Tournaments",
        })
        {
            Assert.Contains(expected, tables);
        }

        var indexes = ReadStringColumn(conn, "SELECT name FROM sqlite_master WHERE type='index' AND name NOT LIKE 'sqlite_%' ORDER BY name");
        foreach (var idx in new[]
        {
            "IX_Games_MatchId", "IX_Groups_TournamentId", "IX_Matches_Complete",
            "IX_Matches_Stage", "IX_Matches_TournamentId", "IX_Matches_WinnerTeamId",
            "IX_Players_CountryCode", "IX_Teams_TournamentId",
        })
        {
            Assert.Contains(idx, indexes);
        }
    }

    [Fact]
    public async Task Sqlite_tables_populate_for_a_simple_state()
    {
        var dir = MakeTempDir();
        var repo = BuildRepo(dir);
        await repo.WriteAsync(BuildSimpleState());

        await using var conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = repo.DatabasePath,
            Mode = SqliteOpenMode.ReadOnly,
        }.ToString());
        await conn.OpenAsync();

        Assert.Equal(2, Scalar(conn, "SELECT COUNT(*) FROM Players"));
        Assert.Equal(1, Scalar(conn, "SELECT COUNT(*) FROM Tournaments"));
        Assert.Equal(2, Scalar(conn, "SELECT COUNT(*) FROM Teams"));
        Assert.Equal(2, Scalar(conn, "SELECT COUNT(*) FROM TeamPlayers"));
        Assert.Equal(1, Scalar(conn, "SELECT COUNT(*) FROM Matches"));
        Assert.Equal(1, Scalar(conn, "SELECT COUNT(*) FROM Games"));
    }

    // ============================================================
    // JSON export
    // ============================================================

    [Fact]
    public async Task Json_export_file_appears_after_a_write()
    {
        var dir = MakeTempDir();
        var repo = BuildRepo(dir, enableJsonExport: true);
        await repo.WriteAsync(BuildSimpleState());

        Assert.True(File.Exists(repo.JsonExportPath), $"missing: {repo.JsonExportPath}");
        var raw = await File.ReadAllTextAsync(repo.JsonExportPath);
        var node = JsonNode.Parse(raw)!;
        Assert.True(node["tournaments"]!.AsObject().ContainsKey("trn_x"));
        Assert.True(node["matches"]!.AsObject().ContainsKey("m_x"));
    }

    [Fact]
    public async Task Json_export_disabled_via_config_does_not_create_a_file()
    {
        var dir = MakeTempDir();
        var repo = BuildRepo(dir, enableJsonExport: false);
        await repo.WriteAsync(BuildSimpleState());

        Assert.False(File.Exists(repo.JsonExportPath));
        // SQL write still succeeded — that's the contract.
        Assert.True(File.Exists(repo.DatabasePath));
    }

    [Fact]
    public async Task Json_export_uses_LF_line_endings_with_no_CR_bytes()
    {
        // Node's JSON.stringify always writes LF on every platform; .NET's
        // default WriteIndented uses Environment.NewLine, which is CRLF on
        // Windows. JsonOptionsFactory pins NewLine = "\n" — verify the
        // bytes on disk match.
        var dir = MakeTempDir();
        var repo = BuildRepo(dir, prettyPrint: true);
        var seeded = MasterStateRepository.EmptyState() with
        {
            Players = new Dictionary<string, Player>
            {
                ["p1"] = new Player("p1", "P1", new Country("IN", "India"), "", "2026-01-01T00:00:00.000Z"),
                ["p2"] = new Player("p2", "P2", new Country("CN", "China"), "", "2026-01-01T00:00:00.000Z"),
            }
        };
        await repo.WriteAsync(seeded);

        var bytes = await File.ReadAllBytesAsync(repo.JsonExportPath);
        var crCount = bytes.Count(b => b == (byte)'\r');
        var lfCount = bytes.Count(b => b == (byte)'\n');

        Assert.Equal(0, crCount);
        Assert.True(lfCount > 0, "pretty-printed output must contain at least one line break");
    }

    [Fact]
    public async Task Json_export_does_not_leave_stale_tmp_files_in_steady_state()
    {
        var dir = MakeTempDir();
        var repo = BuildRepo(dir);
        await repo.WriteAsync(BuildSimpleState());
        await repo.WriteAsync(BuildSimpleState());
        await repo.WriteAsync(BuildSimpleState());

        var leftovers = Directory.EnumerateFiles(dir, "badminton-export.json.tmp.*").ToList();
        Assert.Empty(leftovers);
    }

    // ============================================================
    // v1 (JSON-primary) -> v2 (SQL-primary) in-place upgrade
    // ============================================================

    [Fact]
    public async Task Legacy_v1_json_file_is_imported_into_sqlite_and_renamed_to_bak_on_first_read()
    {
        // Drop a v1 master file in the output dir BEFORE the repo initializes.
        // First ReadAsync must:
        //   (1) detect the file,
        //   (2) parse it through the v1/v2/v3 migration framework,
        //   (3) populate the SQLite database,
        //   (4) rename the JSON file to <name>.v1.bak.
        var dir = MakeTempDir();
        var legacyJson = """
        {
          "meta": { "version": 3, "updatedAt": null, "defaults": { "pointsToWin": 21, "pointsCap": 30, "gamesToWin": 2 } },
          "live": { "currentMatchId": null, "nextMatchId": null },
          "players": {
            "p_legacy": { "id": "p_legacy", "name": "Legacy P", "country": { "code": "IN", "name": "India" }, "photo": "", "createdAt": "2026-01-01T00:00:00.000Z" }
          },
          "tournaments": {},
          "groups": {},
          "matches": {}
        }
        """;
        await File.WriteAllTextAsync(Path.Combine(dir, "badminton.json"), legacyJson);

        var repo = BuildRepo(dir);
        var state = await repo.ReadAsync();

        Assert.True(state.Players.ContainsKey("p_legacy"));
        Assert.Equal("Legacy P", state.Players["p_legacy"].Name);

        // The legacy file was renamed.
        Assert.False(File.Exists(Path.Combine(dir, "badminton.json")));
        Assert.True(File.Exists(Path.Combine(dir, "badminton.json.v1.bak")));

        // The database file exists with the imported data.
        Assert.True(File.Exists(repo.DatabasePath));
    }

    [Fact]
    public async Task Legacy_v1_import_does_not_run_a_second_time_on_subsequent_starts()
    {
        var dir = MakeTempDir();
        var legacyJson = """
        {
          "meta": { "version": 3, "updatedAt": null, "defaults": { "pointsToWin": 21, "pointsCap": 30, "gamesToWin": 2 } },
          "live": { "currentMatchId": null, "nextMatchId": null },
          "players": { "p_one": { "id": "p_one", "name": "One", "country": null, "photo": "", "createdAt": null } },
          "tournaments": {}, "groups": {}, "matches": {}
        }
        """;
        await File.WriteAllTextAsync(Path.Combine(dir, "badminton.json"), legacyJson);

        var first = BuildRepo(dir);
        await first.ReadAsync();
        // First ReadAsync did the import; the .bak now exists.

        // Re-create the legacy file (e.g. someone restored it from backup).
        // The repo must NOT import it again — the database already has data.
        var stale = """
        {
          "meta": { "version": 3, "updatedAt": null, "defaults": { "pointsToWin": 21, "pointsCap": 30, "gamesToWin": 2 } },
          "live": { "currentMatchId": null, "nextMatchId": null },
          "players": { "p_replaced": { "id": "p_replaced", "name": "Stale", "country": null, "photo": "", "createdAt": null } },
          "tournaments": {}, "groups": {}, "matches": {}
        }
        """;
        await File.WriteAllTextAsync(Path.Combine(dir, "badminton.json"), stale);

        var second = BuildRepo(dir);
        var state = await second.ReadAsync();
        Assert.True(state.Players.ContainsKey("p_one"));
        Assert.False(state.Players.ContainsKey("p_replaced"));
    }

    [Fact]
    public async Task Reads_real_node_v3_fixture_via_legacy_import_and_normalizes_country_fields()
    {
        // Skip gracefully if the Node fixture isn't present (e.g. CI).
        if (!File.Exists(NodeFixturePath)) return;

        var dir = MakeTempDir();
        File.Copy(NodeFixturePath, Path.Combine(dir, "badminton.json"), overwrite: true);
        var repo = BuildRepo(dir);
        var state = await repo.ReadAsync();

        // Fixture contents (as of 2026-05-07) — survive the v1 import.
        Assert.Equal(3, state.Meta.Version);
        Assert.Equal(4, state.Tournaments.Count);
        Assert.Equal(4, state.Matches.Count);
        Assert.Equal(4, state.Players.Count);

        foreach (var (id, p) in state.Players)
        {
            Assert.NotNull(p.Country);
            Assert.False(string.IsNullOrEmpty(p.Country!.Code), $"player {id} has empty country code");
            Assert.False(string.IsNullOrEmpty(p.Country.Name), $"player {id} has empty country name");
        }

        foreach (var (mid, m) in state.Matches)
        {
            foreach (var p in (m.TeamA?.Players ?? new()).Concat(m.TeamB?.Players ?? new()))
            {
                if (p.Country is null) continue;
                Assert.False(string.IsNullOrEmpty(p.Country.Code), $"match {mid} player {p.Id} has empty country code");
                Assert.False(string.IsNullOrEmpty(p.Country.Name), $"match {mid} player {p.Id} has empty country name");
            }
        }
    }

    // ============================================================
    // v1/v2/v3 migration framework parity (LegacyJsonImporter still
    // delegates to StateBuilder.cs for the actual JSON -> v3 conversion)
    // ============================================================

    [Fact]
    public void Migrates_v1_to_v3_with_node_parity()
    {
        AssertMigrationMatchesNodeFixture("v1.input.json", "v1.expected.json", isV1: true);
    }

    [Fact]
    public void Migrates_v2_to_v3_with_node_parity()
    {
        AssertMigrationMatchesNodeFixture("v2.input.json", "v2.expected.json", isV1: false);
    }

    // ============================================================
    // NormalizePlayers contract (unchanged from v1)
    // ============================================================

    [Fact]
    public void NormalizePlayers_leaves_object_form_untouched_and_fills_missing_name()
    {
        var input = MasterStateRepository.EmptyState() with
        {
            Players = new Dictionary<string, Player>
            {
                ["p1"] = new Player("p1", "P1", new Country("IN", "India"), "", null),
                ["p2"] = new Player("p2", "P2", new Country("CN", ""),       "", null),
                ["p3"] = new Player("p3", "P3", null,                        "", null),
            }
        };

        var normalized = MasterStateRepository.NormalizePlayers(input);

        Assert.Equal("India", normalized.Players["p1"].Country!.Name);
        Assert.Equal("China", normalized.Players["p2"].Country!.Name);
        Assert.Null(normalized.Players["p3"].Country);
    }

    // ============================================================
    // helpers
    // ============================================================

    private static long Scalar(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    private static List<string> ReadStringColumn(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        using var rdr = cmd.ExecuteReader();
        var rows = new List<string>();
        while (rdr.Read()) rows.Add(rdr.GetString(0));
        return rows;
    }

    private static void AssertMigrationMatchesNodeFixture(string inputName, string expectedName, bool isV1)
    {
        var inputPath = Path.Combine(TestDataDir, inputName);
        var expectedPath = Path.Combine(TestDataDir, expectedName);
        Assert.True(File.Exists(inputPath), $"missing fixture: {inputPath}");
        Assert.True(File.Exists(expectedPath), $"missing fixture: {expectedPath}");

        var inputText = File.ReadAllText(inputPath);
        var inputNode = JsonNode.Parse(inputText)!;

        const long fixedNow = 1778100000000L;
        var jsonOptions = JsonOptionsFactory.Create(prettyPrint: true);
        var actual = isV1
            ? StateBuilder.MigrateV1ToV3(inputNode, jsonOptions, () => fixedNow)
            : StateBuilder.MigrateV2ToV3(inputNode, jsonOptions, () => fixedNow);
        actual = MasterStateRepository.NormalizePlayers(actual);

        var actualJson = JsonSerializer.Serialize(actual, jsonOptions);
        var expectedJson = File.ReadAllText(expectedPath);

        AssertJsonDeepEqual(actualJson, expectedJson);
    }

    private static void AssertJsonDeepEqual(string actual, string expected, IEnumerable<string>? ignorePaths = null)
    {
        var ignore = new HashSet<string>(ignorePaths ?? Array.Empty<string>());
        var actualNode = JsonNode.Parse(actual);
        var expectedNode = JsonNode.Parse(expected);
        var diff = FindFirstDifference(actualNode, expectedNode, "$", ignore);
        if (diff is not null)
            Assert.Fail(diff);
    }

    private static string? FindFirstDifference(JsonNode? a, JsonNode? b, string path, HashSet<string> ignore)
    {
        if (ignore.Contains(path)) return null;
        if (a is null && b is null) return null;
        if (a is null || b is null)
            return $"At {path}: one side null (actual: {a?.ToJsonString() ?? "null"}, expected: {b?.ToJsonString() ?? "null"})";

        if (a is JsonObject ao && b is JsonObject bo)
        {
            var aKeys = ao.Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
            var bKeys = bo.Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
            if (!aKeys.SequenceEqual(bKeys))
            {
                var only = string.Join(",", aKeys.Except(bKeys));
                var missing = string.Join(",", bKeys.Except(aKeys));
                return $"At {path}: key mismatch (only-in-actual: [{only}], only-in-expected: [{missing}])";
            }
            foreach (var k in aKeys)
            {
                var d = FindFirstDifference(ao[k], bo[k], $"{path}.{k}", ignore);
                if (d is not null) return d;
            }
            return null;
        }

        if (a is JsonArray aa && b is JsonArray ba)
        {
            if (aa.Count != ba.Count)
                return $"At {path}: array length {aa.Count} != {ba.Count}";
            for (int i = 0; i < aa.Count; i++)
            {
                var d = FindFirstDifference(aa[i], ba[i], $"{path}[{i}]", ignore);
                if (d is not null) return d;
            }
            return null;
        }

        var aText = a.ToJsonString();
        var bText = b.ToJsonString();
        if (aText != bText)
            return $"At {path}: actual={aText} expected={bText}";
        return null;
    }
}
