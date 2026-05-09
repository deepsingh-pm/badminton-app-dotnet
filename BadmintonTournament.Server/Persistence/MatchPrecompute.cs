namespace BadmintonTournament.Server.Persistence;

// Direct port of the precomputation pipeline in server.js. Source-of-truth
// match data is stored "thin" (team ids + games + stage). The repo runs
// precomputation on every save so the on-disk match dict always carries
// fully-expanded teams, currentGame, gamesWonA/B, complete, winner*, and
// stageLabel — overlays can fetch one match by id and have everything.
internal static class MatchPrecompute
{
    public static readonly Rules DefaultRules = new(21, 30, 2);

    public static readonly IReadOnlyDictionary<string, string> RoundLabel = new Dictionary<string, string>
    {
        ["QF"] = "Quarter-final",
        ["SF"] = "Semi-final",
        ["F"] = "Final",
    };

    public static string? GameWinnerOf(int scoreA, int scoreB, Rules? rules)
    {
        var r = rules ?? DefaultRules;
        var max = Math.Max(scoreA, scoreB);
        if (max >= r.PointsCap) return scoreA > scoreB ? "teamA" : scoreA < scoreB ? "teamB" : null;
        if (max >= r.PointsToWin && Math.Abs(scoreA - scoreB) >= 2) return scoreA > scoreB ? "teamA" : "teamB";
        return null;
    }

    // Returns null on success or an error code string. cap == ptw is the
    // "no overtime" form (game ends as soon as someone reaches points-to-win).
    public static string? ValidateRules(Rules? r)
    {
        if (r is null) return "invalid_body";
        if (r.PointsToWin < 1 || r.PointsToWin > 99) return "invalid_pointsToWin";
        if (r.PointsCap < r.PointsToWin || r.PointsCap > 999) return "invalid_pointsCap";
        if (r.GamesToWin is not (1 or 2 or 3)) return "invalid_gamesToWin";
        return null;
    }

    public static Rules ValidRulesOr(Rules? candidate, Rules fallback)
        => ValidateRules(candidate) is null ? candidate! : fallback;

    public static MatchTeam ExpandTeamForMatch(
        Team? team,
        string? fallbackTeamId,
        string? fallbackLabel,
        IReadOnlyDictionary<string, Player> players)
    {
        var ids = team?.PlayerIds ?? new List<string>();
        var names = team?.PlayerNames ?? new List<string>();
        var teamPlayers = new List<TeamPlayer>(ids.Count);
        for (int i = 0; i < ids.Count; i++)
        {
            var pid = ids[i];
            if (players.TryGetValue(pid, out var p))
            {
                teamPlayers.Add(new TeamPlayer(p.Id, p.Name, p.Country, p.Photo ?? ""));
            }
            else
            {
                var name = i < names.Count ? names[i] : "";
                teamPlayers.Add(new TeamPlayer(pid, name, null, ""));
            }
        }
        return new MatchTeam(
            Id: team?.Id ?? fallbackTeamId ?? "",
            Label: team?.Label ?? fallbackLabel,
            Seed: team?.Seed,
            Players: teamPlayers
        );
    }

    public static string StageLabelFor(string stage, string? groupId, string? round, int? slot, IReadOnlyDictionary<string, Group>? groupsDict)
    {
        if (stage == "dayMatch") return "Quick Match";
        if (stage == "group")
        {
            if (groupId is not null && groupsDict is not null && groupsDict.TryGetValue(groupId, out var g) && !string.IsNullOrEmpty(g.Name))
                return g.Name;
            return "Group";
        }
        if (stage == "knockout")
        {
            var label = round is not null && RoundLabel.TryGetValue(round, out var rl) ? rl : (round ?? "Knockout");
            if (round == "F") return label;
            return slot.HasValue ? $"{label} {slot.Value + 1}" : label;
        }
        return "";
    }

