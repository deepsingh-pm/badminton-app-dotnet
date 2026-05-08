using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace BadmintonTournament.Tests;

// Locks the photo-path resolution contract:
//   photoPath = "<assets.photos.wasp3dPath>\<filenameValue>.<extension>"
//   filenameValue = player.id   when FilenameKey="id" (default)
//                   player.name when FilenameKey="name"
//   empty string when the chosen filenameValue is null/empty
//
// Sentinel Wasp3dPath ("Z:\Test\Photos\Library") so any regression that
// hard-codes another path stands out. Mirrors FlagPathResolutionTests:
// per-test factory + temp dir so service tracking + ComputeLive don't
// see state seeded by a sibling test.
public sealed class PhotoPathResolutionTests : IDisposable
{
    private const string TestPathPrefix = @"Z:\Test\Photos\Library";
    private const string DefaultExtension = "jpg";

    private readonly PerTestFactory _factory;
    private readonly HttpClient _client;

    public PhotoPathResolutionTests()
    {
        _factory = new PerTestFactory(TestPathPrefix, filenameKey: "id", extension: DefaultExtension);
        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    // ---------- per-endpoint coverage ----------

    [Fact]
    public async Task CurrentMatch_per_player_photoPaths_use_configured_prefix()
    {
        var tid = "trn_curr_ph";
        await SeedSinglesMatch(_client, tid, servingPlayerId: $"{tid}_pa", matchUpdatedAt: 9_999_999_999_101L);

        var view = await GetJson("/api/wasp/current-match");
        var teamA = view["teamA"]!;
        var teamB = view["teamB"]!;

        // Per-player photoPath, keyed off id (default).
        Assert.Equal($@"{TestPathPrefix}\{tid}_pa.jpg",
            teamA["players"]![0]!["photoPath"]!.GetValue<string>());
        Assert.Equal($@"{TestPathPrefix}\{tid}_pb.jpg",
            teamB["players"]![0]!["photoPath"]!.GetValue<string>());

        // Team-level objects must NOT carry photoPath (photos are intrinsically
        // per-player; team-level photo would have no defined meaning).
        Assert.False(teamA.AsObject().ContainsKey("photoPath"));
        Assert.False(teamB.AsObject().ContainsKey("photoPath"));
    }

    [Fact]
    public async Task Upcoming_per_match_teamPlayers_carry_photoPath_only()
    {
        var tid = "trn_upc_ph";
        await SeedSinglesMatch(_client, tid, servingPlayerId: null, matchUpdatedAt: 9_999_999_999_102L,
            games: new[] { (0, 0, Array.Empty<string>()) });

        var view = await GetJson("/api/wasp/upcoming?limit=5");
        var match = view["matches"]!.AsArray()
            .First(m => m!["matchId"]!.GetValue<string>() == $"{tid}_match")!;

        var teamAPlayers = match["teamAPlayers"]!.AsArray();
        Assert.Single(teamAPlayers);
        var p0 = teamAPlayers[0]!.AsObject();

        // Exact key set: id, name, photoPath. flagPath stays at team level
        // only in upcoming/bracket — keeping the trim decision intact.
        Assert.Equal(new[] { "id", "name", "photoPath" }, p0.Select(kv => kv.Key).ToArray());
        Assert.Equal($@"{TestPathPrefix}\{tid}_pa.jpg", p0["photoPath"]!.GetValue<string>());

        var teamBPlayers = match["teamBPlayers"]!.AsArray();
        Assert.Equal($@"{TestPathPrefix}\{tid}_pb.jpg",
            teamBPlayers[0]!["photoPath"]!.GetValue<string>());
    }

    [Fact]
    public async Task Bracket_per_match_teamPlayers_carry_photoPath_only()
    {
        var tid = "trn_brk_ph";
        await PutTournamentWithBracket(tid);

        var view = await GetJson($"/api/wasp/bracket/{tid}");
        var firstMatch = view["rounds"]!.AsArray().First()!["matches"]!.AsArray().First()!;

        var teamAPlayers = firstMatch["teamAPlayers"]!.AsArray();
        Assert.Single(teamAPlayers);
        Assert.Equal(new[] { "id", "name", "photoPath" },
            teamAPlayers[0]!.AsObject().Select(kv => kv.Key).ToArray());
        Assert.Equal($@"{TestPathPrefix}\p_alpha.jpg",
            teamAPlayers[0]!["photoPath"]!.GetValue<string>());

        var teamBPlayers = firstMatch["teamBPlayers"]!.AsArray();
        Assert.Equal($@"{TestPathPrefix}\p_beta.jpg",
            teamBPlayers[0]!["photoPath"]!.GetValue<string>());
    }

    [Fact]
    public async Task Player_top_level_photoPath_uses_configured_prefix()
    {
        var tid = "trn_plr_ph";
        await SeedSinglesMatch(_client, tid, servingPlayerId: null, matchUpdatedAt: 9_999_999_999_103L);

        var view = await GetJson($"/api/wasp/players/{tid}_pa");
        Assert.Equal($@"{TestPathPrefix}\{tid}_pa.jpg", view["photoPath"]!.GetValue<string>());
        // photo (the inline base64 channel) stays as a sibling field, untouched.
        Assert.True(view.AsObject().ContainsKey("photo"));
    }

    [Fact]
    public async Task Standings_view_has_no_photoPath_field()
    {
        // Locks the trim decision: standings is team-level only.
        var (tid, gid) = ("trn_std_ph", "g_std_ph");
        await PutTournamentWithGroup(tid, gid);

        var view = await GetJson($"/api/wasp/standings/{gid}");
        var firstRow = view["rows"]!.AsArray().First()!.AsObject();
        Assert.False(firstRow.ContainsKey("photoPath"));
        Assert.False(firstRow.ContainsKey("teamPhotoPath"));
    }

    // ---------- edge cases ----------

    [Fact]
    public async Task Player_without_photo_file_still_emits_path_string()
    {
        // The server never opens the photo file — Wasp3D scenes have a
        // fallback texture for missing assets. The path is always emitted
        // unconditionally as long as id (or name, depending on key) exists.
        var tid = "trn_nopic";
        await SeedSinglesMatch(_client, tid, servingPlayerId: null, matchUpdatedAt: 9_999_999_999_104L);

        var view = await GetJson($"/api/wasp/players/{tid}_pa");
        var photoPath = view["photoPath"]!.GetValue<string>();
        Assert.StartsWith(TestPathPrefix, photoPath);
        Assert.EndsWith(".jpg", photoPath);
        // No "is the file there?" check — that's by design.
    }

    [Fact]
    public async Task Config_endpoint_exposes_assets_photos_block()
    {
        var view = await GetJson("/api/config");
        var photos = view["assets"]!["photos"]!.AsObject();
        Assert.Equal(TestPathPrefix, photos["wasp3dPath"]!.GetValue<string>());
        Assert.Equal("id", photos["filenameKey"]!.GetValue<string>());
        Assert.Equal(DefaultExtension, photos["extension"]!.GetValue<string>());
    }

    // ---------- filenameKey="name" variant ----------

    public sealed class WhenFilenameKeyIsName : IDisposable
    {
        private const string TestPathPrefix = @"Z:\Test\Photos\Library";
        private readonly PerTestFactory _factory;
        private readonly HttpClient _client;

        public WhenFilenameKeyIsName()
        {
            _factory = new PerTestFactory(TestPathPrefix, filenameKey: "name", extension: "jpg");
            _client = _factory.CreateClient();
        }

        public void Dispose()
        {
            _client.Dispose();
            _factory.Dispose();
        }

        [Fact]
        public async Task CurrentMatch_photoPath_uses_player_name_as_filename()
        {
            var tid = "trn_phname";
            await SeedSinglesMatch(_client, tid, servingPlayerId: $"{tid}_pa",
                matchUpdatedAt: 9_999_999_999_110L);

            var view = await GetJsonFrom(_client, "/api/wasp/current-match");

            Assert.Equal($@"{TestPathPrefix}\Alpha.jpg",
                view["teamA"]!["players"]![0]!["photoPath"]!.GetValue<string>());
            Assert.Equal($@"{TestPathPrefix}\Beta.jpg",
                view["teamB"]!["players"]![0]!["photoPath"]!.GetValue<string>());
        }

        [Fact]
        public async Task Player_view_photoPath_also_uses_name()
        {
            var tid = "trn_phname_p";
            await SeedSinglesMatch(_client, tid, servingPlayerId: null,
                matchUpdatedAt: 9_999_999_999_111L);

            var view = await GetJsonFrom(_client, $"/api/wasp/players/{tid}_pa");
            Assert.Equal($@"{TestPathPrefix}\Alpha.jpg", view["photoPath"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task Custom_extension_is_respected_in_photoPath()
    {
        _client.Dispose();
        _factory.Dispose();
        var custom = new PerTestFactory(TestPathPrefix, filenameKey: "id", extension: "png");
        try
        {
            using var c = custom.CreateClient();
            var tid = "trn_phext";
            await SeedSinglesMatch(c, tid, servingPlayerId: null, matchUpdatedAt: 9_999_999_999_120L);

            var view = await GetJsonFrom(c, "/api/wasp/current-match");
            Assert.Equal($@"{TestPathPrefix}\{tid}_pa.png",
                view["teamA"]!["players"]![0]!["photoPath"]!.GetValue<string>());
        }
        finally
        {
            custom.Dispose();
        }
    }

    // ---------- helpers (parallel to FlagPathResolutionTests) ----------

    private Task<JsonNode> GetJson(string path) => GetJsonFrom(_client, path);

    private static async Task<JsonNode> GetJsonFrom(HttpClient client, string path)
    {
        var res = await client.GetAsync(path);
        res.EnsureSuccessStatusCode();
        return JsonNode.Parse(await res.Content.ReadAsStringAsync())!;
    }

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

        var body = new
        {
            tournament = new
            {
                id = tid, name = $"Photo Path Test {tid}", type = "dayMatch", format = "singles", status = "live",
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
                    teamALabel = "A", teamBLabel = "B",
                    games = matchGames,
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

    private async Task PutTournamentWithBracket(string tid)
    {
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
                id = tid, name = "Bracket Photo Test", type = "tournament", format = "singles", status = "knockout",
                rules = new { pointsToWin = 21, pointsCap = 30, gamesToWin = 2 },
                teams = new object[] { ta, tb, tc, td },
                teamCount = 4,
                groupIds = new[] { "g_a_ph", "g_b_ph" },
                bracket = new { rounds = new[] { "F" }, matchIdsByRound = new Dictionary<string, object> { ["F"] = new[] { "m_final_ph" } } },
                matchIds = new[] { "m_final_ph" },
                createdAt = 1_700_000_000_000L,
                updatedAt = 1_700_000_000_010L,
            },
            groups = new Dictionary<string, object>
            {
                ["g_a_ph"] = new { id = "g_a_ph", tournamentId = tid, name = "Group A", index = 0, teamIds = new[] { ta.id, tb.id }, matchIds = Array.Empty<string>() },
                ["g_b_ph"] = new { id = "g_b_ph", tournamentId = tid, name = "Group B", index = 1, teamIds = new[] { tc.id, td.id }, matchIds = Array.Empty<string>() },
            },
            matches = new Dictionary<string, object>
            {
                ["m_final_ph"] = new
                {
                    id = "m_final_ph", teamAId = ta.id, teamBId = tb.id,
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
        var pa = $"{tid}_pa"; var pb = $"{tid}_pb";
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
                id = tid, name = "Standings Photo Test", type = "tournament", format = "singles", status = "group",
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
                    games = new object[] { new { scoreA = 5, scoreB = 3, servers = new[] { pa, pa, pa, pb, pa } } },
                    stage = "group", groupId = gid, servingPlayerId = pa,
                    createdAt = 1_700_000_000_005L, updatedAt = 1_700_000_000_010L,
                },
            },
            newPlayers,
        };
        (await _client.PutAsJsonAsync($"/api/tournament/{tid}", body)).EnsureSuccessStatusCode();
    }

    public sealed class PerTestFactory : WebApplicationFactory<Program>
    {
        public string TempDir { get; } = Path.Combine(Path.GetTempPath(), "BadmintonTournament.PhotoPathTests", Guid.NewGuid().ToString("N"));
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
                    ["Persistence:Assets:Photos:Wasp3dPath"] = _wasp3dPath,
                    ["Persistence:Assets:Photos:FilenameKey"] = _filenameKey,
                    ["Persistence:Assets:Photos:Extension"] = _extension,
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
