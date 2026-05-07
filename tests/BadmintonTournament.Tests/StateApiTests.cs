using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using BadmintonTournament.Server.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace BadmintonTournament.Tests;

// One temp scoring-output dir per test class (xUnit creates one factory
// instance per IClassFixture). Tests inside a class share that dir; each
// test should use distinct ids to avoid stepping on each other.
public sealed class StateApiTests : IClassFixture<StateApiTests.PerClassFactory>
{
    private readonly PerClassFactory _factory;
    private readonly HttpClient _client;

    public StateApiTests(PerClassFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task GET_config_returns_resolved_paths_and_assets()
    {
        var res = await _client.GetAsync("/api/config");
        res.EnsureSuccessStatusCode();
        var node = JsonNode.Parse(await res.Content.ReadAsStringAsync())!;
        Assert.Equal("badminton.json", node["masterFilename"]!.GetValue<string>());
        Assert.False(string.IsNullOrEmpty(node["outputDirectory"]!.GetValue<string>()));
        Assert.False(string.IsNullOrEmpty(node["masterPath"]!.GetValue<string>()));
        Assert.NotNull(node["assets"]);
    }

    [Fact]
    public async Task PUT_tournament_then_GET_state_shows_tournament()
    {
        var tid = "trn_t1";
        var body = MakeTournamentBody(tid, "T1", matchId: "m_t1_1");

        var put = await _client.PutAsJsonAsync($"/api/tournament/{tid}", body);
        put.EnsureSuccessStatusCode();
        AssertOk(await put.Content.ReadAsStringAsync());

        var state = await GetStateAsync();
        Assert.True(state["tournaments"]!.AsObject().ContainsKey(tid));
        Assert.Equal("T1", state["tournaments"]![tid]!["name"]!.GetValue<string>());
        Assert.True(state["matches"]!.AsObject().ContainsKey("m_t1_1"));
    }

    [Fact]
    public async Task PUT_tournament_with_newPlayers_merges_into_roster()
    {
        var tid = "trn_t2";
        var body = MakeTournamentBody(tid, "T2", matchId: "m_t2_1", newPlayers: new[]
        {
            new { id = "p_alpha", name = "Alpha", country = new { code = "IN", name = "India" }, photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
            new { id = "p_beta",  name = "Beta",  country = new { code = "CN", name = "China" }, photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
        });

        var put = await _client.PutAsJsonAsync($"/api/tournament/{tid}", body);
        put.EnsureSuccessStatusCode();

        var state = await GetStateAsync();
        Assert.True(state["players"]!.AsObject().ContainsKey("p_alpha"));
        Assert.True(state["players"]!.AsObject().ContainsKey("p_beta"));
        Assert.Equal("Alpha", state["players"]!["p_alpha"]!["name"]!.GetValue<string>());
    }

    [Fact]
    public async Task DELETE_tournament_removes_it_but_keeps_players()
    {
        var tid = "trn_t3";
        var pid = "p_keep";
        var body = MakeTournamentBody(tid, "T3", matchId: "m_t3_1", newPlayers: new[]
        {
            new { id = pid, name = "Keep", country = new { code = "IN", name = "India" }, photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
        });
        (await _client.PutAsJsonAsync($"/api/tournament/{tid}", body)).EnsureSuccessStatusCode();

        var del = await _client.DeleteAsync($"/api/tournament/{tid}");
        del.EnsureSuccessStatusCode();

        var state = await GetStateAsync();
        Assert.False(state["tournaments"]!.AsObject().ContainsKey(tid));
        Assert.True(state["players"]!.AsObject().ContainsKey(pid));
        // Matches with this tournamentId should also be gone.
        foreach (var kv in state["matches"]!.AsObject())
            Assert.NotEqual(tid, kv.Value!["tournamentId"]!.GetValue<string>());
    }

    [Fact]
    public async Task PUT_meta_defaults_updates_state_and_returns_rules()
    {
        var rules = new { pointsToWin = 15, pointsCap = 21, gamesToWin = 3 };
        var put = await _client.PutAsJsonAsync("/api/meta/defaults", rules);
        put.EnsureSuccessStatusCode();
        var resp = JsonNode.Parse(await put.Content.ReadAsStringAsync())!;
        Assert.True(resp["ok"]!.GetValue<bool>());
        Assert.Equal(15, resp["defaults"]!["pointsToWin"]!.GetValue<int>());

        var state = await GetStateAsync();
        Assert.Equal(15, state["meta"]!["defaults"]!["pointsToWin"]!.GetValue<int>());
        Assert.Equal(21, state["meta"]!["defaults"]!["pointsCap"]!.GetValue<int>());
        Assert.Equal(3,  state["meta"]!["defaults"]!["gamesToWin"]!.GetValue<int>());
    }

    [Fact]
    public async Task PUT_meta_defaults_with_cap_below_pointsToWin_returns_400()
    {
        var bad = new { pointsToWin = 21, pointsCap = 19, gamesToWin = 2 };
        var put = await _client.PutAsJsonAsync("/api/meta/defaults", bad);
        Assert.Equal(HttpStatusCode.BadRequest, put.StatusCode);
        var err = JsonNode.Parse(await put.Content.ReadAsStringAsync())!;
        Assert.Equal("invalid_pointsCap", err["error"]!.GetValue<string>());
    }

    [Fact]
    public async Task PUT_tournament_with_id_mismatch_returns_400()
    {
        var body = MakeTournamentBody("trn_a", "Mismatch", matchId: "m_x");
        // URL id != body.tournament.id
        var put = await _client.PutAsJsonAsync("/api/tournament/trn_b", body);
        Assert.Equal(HttpStatusCode.BadRequest, put.StatusCode);
        var err = JsonNode.Parse(await put.Content.ReadAsStringAsync())!;
        Assert.Equal("invalid_body", err["error"]!.GetValue<string>());
    }

    [Fact]
    public async Task Endpoint_with_unsafe_id_returns_400()
    {
        var put = await _client.PutAsJsonAsync("/api/player/has space", new { name = "Bad" });
        Assert.Equal(HttpStatusCode.BadRequest, put.StatusCode);
        var err = JsonNode.Parse(await put.Content.ReadAsStringAsync())!;
        Assert.Equal("Invalid id", err["error"]!.GetValue<string>());
    }

    [Fact]
    public async Task PUT_player_then_DELETE_player_round_trip()
    {
        var pid = "p_lifecycle";
        var put = await _client.PutAsJsonAsync($"/api/player/{pid}", new
        {
            name = "Lifecycle",
            country = new { code = "JP", name = "Japan" },
            photo = "",
            createdAt = "2026-01-01T00:00:00.000Z",
        });
        put.EnsureSuccessStatusCode();

        var afterPut = await GetStateAsync();
        Assert.True(afterPut["players"]!.AsObject().ContainsKey(pid));

        var del = await _client.DeleteAsync($"/api/player/{pid}");
        del.EnsureSuccessStatusCode();

        var afterDelete = await GetStateAsync();
        Assert.False(afterDelete["players"]!.AsObject().ContainsKey(pid));
    }

    [Fact]
    public async Task GET_match_returns_404_when_missing_and_full_blob_when_present()
    {
        var miss = await _client.GetAsync("/api/match/m_does_not_exist");
        Assert.Equal(HttpStatusCode.NotFound, miss.StatusCode);

        var tid = "trn_match";
        var mid = "m_match_get";
        var body = MakeTournamentBody(tid, "MatchGet", matchId: mid);
        (await _client.PutAsJsonAsync($"/api/tournament/{tid}", body)).EnsureSuccessStatusCode();

        var hit = await _client.GetAsync($"/api/match/{mid}");
        hit.EnsureSuccessStatusCode();
        var node = JsonNode.Parse(await hit.Content.ReadAsStringAsync())!;
        Assert.Equal(mid, node["id"]!.GetValue<string>());
        Assert.Equal(tid, node["tournamentId"]!.GetValue<string>());
        Assert.NotNull(node["teamA"]);
        Assert.NotNull(node["teamB"]);
        Assert.NotNull(node["currentGame"]);
    }

    [Fact]
    public async Task GET_live_returns_ids_only_when_query_param_set()
    {
        // Seed a match so live actually points somewhere.
        var tid = "trn_live";
        var mid = "m_live_1";
        var body = MakeTournamentBody(tid, "Live", matchId: mid);
        (await _client.PutAsJsonAsync($"/api/tournament/{tid}", body)).EnsureSuccessStatusCode();

        var full = JsonNode.Parse(await (await _client.GetAsync("/api/live")).Content.ReadAsStringAsync())!;
        Assert.True(full.AsObject().ContainsKey("currentMatch"));
        Assert.True(full.AsObject().ContainsKey("currentMatchId"));

        var ids = JsonNode.Parse(await (await _client.GetAsync("/api/live?ids=1")).Content.ReadAsStringAsync())!;
        Assert.True(ids.AsObject().ContainsKey("currentMatchId"));
        Assert.False(ids.AsObject().ContainsKey("currentMatch"));
    }

    // --------------- helpers ---------------

    private async Task<JsonNode> GetStateAsync()
    {
        var res = await _client.GetAsync("/api/state");
        res.EnsureSuccessStatusCode();
        return JsonNode.Parse(await res.Content.ReadAsStringAsync())!;
    }

    private static void AssertOk(string body)
    {
        var node = JsonNode.Parse(body)!;
        Assert.True(node["ok"]!.GetValue<bool>());
    }

    // Smallest viable PUT /api/tournament body — one team, one (currently
    // contrived) two-team dayMatch with one match.
    private static object MakeTournamentBody(string tid, string name, string matchId, object[]? newPlayers = null)
    {
        return new
        {
            tournament = new
            {
                id = tid,
                name,
                type = "dayMatch",
                format = "singles",
                status = "live",
                rules = new { pointsToWin = 21, pointsCap = 30, gamesToWin = 2 },
                teams = new object[]
                {
                    new { id = $"{tid}_a", seed = 1, label = "A", playerIds = Array.Empty<string>(), playerNames = new[] { "A" } },
                    new { id = $"{tid}_b", seed = 2, label = "B", playerIds = Array.Empty<string>(), playerNames = new[] { "B" } },
                },
                matchIds = new[] { matchId },
                createdAt = 1700000000000L,
                updatedAt = 1700000000000L,
            },
            matches = new Dictionary<string, object>
            {
                [matchId] = new
                {
                    id = matchId,
                    teamAId = $"{tid}_a",
                    teamBId = $"{tid}_b",
                    teamALabel = "A",
                    teamBLabel = "B",
                    games = new[] { new { scoreA = 5, scoreB = 3 } },
                    stage = "dayMatch",
                    createdAt = 1700000000000L,
                },
            },
            newPlayers,
        };
    }

    public sealed class PerClassFactory : WebApplicationFactory<Program>
    {
        public string TempDir { get; } = Path.Combine(Path.GetTempPath(), "BadmintonTournament.IntegrationTests", Guid.NewGuid().ToString("N"));

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            Directory.CreateDirectory(TempDir);
            // Skip the dev-only YARP catch-all proxy and the prod static-file
            // pipeline. Tests only hit /api/* anyway.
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

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            try { if (Directory.Exists(TempDir)) Directory.Delete(TempDir, recursive: true); }
            catch { /* leave behind for inspection on failure */ }
        }
    }
}
