using System.Text.Json;
using System.Text.Json.Nodes;

namespace BadmintonTournament.Server.Persistence;

// Direct port of migrateV1ToV3 / migrateV2ToV3 / buildTournamentSkeleton
// from server.js. Source-of-truth shape evolved twice:
//   v1: nested — tournaments[].groups[].matches[]; bracket.matchesByRound holds match objects
//   v2: flat — tournaments[] still array; matches dict keyed by id; teamA stored thin
//   v3: tournaments dict; matches dict; teamA fully expanded; precomputed fields
// Any older file is normalized to v3 on first read; the next write persists it.
internal static class StateBuilder
{
    public static MasterState MigrateV1ToV3(JsonNode root, JsonSerializerOptions jsonOptions, Func<long> nowMs)
    {
        var state = new MasterState(
            Meta: new Meta(3, null, MatchPrecompute.DefaultRules),
            Live: new Live(null, null),
            Players: ReadPlayers(root["players"], jsonOptions),
            Tournaments: new Dictionary<string, Tournament>(),
            Groups: new Dictionary<string, Group>(),
            Matches: new Dictionary<string, Match>()
        );

        var tournamentsArr = root["tournaments"]?.AsArray();
        if (tournamentsArr is null) return state with { Live = ComputeLive(state) };

        foreach (var tNode in tournamentsArr)
        {
            if (tNode is null) continue;
            var t = tNode.AsObject();
            var tId = t["id"]?.GetValue<string>() ?? throw new JsonException("v1 tournament missing id");
            var isDayMatch = t["type"]?.GetValue<string>() == "dayMatch";

            var groupsForT = new List<Group>();
            var groupsDict = new Dictionary<string, Group>();
            var allMatchIds = new List<string>();

            var v1Groups = t["groups"]?.AsArray();
            if (v1Groups is not null)
            {
                for (int gi = 0; gi < v1Groups.Count; gi++)
                {
                    var g = v1Groups[gi]?.AsObject() ?? throw new JsonException("v1 group not object");
                    var gId = g["id"]?.GetValue<string>() ?? throw new JsonException("v1 group missing id");
                    var gName = g["name"]?.GetValue<string>();
                    var matches = g["matches"]?.AsArray();
                    var newG = new Group(
                        Id: gId,
                        TournamentId: tId,
                        Name: string.IsNullOrEmpty(gName) ? $"Group {(char)('A' + gi)}" : gName!,
                        Index: gi,
                        TeamIds: ReadStringList(g["teamIds"]),
                        MatchIds: matches?.Select(m => m!["id"]!.GetValue<string>()).ToList() ?? new List<string>()
                    );
                    groupsForT.Add(newG);
                    groupsDict[gId] = newG;
                    state.Groups[gId] = newG;
                    foreach (var mid in newG.MatchIds) allMatchIds.Add(mid);
                }
            }

            var rounds = t["bracket"]?["rounds"]?.AsArray()?.Select(r => r!.GetValue<string>()).ToList() ?? new List<string>();
            var matchIdsByRound = new Dictionary<string, List<string>>();
            foreach (var round in rounds)
            {
                var arr = t["bracket"]?["matchesByRound"]?[round]?.AsArray();
                var ids = arr?.Select(m => m!["id"]!.GetValue<string>()).ToList() ?? new List<string>();
                matchIdsByRound[round] = ids;
                allMatchIds.AddRange(ids);
            }

            // Build a synthetic node mirroring the JS spread used in the Node migration.
            // Use Parse(Serialize(...)) for arrays so they come out as real JsonArray
            // nodes rather than JsonValue-wrapped object arrays.
            var synthetic = JsonNode.Parse(t.ToJsonString())!.AsObject();
            synthetic["matchIds"] = JsonNode.Parse(JsonSerializer.Serialize(allMatchIds));
            synthetic["groupIds"] = JsonNode.Parse(JsonSerializer.Serialize(groupsForT.Select(g => g.Id)));
            synthetic.Remove("groups");
            if (matchIdsByRound.Values.Any(a => a.Count > 0))
            {
                synthetic["bracket"] = JsonNode.Parse(JsonSerializer.Serialize(new
                {
                    rounds,
                    matchIdsByRound
                }));
            }
            else
            {
                synthetic["bracket"] = null;
            }
            var newT = BuildTournamentSkeleton(synthetic, groupsForT);
            state.Tournaments[tId] = newT;

            // Precompute group matches.
            if (v1Groups is not null)
            {
                foreach (var gNode in v1Groups)
                {
                    var g = gNode!.AsObject();
                    var gId = g["id"]!.GetValue<string>();
                    var matches = g["matches"]?.AsArray();
                    if (matches is null) continue;
                    foreach (var mNode in matches)
                    {
                        var m = mNode!.AsObject();
                        var thin = V1NormalizeMatch(m, isDayMatch ? "dayMatch" : "group", isDayMatch ? null : gId);
                        var precomputed = MatchPrecompute.Precompute(thin, newT, state.Players, groupsDict, prev: null, nowMs);
                        state.Matches[thin.Id] = precomputed;
                    }
                }
            }

            foreach (var round in rounds)
            {
                var arr = t["bracket"]?["matchesByRound"]?[round]?.AsArray();
                if (arr is null) continue;
                foreach (var mNode in arr)
                {
                    var m = mNode!.AsObject();
                    var thin = V1NormalizeMatch(m, "knockout", groupId: null, round: round, slot: m["slot"]?.GetValue<int?>());
                    var precomputed = MatchPrecompute.Precompute(thin, newT, state.Players, groupsDict, prev: null, nowMs);
                    state.Matches[thin.Id] = precomputed;
                }
            }
        }

        return state with { Live = ComputeLive(state) };
    }

