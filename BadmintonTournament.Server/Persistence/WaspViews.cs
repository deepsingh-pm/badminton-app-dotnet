namespace BadmintonTournament.Server.Persistence;

// Pre-baked Wasp3D scene payloads. Each view is a flat-ish, scene-bindable
// JSON object — overlays poll these and bind the fields they need without
// having to walk the master state. Trimmed in 2026-05 to drop fields that
// were either duplicates (flagURL alongside flagPath) or trivially derivable
// from another field in the same payload (countryName from country code via
// the COUNTRY_NAMES table the Wasp3D side ships).
//
// ============================================================================
// Canonical field schema
// ============================================================================
//
// /api/wasp/current-match
//   {
//     exists, matchId, tournamentId, tournamentName, stage, stageLabel,
//     status,                       // "live" | "scheduled" | "complete" | "none"
//     teamA, teamB,                 // shape: TeamView (see below)
//     game1, game2, game3,          // { scoreA, scoreB, winner }
//     currentGameIndex, currentGameNumber,
//     currentScoreA, currentScoreB,
//     gamesWonA, gamesWonB,
//     complete, winnerLabel, winnerSide,
//     servingPlayerId, servingTeamId, servingPlayerName,
//     updatedAt                     // ISO-8601 string of last write
//   }
//
//   TeamView = {
//     label, seed,
//     country,                      // ISO-2 code (e.g. "IN") — empty when team is mixed-country
//     flagPath,                     // wasp3d Windows file path; empty when mixed-country
//     players: [ { id, name, flagPath, photoPath } ]
//   }
//
// /api/wasp/upcoming?limit=N
//   {
//     count, matches: [ {
//       matchId, tournamentId, tournamentName, stage, stageLabel,
//       teamALabel, teamACountry, teamAFlagPath, teamASeed,
//       teamBLabel, teamBCountry, teamBFlagPath, teamBSeed,
//       teamAPlayers, teamBPlayers,     // [{ id, name, photoPath }]
//     } ]
//   }
//
// /api/wasp/bracket/{tournamentId}
//   {
//     tournamentId, tournamentName, status, hasKnockout,
//     rounds: [ {
//       roundCode, roundLabel,
//       matches: [ {
//         matchId, stageLabel, slot, status,
//         teamALabel, teamACountry, teamAFlagPath, teamASeed,
//         teamBLabel, teamBCountry, teamBFlagPath, teamBSeed,
//         teamAPlayers, teamBPlayers,   // [{ id, name, photoPath }]
//         score,                          // "21-15, 18-21, 21-19"
//         game1, game2, game3,            // { scoreA, scoreB }
//         gamesWonA, gamesWonB,
//         complete, winnerLabel, winnerSide,
//       } ]
//     } ]
//   }
//
// /api/wasp/standings/{groupId}
//   {
//     groupId, groupName, tournamentId, tournamentName,
//     rows: [ {
//       rank, teamLabel, teamCountry, teamFlagPath,
//       P, W, L, GF, GA, GD, PF, PA, PD
//     } ]
//   }
//   (no photoPath — standings rows are team-level only.)
//
// /api/wasp/players/{playerId}
//   {
//     playerId, name, country, flagPath, photoPath, photo,
//     stats: { matchesPlayed, matchesWon, matchesLost, winRate,
//              gamesWon, gamesLost, pointsScored, pointsConceded },
//     recentMatches: [ {
//       matchId, tournamentName, stageLabel,
//       opponentLabel, opponentCountry, opponentFlagPath,
//       result, score, completedAt,
//     } ]
//   }
//
//   `photoPath` is the templated network-drive file path (parallel to
//   flagPath). `photo` is the existing inline base64 data URL the operator
//   may have uploaded via the web UI — orthogonal channel, kept untouched.
//
// ============================================================================
// What was dropped and why
// ============================================================================
//
//   countryName fields           — derivable from country code via the
//                                  COUNTRY_NAMES table that exists on the
//                                  Wasp3D rendering side (mirrors
//                                  Persistence/Countries.cs).
//   flagURL fields               — duplicate of flagPath. Wasp3D scenes
//                                  bind the flagPath (file:// path on the
//                                  rendering machine), not the flagcdn.com
//                                  URL. Web overlays that wanted the URL
//                                  can compose it from country code.
//   teamA/BPlayersText           — pre-joined "P1 / P2" string. Scenes
//                                  that want this can read the players[]
//                                  array and join client-side; scenes that
//                                  bind individual player names already
//                                  read players[i].name directly.
//   per-player country / countryName / flagURL / photo (in current-match)
//                                — flagPath + photoPath stay on each
//                                  player. country belongs at the team
//                                  level (or empty for mixed-country);
//                                  the inline base64 `photo` was dropped
//                                  in favour of the templated `photoPath`
//                                  string (added 2026-05) — scenes bind
//                                  the path, the rendering machine reads
//                                  the file off the network drive.
internal static class WaspViews
{
    public static object BuildCurrentMatchView(MasterState state, FlagsOptions flags, PhotosOptions photos)
    {
        var id = state.Live.CurrentMatchId;
        Match? m = (id is not null && state.Matches.TryGetValue(id, out var found)) ? found : null;

