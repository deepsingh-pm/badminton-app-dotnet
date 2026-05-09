using System.Text.Json;
using System.Text.Json.Nodes;
using BadmintonTournament.Server.Realtime;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;

namespace BadmintonTournament.Server.Persistence;

// Mirrors server.js's CRUD surface. Every write goes through
// MasterStateRepository.WithLockAsync so concurrent saves serialize.
// Response bodies are deliberately shaped to match Node's JSON output —
// see "Curl parity" notes in the commit message.
public static class StateApiEndpoints
{
    public static IEndpointRouteBuilder MapStateApi(this IEndpointRouteBuilder app)
    {
        // ---- Config + read-only state ----
        app.MapGet("/api/config", GetConfig)
           .WithName("GetConfig")
           .WithTags("State")
           .WithSummary("Server runtime configuration: paths and asset roots.")
           .WithDescription("Returns the resolved scoring-output directory, the master JSON filename and absolute path, and the Wasp3D asset configuration (flag and photo texture roots, filename keys, extensions). Useful for ops dashboards and the React client's debug panel.")
           .Produces<ConfigResponse>(StatusCodes.Status200OK);

        app.MapGet("/api/state", GetState)
           .WithName("GetState")
           .WithTags("State")
           .WithSummary("Full master state snapshot.")
           .WithDescription("Returns the entire MasterState — meta (version, defaults, updatedAt), live pointers (currentMatchId, nextMatchId), and the players / tournaments / groups / matches dictionaries. This is what the React client polls on first load and after a SignalR event tells it state has changed.")
           .Produces<MasterState>(StatusCodes.Status200OK);

        app.MapGet("/api/match/{id}", GetMatch)
           .WithName("GetMatch")
           .WithTags("Matches")
           .WithSummary("Single match by id.")
           .WithDescription("Returns one fully-precomputed Match (expanded teams, currentGame, gamesWonA/B, complete, winner labels, service tracking). Useful when an overlay or external integration only cares about one match — cheaper than fetching /api/state.")
           .Produces<Match>(StatusCodes.Status200OK)
           .Produces<ErrorResponse>(StatusCodes.Status400BadRequest)
           .Produces<ErrorResponse>(StatusCodes.Status404NotFound);

        app.MapGet("/api/live", GetLive)
           .WithName("GetLive")
           .WithTags("State")
           .WithSummary("Current and next match (full or ids only).")
           .WithDescription("By default returns { currentMatchId, nextMatchId, currentMatch, nextMatch } — the live pair fully expanded. Pass any non-empty ?ids query parameter (e.g. ?ids=1) to get just { currentMatchId, nextMatchId } — cheaper for ticker overlays that only need the pointers.")
           .Produces<LiveResponse>(StatusCodes.Status200OK);

        // ---- Tournament write surface ----
        app.MapPut("/api/tournament/{id}", PutTournament)
           .WithName("PutTournament")
           .WithTags("Tournaments")
           .WithSummary("Create or replace a tournament + its groups, matches, and roster additions.")
           .WithDescription("Idempotent upsert. The url id MUST equal body.tournament.id. Replaces this tournament's groups + matches in full; preserves all other tournaments. body.newPlayers entries fill in roster gaps without overwriting existing player records. Triggers a `tournament` SignalR broadcast (and `live` when the current-match pointer changes).")
           .Accepts<PutTournamentRequest>("application/json")
           .Produces<OkResponse>(StatusCodes.Status200OK)
           .Produces<ErrorResponse>(StatusCodes.Status400BadRequest);

        app.MapDelete("/api/tournament/{id}", DeleteTournament)
           .WithName("DeleteTournament")
           .WithTags("Tournaments")
           .WithSummary("Delete a tournament and its groups + matches.")
           .WithDescription("Players are intentionally preserved — the roster outlives any one tournament. Triggers a `deleted` SignalR broadcast (and `live` when the current-match pointer changes).")
           .Produces<OkResponse>(StatusCodes.Status200OK)
           .Produces<ErrorResponse>(StatusCodes.Status400BadRequest);

        // ---- Roster write surface ----
        app.MapPut("/api/player/{id}", PutPlayer)
           .WithName("PutPlayer")
           .WithTags("Players")
           .WithSummary("Create or update one roster player.")
           .WithDescription("Field-merge semantics: existing fields fill in for omissions in the new payload. country accepts the canonical { code, name } object form (legacy bare-string codes are upgraded on the next read). Triggers a `player` SignalR broadcast.")
           .Accepts<PlayerInput>("application/json")
           .Produces<OkResponse>(StatusCodes.Status200OK)
           .Produces<ErrorResponse>(StatusCodes.Status400BadRequest);

        app.MapDelete("/api/player/{id}", DeletePlayer)
           .WithName("DeletePlayer")
           .WithTags("Players")
           .WithSummary("Remove a player from the roster.")
           .WithDescription("Tournaments that referenced this player keep their denormalized name in Team.PlayerNames, so historical match displays stay readable. Triggers a `player` SignalR broadcast with deleted=true.")
           .Produces<OkResponse>(StatusCodes.Status200OK)
           .Produces<ErrorResponse>(StatusCodes.Status400BadRequest);

        // ---- Meta ----
        app.MapPut("/api/meta/defaults", PutMetaDefaults)
           .WithName("PutMetaDefaults")
           .WithTags("Meta")
           .WithSummary("Set the default scoring rules used for new tournaments.")
           .WithDescription("Validates the rules against BWF-style constraints (pointsToWin in [1,99], pointsCap >= pointsToWin, gamesToWin in {1,2,3}). Existing tournaments keep their own rules — this only changes the defaults the setup screen pre-fills. Triggers a `meta` SignalR broadcast.")
           .Accepts<Rules>("application/json")
           .Produces<OkWithDefaultsResponse>(StatusCodes.Status200OK)
           .Produces<ErrorResponse>(StatusCodes.Status400BadRequest);

        // ---- Wasp3D scene views ----
        // Read-only, derived per-request from master state. No WithLockAsync;
        // just ReadAsync. Each endpoint is sized for one specific Wasp3D
        // scene type and has flat-ish, scene-bindable JSON. The exact field
        // schemas are documented in big block comments at the top of
        // WaspViews.cs — kept there so the canonical contract lives next to
        // the code that emits it.
        app.MapGet("/api/wasp/current-match", WaspCurrentMatch)
           .WithName("WaspCurrentMatch")
           .WithTags("Wasp3D Views")
           .WithSummary("Live scoreboard payload for the current match.")
           .WithDescription("Bound by live scoreboard scenes — players, flags, photos, current/total scores, service indicator, status. Updates as the operator scores; pair with the SignalR `live` and `tournament` events to know when to refetch. Returns { exists: false, ... } when no current match has been set.")
           .Produces<object>(StatusCodes.Status200OK);

        app.MapGet("/api/wasp/upcoming", WaspUpcoming)
           .WithName("WaspUpcoming")
           .WithTags("Wasp3D Views")
           .WithSummary("Compact list of the next N matches.")
           .WithDescription("Bound by between-matches \"coming up\" scenes. Default limit 5; ?limit=N clamped to [1, 20]. Each entry carries team labels, country flags, seeds, and player thumbnails — enough to render a card without joining anything.")
           .Produces<object>(StatusCodes.Status200OK);

        app.MapGet("/api/wasp/bracket/{tournamentId}", WaspBracket)
           .WithName("WaspBracket")
           .WithTags("Wasp3D Views")
           .WithSummary("Knockout bracket for one tournament.")
           .WithDescription("Bound by bracket scenes during knockouts. Returns { tournamentId, tournamentName, status, hasKnockout, rounds: [{ roundCode, roundLabel, matches: [...] }] }. 404 when the tournament id is unknown.")
           .Produces<object>(StatusCodes.Status200OK)
           .Produces<ErrorResponse>(StatusCodes.Status400BadRequest)
           .Produces<ErrorResponse>(StatusCodes.Status404NotFound);

        app.MapGet("/api/wasp/standings/{groupId}", WaspStandings)
           .WithName("WaspStandings")
           .WithTags("Wasp3D Views")
           .WithSummary("Standings table for one group.")
           .WithDescription("Bound by group-stage standings scenes. Returns the group's table — played, won, lost, games for/against, points for/against — sorted by the same tiebreakers the engine uses to seed the knockout. 404 when the group id is unknown.")
           .Produces<object>(StatusCodes.Status200OK)
           .Produces<ErrorResponse>(StatusCodes.Status400BadRequest)
           .Produces<ErrorResponse>(StatusCodes.Status404NotFound);

        app.MapGet("/api/wasp/players/{playerId}", WaspPlayer)
           .WithName("WaspPlayer")
           .WithTags("Wasp3D Views")
           .WithSummary("Player stat card.")
           .WithDescription("Bound by player profile / stat-card scenes. Returns { playerId, name, country, flagPath, photoPath, matchesPlayed, matchesWon, ... }. 404 when the player id is unknown.")
           .Produces<object>(StatusCodes.Status200OK)
           .Produces<ErrorResponse>(StatusCodes.Status400BadRequest)
           .Produces<ErrorResponse>(StatusCodes.Status404NotFound);

        return app;
    }

