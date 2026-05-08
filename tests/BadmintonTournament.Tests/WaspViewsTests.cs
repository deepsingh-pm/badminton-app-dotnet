using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace BadmintonTournament.Tests;

// One factory per test class; the fixture seeds a deterministic state via
// PUT /api/tournament before any test runs. Tests then read /api/wasp/*
// and assert on the derived payloads.
public sealed class WaspViewsTests : IClassFixture<WaspViewsTests.SeededFactory>
{
    private readonly SeededFactory _factory;
    private readonly HttpClient _client;

    public WaspViewsTests(SeededFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task GET_current_match_returns_the_live_match_with_expanded_teams()
    {
        var node = await GetJson("/api/wasp/current-match");
        Assert.True(node["exists"]!.GetValue<bool>());
        Assert.NotNull(node["matchId"]!.GetValue<string>());
        Assert.NotNull(node["teamA"]);
        Assert.NotNull(node["teamB"]);
        // game1/game2/game3 always present, currentGameNumber == index + 1.
        Assert.NotNull(node["game1"]);
        Assert.NotNull(node["game2"]);
        Assert.NotNull(node["game3"]);
        Assert.Equal(node["currentGameIndex"]!.GetValue<int>() + 1, node["currentGameNumber"]!.GetValue<int>());
        // ISO updatedAt string.
        var updatedAt = node["updatedAt"]!.GetValue<string>();
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$", updatedAt);
    }

    [Fact]
    public async Task GET_upcoming_returns_unstarted_matches_capped_by_limit()
    {
        // The seeded fixture has at least one unstarted match (`m_upcoming`).
        var node = await GetJson("/api/wasp/upcoming?limit=3");
        Assert.True(node["count"]!.GetValue<int>() >= 1);
        var matches = node["matches"]!.AsArray();
        Assert.True(matches.Count <= 3);
        Assert.True(matches.Count == node["count"]!.GetValue<int>());

        foreach (var m in matches)
        {
            Assert.NotNull(m!["matchId"]);
            Assert.NotNull(m["teamALabel"]);
            Assert.NotNull(m["teamBLabel"]);
        }
    }

    [Fact]
    public async Task GET_upcoming_clamps_limit_to_one_to_twenty()
    {
        var hi = await GetJson("/api/wasp/upcoming?limit=999");   // -> 20
        var lo = await GetJson("/api/wasp/upcoming?limit=-5");    // -> 5 (default fallback)
        Assert.True(hi["count"]!.GetValue<int>() <= 20);
        Assert.True(lo["count"]!.GetValue<int>() <= 5);
    }

    [Fact]
    public async Task GET_bracket_404s_for_unknown_tournament()
    {
        var res = await _client.GetAsync("/api/wasp/bracket/trn_does_not_exist");
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        var err = JsonNode.Parse(await res.Content.ReadAsStringAsync())!;
        Assert.Equal("not_found", err["error"]!.GetValue<string>());
    }

    [Fact]
    public async Task GET_bracket_returns_empty_rounds_array_when_no_knockout()
    {
        // The seeded "groups" tournament has groups but no knockout stage,
        // so hasKnockout==false and rounds is the empty array.
        var node = await GetJson($"/api/wasp/bracket/{SeededFactory.TournamentId}");
        Assert.False(node["hasKnockout"]!.GetValue<bool>());
        Assert.Empty(node["rounds"]!.AsArray());
    }

    [Fact]
    public async Task GET_standings_orders_rows_by_won_then_gameDiff_then_pointDiff()
    {
        var node = await GetJson($"/api/wasp/standings/{SeededFactory.GroupId}");
        var rows = node["rows"]!.AsArray();
        Assert.True(rows.Count >= 2);

        // Verify monotonic non-increasing (W, GD, PD).
        for (int i = 1; i < rows.Count; i++)
        {
            var prev = rows[i - 1]!;
            var cur = rows[i]!;
            var prevW = prev["W"]!.GetValue<int>();
            var curW = cur["W"]!.GetValue<int>();
            if (prevW != curW) { Assert.True(prevW >= curW, "rows must be ordered W desc"); continue; }

            var prevGD = prev["GD"]!.GetValue<int>();
            var curGD = cur["GD"]!.GetValue<int>();
            if (prevGD != curGD) { Assert.True(prevGD >= curGD, "rows must be ordered GD desc on equal W"); continue; }

            var prevPD = prev["PD"]!.GetValue<int>();
            var curPD = cur["PD"]!.GetValue<int>();
            Assert.True(prevPD >= curPD, "rows must be ordered PD desc on equal W,GD");
        }

        // Rank field is 1-indexed.
        for (int i = 0; i < rows.Count; i++)
            Assert.Equal(i + 1, rows[i]!["rank"]!.GetValue<int>());
    }

    [Fact]
    public async Task Single_country_doubles_team_has_populated_team_and_player_flagPaths()
    {
        // The seeded live match (currentMatchId) has teamA = two India players
        // (single-country doubles).
        var node = await GetJson("/api/wasp/current-match");
        Assert.Equal(SeededFactory.LiveMatchId, node["matchId"]!.GetValue<string>());
        var teamA = node["teamA"]!;

        Assert.Equal(2, teamA["players"]!.AsArray().Count);
        Assert.False(string.IsNullOrEmpty(teamA["flagPath"]!.GetValue<string>()));
        Assert.False(string.IsNullOrEmpty(teamA["country"]!.GetValue<string>()));
        foreach (var p in teamA["players"]!.AsArray())
            Assert.False(string.IsNullOrEmpty(p!["flagPath"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Mixed_country_doubles_team_has_empty_team_flagPath_but_per_player_paths()
    {
        // The seeded live match has teamB = two players from different
        // countries (CN + JP) → mixed. Trimmed wasp payload exposes only
        // {id, name, flagPath} per player, so we can't read country
        // directly here. Instead we infer "mixed" from the team-level
        // country/flagPath being empty AND the per-player flagPath
        // strings differing (different country = different filename).
        var node = await GetJson("/api/wasp/current-match");
        Assert.Equal(SeededFactory.LiveMatchId, node["matchId"]!.GetValue<string>());
        var teamB = node["teamB"]!;

        Assert.Equal(2, teamB["players"]!.AsArray().Count);
        Assert.Equal("", teamB["flagPath"]!.GetValue<string>());
        Assert.Equal("", teamB["country"]!.GetValue<string>());

        // The two player flagPaths must differ — that's the wire-side
        // observable proof the team is mixed-country.
        var p0Path = teamB["players"]![0]!["flagPath"]!.GetValue<string>();
        var p1Path = teamB["players"]![1]!["flagPath"]!.GetValue<string>();
        Assert.NotEqual(p0Path, p1Path);
        Assert.False(string.IsNullOrEmpty(p0Path));
        Assert.False(string.IsNullOrEmpty(p1Path));
    }

    [Fact]
    public async Task Wasp_team_view_carries_only_the_canonical_fields_from_the_schema()
    {
        // Locks down the trimmed shape — countryName / flagURL / playersText
        // were dropped, per-player is {id, name, flagPath, photoPath}
        // (photoPath added 2026-05 alongside the assets.photos config).
        // Adding any field back here is a deliberate schema change that
        // should fail this test until intentionally updated.
        var node = await GetJson("/api/wasp/current-match");
        var teamA = node["teamA"]!.AsObject();
        Assert.Equal(
            new[] { "label", "seed", "country", "flagPath", "players" },
            teamA.Select(kv => kv.Key).ToArray());
        var firstPlayer = teamA["players"]![0]!.AsObject();
        Assert.Equal(
            new[] { "id", "name", "flagPath", "photoPath" },
            firstPlayer.Select(kv => kv.Key).ToArray());
    }

    [Fact]
    public async Task Wasp_standings_row_carries_only_the_canonical_fields_from_the_schema()
    {
        var node = await GetJson($"/api/wasp/standings/{SeededFactory.GroupId}");
        var firstRow = node["rows"]![0]!.AsObject();
        Assert.Equal(
            new[] { "rank", "teamLabel", "teamCountry", "teamFlagPath",
                    "P", "W", "L", "GF", "GA", "GD", "PF", "PA", "PD" },
            firstRow.Select(kv => kv.Key).ToArray());
    }

    [Fact]
    public async Task GET_player_view_404s_for_unknown_player_and_returns_stats_for_known()
    {
        var miss = await _client.GetAsync("/api/wasp/players/p_unknown");
        Assert.Equal(HttpStatusCode.NotFound, miss.StatusCode);

        var node = await GetJson($"/api/wasp/players/{SeededFactory.PlayerId}");
        Assert.Equal(SeededFactory.PlayerId, node["playerId"]!.GetValue<string>());
        Assert.NotNull(node["stats"]);
        Assert.NotNull(node["recentMatches"]);
        // flagPath uses a Windows-style backslash path under our default config.
        Assert.Contains("\\", node["flagPath"]!.GetValue<string>());
    }

    // ---------- helpers ----------

    private async Task<JsonNode> GetJson(string url)
    {
        var res = await _client.GetAsync(url);
        res.EnsureSuccessStatusCode();
        return JsonNode.Parse(await res.Content.ReadAsStringAsync())!;
    }

    public sealed class SeededFactory : WebApplicationFactory<Program>, IAsyncLifetime
    {
        public string TempDir { get; } = Path.Combine(Path.GetTempPath(), "BadmintonTournament.WaspTests", Guid.NewGuid().ToString("N"));

        // Stable IDs for the seeded fixture.
        public const string TournamentId = "trn_wasp";
        public const string GroupId = "g_wasp";
        public const string PlayerId = "p_wasp_alpha";
        public const string LiveMatchId = "m_wasp_live";
        public const string MixedDoublesMatchId = "m_wasp_live"; // same — teamB is mixed in the live match
        public const string UpcomingMatchId = "m_wasp_upcoming";
        public const string DoneMatchId1 = "m_wasp_done1";
        public const string DoneMatchId2 = "m_wasp_done2";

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
                });
            });
        }

        public async Task InitializeAsync()
        {
            var client = CreateClient();

            // Tournament with one knockout-less group of three teams, plus one
            // dayMatch (live) with a doubles team. Built so:
            //   * teamA has two same-country players  -> populated team flagPath
            //   * teamB has two different-country players -> empty team flagPath
            //   * Group has 3 teams, with two completed matches producing a
            //     deterministic standings order (T_alpha 2W, T_beta 1W, T_gamma 0W).
            var newPlayers = new object[]
            {
                new { id = "p_wasp_alpha",   name = "Alpha",   country = new { code = "IN", name = "India" }, photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
                new { id = "p_wasp_alpha_b", name = "AlphaB",  country = new { code = "IN", name = "India" }, photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
                new { id = "p_wasp_beta",    name = "Beta",    country = new { code = "CN", name = "China" }, photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
                new { id = "p_wasp_beta_b",  name = "BetaB",   country = new { code = "JP", name = "Japan" }, photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
                new { id = "p_wasp_gamma",   name = "Gamma",   country = new { code = "DK", name = "Denmark" }, photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
            };

            var teams = new object[]
            {
                new { id = "tm_alpha", seed = 1, label = "Alpha", playerIds = new[] { "p_wasp_alpha", "p_wasp_alpha_b" }, playerNames = new[] { "Alpha", "AlphaB" } },
                new { id = "tm_beta",  seed = 2, label = "Beta",  playerIds = new[] { "p_wasp_beta",  "p_wasp_beta_b"  }, playerNames = new[] { "Beta",  "BetaB"  } },
                new { id = "tm_gamma", seed = 3, label = "Gamma", playerIds = new[] { "p_wasp_gamma" },                   playerNames = new[] { "Gamma" } },
            };

            var groups = new Dictionary<string, object>
            {
                [GroupId] = new
                {
                    id = GroupId,
                    tournamentId = TournamentId,
                    name = "Group A",
                    index = 0,
                    teamIds = new[] { "tm_alpha", "tm_beta", "tm_gamma" },
                    matchIds = new[] { DoneMatchId1, DoneMatchId2, UpcomingMatchId, LiveMatchId },
                },
            };

            var matches = new Dictionary<string, object>
            {
                // alpha 2-0 beta -> alpha wins, big point margin
                [DoneMatchId1] = new
                {
                    id = DoneMatchId1, teamAId = "tm_alpha", teamBId = "tm_beta",
                    teamALabel = "Alpha", teamBLabel = "Beta",
                    games = new[] { new { scoreA = 21, scoreB = 5 }, new { scoreA = 21, scoreB = 7 } },
                    stage = "group", groupId = GroupId,
                    createdAt = 1700000000000L, updatedAt = 1700000000000L,
                },
                // alpha 2-1 gamma -> alpha wins
                [DoneMatchId2] = new
                {
                    id = DoneMatchId2, teamAId = "tm_alpha", teamBId = "tm_gamma",
                    teamALabel = "Alpha", teamBLabel = "Gamma",
                    games = new[] { new { scoreA = 21, scoreB = 18 }, new { scoreA = 18, scoreB = 21 }, new { scoreA = 21, scoreB = 19 } },
                    stage = "group", groupId = GroupId,
                    createdAt = 1700000010000L, updatedAt = 1700000010000L,
                },
                // upcoming: not started yet (zero points). updatedAt deliberately
                // older than the live match's so ComputeLive picks the live one.
                [UpcomingMatchId] = new
                {
                    id = UpcomingMatchId, teamAId = "tm_beta", teamBId = "tm_gamma",
                    teamALabel = "Beta", teamBLabel = "Gamma",
                    games = new[] { new { scoreA = 0, scoreB = 0 } },
                    stage = "group", groupId = GroupId,
                    createdAt = 1700000020000L, updatedAt = 1700000020000L,
                },
                // live: ongoing. teamA = alpha (single-country doubles),
                // teamB = beta (mixed-country doubles). Highest updatedAt so
                // it wins ComputeLive over the other incomplete one.
                [LiveMatchId] = new
                {
                    id = LiveMatchId, teamAId = "tm_alpha", teamBId = "tm_beta",
                    teamALabel = "Alpha", teamBLabel = "Beta",
                    games = new[] { new { scoreA = 11, scoreB = 13 } },
                    stage = "group", groupId = GroupId,
                    createdAt = 1700000030000L, updatedAt = 1700000030000L,
                },
            };

            var body = new
            {
                tournament = new
                {
                    id = TournamentId,
                    name = "Wasp Test",
                    type = "tournament",
                    format = "doubles",
                    status = "live",
                    rules = new { pointsToWin = 21, pointsCap = 30, gamesToWin = 2 },
                    teams,
                    teamCount = 3,
                    groupIds = new[] { GroupId },
                    matchIds = new[] { DoneMatchId1, DoneMatchId2, UpcomingMatchId, LiveMatchId },
                    createdAt = 1699999000000L,
                    updatedAt = 1700000050000L,
                },
                groups,
                matches,
                newPlayers,
            };

            var res = await client.PutAsJsonAsync($"/api/tournament/{TournamentId}", body);
            res.EnsureSuccessStatusCode();
        }

        public new Task DisposeAsync()
        {
            try { if (Directory.Exists(TempDir)) Directory.Delete(TempDir, recursive: true); }
            catch { /* leave behind on failure */ }
            return Task.CompletedTask;
        }
    }
}