        if (m is null)
        {
            return new
            {
                exists = false,
                matchId = (string?)null,
                tournamentName = "",
                stageLabel = "",
                status = "none",
                updatedAt = (string?)null,
                teamA = TeamForView(null, flags, photos),
                teamB = TeamForView(null, flags, photos),
                game1 = EmptyGame(),
                game2 = EmptyGame(),
                game3 = EmptyGame(),
                currentGameIndex = 0,
                currentGameNumber = 1,
                currentScoreA = 0,
                currentScoreB = 0,
                gamesWonA = 0,
                gamesWonB = 0,
                complete = false,
                winnerLabel = "",
                winnerSide = (string?)null,
                servingPlayerId = "",
                servingTeamId = "",
                servingPlayerName = "",
            };
        }

        var teamA = TeamForView(m.TeamA, flags, photos);
        var teamB = TeamForView(m.TeamB, flags, photos);
        var winnerSide = m.WinnerTeamId is null
            ? null
            : (m.WinnerTeamId == m.TeamA?.Id ? "A" : "B");

        // Resolve the serving player to the side ("A"/"B") and display name.
        // The expanded m.TeamA/TeamB.Players carry name + id together so we
        // don't have to hop through the top-level players dict.
        var servingPlayerId = m.ServingPlayerId ?? "";
        var servingTeamId = "";
        var servingPlayerName = "";
        if (!string.IsNullOrEmpty(servingPlayerId))
        {
            var onA = m.TeamA?.Players.FirstOrDefault(p => p.Id == servingPlayerId);
            var onB = m.TeamB?.Players.FirstOrDefault(p => p.Id == servingPlayerId);
            if (onA is not null) { servingTeamId = "A"; servingPlayerName = onA.Name; }
            else if (onB is not null) { servingTeamId = "B"; servingPlayerName = onB.Name; }
        }

        return new
        {
            exists = true,
            matchId = m.Id,
            tournamentId = m.TournamentId,
            tournamentName = m.TournamentName ?? "",
            stage = m.Stage,
            stageLabel = m.StageLabel ?? "",
            status = MatchStatus(m),
            teamA,
            teamB,
            game1 = GameAt(m, 0),
            game2 = GameAt(m, 1),
            game3 = GameAt(m, 2),
            currentGameIndex = m.CurrentGame.Index,
            currentGameNumber = m.CurrentGame.Index + 1,
            currentScoreA = m.CurrentGame.ScoreA,
            currentScoreB = m.CurrentGame.ScoreB,
            gamesWonA = m.GamesWonA,
            gamesWonB = m.GamesWonB,
            complete = m.Complete,
            winnerLabel = m.WinnerLabel ?? "",
            winnerSide,
            servingPlayerId,
            servingTeamId,
            servingPlayerName,
            updatedAt = MillisToIso(m.UpdatedAt),
        };
    }

    public static object BuildUpcomingView(MasterState state, int limit, FlagsOptions flags, PhotosOptions photos)
    {
        var all = state.Matches.Values.ToList();
        // "Unstarted" = not complete AND zero points across all games.
        var unstarted = all
            .Where(m => !m.Complete && m.Games.All(g => g.ScoreA + g.ScoreB == 0))
            .ToList();
        unstarted.Sort((a, b) => CompareMatchOrderForUpcoming(a, b));