    // --------------- handlers ---------------

    private static IResult GetConfig(MasterStateRepository repo)
    {
        var opts = repo.Options;
        return Results.Json(new
        {
            outputDirectory = repo.ResolvedOutputDirectory,
            masterFilename = opts.MasterFilename,
            masterPath = repo.MasterFilePath,
            assets = opts.Assets,
        }, repo.HttpJsonOptions);
    }

    private static async Task<IResult> GetState(MasterStateRepository repo, CancellationToken ct)
    {
        var state = await repo.ReadAsync(ct);
        return Results.Json(state, repo.HttpJsonOptions);
    }

    private static async Task<IResult> GetMatch(string id, MasterStateRepository repo, CancellationToken ct)
    {
        if (!IdValidation.IsValid(id)) return InvalidId();
        var state = await repo.ReadAsync(ct);
        if (!state.Matches.TryGetValue(id, out var m)) return NotFound();
        return Results.Json(m, repo.HttpJsonOptions);
    }

    private static async Task<IResult> GetLive(MasterStateRepository repo, HttpRequest request, CancellationToken ct)
    {
        var state = await repo.ReadAsync(ct);
        // Match Node's `if (req.query.ids)` — any non-empty string for ?ids is truthy.
        if (!string.IsNullOrEmpty(request.Query["ids"]))
            return Results.Json(state.Live, repo.HttpJsonOptions);

        Match? currentMatch = state.Live.CurrentMatchId is { } cid && state.Matches.TryGetValue(cid, out var c) ? c : null;
        Match? nextMatch    = state.Live.NextMatchId    is { } nid && state.Matches.TryGetValue(nid, out var n) ? n : null;
        return Results.Json(new
        {
            currentMatchId = state.Live.CurrentMatchId,
            nextMatchId    = state.Live.NextMatchId,
            currentMatch,
            nextMatch,
        }, repo.HttpJsonOptions);
    }

