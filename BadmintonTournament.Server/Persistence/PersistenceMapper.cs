using System.Text.Json;
using BadmintonTournament.Server.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace BadmintonTournament.Server.Persistence;

// Two-way bridge between the in-memory MasterState shape (the canonical
// runtime model that the API and Wasp views depend on) and the EF entity
// graph backed by SQLite.
//
// Persist semantics: full rewrite. Each WriteAsync wipes every table in
// dependency order and re-inserts the new state inside one transaction —
// matches the v1 "rewrite the whole JSON file every save" mental model and
// keeps the persist code small enough to verify by inspection. Tournaments
// are bounded in size (hundreds of matches max), so the cost is fine.
//
// Hydrate semantics: load all rows, run group/team data back through
// MatchPrecompute so the resulting Match records are byte-identical to
// what the API returns for live writes. This means a write-then-restart
// produces the same MasterState the live process would have served.
internal static class PersistenceMapper
{
    private static readonly JsonSerializerOptions InternalJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never,
    };

    // ============================================================
    // Persist (MasterState -> EF entities)
    // ============================================================

    public static async Task PersistAsync(BadmintonDbContext db, MasterState state, CancellationToken ct)
    {
        // SQLite + EF. Wipe in FK-safe order, then bulk-add.
        // ExecuteDeleteAsync issues a single DELETE per table without
        // materializing rows — fast and avoids change-tracking churn.
        await db.Games.ExecuteDeleteAsync(ct);
        await db.TeamPlayers.ExecuteDeleteAsync(ct);
        await db.GroupTeams.ExecuteDeleteAsync(ct);
        await db.Matches.ExecuteDeleteAsync(ct);
        await db.Teams.ExecuteDeleteAsync(ct);
        await db.Groups.ExecuteDeleteAsync(ct);
        await db.Tournaments.ExecuteDeleteAsync(ct);
        await db.Players.ExecuteDeleteAsync(ct);
        await db.Live.ExecuteDeleteAsync(ct);
        await db.Meta.ExecuteDeleteAsync(ct);

        db.ChangeTracker.Clear();

        // ---- Players ----
        foreach (var (id, p) in state.Players)
        {
            db.Players.Add(new PlayerEntity
            {
                Id = id,
                Name = p.Name,
                CountryCode = p.Country?.Code,
                CountryName = p.Country?.Name,
                Photo = p.Photo ?? "",
                CreatedAt = p.CreatedAt,
            });
        }

        // ---- Tournaments + Teams + TeamPlayers ----
        foreach (var (tid, t) in state.Tournaments)
        {
            var completedAt = t.Status == "complete" && t.UpdatedAt.HasValue ? t.UpdatedAt : null;
            db.Tournaments.Add(new TournamentEntity
            {
                Id = tid,
                Name = t.Name,
                Type = t.Type,
                Format = t.Format,
                Status = t.Status,
                RulesJson = JsonSerializer.Serialize(t.Rules, InternalJson),
                BracketJson = t.Bracket is null ? null : JsonSerializer.Serialize(t.Bracket, InternalJson),
                TeamCount = t.TeamCount,
                ChampionTeamId = t.Champion?.TeamId,
                ChampionLabel = t.Champion?.Label,
                CreatedAt = t.CreatedAt,
                UpdatedAt = t.UpdatedAt,
                CompletedAt = completedAt,
            });

            foreach (var team in t.Teams)
            {
                db.Teams.Add(new TeamEntity
                {
                    Id = team.Id,
                    TournamentId = tid,
                    Label = team.Label,
                    Seed = team.Seed,
                    Country = TeamSharedCountryCode(team.Id, state),
                });
                var n = Math.Max(team.PlayerIds.Count, team.PlayerNames.Count);
                for (int i = 0; i < n; i++)
                {
                    db.TeamPlayers.Add(new TeamPlayerEntity
                    {
                        TeamId = team.Id,
                        PlayerId = i < team.PlayerIds.Count ? team.PlayerIds[i] : "",
                        PlayerName = i < team.PlayerNames.Count ? team.PlayerNames[i] : "",
                        Order = i,
                    });
                }
            }
        }

        // ---- Groups + GroupTeams ----
        foreach (var (gid, g) in state.Groups)
        {
            db.Groups.Add(new GroupEntity
            {
                Id = gid,
                TournamentId = g.TournamentId,
                Name = g.Name,
                Index = g.Index,
                CreatedAt = null,
            });
            for (int i = 0; i < g.TeamIds.Count; i++)
            {
                db.GroupTeams.Add(new GroupTeamEntity
                {
                    GroupId = gid,
                    TeamId = g.TeamIds[i],
                    Order = i,
                });
            }
        }

        // ---- Matches + Games ----
        // GroupOrder restores Group.MatchIds list order on hydrate. We compute
        // it here from the group's own MatchIds list so the round-trip is
        // exact even when matches were inserted out of order.
        var matchIdToGroupOrder = new Dictionary<string, int>();
        foreach (var g in state.Groups.Values)
        {
            for (int i = 0; i < g.MatchIds.Count; i++)
            {
                matchIdToGroupOrder[g.MatchIds[i]] = i;
            }
        }

        foreach (var (mid, m) in state.Matches)
        {
            int? groupOrder = m.GroupId is not null && matchIdToGroupOrder.TryGetValue(mid, out var ord) ? ord : null;
            db.Matches.Add(new MatchEntity
            {
                Id = mid,
                TournamentId = m.TournamentId,
                Stage = m.Stage,
                GroupId = m.GroupId,
                Round = m.Round,
                Slot = m.Slot,
                GroupOrder = groupOrder,
                TeamAId = m.TeamA?.Id,
                TeamALabel = m.TeamA?.Label,
                TeamBId = m.TeamB?.Id,
                TeamBLabel = m.TeamB?.Label,
                GamesWonA = m.GamesWonA,
                GamesWonB = m.GamesWonB,
                Complete = m.Complete,
                WinnerTeamId = m.WinnerTeamId,
                ServingPlayerId = m.ServingPlayerId,
                CreatedAt = m.CreatedAt,
                UpdatedAt = m.UpdatedAt,
            });

            for (int i = 0; i < m.Games.Count; i++)
            {
                var game = m.Games[i];
                db.Games.Add(new GameEntity
                {
                    MatchId = mid,
                    GameIndex = i,
                    ScoreA = game.ScoreA,
                    ScoreB = game.ScoreB,
                    Winner = game.Winner,
                    ServersJson = JsonSerializer.Serialize(game.Servers, InternalJson),
                    ScorersJson = JsonSerializer.Serialize(game.Scorers, InternalJson),
                });
            }
        }

        // ---- Meta + Live ----
        db.Meta.Add(new MetaEntity
        {
            Id = 1,
            Version = state.Meta.Version,
            UpdatedAt = state.Meta.UpdatedAt,
            DefaultsRulesJson = JsonSerializer.Serialize(state.Meta.Defaults, InternalJson),
        });
        db.Live.Add(new LiveEntity
        {
            Id = 1,
            CurrentMatchId = state.Live.CurrentMatchId,
            NextMatchId = state.Live.NextMatchId,
        });

        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }

    // ============================================================
    // Hydrate (EF entities -> MasterState)
    // ============================================================

    public static async Task<MasterState> HydrateAsync(BadmintonDbContext db, Func<long> nowMs, CancellationToken ct)
    {
        // Load every table once, no tracking — the repo only ever rebuilds
        // the in-memory state, never mutates entities through the context
        // outside PersistAsync.
        var players = await db.Players.AsNoTracking().ToListAsync(ct);
        var tournaments = await db.Tournaments.AsNoTracking().ToListAsync(ct);
        var teams = await db.Teams.AsNoTracking().ToListAsync(ct);
        var teamPlayers = await db.TeamPlayers.AsNoTracking().ToListAsync(ct);
        var groups = await db.Groups.AsNoTracking().ToListAsync(ct);
        var groupTeams = await db.GroupTeams.AsNoTracking().ToListAsync(ct);
        var matches = await db.Matches.AsNoTracking().ToListAsync(ct);
        var games = await db.Games.AsNoTracking().ToListAsync(ct);
        var meta = await db.Meta.AsNoTracking().FirstOrDefaultAsync(ct);
        var live = await db.Live.AsNoTracking().FirstOrDefaultAsync(ct);

        // Build the runtime players dict.
        var playersDict = new Dictionary<string, Player>(players.Count);
        foreach (var p in players)
        {
            Country? country = (p.CountryCode is null || p.CountryCode.Length == 0)
                ? null
                : Countries.ExpandFromObject(p.CountryCode, p.CountryName);
            playersDict[p.Id] = new Player(p.Id, p.Name, country, p.Photo ?? "", p.CreatedAt);
        }

        // Index team-players by team id, preserving Order.
        var teamPlayersByTeam = teamPlayers
            .GroupBy(tp => tp.TeamId)
            .ToDictionary(g => g.Key, g => g.OrderBy(tp => tp.Order).ToList());

        // Index group-teams by group id, preserving Order.
        var groupTeamsByGroup = groupTeams
            .GroupBy(gt => gt.GroupId)
            .ToDictionary(g => g.Key, g => g.OrderBy(gt => gt.Order).ToList());

        // Index games by match id, preserving GameIndex order.
        var gamesByMatch = games
            .GroupBy(g => g.MatchId)
            .ToDictionary(g => g.Key, g => g.OrderBy(x => x.GameIndex).ToList());

        // ---- Tournaments ----
        var tournamentsDict = new Dictionary<string, Tournament>(tournaments.Count);
        var teamsByTournament = teams.GroupBy(t => t.TournamentId)
                                     .ToDictionary(g => g.Key, g => g.ToList());
        var groupsByTournament = groups.GroupBy(g => g.TournamentId)
                                       .ToDictionary(g => g.Key, g => g.OrderBy(x => x.Index).ToList());

        var groupRecords = new Dictionary<string, Group>(groups.Count);

        foreach (var t in tournaments)
        {
            var teamsForT = teamsByTournament.TryGetValue(t.Id, out var ts) ? ts : new List<TeamEntity>();
            var teamRecords = teamsForT.Select(team =>
            {
                var tps = teamPlayersByTeam.TryGetValue(team.Id, out var x) ? x : new List<TeamPlayerEntity>();
                return new Team(
                    Id: team.Id,
                    Seed: team.Seed,
                    Label: team.Label,
                    PlayerIds: tps.Select(tp => tp.PlayerId).ToList(),
                    PlayerNames: tps.Select(tp => tp.PlayerName).ToList()
                );
            }).ToList();

            var groupsForT = groupsByTournament.TryGetValue(t.Id, out var gs) ? gs : new List<GroupEntity>();
            // Match.MatchIds for groups comes from `matches` joined and ordered
            // by GroupOrder. We need both — to populate Group.MatchIds and to
            // build Tournament.MatchIds.
            var matchesForT = matches.Where(m => m.TournamentId == t.Id).ToList();

            var groupIds = new List<string>();
            foreach (var g in groupsForT)
            {
                var groupTeamsList = groupTeamsByGroup.TryGetValue(g.Id, out var gt) ? gt : new List<GroupTeamEntity>();
                var groupMatches = matchesForT
                    .Where(m => m.GroupId == g.Id)
                    .OrderBy(m => m.GroupOrder ?? int.MaxValue)
                    .ThenBy(m => m.CreatedAt)
                    .Select(m => m.Id)
                    .ToList();
                var rec = new Group(
                    Id: g.Id,
                    TournamentId: g.TournamentId,
                    Name: g.Name,
                    Index: g.Index,
                    TeamIds: groupTeamsList.Select(gt2 => gt2.TeamId).ToList(),
                    MatchIds: groupMatches
                );
                groupRecords[g.Id] = rec;
                groupIds.Add(g.Id);
            }

            Bracket? bracket = null;
            if (!string.IsNullOrEmpty(t.BracketJson))
            {
                bracket = JsonSerializer.Deserialize<Bracket>(t.BracketJson!, InternalJson);
            }

            var rules = !string.IsNullOrEmpty(t.RulesJson)
                ? (JsonSerializer.Deserialize<Rules>(t.RulesJson, InternalJson) ?? MatchPrecompute.DefaultRules)
                : MatchPrecompute.DefaultRules;

            // Build MatchIds in canonical order — group matches first (by
            // group index, then within-group order), then bracket round
            // matches (by round order, then slot). For dayMatch tournaments
            // there are no groups/bracket so we fall back to insertion order.
            var matchIds = new List<string>();
            if (t.Type == "dayMatch")
            {
                matchIds.AddRange(matchesForT.OrderBy(m => m.CreatedAt).Select(m => m.Id));
            }
            else
            {
                foreach (var g in groupsForT)
                {
                    matchIds.AddRange(groupRecords[g.Id].MatchIds);
                }
                if (bracket is not null)
                {
                    foreach (var round in bracket.Rounds)
                    {
                        if (bracket.MatchIdsByRound.TryGetValue(round, out var roundIds))
                        {
                            matchIds.AddRange(roundIds);
                        }
                    }
                }
            }

            Champion? champion = null;
            if (!string.IsNullOrEmpty(t.ChampionTeamId))
            {
                champion = new Champion(t.ChampionTeamId!, t.ChampionLabel ?? "");
            }

            tournamentsDict[t.Id] = new Tournament
            {
                Id = t.Id,
                Name = t.Name,
                Type = t.Type,
                Format = t.Format,
                Status = t.Status,
                Rules = rules,
                Teams = teamRecords,
                CreatedAt = t.CreatedAt,
                UpdatedAt = t.UpdatedAt,
                TeamCount = t.TeamCount,
                GroupIds = t.Type == "dayMatch" ? null : groupIds,
                Bracket = bracket,
                MatchIds = matchIds,
                Champion = champion,
            };
        }

        // ---- Matches ----
        // Run each match through MatchPrecompute so the hydrated record
        // carries fully-expanded teams + currentGame + stageLabel — same
        // shape the live API serves.
        var matchesDict = new Dictionary<string, Match>(matches.Count);
        foreach (var m in matches)
        {
            var tournament = tournamentsDict.TryGetValue(m.TournamentId, out var tr) ? tr : null;
            var groupsDict = groupRecords;

            var matchGames = (gamesByMatch.TryGetValue(m.Id, out var gs) ? gs : new List<GameEntity>())
                .Select(g =>
                {
                    var servers = string.IsNullOrEmpty(g.ServersJson)
                        ? new List<string>()
                        : (JsonSerializer.Deserialize<List<string>>(g.ServersJson, InternalJson) ?? new List<string>());
                    var scorers = string.IsNullOrEmpty(g.ScorersJson)
                        ? new List<string>()
                        : (JsonSerializer.Deserialize<List<string>>(g.ScorersJson, InternalJson) ?? new List<string>());
                    return new Game(g.ScoreA, g.ScoreB, g.Winner) { Servers = servers, Scorers = scorers };
                })
                .ToList();

            var input = new MatchInput
            {
                Id = m.Id,
                TournamentId = m.TournamentId,
                Stage = m.Stage,
                TeamAId = m.TeamAId,
                TeamBId = m.TeamBId,
                TeamALabel = m.TeamALabel,
                TeamBLabel = m.TeamBLabel,
                Games = matchGames,
                GroupId = m.GroupId,
                Round = m.Round,
                Slot = m.Slot,
                ServingPlayerId = m.ServingPlayerId,
                CreatedAt = m.CreatedAt,
                UpdatedAt = m.UpdatedAt,
            };
            matchesDict[m.Id] = MatchPrecompute.Precompute(input, tournament, playersDict, groupsDict, prev: null, nowMs);
        }

        // ---- Meta + Live ----
        Rules defaults = MatchPrecompute.DefaultRules;
        if (meta is not null && !string.IsNullOrEmpty(meta.DefaultsRulesJson))
        {
            defaults = JsonSerializer.Deserialize<Rules>(meta.DefaultsRulesJson, InternalJson) ?? MatchPrecompute.DefaultRules;
            defaults = MatchPrecompute.ValidRulesOr(defaults, MatchPrecompute.DefaultRules);
        }
        var metaRec = new Meta(
            Version: meta?.Version ?? 3,
            UpdatedAt: meta?.UpdatedAt,
            Defaults: defaults
        );
        var liveRec = new Live(live?.CurrentMatchId, live?.NextMatchId);

        return new MasterState(
            Meta: metaRec,
            Live: liveRec,
            Players: playersDict,
            Tournaments: tournamentsDict,
            Groups: groupRecords,
            Matches: matchesDict
        );
    }

    // ============================================================
    // Helpers
    // ============================================================

    // Walks state.Matches looking for the first match where this team
    // appears, then returns the shared-country code (or null when the
    // team is mixed-country / has no expanded snapshot yet). Same logic
    // the v1 SqliteExporter used so analytical queries see the same shape.
    private static string? TeamSharedCountryCode(string teamId, MasterState state)
    {
        foreach (var m in state.Matches.Values)
        {
            MatchTeam? side = m.TeamA?.Id == teamId ? m.TeamA : m.TeamB?.Id == teamId ? m.TeamB : null;
            if (side is null) continue;
            var shared = WaspViews.TeamSharedCountry(side);
            return shared?.Code;
        }
        return null;
    }
}