        var picked = unstarted.Take(limit).ToList();
        return new
        {
            count = picked.Count,
            matches = picked.Select(m =>
            {
                var a = TeamForViewRecord(m.TeamA, flags, photos);
                var b = TeamForViewRecord(m.TeamB, flags, photos);
                return new
                {
                    matchId = m.Id,
                    tournamentId = m.TournamentId,
                    tournamentName = m.TournamentName ?? "",
                    stage = m.Stage,
                    stageLabel = m.StageLabel ?? "",
                    teamALabel = a.Label, teamACountry = a.Country, teamAFlagPath = a.FlagPath, teamASeed = a.Seed,
                    teamBLabel = b.Label, teamBCountry = b.Country, teamBFlagPath = b.FlagPath, teamBSeed = b.Seed,
                    // Per-player photoPath only — flagPath stays at team level
                    // here (the trim decision); team-level photo doesn't exist
                    // (photos are intrinsically per-player).
                    teamAPlayers = PlayerPhotoSummaries(a),
                    teamBPlayers = PlayerPhotoSummaries(b),
                };
            }).ToList(),
        };
    }

    public static object? BuildBracketView(MasterState state, string tournamentId, FlagsOptions flags, PhotosOptions photos)
    {
        if (!state.Tournaments.TryGetValue(tournamentId, out var t)) return null;
        var rounds = t.Bracket?.Rounds ?? new List<string>();
        var matchIdsByRound = t.Bracket?.MatchIdsByRound ?? new Dictionary<string, List<string>>();
        var hasKnockout = rounds.Count > 0 && matchIdsByRound.Values.Any(a => a.Count > 0);

        return new
        {
            tournamentId = t.Id,
            tournamentName = t.Name,
            status = t.Status ?? "",
            hasKnockout,
            rounds = rounds.Select(roundCode =>
            {
                var ids = matchIdsByRound.TryGetValue(roundCode, out var rids) ? rids : new List<string>();
                var matches = ids
                    .Select(mid => state.Matches.TryGetValue(mid, out var m) ? m : null)
                    .Where(m => m is not null)
                    .Select(m =>
                    {
                        var a = TeamForViewRecord(m!.TeamA, flags, photos);
                        var b = TeamForViewRecord(m.TeamB, flags, photos);
                        return new
                        {
                            matchId = m.Id,
                            stageLabel = m.StageLabel ?? "",
                            slot = m.Slot,
                            status = MatchStatus(m),
                            teamALabel = a.Label, teamACountry = a.Country, teamAFlagPath = a.FlagPath, teamASeed = a.Seed,
                            teamBLabel = b.Label, teamBCountry = b.Country, teamBFlagPath = b.FlagPath, teamBSeed = b.Seed,
                            teamAPlayers = PlayerPhotoSummaries(a),
                            teamBPlayers = PlayerPhotoSummaries(b),
                            score = MatchScoreText(m),
                            game1 = ScoreOnly(m, 0),
                            game2 = ScoreOnly(m, 1),
                            game3 = ScoreOnly(m, 2),
                            gamesWonA = m.GamesWonA,
                            gamesWonB = m.GamesWonB,
                            complete = m.Complete,
                            winnerLabel = m.WinnerLabel ?? "",
                            winnerSide = m.WinnerTeamId is null ? null : (m.WinnerTeamId == m.TeamA?.Id ? "A" : "B"),
                        };
                    })
                    .ToList();

                return new
                {
                    roundCode,
                    roundLabel = MatchPrecompute.RoundLabel.TryGetValue(roundCode, out var rl) ? rl : roundCode,
                    matches,
                };
            }).ToList(),
        };
    }

    // photos param accepted for caller-site uniformity; standings rows are
    // strictly team-level (no per-player photoPath). The negative is locked
    // by Standings_view_has_no_photoPath_field in PhotoPathResolutionTests.
    public static object? BuildStandingsView(MasterState state, string groupId, FlagsOptions flags, PhotosOptions photos)
    {
        _ = photos;
        if (!state.Groups.TryGetValue(groupId, out var g)) return null;
        if (!state.Tournaments.TryGetValue(g.TournamentId, out var t)) return null;

        var rows = g.TeamIds.Select(tid =>
        {
            var team = t.Teams.FirstOrDefault(x => x.Id == tid);
            // Sample any match where this team appears so we can pull the
            // (already-expanded) player country off the snapshot — there's
            // no canonical team→country mapping otherwise.
            Match? sampleMatch = null;
            foreach (var mid in g.MatchIds)
            {
                if (!state.Matches.TryGetValue(mid, out var m)) continue;
                if (m.TeamA?.Id == tid || m.TeamB?.Id == tid) { sampleMatch = m; break; }
            }
            MatchTeam? teamSide = sampleMatch is null
                ? null
                : (sampleMatch.TeamA?.Id == tid ? sampleMatch.TeamA : sampleMatch.TeamB);
            var shared = teamSide is null ? null : TeamSharedCountry(teamSide);

            return new StandingsRow
            {
                TeamId = tid,
                TeamLabel = team?.Label ?? "TBD",
                TeamCountry = shared?.Code ?? "",
                TeamFlagPath = FlagPathFor(shared, flags),
            };
        }).ToList();