    public static MasterState MigrateV2ToV3(JsonNode root, JsonSerializerOptions jsonOptions, Func<long> nowMs)
    {
        var state = new MasterState(
            Meta: new Meta(3, null, MatchPrecompute.DefaultRules),
            Live: new Live(null, null),
            Players: ReadPlayers(root["players"], jsonOptions),
            Tournaments: new Dictionary<string, Tournament>(),
            Groups: new Dictionary<string, Group>(),
            Matches: new Dictionary<string, Match>()
        );

        var tournamentsArr = root["tournaments"]?.AsArray();
        if (tournamentsArr is null) return state with { Live = ComputeLive(state) };

        var v2Matches = root["matches"]?.AsObject();

        foreach (var tNode in tournamentsArr)
        {
            if (tNode is null) continue;
            var t = tNode.AsObject();
            var tId = t["id"]?.GetValue<string>() ?? throw new JsonException("v2 tournament missing id");

            var groupsForT = new List<Group>();
            var v2Groups = t["groups"]?.AsArray();
            if (v2Groups is not null)
            {
                for (int i = 0; i < v2Groups.Count; i++)
                {
                    var g = v2Groups[i]?.AsObject() ?? throw new JsonException("v2 group not object");
                    var gId = g["id"]?.GetValue<string>() ?? throw new JsonException("v2 group missing id");
                    var gName = g["name"]?.GetValue<string>();
                    var newG = new Group(
                        Id: gId,
                        TournamentId: tId,
                        Name: string.IsNullOrEmpty(gName) ? $"Group {(char)('A' + i)}" : gName!,
                        Index: i,
                        TeamIds: ReadStringList(g["teamIds"]),
                        MatchIds: ReadStringList(g["matchIds"])
                    );
                    groupsForT.Add(newG);
                    state.Groups[gId] = newG;
                }
            }

            var newT = BuildTournamentSkeleton(t, groupsForT);
            state.Tournaments[tId] = newT;

            var groupsDict = groupsForT.ToDictionary(g => g.Id, g => g);
            foreach (var mid in newT.MatchIds)
            {
                var v2m = v2Matches?[mid]?.AsObject();
                if (v2m is null) continue;
                var thin = V2NormalizeMatch(v2m);
                state.Matches[thin.Id] = MatchPrecompute.Precompute(thin, newT, state.Players, groupsDict, prev: null, nowMs);
            }
        }

        return state with { Live = ComputeLive(state) };
    }