    private static async Task<IResult> PutTournament(string id, JsonNode? body, MasterStateRepository repo, IHubContext<EventsHub> hub, CancellationToken ct)
    {
        if (!IdValidation.IsValid(id)) return InvalidId();
        if (body is null) return InvalidBody();

        var tournamentNode = body["tournament"]?.AsObject();
        if (tournamentNode is null) return InvalidBody();

        var bodyId = tournamentNode["id"]?.GetValue<string>();
        if (!string.Equals(bodyId, id, StringComparison.Ordinal)) return InvalidBody();

        var groupsNode = body["groups"]?.AsObject();
        var matchesNode = body["matches"]?.AsObject();
        var newPlayersNode = body["newPlayers"]?.AsArray();

        // Capture current-match before/after so we only broadcast `live` if it
        // actually changed. WriteAsync re-runs ComputeLive on the persisted
        // state, so computing it here on the same normalized input gives the
        // same value the disk file ends up with.
        string? oldCurrent = null;
        var newLive = await repo.WithLockAsync<Live>(async state =>
        {
            oldCurrent = state.Live.CurrentMatchId;
            // Merge new players. Existing entries win — only fill in roster gaps.
            var players = new Dictionary<string, Player>(state.Players);
            if (newPlayersNode is not null)
            {
                foreach (var pn in newPlayersNode)
                {
                    if (pn is null) continue;
                    var p = JsonSerializer.Deserialize<Player>(pn.ToJsonString(), repo.JsonOptions);
                    if (p is null || string.IsNullOrEmpty(p.Id) || string.IsNullOrEmpty(p.Name)) continue;
                    if (!players.ContainsKey(p.Id)) players[p.Id] = p;
                }
            }
            state = state with { Players = players };

            // Build groups list, sorted by index (insertion order for ties).
            var groupsForT = new List<Group>();
            if (groupsNode is not null)
            {
                var raw = new List<(string Key, JsonObject Obj, int Order)>();
                int order = 0;
                foreach (var kv in groupsNode)
                {
                    if (kv.Value is JsonObject go) raw.Add((kv.Key, go, order));
                    order++;
                }
                var sorted = raw.OrderBy(x => x.Obj["index"]?.GetValue<int?>() ?? x.Order).ToList();
                for (int i = 0; i < sorted.Count; i++)
                {
                    var (key, obj, ord) = sorted[i];
                    var gId = obj["id"]?.GetValue<string>() ?? key;
                    var gName = obj["name"]?.GetValue<string>();
                    var newG = new Group(
                        Id: gId,
                        TournamentId: id,
                        Name: string.IsNullOrEmpty(gName) ? $"Group {(char)('A' + i)}" : gName,
                        Index: obj["index"]?.GetValue<int?>() ?? i,
                        TeamIds: StateBuilder.ReadStringList(obj["teamIds"]),
                        MatchIds: StateBuilder.ReadStringList(obj["matchIds"])
                    );
                    groupsForT.Add(newG);
                }
            }

            var newT = StateBuilder.BuildTournamentSkeleton(tournamentNode, groupsForT);

            var tournaments = new Dictionary<string, Tournament>(state.Tournaments) { [id] = newT };

            // Replace this tournament's groups + matches; preserve everything else.
            var groups = new Dictionary<string, Group>();
            foreach (var (gid, g) in state.Groups)
                if (g.TournamentId != id) groups[gid] = g;
            foreach (var g in groupsForT) groups[g.Id] = g;

            var matches = new Dictionary<string, Match>();
            foreach (var (mid, m) in state.Matches)
                if (m.TournamentId != id) matches[mid] = m;

            var groupsDict = groupsForT.ToDictionary(g => g.Id, g => g);
            if (matchesNode is not null)
            {
                foreach (var kv in matchesNode)
                {
                    if (kv.Value is not JsonObject mo) continue;
                    var input = ParseMatchInput(kv.Key, mo);
                    matches[input.Id] = MatchPrecompute.Precompute(input, newT, players, groupsDict, prev: null, repo.Clock);
                }
            }

            var next = state with
            {
                Tournaments = tournaments,
                Groups = groups,
                Matches = matches,
            };
            var normalized = MasterStateRepository.NormalizePlayers(next);
            return (next, MasterStateRepository.ComputeLive(normalized));
        }, ct);

        // Match Node ordering: live first (when changed), then tournament.
        if (oldCurrent != newLive.CurrentMatchId)
            await hub.Clients.All.SendAsync("live", newLive, ct);
        await hub.Clients.All.SendAsync("tournament", new { id, updatedAt = repo.Clock() }, ct);

        return Results.Json(new { ok = true });
    }