    // Build one fully-precomputed match from "thin" client input (or migrated
    // legacy data). `input` carries: id, teamAId, teamBId, games, stage, plus
    // optional groupId/round/slot/createdAt/updatedAt.
    public static Match Precompute(MatchInput input, Tournament? tournament, IReadOnlyDictionary<string, Player> players, IReadOnlyDictionary<string, Group>? groupsDict, Match? prev, Func<long> nowMs)
    {
        var rules = tournament?.Rules ?? DefaultRules;
        var teams = tournament?.Teams ?? new List<Team>();
        var teamARecord = teams.FirstOrDefault(x => x.Id == input.TeamAId);
        var teamBRecord = teams.FirstOrDefault(x => x.Id == input.TeamBId);
        var teamA = ExpandTeamForMatch(teamARecord, input.TeamAId, input.TeamALabel, players);
        var teamB = ExpandTeamForMatch(teamBRecord, input.TeamBId, input.TeamBLabel, players);

        var rawGames = (input.Games is { Count: > 0 }) ? input.Games : new List<Game> { new(0, 0, null) };
        var games = rawGames.Select(g =>
        {
            var w = GameWinnerOf(g.ScoreA, g.ScoreB, rules);
            // Preserve the per-game pre-rally service log + the per-rally
            // scoring log across writes. Pre-existing matches without
            // `servers` / `scorers` on disk arrive as empty lists (Game's
            // default), which is the correct migration outcome — no
            // spurious history materialises and undo falls back to the
            // service-flip derivation.
            return new Game(g.ScoreA, g.ScoreB, w)
            {
                Servers = g.Servers.ToList(),
                Scorers = g.Scorers.ToList(),
            };
        }).ToList();

        int gamesWonA = 0, gamesWonB = 0, lastDecidedIdx = -1;
        for (int i = 0; i < games.Count; i++)
        {
            if (games[i].Winner == "teamA") { gamesWonA++; lastDecidedIdx = i; }
            else if (games[i].Winner == "teamB") { gamesWonB++; lastDecidedIdx = i; }
        }
        var gamesToWin = rules.GamesToWin;
        var complete = gamesWonA >= gamesToWin || gamesWonB >= gamesToWin;
        string? winnerTeamId = complete ? (gamesWonA > gamesWonB ? teamA.Id : teamB.Id) : null;
        string? winnerLabel = complete ? (gamesWonA > gamesWonB ? teamA.Label : teamB.Label) : null;

        var currentGameIdx = complete ? games.Count - 1 : Math.Min(games.Count - 1, lastDecidedIdx + 1);
        var cg = games[currentGameIdx];

        var stage = string.IsNullOrEmpty(input.Stage) ? "group" : input.Stage!;
        var stageLabel = StageLabelFor(stage, input.GroupId, input.Round, input.Slot, groupsDict);

        var now = nowMs();

        return new Match
        {
            Id = input.Id,
            TournamentId = tournament?.Id ?? input.TournamentId ?? "",
            TournamentName = tournament?.Name ?? input.TournamentName,
            Stage = stage,
            StageLabel = stageLabel,
            TeamA = teamA,
            TeamB = teamB,
            Games = games,
            CurrentGame = new CurrentGame(currentGameIdx, cg.ScoreA, cg.ScoreB),
            GamesWonA = gamesWonA,
            GamesWonB = gamesWonB,
            Complete = complete,
            WinnerTeamId = winnerTeamId,
            WinnerLabel = winnerLabel,
            // Pass-through. Service-rotation logic lives client-side; the
            // server is just the canonical store for whatever the client
            // last decided. Null is the "no server picked yet" sentinel.
            ServingPlayerId = string.IsNullOrEmpty(input.ServingPlayerId) ? null : input.ServingPlayerId,
            CreatedAt = input.CreatedAt ?? prev?.CreatedAt ?? now,
            UpdatedAt = input.UpdatedAt ?? now,
            GroupId = string.IsNullOrEmpty(input.GroupId) ? null : input.GroupId,
            Round = string.IsNullOrEmpty(input.Round) ? null : input.Round,
            Slot = input.Slot,
        };
    }
}

internal sealed class MatchInput
{
    public required string Id { get; init; }
    public string? TournamentId { get; init; }
    public string? TournamentName { get; init; }
    public string? Stage { get; init; }
    public string? TeamAId { get; init; }
    public string? TeamBId { get; init; }
    public string? TeamALabel { get; init; }
    public string? TeamBLabel { get; init; }
    public List<Game>? Games { get; init; }
    public string? GroupId { get; init; }
    public string? Round { get; init; }
    public int? Slot { get; init; }
    public string? ServingPlayerId { get; init; }
    public long? CreatedAt { get; init; }
    public long? UpdatedAt { get; init; }
}
