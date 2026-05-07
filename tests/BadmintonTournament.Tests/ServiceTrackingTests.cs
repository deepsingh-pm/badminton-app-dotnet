using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace BadmintonTournament.Tests;

// Wasp current-match view exposes three new fields (servingPlayerId,
// servingTeamId, servingPlayerName) once service tracking lands. Singles
// and doubles share the same resolution code, but we cover both shapes
// to lock down the contract from the operator's perspective.
//
// Each test gets a fresh factory + temp dir so ComputeLive can't pick up
// a tournament left behind by an earlier test in the class — service
// tracking puts every test on the same currentMatchId resolution path.
public sealed class ServiceTrackingTests : IDisposable
{
    private readonly PerTestFactory _factory;
    private readonly HttpClient _client;

    public ServiceTrackingTests()
    {
        _factory = new PerTestFactory();
        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Fact]
    public async Task Wasp_current_match_emits_empty_serving_fields_when_no_server_picked()
    {
        var tid = "trn_svc_unset";
        await PutSinglesMatch(tid, servingPlayerId: null, matchUpdatedAt: 9_999_000_000_001L);

        var view = await GetJson("/api/wasp/current-match");
        Assert.Equal(tid, view["tournamentId"]!.GetValue<string>());
        Assert.Equal("", view["servingPlayerId"]!.GetValue<string>());
        Assert.Equal("", view["servingTeamId"]!.GetValue<string>());
        Assert.Equal("", view["servingPlayerName"]!.GetValue<string>());
    }

    [Fact]
    public async Task Wasp_current_match_resolves_singles_serving_player_to_side_A()
    {
        var tid = "trn_svc_singles";
        // Pin a server on side A. matchUpdatedAt > the previous test's so
        // ComputeLive picks this match deterministically over leftover ones.
        await PutSinglesMatch(tid, servingPlayerId: $"{tid}_pa", matchUpdatedAt: 9_999_000_000_002L);

        var view = await GetJson("/api/wasp/current-match");
        Assert.Equal(tid, view["tournamentId"]!.GetValue<string>());
        Assert.Equal($"{tid}_pa", view["servingPlayerId"]!.GetValue<string>());
        Assert.Equal("A", view["servingTeamId"]!.GetValue<string>());
        Assert.Equal("Alpha", view["servingPlayerName"]!.GetValue<string>());
    }

    [Fact]
    public async Task Wasp_current_match_resolves_doubles_serving_player_to_correct_side_and_name()
    {
        var tid = "trn_svc_doubles";
        // Doubles teamA = [Alpha, AlphaB], teamB = [Beta, BetaB]. Pin
        // service on AlphaB (the second-listed partner of side A).
        await PutDoublesMatch(tid, servingPlayerId: $"{tid}_pab", matchUpdatedAt: 9_999_000_000_003L);

        var view = await GetJson("/api/wasp/current-match");
        Assert.Equal(tid, view["tournamentId"]!.GetValue<string>());
        Assert.Equal($"{tid}_pab", view["servingPlayerId"]!.GetValue<string>());
        Assert.Equal("A", view["servingTeamId"]!.GetValue<string>());
        Assert.Equal("AlphaB", view["servingPlayerName"]!.GetValue<string>());
    }

    [Fact]
    public async Task GET_match_carries_servingPlayerId_and_per_game_servers()
    {
        var tid = "trn_svc_persist";
        await PutSinglesMatch(
            tid,
            servingPlayerId: $"{tid}_pa",
            matchUpdatedAt: 9_999_000_000_004L,
            games: new[] { (21, 19, new[] { $"{tid}_pa", $"{tid}_pa", $"{tid}_pb" }) });

        var match = await GetJson($"/api/match/{tid}_match");
        Assert.Equal($"{tid}_pa", match["servingPlayerId"]!.GetValue<string>());
        var g0 = match["games"]![0]!;
        var servers = g0["servers"]!.AsArray();
        Assert.Equal(3, servers.Count);
        Assert.Equal($"{tid}_pa", servers[0]!.GetValue<string>());
        Assert.Equal($"{tid}_pb", servers[2]!.GetValue<string>());
    }

    // ---------- helpers ----------