        // Tally completed matches.
        foreach (var mid in g.MatchIds)
        {
            if (!state.Matches.TryGetValue(mid, out var m)) continue;
            if (!m.Complete) continue;
            var aRow = rows.FirstOrDefault(r => r.TeamId == m.TeamA?.Id);
            var bRow = rows.FirstOrDefault(r => r.TeamId == m.TeamB?.Id);
            if (aRow is null || bRow is null) continue;
            aRow.Played++; bRow.Played++;
            int aGames = 0, bGames = 0, aPts = 0, bPts = 0;
            foreach (var game in m.Games)
            {
                aPts += game.ScoreA;
                bPts += game.ScoreB;
                if (game.Winner == "teamA") aGames++;
                else if (game.Winner == "teamB") bGames++;
            }
            aRow.GamesFor += aGames; aRow.GamesAgainst += bGames;
            bRow.GamesFor += bGames; bRow.GamesAgainst += aGames;
            aRow.PointsFor += aPts; aRow.PointsAgainst += bPts;
            bRow.PointsFor += bPts; bRow.PointsAgainst += aPts;
            if (m.WinnerTeamId == aRow.TeamId) { aRow.Won++; bRow.Lost++; }
            else if (m.WinnerTeamId == bRow.TeamId) { bRow.Won++; aRow.Lost++; }
        }

        rows.Sort((x, y) =>
        {
            if (y.Won != x.Won) return y.Won - x.Won;
            var gd = (y.GamesFor - y.GamesAgainst) - (x.GamesFor - x.GamesAgainst);
            if (gd != 0) return gd;
            return (y.PointsFor - y.PointsAgainst) - (x.PointsFor - x.PointsAgainst);
        });

        return new
        {
            groupId,
            groupName = g.Name,
            tournamentId = t.Id,
            tournamentName = t.Name,
            // Each row uses uppercase short keys (P/W/L/GF/GA/GD/PF/PA/PD) — keep
            // them as a Dictionary so JsonNamingPolicy.CamelCase doesn't lowercase them.
            rows = rows.Select((r, i) => new Dictionary<string, object?>
            {
                ["rank"] = i + 1,
                ["teamLabel"] = r.TeamLabel,
                ["teamCountry"] = r.TeamCountry,
                ["teamFlagPath"] = r.TeamFlagPath,
                ["P"] = r.Played,
                ["W"] = r.Won,
                ["L"] = r.Lost,
                ["GF"] = r.GamesFor,
                ["GA"] = r.GamesAgainst,
                ["GD"] = r.GamesFor - r.GamesAgainst,
                ["PF"] = r.PointsFor,
                ["PA"] = r.PointsAgainst,
                ["PD"] = r.PointsFor - r.PointsAgainst,
            }).ToList(),
        };
    }

    public static object? BuildPlayerView(MasterState state, string playerId, FlagsOptions flags, PhotosOptions photos)
    {
        if (!state.Players.TryGetValue(playerId, out var p)) return null;

        int played = 0, won = 0, lost = 0, gamesWon = 0, gamesLost = 0, pointsFor = 0, pointsAgainst = 0;
        var recent = new List<RecentMatch>();

        foreach (var m in state.Matches.Values)
        {
            var onA = m.TeamA?.Players.Any(pp => pp.Id == playerId) ?? false;
            var onB = m.TeamB?.Players.Any(pp => pp.Id == playerId) ?? false;
            if (!onA && !onB) continue;
            if (!m.Complete) continue;

            played++;
            var wonThis = (onA && m.WinnerTeamId == m.TeamA?.Id) || (onB && m.WinnerTeamId == m.TeamB?.Id);
            if (wonThis) won++; else lost++;

            if (onA)
            {
                gamesWon += m.GamesWonA; gamesLost += m.GamesWonB;
                foreach (var g in m.Games) { pointsFor += g.ScoreA; pointsAgainst += g.ScoreB; }
            }
            else
            {
                gamesWon += m.GamesWonB; gamesLost += m.GamesWonA;
                foreach (var g in m.Games) { pointsFor += g.ScoreB; pointsAgainst += g.ScoreA; }
            }

            var opponentTeam = onA ? m.TeamB : m.TeamA;
            var opp = TeamForViewRecord(opponentTeam, flags, photos);
            var score = string.Join(", ", m.Games.Select(g => onA ? $"{g.ScoreA}-{g.ScoreB}" : $"{g.ScoreB}-{g.ScoreA}"));

            recent.Add(new RecentMatch
            {
                MatchId = m.Id,
                TournamentName = m.TournamentName ?? "",
                StageLabel = m.StageLabel ?? "",
                OpponentLabel = opp.Label,
                OpponentCountry = opp.Country,
                OpponentFlagPath = opp.FlagPath,
                Result = wonThis ? "W" : "L",
                Score = score,
                CompletedAt = MillisToIso(m.UpdatedAt),
            });
        }

