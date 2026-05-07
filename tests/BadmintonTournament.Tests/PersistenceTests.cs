using System.Text.Json;
using System.Text.Json.Nodes;
using BadmintonTournament.Server.Persistence;

namespace BadmintonTournament.Tests;

public class PersistenceTests
{
    // The real Node-app fixture committed at HEAD. Lives outside this repo
    // by design — we reference it through an absolute path because the
    // fixture is the contract.
    private const string NodeFixturePath = @"c:\Users\mandeep\source\repos\Badminton App\scoring-output\badminton.json";

    private static string TestDataDir =>
        Path.Combine(AppContext.BaseDirectory, "TestData");

    private static MasterStateRepository BuildRepo(string outputDir, bool prettyPrint = true, long fixedNow = 1778100000000L)
    {
        var options = new PersistenceOptions
        {
            OutputDirectory = outputDir,
            MasterFilename = "badminton.json",
            PrettyPrint = prettyPrint,
        };
        return new MasterStateRepository(options, contentRootPath: outputDir, nowMs: () => fixedNow);
    }

    private static string MakeTempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "BadmintonTournament.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public async Task Reads_real_node_v3_fixture_and_normalizes_country_fields()
    {
        // Skip gracefully if the Node fixture isn't present (e.g. CI).
        if (!File.Exists(NodeFixturePath)) return;

        var dir = MakeTempDir();
        File.Copy(NodeFixturePath, Path.Combine(dir, "badminton.json"), overwrite: true);
        var repo = BuildRepo(dir);
        var state = await repo.ReadAsync();

        // Fixture contents (as of 2026-05-07):
        Assert.Equal(3, state.Meta.Version);
        Assert.Equal(4, state.Tournaments.Count);
        Assert.Equal(4, state.Matches.Count);
        Assert.Equal(4, state.Players.Count);

        // Every player country must be a Country object after normalization (never a bare string).
        foreach (var (id, p) in state.Players)
        {
            Assert.NotNull(p.Country);
            Assert.False(string.IsNullOrEmpty(p.Country!.Code), $"player {id} has empty country code");
            Assert.False(string.IsNullOrEmpty(p.Country.Name), $"player {id} has empty country name");
        }

        // Every match team-player country must also be the object form
        // (the converter normalizes any legacy bare-string entries on read).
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

    [Fact]
    public async Task Round_trips_real_node_v3_fixture_to_a_deep_equal_state()
    {
        if (!File.Exists(NodeFixturePath)) return;

        var dir = MakeTempDir();
        File.Copy(NodeFixturePath, Path.Combine(dir, "badminton.json"), overwrite: true);
        var repo = BuildRepo(dir);

        var first = await repo.ReadAsync();
        await repo.WriteAsync(first);
        var second = await repo.ReadAsync();

        // Compare structurally, not byte-wise: round-trip normalizes legacy
        // bare-string countries and stamps a fresh meta.updatedAt.
        var firstJson = SerializeForCompare(first, repo);
        var secondJson = SerializeForCompare(second, repo);
        AssertJsonDeepEqual(firstJson, secondJson, ignorePaths: new[] { "$.meta.updatedAt" });
    }

    [Fact]
    public async Task WithLockAsync_serializes_concurrent_writers()
    {
        var dir = MakeTempDir();
        var repo = BuildRepo(dir);
        await repo.WriteAsync(MasterStateRepository.EmptyState());

        var tasks = Enumerable.Range(0, 25).Select(i => repo.WithLockAsync(async state =>
        {
            // Simulate a non-trivial mutation. Each iteration reads + adds one player.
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

    [Fact]
    public async Task Persisted_file_uses_LF_line_endings_with_no_CR_bytes()
    {
        // Node's JSON.stringify always writes LF on every platform; .NET's
        // default WriteIndented uses Environment.NewLine, which is CRLF on
        // Windows. JsonOptionsFactory pins NewLine = "\n" — verify the
        // bytes on disk match.
        var dir = MakeTempDir();
        var repo = BuildRepo(dir, prettyPrint: true);
        // Seed enough state that the indented output has multiple lines.
        var seeded = MasterStateRepository.EmptyState() with
        {
            Players = new Dictionary<string, Player>
            {
                ["p1"] = new Player("p1", "P1", new Country("IN", "India"), "", "2026-01-01T00:00:00.000Z"),
                ["p2"] = new Player("p2", "P2", new Country("CN", "China"), "", "2026-01-01T00:00:00.000Z"),
            }
        };
        await repo.WriteAsync(seeded);

        var bytes = await File.ReadAllBytesAsync(repo.MasterFilePath);
        var crCount = bytes.Count(b => b == (byte)'\r');
        var lfCount = bytes.Count(b => b == (byte)'\n');

        Assert.Equal(0, crCount);
        Assert.True(lfCount > 0, "pretty-printed output must contain at least one line break");
    }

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

    [Fact]
    public async Task Empty_state_is_used_when_master_file_is_missing()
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
    public async Task Atomic_write_does_not_leave_stale_tmp_files_in_steady_state()
    {
        var dir = MakeTempDir();
        var repo = BuildRepo(dir);
        await repo.WriteAsync(MasterStateRepository.EmptyState());
        await repo.WriteAsync(MasterStateRepository.EmptyState());
        await repo.WriteAsync(MasterStateRepository.EmptyState());

        var leftovers = Directory.EnumerateFiles(dir, "badminton.json.tmp.*").ToList();
        Assert.Empty(leftovers);
    }

    [Fact]
    public async Task Match_round_trip_preserves_servingPlayerId_and_per_game_servers()
    {
        var dir = MakeTempDir();
        var repo = BuildRepo(dir);

        var seeded = MasterStateRepository.EmptyState() with
        {
            Players = new Dictionary<string, Player>
            {
                ["p_a"] = new Player("p_a", "A", null, "", null),
                ["p_b"] = new Player("p_b", "B", null, "", null),
            },
            Matches = new Dictionary<string, Match>
            {
                ["m_svc"] = new Match
                {
                    Id = "m_svc",
                    TournamentId = "trn_x",
                    TournamentName = null,
                    Stage = "dayMatch",
                    StageLabel = "Quick Match",
                    TeamA = new MatchTeam("tm_a", "A", 1, new() { new TeamPlayer("p_a", "A", null, "") }),
                    TeamB = new MatchTeam("tm_b", "B", 2, new() { new TeamPlayer("p_b", "B", null, "") }),
                    Games = new()
                    {
                        new Game(2, 1, null) { Servers = new() { "p_a", "p_a", "p_b" } },
                    },
                    CurrentGame = new CurrentGame(0, 2, 1),
                    GamesWonA = 0, GamesWonB = 0, Complete = false,
                    WinnerTeamId = null, WinnerLabel = null,
                    ServingPlayerId = "p_a",
                    CreatedAt = 1, UpdatedAt = 1,
                },
            },
        };

        await repo.WriteAsync(seeded);
        var readBack = await repo.ReadAsync();
        var m = readBack.Matches["m_svc"];

        Assert.Equal("p_a", m.ServingPlayerId);
        Assert.Equal(3, m.Games[0].Servers.Count);
        Assert.Equal(new[] { "p_a", "p_a", "p_b" }, m.Games[0].Servers);
    }

    [Fact]
    public async Task Pre_existing_match_without_servingPlayerId_defaults_to_null_after_round_trip()
    {
        // Hand-seed a match file in the legacy v3 shape (no servingPlayerId,
        // no games[].servers) and confirm read+write produces servingPlayerId
        // = null and an empty servers array — the migration story for any
        // master file written before this commit.
        var dir = MakeTempDir();
        var legacy = """
        {
          "meta": { "version": 3, "updatedAt": null, "defaults": { "pointsToWin": 21, "pointsCap": 30, "gamesToWin": 2 } },
          "live": { "currentMatchId": null, "nextMatchId": null },
          "players": {},
          "tournaments": {},
          "groups": {},
          "matches": {
            "m_legacy": {
              "id": "m_legacy",
              "tournamentId": "trn_legacy",
              "tournamentName": null,
              "stage": "dayMatch",
              "stageLabel": "Quick Match",
              "teamA": { "id": "tm_a", "label": "A", "seed": 1, "players": [] },
              "teamB": { "id": "tm_b", "label": "B", "seed": 2, "players": [] },
              "games": [{ "scoreA": 5, "scoreB": 3, "winner": null }],
              "currentGame": { "index": 0, "scoreA": 5, "scoreB": 3 },
              "gamesWonA": 0, "gamesWonB": 0,
              "complete": false,
              "winnerTeamId": null, "winnerLabel": null,
              "createdAt": 1, "updatedAt": 1
            }
          }
        }
        """;
        await File.WriteAllTextAsync(Path.Combine(dir, "badminton.json"), legacy);

        var repo = BuildRepo(dir);
        var state = await repo.ReadAsync();
        var m = state.Matches["m_legacy"];

        Assert.Null(m.ServingPlayerId);
        Assert.Empty(m.Games[0].Servers);

        // Round-trip the state and confirm the on-disk shape now includes
        // both fields with their default values (null + empty array).
        await repo.WriteAsync(state);
        var raw = await File.ReadAllTextAsync(Path.Combine(dir, "badminton.json"));
        Assert.Contains("\"servingPlayerId\": null", raw);
        Assert.Contains("\"servers\": []", raw);
    }

    [Fact]
    public void NormalizePlayers_leaves_object_form_untouched_and_fills_missing_name()
    {
        var input = MasterStateRepository.EmptyState() with
        {
            Players = new Dictionary<string, Player>
            {
                ["p1"] = new Player("p1", "P1", new Country("IN", "India"),         "", null),
                // Missing name should be reconstituted via Countries lookup.
                ["p2"] = new Player("p2", "P2", new Country("CN", ""),              "", null),
                ["p3"] = new Player("p3", "P3", null,                                "", null),
            }
        };

        var normalized = MasterStateRepository.NormalizePlayers(input);

        Assert.Equal("India", normalized.Players["p1"].Country!.Name);
        Assert.Equal("China", normalized.Players["p2"].Country!.Name);
        Assert.Null(normalized.Players["p3"].Country);
    }

    // ---------- helpers ----------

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
            ? Migrations.MigrateV1ToV3(inputNode, jsonOptions, () => fixedNow)
            : Migrations.MigrateV2ToV3(inputNode, jsonOptions, () => fixedNow);
        actual = MasterStateRepository.NormalizePlayers(actual);

        var actualJson = JsonSerializer.Serialize(actual, jsonOptions);
        var expectedJson = File.ReadAllText(expectedPath);

        AssertJsonDeepEqual(actualJson, expectedJson);
    }

    private static string SerializeForCompare(MasterState state, MasterStateRepository repo)
        => JsonSerializer.Serialize(state, repo.JsonOptions);

    // Order-insensitive deep equality for two JSON strings. Path-aware error
    // reporting so a mismatch tells us which field broke parity.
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

        // Compare leaves via their canonical JSON form.
        var aText = a.ToJsonString();
        var bText = b.ToJsonString();
        if (aText != bText)
            return $"At {path}: actual={aText} expected={bText}";
        return null;
    }
}