    // Mirrors buildTournamentSkeleton(t, groupsForT) — strips inline match
    // data from t and emits the v3 tournament record (references only).
    public static Tournament BuildTournamentSkeleton(JsonObject t, List<Group> groupsForT)
    {
        var id = t["id"]?.GetValue<string>() ?? throw new JsonException("tournament missing id");
        var name = t["name"]?.GetValue<string>() ?? "";
        var type = t["type"]?.GetValue<string>() ?? "tournament";
        var isDayMatch = type == "dayMatch";

        var rules = ReadRules(t["rules"]) ?? MatchPrecompute.DefaultRules;
        var teams = (t["teams"]?.AsArray() ?? new JsonArray())
            .Where(n => n is not null)
            .Select(n => ReadTeam(n!.AsObject()))
            .ToList();

        int? teamCount = null;
        List<string>? groupIds = null;
        Bracket? bracket = null;

        if (!isDayMatch)
        {
            teamCount = t["teamCount"]?.GetValue<int?>();
            groupIds = groupsForT.Select(g => g.Id).ToList();

            var bracketNode = t["bracket"];
            if (bracketNode is JsonObject bObj)
            {
                var bRounds = bObj["rounds"]?.AsArray()?.Select(r => r!.GetValue<string>()).ToList();
                if (bRounds is not null)
                {
                    // v1 supplies bracket.matchesByRound (objects), v2/v3 supply bracket.matchIdsByRound (strings).
                    // Either way, normalize into a string-id dictionary.
                    var src = (JsonNode?)bObj["matchIdsByRound"] ?? bObj["matchesByRound"];
                    var matchIdsByRound = new Dictionary<string, List<string>>();
                    foreach (var r in bRounds)
                    {
                        var arr = src?[r]?.AsArray();
                        var ids = new List<string>();
                        if (arr is not null)
                        {
                            foreach (var item in arr)
                            {
                                if (item is null) continue;
                                ids.Add(item is JsonObject jo ? jo["id"]!.GetValue<string>() : item.GetValue<string>());
                            }
                        }
                        matchIdsByRound[r] = ids;
                    }
                    if (matchIdsByRound.Values.Any(a => a.Count > 0))
                        bracket = new Bracket(bRounds, matchIdsByRound);
                }
            }
        }

        List<string> matchIds;
        if (isDayMatch)
        {
            matchIds = ReadStringList(t["matchIds"]);
        }
        else
        {
            matchIds = new List<string>();
            foreach (var g in groupsForT) matchIds.AddRange(g.MatchIds);
            if (bracket is not null)
            {
                foreach (var r in bracket.Rounds)
                {
                    if (bracket.MatchIdsByRound.TryGetValue(r, out var ids)) matchIds.AddRange(ids);
                }
            }
        }

        Champion? champion = null;
        var champNode = t["champion"];
        if (champNode is JsonObject co)
        {
            champion = new Champion(
                co["teamId"]?.GetValue<string>() ?? "",
                co["label"]?.GetValue<string>() ?? ""
            );
        }
        else
        {
            var ctid = t["championTeamId"]?.GetValue<string>();
            if (!string.IsNullOrEmpty(ctid))
            {
                var champTeam = teams.FirstOrDefault(x => x.Id == ctid);
                if (champTeam is not null) champion = new Champion(champTeam.Id, champTeam.Label);
            }
        }

        return new Tournament
        {
            Id = id,
            Name = name,
            Type = type,
            Format = t["format"]?.GetValue<string>(),
            Status = t["status"]?.GetValue<string>(),
            Rules = rules,
            Teams = teams,
            CreatedAt = t["createdAt"]?.GetValue<long?>(),
            UpdatedAt = t["updatedAt"]?.GetValue<long?>(),
            TeamCount = teamCount,
            GroupIds = groupIds,
            Bracket = bracket,
            MatchIds = matchIds,
            Champion = champion,
        };
    }

    private static MatchInput V1NormalizeMatch(JsonObject m, string stage, string? groupId = null, string? round = null, int? slot = null)
    {
        return new MatchInput
        {
            Id = m["id"]!.GetValue<string>(),
            TeamAId = m["teamAId"]?.GetValue<string>(),
            TeamBId = m["teamBId"]?.GetValue<string>(),
            TeamALabel = m["teamALabel"]?.GetValue<string>(),
            TeamBLabel = m["teamBLabel"]?.GetValue<string>(),
            Games = ReadThinGames(m["games"]),
            Stage = stage,
            GroupId = groupId,
            Round = round,
            Slot = slot,
        };
    }