        recent.Sort((a, b) => string.Compare(b.CompletedAt ?? "", a.CompletedAt ?? "", StringComparison.Ordinal));
        var country = p.Country;

        return new
        {
            playerId = p.Id,
            name = p.Name,
            country = country?.Code ?? "",
            flagPath = FlagPathFor(country, flags),
            photoPath = PhotoPathFor(p.Id, p.Name, photos),
            photo = p.Photo ?? "",
            stats = new
            {
                matchesPlayed = played,
                matchesWon = won,
                matchesLost = lost,
                // Round to 3 decimals to match Math.round(x * 1000) / 1000 in JS.
                winRate = played > 0 ? Math.Round(won / (double)played, 3, MidpointRounding.AwayFromZero) : 0,
                gamesWon,
                gamesLost,
                pointsScored = pointsFor,
                pointsConceded = pointsAgainst,
            },
            recentMatches = recent.Take(10).Select(r => new
            {
                matchId = r.MatchId,
                tournamentName = r.TournamentName,
                stageLabel = r.StageLabel,
                opponentLabel = r.OpponentLabel,
                opponentCountry = r.OpponentCountry,
                opponentFlagPath = r.OpponentFlagPath,
                result = r.Result,
                score = r.Score,
                completedAt = r.CompletedAt,
            }).ToList(),
        };
    }

    // --------------- helpers ---------------

    public static string FlagPathFor(Country? country, FlagsOptions flags)
    {
        if (country is null) return "";
        var filenameValue = string.Equals(flags.FilenameKey, "code", StringComparison.OrdinalIgnoreCase)
            ? country.Code
            : country.Name;
        if (string.IsNullOrEmpty(filenameValue)) return "";
        return $"{flags.Wasp3dPath}\\{filenameValue}.{flags.Extension}";
    }

    // Parallel to FlagPathFor: id by default, name when configured.
    // Takes id+name (not Player) — the per-match snapshot is TeamPlayer,
    // not the top-level Player record, and id+name is the common shape
    // both expose. No file existence check; Wasp3D scenes fall back to a
    // placeholder texture if the file isn't on the network drive.
    public static string PhotoPathFor(string? id, string? name, PhotosOptions photos)
    {
        var filenameValue = string.Equals(photos.FilenameKey, "name", StringComparison.OrdinalIgnoreCase)
            ? name
            : id;
        if (string.IsNullOrEmpty(filenameValue)) return "";
        return $"{photos.Wasp3dPath}\\{filenameValue}.{photos.Extension}";
    }

    public static Country? TeamSharedCountry(MatchTeam? team)
    {
        if (team is null) return null;
        var codes = team.Players
            .Select(p => p.Country?.Code)
            .Where(c => !string.IsNullOrEmpty(c))
            .Cast<string>()
            .ToList();
        if (codes.Count == 0) return null;
        var first = codes[0];
        if (!codes.All(c => c == first)) return null;
        return team.Players.First(p => p.Country?.Code == first).Country;
    }

    public static string MatchStatus(Match? m)
    {
        if (m is null) return "unknown";
        if (m.Complete) return "complete";
        var anyPoints = m.Games.Any(g => g.ScoreA + g.ScoreB > 0);
        return anyPoints ? "live" : "scheduled";
    }

    private static TeamView TeamForViewRecord(MatchTeam? team, FlagsOptions flags, PhotosOptions photos)
    {
        if (team is null) return TeamView.Tbd;
        var players = team.Players.Select(p => new TeamPlayerView
        {
            Id = p.Id,
            Name = p.Name,
            FlagPath = FlagPathFor(p.Country, flags),
            PhotoPath = PhotoPathFor(p.Id, p.Name, photos),
        }).ToList();
        var shared = TeamSharedCountry(team);
        return new TeamView
        {
            Label = string.IsNullOrEmpty(team.Label) ? "TBD" : team.Label,
            Seed = team.Seed,
            Country = shared?.Code ?? "",
            FlagPath = FlagPathFor(shared, flags),
            Players = players,
        };
    }