    private static async Task<IResult> DeleteTournament(string id, MasterStateRepository repo, IHubContext<EventsHub> hub, CancellationToken ct)
    {
        if (!IdValidation.IsValid(id)) return InvalidId();

        string? oldCurrent = null;
        var newLive = await repo.WithLockAsync<Live>(async state =>
        {
            await Task.CompletedTask;
            oldCurrent = state.Live.CurrentMatchId;
            var tournaments = new Dictionary<string, Tournament>(state.Tournaments);
            tournaments.Remove(id);

            var groups = new Dictionary<string, Group>();
            foreach (var (gid, g) in state.Groups)
                if (g.TournamentId != id) groups[gid] = g;

            var matches = new Dictionary<string, Match>();
            foreach (var (mid, m) in state.Matches)
                if (m.TournamentId != id) matches[mid] = m;

            // Players are intentionally preserved — roster outlives tournaments.
            var next = state with
            {
                Tournaments = tournaments,
                Groups = groups,
                Matches = matches,
            };
            var normalized = MasterStateRepository.NormalizePlayers(next);
            return (next, MasterStateRepository.ComputeLive(normalized));
        }, ct);

        if (oldCurrent != newLive.CurrentMatchId)
            await hub.Clients.All.SendAsync("live", newLive, ct);
        await hub.Clients.All.SendAsync("deleted", new { id }, ct);

        return Results.Json(new { ok = true });
    }

