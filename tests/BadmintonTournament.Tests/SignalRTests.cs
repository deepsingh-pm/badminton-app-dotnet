using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BadmintonTournament.Tests;

public sealed class SignalRTests : IClassFixture<SignalRTests.SignalRFactory>, IAsyncLifetime
{
    private readonly SignalRFactory _factory;
    private readonly HttpClient _client;
    private HubConnection _hub = null!;

    private static readonly TimeSpan EventTimeout = TimeSpan.FromSeconds(5);

    public SignalRTests(SignalRFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    public async Task InitializeAsync()
    {
        // TestServer's transport plumbing only handles long-polling reliably,
        // so pin to it instead of letting SignalR negotiate WebSockets.
        _hub = new HubConnectionBuilder()
            .WithUrl("http://localhost/hubs/events", options =>
            {
                options.Transports = HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
            })
            .Build();
        await _hub.StartAsync();
    }

    public async Task DisposeAsync()
    {
        if (_hub is not null) await _hub.DisposeAsync();
    }

    [Fact]
    public async Task PUT_tournament_broadcasts_tournament_event_with_id_and_updatedAt()
    {
        var tcs = new TaskCompletionSource<JsonElement>();
        using var sub = _hub.On<JsonElement>("tournament", payload => tcs.TrySetResult(payload));

        var tid = "trn_signalr_t1";
        var put = await _client.PutAsJsonAsync($"/api/tournament/{tid}", MakeTournamentBody(tid, "T1", "m_signalr_t1"));
        put.EnsureSuccessStatusCode();

        var payload = await tcs.Task.WaitAsync(EventTimeout);
        Assert.Equal(tid, payload.GetProperty("id").GetString());
        Assert.True(payload.GetProperty("updatedAt").GetInt64() > 0);
    }

    [Fact]
    public async Task PUT_meta_defaults_broadcasts_meta_event_with_defaults_payload()
    {
        var tcs = new TaskCompletionSource<JsonElement>();
        using var sub = _hub.On<JsonElement>("meta", payload => tcs.TrySetResult(payload));

        var rules = new { pointsToWin = 11, pointsCap = 11, gamesToWin = 3 };
        var put = await _client.PutAsJsonAsync("/api/meta/defaults", rules);
        put.EnsureSuccessStatusCode();

        var payload = await tcs.Task.WaitAsync(EventTimeout);
        var defaults = payload.GetProperty("defaults");
        Assert.Equal(11, defaults.GetProperty("pointsToWin").GetInt32());
        Assert.Equal(11, defaults.GetProperty("pointsCap").GetInt32());
        Assert.Equal(3,  defaults.GetProperty("gamesToWin").GetInt32());
    }

    [Fact]
    public async Task DELETE_tournament_broadcasts_deleted_event_with_id()
    {
        // Seed first so the DELETE has something to remove.
        var tid = "trn_signalr_del";
        await _client.PutAsJsonAsync($"/api/tournament/{tid}", MakeTournamentBody(tid, "Del", "m_signalr_del"));

        var tcs = new TaskCompletionSource<JsonElement>();
        using var sub = _hub.On<JsonElement>("deleted", payload => tcs.TrySetResult(payload));

        var del = await _client.DeleteAsync($"/api/tournament/{tid}");
        del.EnsureSuccessStatusCode();

        var payload = await tcs.Task.WaitAsync(EventTimeout);
        Assert.Equal(tid, payload.GetProperty("id").GetString());
    }

    [Fact]
    public async Task PUT_player_broadcasts_player_event_without_deleted_flag()
    {
        var tcs = new TaskCompletionSource<JsonElement>();
        using var sub = _hub.On<JsonElement>("player", payload => tcs.TrySetResult(payload));

        var pid = "p_signalr_put";
        var put = await _client.PutAsJsonAsync($"/api/player/{pid}", new
        {
            name = "Sig",
            country = new { code = "IN", name = "India" },
            createdAt = "2026-01-01T00:00:00.000Z",
        });
        put.EnsureSuccessStatusCode();

        var payload = await tcs.Task.WaitAsync(EventTimeout);
        Assert.Equal(pid, payload.GetProperty("id").GetString());
        Assert.False(payload.TryGetProperty("deleted", out _), "PUT player must not set the deleted flag");
    }

    [Fact]
    public async Task DELETE_player_broadcasts_player_event_with_deleted_true()
    {
        var pid = "p_signalr_del";
        // Seed first.
        (await _client.PutAsJsonAsync($"/api/player/{pid}", new { name = "Goner" })).EnsureSuccessStatusCode();

        var tcs = new TaskCompletionSource<JsonElement>();
        using var sub = _hub.On<JsonElement>("player", payload => tcs.TrySetResult(payload));

        var del = await _client.DeleteAsync($"/api/player/{pid}");
        del.EnsureSuccessStatusCode();

        var payload = await tcs.Task.WaitAsync(EventTimeout);
        Assert.Equal(pid, payload.GetProperty("id").GetString());
        Assert.True(payload.GetProperty("deleted").GetBoolean());
    }

    [Fact]
    public async Task PUT_tournament_broadcasts_live_when_currentMatchId_changes()
    {
        // The class fixture is shared, so earlier tests may have left matches
        // around. Pin this match's updatedAt far into the future so it
        // unambiguously wins ComputeLive over anything else in the dict.
        var liveTcs = new TaskCompletionSource<JsonElement>();
        using var sub = _hub.On<JsonElement>("live", payload => liveTcs.TrySetResult(payload));

        var tid = "trn_signalr_live";
        var mid = "m_signalr_live";
        var put = await _client.PutAsJsonAsync($"/api/tournament/{tid}", MakeTournamentBody(tid, "Live", mid, matchUpdatedAt: 9_999_999_999_999L));
        put.EnsureSuccessStatusCode();

        var payload = await liveTcs.Task.WaitAsync(EventTimeout);
        Assert.Equal(mid, payload.GetProperty("currentMatchId").GetString());
    }

    [Fact]
    public async Task PUT_meta_defaults_does_not_broadcast_live_event()
    {
        // Live broadcast is gated on currentMatchId changing — meta updates
        // never touch matches, so the event should not fire.
        var liveTcs = new TaskCompletionSource<JsonElement>();
        using var sub = _hub.On<JsonElement>("live", payload => liveTcs.TrySetResult(payload));

        var put = await _client.PutAsJsonAsync("/api/meta/defaults", new { pointsToWin = 21, pointsCap = 30, gamesToWin = 2 });
        put.EnsureSuccessStatusCode();

        // Wait briefly — if a live event is going to fire, it'd happen well within this window.
        var winner = await Task.WhenAny(liveTcs.Task, Task.Delay(500));
        Assert.NotEqual(liveTcs.Task, winner);
    }

    // ---------- helpers ----------

    private static object MakeTournamentBody(string tid, string name, string matchId, long matchUpdatedAt = 1700000000000L)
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
                updatedAt = matchUpdatedAt,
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
                    updatedAt = matchUpdatedAt,
                },
            },
        };
    }

    public sealed class SignalRFactory : WebApplicationFactory<Program>
    {
        public string TempDir { get; } = Path.Combine(Path.GetTempPath(), "BadmintonTournament.SignalRTests", Guid.NewGuid().ToString("N"));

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
