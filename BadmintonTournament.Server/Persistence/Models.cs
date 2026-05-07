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

public record Game(int ScoreA, int ScoreB, string? Winner);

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