    private static async Task<IResult> PutPlayer(string id, PlayerInput? body, MasterStateRepository repo, IHubContext<EventsHub> hub, CancellationToken ct)
    {
        if (!IdValidation.IsValid(id)) return InvalidId();
        if (body is null || string.IsNullOrEmpty(body.Name)) return InvalidBody();

        await repo.WithLockAsync<object?>(async state =>
        {
            await Task.CompletedTask;
            var players = new Dictionary<string, Player>(state.Players);
            // Mirrors `state.players[id] = { ...state.players[id], ...player }`:
            // existing fields fill in for omissions in the new payload.
            var existing = players.TryGetValue(id, out var prev) ? prev : null;
            var merged = new Player(
                Id: id,
                Name: body.Name,
                Country: body.Country ?? existing?.Country,
                Photo: body.Photo ?? existing?.Photo ?? "",
                CreatedAt: body.CreatedAt ?? existing?.CreatedAt
            );
            players[id] = merged;
            return (state with { Players = players }, (object?)null);
        }, ct);

        await hub.Clients.All.SendAsync("player", new { id }, ct);
        return Results.Json(new { ok = true });
    }

    private static async Task<IResult> DeletePlayer(string id, MasterStateRepository repo, IHubContext<EventsHub> hub, CancellationToken ct)
    {
        if (!IdValidation.IsValid(id)) return InvalidId();

        await repo.WithLockAsync<object?>(async state =>
        {
            await Task.CompletedTask;
            var players = new Dictionary<string, Player>(state.Players);
            players.Remove(id);
            return (state with { Players = players }, (object?)null);
        }, ct);

        await hub.Clients.All.SendAsync("player", new { id, deleted = true }, ct);
        return Results.Json(new { ok = true });
    }

    private static async Task<IResult> PutMetaDefaults(Rules? body, MasterStateRepository repo, IHubContext<EventsHub> hub, CancellationToken ct)
    {
        var err = MatchPrecompute.ValidateRules(body);
        if (err is not null) return Results.Json(new { error = err }, statusCode: 400);
        var rules = body!;

        await repo.WithLockAsync<object?>(async state =>
        {
            await Task.CompletedTask;
            var meta = state.Meta with { Defaults = rules };
            return (state with { Meta = meta }, (object?)null);
        }, ct);

        await hub.Clients.All.SendAsync("meta", new { defaults = rules }, ct);
        return Results.Json(new { ok = true, defaults = rules }, repo.HttpJsonOptions);
    }

    // --------------- wasp handlers ---------------

    private static async Task<IResult> WaspCurrentMatch(MasterStateRepository repo, CancellationToken ct)
    {
        var state = await repo.ReadAsync(ct);
        var assets = repo.Options.Assets;
        var view = WaspViews.BuildCurrentMatchView(state, assets.Flags, assets.Photos);
        return Results.Json(view, repo.HttpJsonOptions);
    }

    private static async Task<IResult> WaspUpcoming(MasterStateRepository repo, HttpRequest request, CancellationToken ct)
    {
        // Mirrors `Math.min(20, Math.max(1, parseInt(req.query.limit, 10) || 5))`.
        var raw = request.Query["limit"].ToString();
        var limit = 5;
        if (!string.IsNullOrEmpty(raw) && int.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var parsed) && parsed > 0)
        {
            limit = parsed;
        }
        limit = Math.Min(20, Math.Max(1, limit));