    // {id, name, photoPath} per player — the shape upcoming + bracket emit
    // for teamAPlayers / teamBPlayers. flagPath deliberately omitted at the
    // per-player level in those views (kept at team level only — matches
    // the existing trim decision; no behaviour change for flag bindings).
    private static List<object> PlayerPhotoSummaries(TeamView v)
        => v.Players.Select(p => (object)new
        {
            id = p.Id,
            name = p.Name,
            photoPath = p.PhotoPath,
        }).ToList();

    private static object TeamForView(MatchTeam? team, FlagsOptions flags, PhotosOptions photos)
    {
        var v = TeamForViewRecord(team, flags, photos);
        return new
        {
            label = v.Label,
            seed = v.Seed,
            country = v.Country,
            flagPath = v.FlagPath,
            players = v.Players.Select(p => new
            {
                id = p.Id,
                name = p.Name,
                flagPath = p.FlagPath,
                photoPath = p.PhotoPath,
            }).ToList(),
        };
    }

    private static string? MillisToIso(long ms)
        => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);

    private static object EmptyGame() => new { scoreA = 0, scoreB = 0, winner = (string?)null };

    private static object GameAt(Match m, int i)
    {
        if (i >= m.Games.Count) return EmptyGame();
        var g = m.Games[i];
        return new { scoreA = g.ScoreA, scoreB = g.ScoreB, winner = g.Winner };
    }

    private static object ScoreOnly(Match m, int i)
    {
        if (i >= m.Games.Count) return new { scoreA = 0, scoreB = 0 };
        var g = m.Games[i];
        return new { scoreA = g.ScoreA, scoreB = g.ScoreB };
    }

    private static string MatchScoreText(Match m)
        => string.Join(", ", m.Games.Select(g => $"{g.ScoreA}-{g.ScoreB}"));

    // sortMatchOrder(a, b, null) — same comparator the live-match logic uses,
    // but with a null reference (so the "same tournament" tie-breaker is moot
    // because both sides flag as 1).
    private static int CompareMatchOrderForUpcoming(Match a, Match b)
    {
        int StageRank(string s) => s switch { "group" => 0, "dayMatch" => 1, "knockout" => 2, _ => 3 };
        var sa = StageRank(a.Stage);
        var sb = StageRank(b.Stage);
        if (sa != sb) return sa - sb;
        if (a.Stage == "knockout")
        {
            int RoundRank(string? r) => r switch { "QF" => 0, "SF" => 1, "F" => 2, _ => 99 };
            var ra = RoundRank(a.Round);
            var rb = RoundRank(b.Round);
            if (ra != rb) return ra - rb;
            return (a.Slot ?? 0) - (b.Slot ?? 0);
        }
        if (a.GroupId != b.GroupId) return string.Compare(a.GroupId ?? "", b.GroupId ?? "", StringComparison.Ordinal);
        return (int)(a.CreatedAt - b.CreatedAt);
    }

    // --------------- internal record buckets ---------------

    private sealed class StandingsRow
    {
        public required string TeamId { get; init; }
        public required string TeamLabel { get; init; }
        public required string TeamCountry { get; init; }
        public required string TeamFlagPath { get; init; }
        public int Played, Won, Lost, GamesFor, GamesAgainst, PointsFor, PointsAgainst;
    }

    private sealed class RecentMatch
    {
        public required string MatchId { get; init; }
        public required string TournamentName { get; init; }
        public required string StageLabel { get; init; }
        public required string OpponentLabel { get; init; }
        public required string OpponentCountry { get; init; }
        public required string OpponentFlagPath { get; init; }
        public required string Result { get; init; }
        public required string Score { get; init; }
        public required string? CompletedAt { get; init; }
    }

    private sealed class TeamView
    {
        public required string Label { get; init; }
        public required int? Seed { get; init; }
        public required string Country { get; init; }
        public required string FlagPath { get; init; }
        public required List<TeamPlayerView> Players { get; init; }

        public static readonly TeamView Tbd = new()
        {
            Label = "TBD",
            Seed = null,
            Country = "",
            FlagPath = "",
            Players = new List<TeamPlayerView>(),
        };
    }

    private sealed class TeamPlayerView
    {
        public required string Id { get; init; }
        public required string Name { get; init; }
        public required string FlagPath { get; init; }
        public required string PhotoPath { get; init; }
    }
}
