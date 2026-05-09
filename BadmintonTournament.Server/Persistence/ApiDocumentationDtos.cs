namespace BadmintonTournament.Server.Persistence;

// Documentation-only DTOs surfaced through .Produces<T>() / .Accepts<T>()
// metadata on the minimal-API routes. The actual runtime handlers do NOT
// bind to these types — they read JsonNode directly for the flexible
// PUT bodies and emit anonymous shapes for response bodies. Defining
// concrete types here is purely so Swagger/OpenAPI can describe the
// request and response schemas in the generated swagger.json.
//
// If the runtime shapes drift from these documentation DTOs, the tests
// in StateApiTests / WaspViewsTests pin the actual wire format — those
// are the contract. Update these types to match.

public sealed class OkResponse
{
    /// <summary>Always true for a successful mutation; canonical "ack" body.</summary>
    public bool Ok { get; set; } = true;
}

public sealed class OkWithDefaultsResponse
{
    public bool Ok { get; set; } = true;
    /// <summary>The validated rules object the server now treats as the tournament-creation default.</summary>
    public Rules Defaults { get; set; } = new(21, 30, 2);
}

public sealed class ErrorResponse
{
    /// <summary>Short error code. Stable values: "Invalid id", "invalid_body", "not_found", "invalid_pointsToWin", "invalid_pointsCap", "invalid_gamesToWin".</summary>
    public string Error { get; set; } = "";
}

public sealed class HealthResponse
{
    /// <summary>Always "ok" while the process is accepting connections.</summary>
    public string Status { get; set; } = "ok";
}

public sealed class ConfigResponse
{
    /// <summary>Resolved absolute path to the scoring-output directory.</summary>
    public string OutputDirectory { get; set; } = "";
    /// <summary>Filename of the JSON master view (also returned by /api/config for legacy compatibility).</summary>
    public string MasterFilename { get; set; } = "";
    /// <summary>Resolved absolute path to the master JSON file (output dir + master filename).</summary>
    public string MasterPath { get; set; } = "";
    /// <summary>Asset paths used to compute Wasp3D flagPath / photoPath fields in the view payloads.</summary>
    public AssetsOptions Assets { get; set; } = new();
}

public sealed class LiveResponse
{
    public string? CurrentMatchId { get; set; }
    public string? NextMatchId { get; set; }
    /// <summary>Fully expanded current match (TeamA, TeamB, games, currentGame, scores). Null when no current match exists.</summary>
    public Match? CurrentMatch { get; set; }
    /// <summary>Fully expanded next match. Null when no next match has been determined.</summary>
    public Match? NextMatch { get; set; }
}

// PUT /api/tournament request shape. The server accepts a richer JsonNode
// than this type captures — `tournament` must echo the URL id, `groups`
// is keyed by group id, `matches` is keyed by match id, and `newPlayers`
// merges into the roster. See StateApiEndpoints.PutTournament for the
// exact binding rules.
public sealed class PutTournamentRequest
{
    public PutTournamentRequestTournament Tournament { get; set; } = new();
    public Dictionary<string, PutTournamentRequestGroup>? Groups { get; set; }
    public Dictionary<string, PutTournamentRequestMatch>? Matches { get; set; }
    public List<Player>? NewPlayers { get; set; }
}

public sealed class PutTournamentRequestTournament
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Type { get; set; } = "tournament";
    public string? Format { get; set; }
    public string? Status { get; set; }
    public Rules Rules { get; set; } = new(21, 30, 2);
    public List<Team>? Teams { get; set; }
    public int? TeamCount { get; set; }
    public List<string>? MatchIds { get; set; }
    public Bracket? Bracket { get; set; }
    public Champion? Champion { get; set; }
    public long? CreatedAt { get; set; }
    public long? UpdatedAt { get; set; }
}

public sealed class PutTournamentRequestGroup
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int? Index { get; set; }
    public List<string>? TeamIds { get; set; }
    public List<string>? MatchIds { get; set; }
}

public sealed class PutTournamentRequestMatch
{
    public string Id { get; set; } = "";
    public string? Stage { get; set; }
    public string? TeamAId { get; set; }
    public string? TeamBId { get; set; }
    public string? TeamALabel { get; set; }
    public string? TeamBLabel { get; set; }
    public string? GroupId { get; set; }
    public string? Round { get; set; }
    public int? Slot { get; set; }
    public string? ServingPlayerId { get; set; }
    public List<PutTournamentRequestGame>? Games { get; set; }
    public long? CreatedAt { get; set; }
    public long? UpdatedAt { get; set; }
}

public sealed class PutTournamentRequestGame
{
    public int ScoreA { get; set; }
    public int ScoreB { get; set; }
    public List<string>? Servers { get; set; }
    public List<string>? Scorers { get; set; }
}
