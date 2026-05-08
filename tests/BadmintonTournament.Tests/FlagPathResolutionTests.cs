using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace BadmintonTournament.Tests;

// Locks the flag-path resolution contract:
//   flagPath = "<assets.flags.wasp3dPath>\<filenameValue>.<extension>"
//   filenameValue = country.name when FilenameKey="name", country.code when "code"
//   empty string when country is null OR the chosen filenameValue is empty
//
// Every wasp endpoint that emits a flagPath gets its own test. The
// Wasp3dPath is set to a non-default sentinel ("Z:\Test\Flags\Library")
// so a regression that hard-codes any other path will fail visibly.
//
// Each test gets its own factory + temp dir (IDisposable) so service
// tracking + ComputeLive resolution can't pick up state seeded by an
// earlier test in the same class.
public sealed class FlagPathResolutionTests : IDisposable
{
    private const string TestPathPrefix = @"Z:\Test\Flags\Library";
    private const string DefaultExtension = "png";

    private readonly PerTestFactory _factory;
    private readonly HttpClient _client;

    public FlagPathResolutionTests() : this(filenameKey: "name") { }

    private FlagPathResolutionTests(string filenameKey)
    {
        _factory = new PerTestFactory(TestPathPrefix, filenameKey, DefaultExtension);
        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    // ---------- per-endpoint coverage ----------

    [Fact]
    public async Task CurrentMatch_team_and_per_player_flagPaths_use_configured_prefix()
    {
        var tid = "trn_curr";
        await PutSinglesMatch(tid, servingPlayerId: $"{tid}_pa", matchUpdatedAt: 9_999_999_999_001L);

        var view = await GetJson("/api/wasp/current-match");

        Assert.Equal($@"{TestPathPrefix}\India.png", view["teamA"]!["flagPath"]!.GetValue<string>());
        Assert.Equal($@"{TestPathPrefix}\China.png", view["teamB"]!["flagPath"]!.GetValue<string>());
        Assert.Equal($@"{TestPathPrefix}\India.png", view["teamA"]!["players"]![0]!["flagPath"]!.GetValue<string>());
        Assert.Equal($@"{TestPathPrefix}\China.png", view["teamB"]!["players"]![0]!["flagPath"]!.GetValue<string>());
    }

    [Fact]
    public async Task Upcoming_per_match_flagPaths_use_configured_prefix()
    {
        // Upcoming = unstarted matches, so games[0] must be 0-0.
        var tid = "trn_upc";
        await PutSinglesMatch(tid, servingPlayerId: null, matchUpdatedAt: 9_999_999_999_002L,
            games: new[] { (0, 0, Array.Empty<string>()) });

        var view = await GetJson("/api/wasp/upcoming?limit=5");
        var first = view["matches"]!.AsArray().First(m => m!["matchId"]!.GetValue<string>() == $"{tid}_match")!;

        Assert.Equal($@"{TestPathPrefix}\India.png", first["teamAFlagPath"]!.GetValue<string>());
        Assert.Equal($@"{TestPathPrefix}\China.png", first["teamBFlagPath"]!.GetValue<string>());
    }

    [Fact]
    public async Task Bracket_per_match_flagPaths_use_configured_prefix()
    {
        var tid = "trn_brk";
        await PutTournamentWithBracket(tid);

        var view = await GetJson($"/api/wasp/bracket/{tid}");
        var rounds = view!["rounds"]!.AsArray();
        Assert.NotEmpty(rounds);
        var firstMatch = rounds[0]!["matches"]!.AsArray().First()!;

        Assert.Equal($@"{TestPathPrefix}\India.png", firstMatch["teamAFlagPath"]!.GetValue<string>());
        Assert.Equal($@"{TestPathPrefix}\China.png", firstMatch["teamBFlagPath"]!.GetValue<string>());
    }

    [Fact]
    public async Task Standings_per_row_flagPath_uses_configured_prefix()
    {
        var (tid, gid) = ("trn_std", "g_std");
        await PutTournamentWithGroup(tid, gid);

        var view = await GetJson($"/api/wasp/standings/{gid}");
        var rows = view!["rows"]!.AsArray();
        Assert.Equal(2, rows.Count);

        // Order is W/GD/PD desc — both teams have 0/0/0 here, so we can't
        // assume which row is which. Match by teamLabel instead.
        var alphaRow = rows.First(r => r!["teamLabel"]!.GetValue<string>() == "Alpha")!;
        var betaRow = rows.First(r => r!["teamLabel"]!.GetValue<string>() == "Beta")!;
        Assert.Equal($@"{TestPathPrefix}\India.png", alphaRow["teamFlagPath"]!.GetValue<string>());
        Assert.Equal($@"{TestPathPrefix}\China.png", betaRow["teamFlagPath"]!.GetValue<string>());
    }

    [Fact]
    public async Task Player_top_level_flagPath_uses_configured_prefix()
    {
        var tid = "trn_plr";
        await PutSinglesMatch(tid, servingPlayerId: null, matchUpdatedAt: 9_999_999_999_003L);

        var view = await GetJson($"/api/wasp/players/{tid}_pa");
        Assert.Equal($@"{TestPathPrefix}\India.png", view["flagPath"]!.GetValue<string>());
    }

    // ---------- edge cases ----------

    [Fact]
    public async Task Mixed_country_doubles_team_emits_empty_team_flagPath_with_populated_per_player_paths()
    {
        // teamB = Beta(CN) + BetaB(JP) — mixed.
        var tid = "trn_mixed";
        await PutDoublesMatch(tid, servingPlayerId: null, matchUpdatedAt: 9_999_999_999_004L);

        var view = await GetJson("/api/wasp/current-match");
        var teamB = view["teamB"]!;

        // Team-level: empty (mixed-country teams have no shared flag).
        Assert.Equal("", teamB["flagPath"]!.GetValue<string>());
        // Per-player: each gets their own flagPath under the configured prefix.
        var playerPaths = teamB["players"]!.AsArray()
            .Select(p => p!["flagPath"]!.GetValue<string>()).ToArray();
        Assert.Contains($@"{TestPathPrefix}\China.png", playerPaths);
        Assert.Contains($@"{TestPathPrefix}\Japan.png", playerPaths);
    }

    [Fact]
    public async Task Null_country_player_emits_empty_string_flagPath()
    {
        // Seed a player with no country.
        var pid = "p_no_country";
        var tid = "trn_nullcountry";
        var matchId = $"{tid}_match";
        var teamA = new { id = $"{tid}_a", seed = 1, label = "NoCountry", playerIds = new[] { pid }, playerNames = new[] { "NoCountry" } };
        var teamB = new { id = $"{tid}_b", seed = 2, label = "Beta", playerIds = new[] { $"{tid}_pb" }, playerNames = new[] { "Beta" } };
        var newPlayers = new object[]
        {
            new { id = pid,         name = "NoCountry", country = (object?)null,                              photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
            new { id = $"{tid}_pb", name = "Beta",      country = new { code = "CN", name = "China" }, photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
        };
        await PutTournamentRaw(tid, matchUpdatedAt: 9_999_999_999_005L,
            teams: new object[] { teamA, teamB }, matchId: matchId, teamAId: teamA.id, teamBId: teamB.id,
            servingPlayerId: null,
            games: new object[] { new { scoreA = 0, scoreB = 0, servers = Array.Empty<string>() } },
            newPlayers: newPlayers);

        // Player view: country is null → flagPath is "".
        var pv = await GetJson($"/api/wasp/players/{pid}");
        Assert.Equal("", pv["country"]!.GetValue<string>());
        Assert.Equal("", pv["flagPath"]!.GetValue<string>());

        // Team A in the live match: only player has no country → team-level + per-player both "".
        var cm = await GetJson("/api/wasp/current-match");
        Assert.Equal("", cm["teamA"]!["flagPath"]!.GetValue<string>());
        Assert.Equal("", cm["teamA"]!["players"]![0]!["flagPath"]!.GetValue<string>());
    }

    // ---------- filenameKey="code" variant ----------
    //
    // Subclasses with the alternate config so the "name" (default) tests
    // above stay focused on a single filenameKey shape — and the same
    // resolution logic gets coverage under the "code" path.

    public sealed class WhenFilenameKeyIsCode : IDisposable
    {
        private const string TestPathPrefix = @"Z:\Test\Flags\Library";
        private readonly PerTestFactory _factory;
        private readonly HttpClient _client;

        public WhenFilenameKeyIsCode()
        {
            _factory = new PerTestFactory(TestPathPrefix, filenameKey: "code", extension: "png");
            _client = _factory.CreateClient();
        }

        public void Dispose()
        {
            _client.Dispose();
            _factory.Dispose();
        }

        [Fact]
        public async Task CurrentMatch_flagPath_uses_country_code_as_filename()
        {
            var tid = "trn_code";
            await SeedSinglesMatch(_client, tid, servingPlayerId: $"{tid}_pa",
                matchUpdatedAt: 9_999_999_999_010L);

            var view = await GetJsonFrom(_client, "/api/wasp/current-match");

            Assert.Equal($@"{TestPathPrefix}\IN.png", view["teamA"]!["flagPath"]!.GetValue<string>());
            Assert.Equal($@"{TestPathPrefix}\CN.png", view["teamB"]!["flagPath"]!.GetValue<string>());
            Assert.Equal($@"{TestPathPrefix}\IN.png", view["teamA"]!["players"]![0]!["flagPath"]!.GetValue<string>());
        }

        [Fact]
        public async Task Player_view_flagPath_also_uses_country_code()
        {
            var tid = "trn_code_p";
            await SeedSinglesMatch(_client, tid, servingPlayerId: null,
                matchUpdatedAt: 9_999_999_999_011L);

            var view = await GetJsonFrom(_client, $"/api/wasp/players/{tid}_pa");
            Assert.Equal($@"{TestPathPrefix}\IN.png", view["flagPath"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task Custom_extension_is_respected_in_flagPath()
    {
        // Replace the default factory with one that uses a non-default
        // extension. Confirms the third FlagsOptions field also threads
        // through correctly.
        _client.Dispose();
        _factory.Dispose();
        var custom = new PerTestFactory(TestPathPrefix, filenameKey: "name", extension: "tga");
        try
        {
            using var c = custom.CreateClient();
            var tid = "trn_ext";
            await SeedSinglesMatch(c, tid, servingPlayerId: null, matchUpdatedAt: 9_999_999_999_020L);
            var view = await GetJsonFrom(c, "/api/wasp/current-match");
            Assert.Equal($@"{TestPathPrefix}\India.tga", view["teamA"]!["flagPath"]!.GetValue<string>());
        }
        finally
        {
            custom.Dispose();
        }
    }

    // ---------- helpers ----------

    private Task<JsonNode> GetJson(string path) => GetJsonFrom(_client, path);

    private static async Task<JsonNode> GetJsonFrom(HttpClient client, string path)
    {
        var res = await client.GetAsync(path);
        res.EnsureSuccessStatusCode();
        return JsonNode.Parse(await res.Content.ReadAsStringAsync())!;
    }

    private Task PutSinglesMatch(string tid, string? servingPlayerId, long matchUpdatedAt,
        IEnumerable<(int scoreA, int scoreB, string[] servers)>? games = null)
        => SeedSinglesMatch(_client, tid, servingPlayerId, matchUpdatedAt, games);

    private static async Task SeedSinglesMatch(HttpClient client, string tid, string? servingPlayerId, long matchUpdatedAt,
        IEnumerable<(int scoreA, int scoreB, string[] servers)>? games = null)
    {
        var pa = $"{tid}_pa";
        var pb = $"{tid}_pb";
        var matchId = $"{tid}_match";
        var teamA = new { id = $"{tid}_a", seed = 1, label = "Alpha", playerIds = new[] { pa }, playerNames = new[] { "Alpha" } };
        var teamB = new { id = $"{tid}_b", seed = 2, label = "Beta",  playerIds = new[] { pb }, playerNames = new[] { "Beta"  } };
        var newPlayers = new object[]
        {
            new { id = pa, name = "Alpha", country = new { code = "IN", name = "India" }, photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
            new { id = pb, name = "Beta",  country = new { code = "CN", name = "China" }, photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
        };
        var matchGames = (games ?? new[] { (1, 0, new[] { pa }) })
            .Select(g => new { scoreA = g.scoreA, scoreB = g.scoreB, servers = g.servers })
            .ToArray<object>();

        await PutTournamentRawCore(client, tid, matchUpdatedAt,
            teams: new object[] { teamA, teamB }, matchId: matchId, teamAId: teamA.id, teamBId: teamB.id,
            servingPlayerId: servingPlayerId, games: matchGames, newPlayers: newPlayers);
    }

    private async Task PutDoublesMatch(string tid, string? servingPlayerId, long matchUpdatedAt)
    {
        var pa = $"{tid}_pa";
        var pab = $"{tid}_pab";
        var pb = $"{tid}_pb";
        var pbb = $"{tid}_pbb";
        var matchId = $"{tid}_match";
        var teamA = new { id = $"{tid}_a", seed = 1, label = "Alpha / AlphaB", playerIds = new[] { pa, pab }, playerNames = new[] { "Alpha", "AlphaB" } };
        var teamB = new { id = $"{tid}_b", seed = 2, label = "Beta / BetaB",   playerIds = new[] { pb, pbb }, playerNames = new[] { "Beta",  "BetaB"  } };
        var newPlayers = new object[]
        {
            new { id = pa,  name = "Alpha",  country = new { code = "IN", name = "India" }, photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
            new { id = pab, name = "AlphaB", country = new { code = "IN", name = "India" }, photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
            new { id = pb,  name = "Beta",   country = new { code = "CN", name = "China" }, photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
            new { id = pbb, name = "BetaB",  country = new { code = "JP", name = "Japan" }, photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
        };
        await PutTournamentRawCore(_client, tid, matchUpdatedAt,
            teams: new object[] { teamA, teamB }, matchId: matchId, teamAId: teamA.id, teamBId: teamB.id,
            servingPlayerId: servingPlayerId,
            games: new object[] { new { scoreA = 0, scoreB = 0, servers = Array.Empty<string>() } },
            newPlayers: newPlayers);
    }

    private async Task PutTournamentWithBracket(string tid)
    {
        // Singles tournament with 4 teams in 2 groups + bracket final.
        var pa = "p_alpha"; var pb = "p_beta"; var pc = "p_gamma"; var pd = "p_delta";
        var ta = new { id = "tm_alpha", seed = 1, label = "Alpha", playerIds = new[] { pa }, playerNames = new[] { "Alpha" } };
        var tb = new { id = "tm_beta",  seed = 2, label = "Beta",  playerIds = new[] { pb }, playerNames = new[] { "Beta"  } };
        var tc = new { id = "tm_gamma", seed = 3, label = "Gamma", playerIds = new[] { pc }, playerNames = new[] { "Gamma" } };
        var td = new { id = "tm_delta", seed = 4, label = "Delta", playerIds = new[] { pd }, playerNames = new[] { "Delta" } };
        var newPlayers = new object[]
        {
            new { id = pa, name = "Alpha", country = new { code = "IN", name = "India" }, photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
            new { id = pb, name = "Beta",  country = new { code = "CN", name = "China" }, photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
            new { id = pc, name = "Gamma", country = new { code = "JP", name = "Japan" }, photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
            new { id = pd, name = "Delta", country = new { code = "KR", name = "South Korea" }, photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
        };
        var body = new
        {
            tournament = new
            {
                id = tid, name = "Bracket Test", type = "tournament", format = "singles", status = "knockout",
                rules = new { pointsToWin = 21, pointsCap = 30, gamesToWin = 2 },
                teams = new object[] { ta, tb, tc, td },
                teamCount = 4,
                groupIds = new[] { "g_a", "g_b" },
                bracket = new { rounds = new[] { "F" }, matchIdsByRound = new Dictionary<string, object> { ["F"] = new[] { "m_final" } } },
                matchIds = new[] { "m_final" },
                createdAt = 1_700_000_000_000L,
                updatedAt = 1_700_000_000_010L,
            },
            groups = new Dictionary<string, object>
            {
                ["g_a"] = new { id = "g_a", tournamentId = tid, name = "Group A", index = 0, teamIds = new[] { ta.id, tb.id }, matchIds = Array.Empty<string>() },
                ["g_b"] = new { id = "g_b", tournamentId = tid, name = "Group B", index = 1, teamIds = new[] { tc.id, td.id }, matchIds = Array.Empty<string>() },
            },
            matches = new Dictionary<string, object>
            {
                ["m_final"] = new
                {
                    id = "m_final", teamAId = ta.id, teamBId = tb.id,
                    teamALabel = ta.label, teamBLabel = tb.label,
                    games = new object[] { new { scoreA = 11, scoreB = 9, servers = new[] { pa } } },
                    stage = "knockout", round = "F", slot = 0, servingPlayerId = pa,
                    createdAt = 1_700_000_000_005L, updatedAt = 1_700_000_000_010L,
                },
            },
            newPlayers,
        };
        (await _client.PutAsJsonAsync($"/api/tournament/{tid}", body)).EnsureSuccessStatusCode();
    }

    private async Task PutTournamentWithGroup(string tid, string gid)
    {
        var pa = "p_alpha_g"; var pb = "p_beta_g";
        var ta = new { id = $"{tid}_a", seed = 1, label = "Alpha", playerIds = new[] { pa }, playerNames = new[] { "Alpha" } };
        var tb = new { id = $"{tid}_b", seed = 2, label = "Beta",  playerIds = new[] { pb }, playerNames = new[] { "Beta"  } };
        var matchId = $"{tid}_match";
        var newPlayers = new object[]
        {
            new { id = pa, name = "Alpha", country = new { code = "IN", name = "India" }, photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
            new { id = pb, name = "Beta",  country = new { code = "CN", name = "China" }, photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
        };
        var body = new
        {
            tournament = new
            {
                id = tid, name = "Standings Test", type = "tournament", format = "singles", status = "group",
                rules = new { pointsToWin = 21, pointsCap = 30, gamesToWin = 2 },
                teams = new object[] { ta, tb },
                teamCount = 2,
                groupIds = new[] { gid },
                matchIds = new[] { matchId },
                createdAt = 1_700_000_000_000L,
                updatedAt = 1_700_000_000_010L,
            },
            groups = new Dictionary<string, object>
            {
                [gid] = new { id = gid, tournamentId = tid, name = "Group A", index = 0, teamIds = new[] { ta.id, tb.id }, matchIds = new[] { matchId } },
            },
            matches = new Dictionary<string, object>
            {
                [matchId] = new
                {
                    id = matchId, teamAId = ta.id, teamBId = tb.id,
                    teamALabel = ta.label, teamBLabel = tb.label,
                    // Some points scored so the team-flag-from-sample-match resolution
                    // has a TeamA/TeamB.Players snapshot to work with.
                    games = new object[] { new { scoreA = 5, scoreB = 3, servers = new[] { pa, pa, pa, pb, pa } } },
                    stage = "group", groupId = gid, servingPlayerId = pa,
                    createdAt = 1_700_000_000_005L, updatedAt = 1_700_000_000_010L,
                },
            },
            newPlayers,
        };
        (await _client.PutAsJsonAsync($"/api/tournament/{tid}", body)).EnsureSuccessStatusCode();
    }

    private Task PutTournamentRaw(string tid, long matchUpdatedAt, object[] teams, string matchId,
        string teamAId, string teamBId, string? servingPlayerId, IEnumerable<object> games, object[] newPlayers)
        => PutTournamentRawCore(_client, tid, matchUpdatedAt, teams, matchId, teamAId, teamBId, servingPlayerId, games.ToArray<object>(), newPlayers);

    private static async Task PutTournamentRawCore(HttpClient client, string tid, long matchUpdatedAt,
        object[] teams, string matchId, string teamAId, string teamBId, string? servingPlayerId,
        object[] games, object[] newPlayers)
    {
        var body = new
        {
            tournament = new
            {
                id = tid, name = $"Flag Path Test {tid}", type = "dayMatch", format = "singles", status = "live",
                rules = new { pointsToWin = 21, pointsCap = 30, gamesToWin = 2 },
                teams,
                matchIds = new[] { matchId },
                createdAt = 1_700_000_000_000L,
                updatedAt = matchUpdatedAt,
            },
            matches = new Dictionary<string, object>
            {
                [matchId] = new
                {
                    id = matchId, teamAId, teamBId,
                    teamALabel = "A", teamBLabel = "B",
                    games,
                    stage = "dayMatch",
                    servingPlayerId,
                    createdAt = 1_700_000_000_000L,
                    updatedAt = matchUpdatedAt,
                },
            },
            newPlayers,
        };
        (await client.PutAsJsonAsync($"/api/tournament/{tid}", body)).EnsureSuccessStatusCode();
    }

    public sealed class PerTestFactory : WebApplicationFactory<Program>
    {
        public string TempDir { get; } = Path.Combine(Path.GetTempPath(), "BadmintonTournament.FlagPathTests", Guid.NewGuid().ToString("N"));
        private readonly string _wasp3dPath;
        private readonly string _filenameKey;
        private readonly string _extension;

        public PerTestFactory(string wasp3dPath, string filenameKey, string extension)
        {
            _wasp3dPath = wasp3dPath;
            _filenameKey = filenameKey;
            _extension = extension;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            Directory.CreateDirectory(TempDir);
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, cfg) =>
            {
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Persistence:OutputDirectory"] = TempDir,
                    ["Persistence:MasterFilename"] = "badminton.json",
                    ["Persistence:PrettyPrint"] = "true",
                    ["Persistence:EnableSqliteExport"] = "false",
                    ["Persistence:Assets:Flags:Wasp3dPath"] = _wasp3dPath,
                    ["Persistence:Assets:Flags:FilenameKey"] = _filenameKey,
                    ["Persistence:Assets:Flags:Extension"] = _extension,
                });
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            try { if (Directory.Exists(TempDir)) Directory.Delete(TempDir, recursive: true); }
            catch { /* leave behind on failure */ }
        }
    }
}