        var state = await repo.ReadAsync(ct);
        var assets = repo.Options.Assets;
        var view = WaspViews.BuildUpcomingView(state, limit, assets.Flags, assets.Photos);
        return Results.Json(view, repo.HttpJsonOptions);
    }

    private static async Task<IResult> WaspBracket(string tournamentId, MasterStateRepository repo, CancellationToken ct)
    {
        if (!IdValidation.IsValid(tournamentId)) return InvalidId();
        var state = await repo.ReadAsync(ct);
        var assets = repo.Options.Assets;
        var view = WaspViews.BuildBracketView(state, tournamentId, assets.Flags, assets.Photos);
        if (view is null) return NotFound();
        return Results.Json(view, repo.HttpJsonOptions);
    }

    private static async Task<IResult> WaspStandings(string groupId, MasterStateRepository repo, CancellationToken ct)
    {
        if (!IdValidation.IsValid(groupId)) return InvalidId();
        var state = await repo.ReadAsync(ct);
        var assets = repo.Options.Assets;
        var view = WaspViews.BuildStandingsView(state, groupId, assets.Flags, assets.Photos);
        if (view is null) return NotFound();
        return Results.Json(view, repo.HttpJsonOptions);
    }

    private static async Task<IResult> WaspPlayer(string playerId, MasterStateRepository repo, CancellationToken ct)
    {
        if (!IdValidation.IsValid(playerId)) return InvalidId();
        var state = await repo.ReadAsync(ct);
        var assets = repo.Options.Assets;
        var view = WaspViews.BuildPlayerView(state, playerId, assets.Flags, assets.Photos);
        if (view is null) return NotFound();
        return Results.Json(view, repo.HttpJsonOptions);
    }

    // --------------- helpers ---------------

    private static IResult InvalidId() => Results.Json(new { error = "Invalid id" }, statusCode: 400);
    private static IResult InvalidBody() => Results.Json(new { error = "invalid_body" }, statusCode: 400);
    private static IResult NotFound() => Results.Json(new { error = "not_found" }, statusCode: 404);

    // Parse the "thin" match input shape from PUT /api/tournament's matches dict.
    private static MatchInput ParseMatchInput(string fallbackId, JsonObject m)
    {
        var games = new List<Game>();
        if (m["games"] is JsonArray arr)
        {
            foreach (var g in arr)
            {
                if (g is not JsonObject go) continue;
                var sa = go["scoreA"]?.GetValue<int?>() ?? 0;
                var sb = go["scoreB"]?.GetValue<int?>() ?? 0;
                // Carry the per-game pre-rally service log + per-rally
                // scoring log through unchanged. Empty lists when absent
                // (legacy match shape — undo on the client falls back to
                // service-flip derivation in that case).
                var servers = new List<string>();
                if (go["servers"] is JsonArray sa2)
                {
                    foreach (var s in sa2)
                    {
                        if (s is null) continue;
                        servers.Add(s.GetValue<string>());
                    }
                }
                var scorers = new List<string>();
                if (go["scorers"] is JsonArray sc2)
                {
                    foreach (var s in sc2)
                    {
                        if (s is null) continue;
                        scorers.Add(s.GetValue<string>());
                    }
                }
                games.Add(new Game(sa, sb, null) { Servers = servers, Scorers = scorers });
            }
        }
        return new MatchInput
        {
            Id = m["id"]?.GetValue<string>() ?? fallbackId,
            TournamentId = m["tournamentId"]?.GetValue<string>(),
            TournamentName = m["tournamentName"]?.GetValue<string>(),
            Stage = m["stage"]?.GetValue<string>(),
            TeamAId = m["teamAId"]?.GetValue<string>(),
            TeamBId = m["teamBId"]?.GetValue<string>(),
            TeamALabel = m["teamALabel"]?.GetValue<string>(),
            TeamBLabel = m["teamBLabel"]?.GetValue<string>(),
            Games = games,
            GroupId = m["groupId"]?.GetValue<string>(),
            Round = m["round"]?.GetValue<string>(),
            Slot = m["slot"]?.GetValue<int?>(),
            ServingPlayerId = m["servingPlayerId"]?.GetValue<string>(),
            CreatedAt = m["createdAt"]?.GetValue<long?>(),
            UpdatedAt = m["updatedAt"]?.GetValue<long?>(),
        };
    }
}