    private async Task<JsonNode> GetJson(string path)
    {
        var res = await _client.GetAsync(path);
        res.EnsureSuccessStatusCode();
        return JsonNode.Parse(await res.Content.ReadAsStringAsync())!;
    }

    private async Task PutSinglesMatch(
        string tid,
        string? servingPlayerId,
        long matchUpdatedAt,
        IEnumerable<(int scoreA, int scoreB, string[] servers)>? games = null)
    {
        var pa = $"{tid}_pa";
        var pb = $"{tid}_pb";
        var matchId = $"{tid}_match";
        var teamA = new { id = $"{tid}_a", seed = 1, label = "Alpha", playerIds = new[] { pa }, playerNames = new[] { "Alpha" } };
        var teamB = new { id = $"{tid}_b", seed = 2, label = "Beta",  playerIds = new[] { pb }, playerNames = new[] { "Beta"  } };
        var newPlayers = new object[]
        {
            new { id = pa, name = "Alpha", country = (object?)null, photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
            new { id = pb, name = "Beta",  country = (object?)null, photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
        };
        var matchGames = (games ?? new[] { (0, 0, Array.Empty<string>()) })
            .Select(g => new { scoreA = g.scoreA, scoreB = g.scoreB, servers = g.servers })
            .ToArray<object>();

        var body = new
        {
            tournament = new
            {
                id = tid, name = $"Svc test {tid}", type = "dayMatch", format = "singles", status = "live",
                rules = new { pointsToWin = 21, pointsCap = 30, gamesToWin = 2 },
                teams = new object[] { teamA, teamB },
                matchIds = new[] { matchId },
                createdAt = 1_700_000_000_000L,
                updatedAt = matchUpdatedAt,
            },
            matches = new Dictionary<string, object>
            {
                [matchId] = new
                {
                    id = matchId, teamAId = teamA.id, teamBId = teamB.id,
                    teamALabel = teamA.label, teamBLabel = teamB.label,
                    games = matchGames,
                    stage = "dayMatch",
                    servingPlayerId,
                    createdAt = 1_700_000_000_000L,
                    updatedAt = matchUpdatedAt,
                },
            },
            newPlayers,
        };
        (await _client.PutAsJsonAsync($"/api/tournament/{tid}", body)).EnsureSuccessStatusCode();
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
            new { id = pa,  name = "Alpha",  country = (object?)null, photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
            new { id = pab, name = "AlphaB", country = (object?)null, photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
            new { id = pb,  name = "Beta",   country = (object?)null, photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
            new { id = pbb, name = "BetaB",  country = (object?)null, photo = "", createdAt = "2026-01-01T00:00:00.000Z" },
        };

        var body = new
        {
            tournament = new
            {
                id = tid, name = $"Svc doubles {tid}", type = "dayMatch", format = "doubles", status = "live",
                rules = new { pointsToWin = 21, pointsCap = 30, gamesToWin = 2 },
                teams = new object[] { teamA, teamB },
                matchIds = new[] { matchId },
                createdAt = 1_700_000_000_000L,
                updatedAt = matchUpdatedAt,
            },
            matches = new Dictionary<string, object>
            {
                [matchId] = new
                {
                    id = matchId, teamAId = teamA.id, teamBId = teamB.id,
                    teamALabel = teamA.label, teamBLabel = teamB.label,
                    games = new object[] { new { scoreA = 0, scoreB = 0, servers = Array.Empty<string>() } },
                    stage = "dayMatch",
                    servingPlayerId,
                    createdAt = 1_700_000_000_000L,
                    updatedAt = matchUpdatedAt,
                },
            },
            newPlayers,
        };
        (await _client.PutAsJsonAsync($"/api/tournament/{tid}", body)).EnsureSuccessStatusCode();
    }

    public sealed class PerTestFactory : WebApplicationFactory<Program>
    {
        public string TempDir { get; } = Path.Combine(Path.GetTempPath(), "BadmintonTournament.ServiceTrackingTests", Guid.NewGuid().ToString("N"));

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

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            try { if (Directory.Exists(TempDir)) Directory.Delete(TempDir, recursive: true); }
            catch { /* leave behind on failure */ }
        }
    }
}
