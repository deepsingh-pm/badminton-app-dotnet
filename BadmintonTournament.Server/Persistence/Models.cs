using System.Text.Json.Serialization;

namespace BadmintonTournament.Server.Persistence;

public record Country(string Code, string Name);

public record Rules(int PointsToWin, int PointsCap, int GamesToWin);

public record Player(
    string Id,
    string Name,
    Country? Country,
    string Photo,
    string? CreatedAt
);

// `Servers` is the per-game pre-rally service log: Servers[i] is the player
// id who served before the (i+1)-th rally of this game. Length tracks
// scoreA + scoreB. Defaults to an empty list so positional construction
// stays terse and pre-existing v3 files (no servers field on disk) still
// deserialise cleanly. Always emitted as [] on write — never omitted —
// to match Node's output.
//
// `Scorers` is the parallel per-rally scoring log: Scorers[i] is the
// side ('A' or 'B') that scored the (i+1)-th rally. Same length contract
// as Servers — together they pin "who served" + "who scored" for each
// rally so the scoring-screen undo can reverse exactly the right side.
// Without this, the prior heuristic of "decrement the higher-scoring
// side" got it wrong every time service flipped on the rally being
// undone. Pre-existing matches without Scorers on disk arrive as an
// empty list; the client falls back to deriving from Servers + the
// post-rally next server.
public record Game(int ScoreA, int ScoreB, string? Winner)
{
    public List<string> Servers { get; init; } = new();
    public List<string> Scorers { get; init; } = new();
}

public record CurrentGame(int Index, int ScoreA, int ScoreB);

public record TeamPlayer(
    string Id,
    string Name,
    Country? Country,
    string Photo
);

public record MatchTeam(
    string Id,
    string? Label,
    int? Seed,
    List<TeamPlayer> Players
);

public record Match
{
    public required string Id { get; init; }
    public required string TournamentId { get; init; }
    public string? TournamentName { get; init; }
    public required string Stage { get; init; }
    public string? StageLabel { get; init; }
    public MatchTeam? TeamA { get; init; }
    public MatchTeam? TeamB { get; init; }
    public required List<Game> Games { get; init; }
    public required CurrentGame CurrentGame { get; init; }
    public int GamesWonA { get; init; }
    public int GamesWonB { get; init; }
    public bool Complete { get; init; }
    public string? WinnerTeamId { get; init; }
    public string? WinnerLabel { get; init; }

    // Service tracking: who serves the next rally. Operator picks the
    // initial server before any point is scored; auto-rotation logic on
    // the client drives subsequent updates. Null means "no server picked
    // yet" (start of match, or right after a game completes). Always
    // emitted (never omitted when null) to match Node's output.
    public string? ServingPlayerId { get; init; }

    public long CreatedAt { get; init; }
    public long UpdatedAt { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? GroupId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Round { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Slot { get; init; }
}

public record Team(
    string Id,
    int? Seed,
    string Label,
    List<string> PlayerIds,
    List<string> PlayerNames
);

public record Bracket(
    List<string> Rounds,
    Dictionary<string, List<string>> MatchIdsByRound
);

public record Champion(string TeamId, string Label);

public record Tournament
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Type { get; init; }
    public string? Format { get; init; }
    public string? Status { get; init; }
    public required Rules Rules { get; init; }
    public required List<Team> Teams { get; init; }
    public long? CreatedAt { get; init; }
    public long? UpdatedAt { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? TeamCount { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? GroupIds { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Bracket? Bracket { get; init; }

    public required List<string> MatchIds { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Champion? Champion { get; init; }
}

public record Group(
    string Id,
    string TournamentId,
    string Name,
    int Index,
    List<string> TeamIds,
    List<string> MatchIds
);

public record Meta(int Version, string? UpdatedAt, Rules Defaults);

public record Live(string? CurrentMatchId, string? NextMatchId);

public record MasterState(
    Meta Meta,
    Live Live,
    Dictionary<string, Player> Players,
    Dictionary<string, Tournament> Tournaments,
    Dictionary<string, Group> Groups,
    Dictionary<string, Match> Matches
);