    private static MatchInput V2NormalizeMatch(JsonObject m)
    {
        var stage = m["stage"]?.GetValue<string>() ?? "group";
        var teamA = m["teamA"]?.AsObject();
        var teamB = m["teamB"]?.AsObject();
        return new MatchInput
        {
            Id = m["id"]!.GetValue<string>(),
            TeamAId = teamA?["id"]?.GetValue<string>(),
            TeamBId = teamB?["id"]?.GetValue<string>(),
            TeamALabel = teamA?["label"]?.GetValue<string>(),
            TeamBLabel = teamB?["label"]?.GetValue<string>(),
            Games = ReadThinGames(m["games"]),
            Stage = stage,
            GroupId = m["groupId"]?.GetValue<string>(),
            Round = m["round"]?.GetValue<string>(),
            Slot = m["slot"]?.GetValue<int?>(),
            CreatedAt = m["createdAt"]?.GetValue<long?>(),
            UpdatedAt = m["updatedAt"]?.GetValue<long?>(),
        };
    }

    private static List<Game> ReadThinGames(JsonNode? node)
    {
        var arr = node?.AsArray();
        if (arr is null) return new List<Game>();
        return arr.Where(g => g is not null).Select(g =>
        {
            var o = g!.AsObject();
            var sa = o["scoreA"]?.GetValue<int?>() ?? 0;
            var sb = o["scoreB"]?.GetValue<int?>() ?? 0;
            return new Game(sa, sb, null);
        }).ToList();
    }

    private static Dictionary<string, Player> ReadPlayers(JsonNode? node, JsonSerializerOptions jsonOptions)
    {
        var result = new Dictionary<string, Player>();
        if (node is not JsonObject obj) return result;
        foreach (var kv in obj)
        {
            if (kv.Value is null) continue;
            var p = JsonSerializer.Deserialize<Player>(kv.Value.ToJsonString(), jsonOptions);
            if (p is not null) result[kv.Key] = p;
        }
        return result;
    }

    private static Team ReadTeam(JsonObject t) => new Team(
        Id: t["id"]?.GetValue<string>() ?? "",
        Seed: t["seed"]?.GetValue<int?>(),
        Label: t["label"]?.GetValue<string>() ?? "",
        PlayerIds: ReadStringList(t["playerIds"]),
        PlayerNames: ReadStringList(t["playerNames"])
    );

    private static Rules? ReadRules(JsonNode? node)
    {
        if (node is not JsonObject o) return null;
        var ptw = o["pointsToWin"]?.GetValue<int?>();
        var cap = o["pointsCap"]?.GetValue<int?>();
        var gtw = o["gamesToWin"]?.GetValue<int?>();
        if (ptw is null || cap is null || gtw is null) return null;
        var candidate = new Rules(ptw.Value, cap.Value, gtw.Value);
        return MatchPrecompute.ValidRulesOr(candidate, MatchPrecompute.DefaultRules);
    }

    internal static List<string> ReadStringList(JsonNode? node)
    {
        if (node is not JsonArray arr) return new List<string>();
        return arr.Where(x => x is not null).Select(x => x!.GetValue<string>()).ToList();
    }

    // Recompute live.currentMatchId and live.nextMatchId from state.matches.
    // Mirrors computeLive() / sortMatchOrder() in server.js.
    public static Live ComputeLive(MasterState state)
    {
        var all = state.Matches.Values.ToList();
        if (all.Count == 0) return new Live(null, null);

        var sorted = all.OrderByDescending(m => m.UpdatedAt).ToList();
        var incomplete = sorted.FirstOrDefault(m => !m.Complete);
        var current = incomplete ?? sorted.FirstOrDefault();
        var currentId = current?.Id;
        string? nextId = null;

        if (currentId is not null && state.Matches.TryGetValue(currentId, out var cur))
        {
            var ranked = all
                .Where(m => m.Id != currentId && !m.Complete)
                .ToList();
            ranked.Sort((x, y) => CompareMatchOrder(x, y, cur));
            nextId = ranked.FirstOrDefault()?.Id;
        }
        return new Live(currentId, nextId);
    }

    private static int CompareMatchOrder(Match a, Match b, Match? reference)
    {
        var aSame = reference is not null && a.TournamentId == reference.TournamentId ? 0 : 1;
        var bSame = reference is not null && b.TournamentId == reference.TournamentId ? 0 : 1;
        if (aSame != bSame) return aSame - bSame;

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
        return (int)((a.CreatedAt) - (b.CreatedAt));
    }
}
