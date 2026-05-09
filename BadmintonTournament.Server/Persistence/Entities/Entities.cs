using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace BadmintonTournament.Server.Persistence.Entities;

// EF Core entity classes. Schema mirrors the master JSON shape, normalized.
//
// No navigation properties — the persistence layer wipes-and-rewrites the
// full state in one transaction, and hydrate loads each table once and
// joins in memory. Skipping navigations keeps the EF model simple and,
// critically, drops the implied FK constraints that would reject the v1
// "orphan match references deleted tournament" edge case the JSON master
// always tolerated. FK fields are plain columns; tables are referenced by
// id at the application layer only.

[Table("Players")]
public sealed class PlayerEntity
{
    [Key, MaxLength(64)]
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    [MaxLength(8)]
    public string? CountryCode { get; set; }
    public string? CountryName { get; set; }
    public string Photo { get; set; } = "";
    public string? CreatedAt { get; set; }
}

[Table("Tournaments")]
public sealed class TournamentEntity
{
    [Key, MaxLength(64)]
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Type { get; set; } = "tournament";
    public string? Format { get; set; }
    public string? Status { get; set; }

    // Rules and Bracket are small, list-shaped, never queried directly —
    // store as JSON text alongside the row instead of breaking them out.
    public string RulesJson { get; set; } = "{}";
    public string? BracketJson { get; set; }

    public int? TeamCount { get; set; }
    public string? ChampionTeamId { get; set; }
    public string? ChampionLabel { get; set; }
    public long? CreatedAt { get; set; }
    public long? UpdatedAt { get; set; }
    public long? CompletedAt { get; set; }
}

[Table("Groups")]
public sealed class GroupEntity
{
    [Key, MaxLength(64)]
    public string Id { get; set; } = "";
    [MaxLength(64)]
    public string TournamentId { get; set; } = "";
    public string Name { get; set; } = "";
    // Display order within tournament. Mirrors Group.Index in the JSON model.
    [Column("OrderIndex")]
    public int Index { get; set; }
    public long? CreatedAt { get; set; }
}

// Group ↔ Team many-to-many join table. `Order` preserves the original
// Group.TeamIds list ordering so hydrate produces the same on-disk shape
// the API caller wrote.
[Table("GroupTeams")]
[PrimaryKey(nameof(GroupId), nameof(TeamId))]
public sealed class GroupTeamEntity
{
    [MaxLength(64)] public string GroupId { get; set; } = "";
    [MaxLength(64)] public string TeamId { get; set; } = "";
    public int Order { get; set; }
}

[Table("Teams")]
public sealed class TeamEntity
{
    [Key, MaxLength(64)]
    public string Id { get; set; } = "";
    [MaxLength(64)]
    public string TournamentId { get; set; } = "";
    public string Label { get; set; } = "";
    public int? Seed { get; set; }
    // Denormalized shared-country code (matches the v1 SQLite export field) —
    // null for mixed-country / not-yet-decided teams.
    [MaxLength(8)]
    public string? Country { get; set; }
}

// Team ↔ Player many-to-many. `PlayerName` is denormalized so a deleted
// player still leaves a readable team roster — parity with how Team.PlayerNames
// in the JSON model survives a player deletion.
[Table("TeamPlayers")]
[PrimaryKey(nameof(TeamId), nameof(PlayerId), nameof(Order))]
public sealed class TeamPlayerEntity
{
    [MaxLength(64)] public string TeamId { get; set; } = "";
    [MaxLength(64)] public string PlayerId { get; set; } = "";
    public int Order { get; set; }
    public string PlayerName { get; set; } = "";
}

[Table("Matches")]
public sealed class MatchEntity
{
    [Key, MaxLength(64)]
    public string Id { get; set; } = "";
    [MaxLength(64)]
    public string TournamentId { get; set; } = "";
    [MaxLength(32)]
    public string Stage { get; set; } = "group";
    [MaxLength(64)]
    public string? GroupId { get; set; }
    [MaxLength(8)]
    public string? Round { get; set; }
    public int? Slot { get; set; }

    // Position within Group.MatchIds (so hydrate restores the caller's
    // list order). Null for non-group matches.
    public int? GroupOrder { get; set; }

    [MaxLength(64)]
    public string? TeamAId { get; set; }
    public string? TeamALabel { get; set; }
    [MaxLength(64)]
    public string? TeamBId { get; set; }
    public string? TeamBLabel { get; set; }

    public int GamesWonA { get; set; }
    public int GamesWonB { get; set; }
    public bool Complete { get; set; }
    [MaxLength(64)]
    public string? WinnerTeamId { get; set; }
    [MaxLength(64)]
    public string? ServingPlayerId { get; set; }

    public long CreatedAt { get; set; }
    public long UpdatedAt { get; set; }
}

// One row per played-or-in-progress game inside a match. Composite PK
// (MatchId, GameIndex) makes "third game of match X" a primary-key lookup.
// The per-game pre-rally service log and per-rally scoring log live in
// JSON columns alongside the row — both list-shaped, only ever read with
// the parent game.
[Table("Games")]
[PrimaryKey(nameof(MatchId), nameof(GameIndex))]
public sealed class GameEntity
{
    [MaxLength(64)] public string MatchId { get; set; } = "";
    public int GameIndex { get; set; }
    public int ScoreA { get; set; }
    public int ScoreB { get; set; }
    [MaxLength(8)]
    public string? Winner { get; set; }
    public string ServersJson { get; set; } = "[]";
    public string ScorersJson { get; set; } = "[]";
}

// Singleton — Id is always 1. Holding it in an ordinary table keeps EF Core's
// migration story uniform (no ad-hoc PRAGMA / sqlite_master rows).
[Table("Meta")]
public sealed class MetaEntity
{
    [Key]
    public int Id { get; set; } = 1;
    public int Version { get; set; } = 3;
    public string? UpdatedAt { get; set; }
    public string DefaultsRulesJson { get; set; } = "{}";
}

// Singleton — Id is always 1.
[Table("Live")]
public sealed class LiveEntity
{
    [Key]
    public int Id { get; set; } = 1;
    [MaxLength(64)]
    public string? CurrentMatchId { get; set; }
    [MaxLength(64)]
    public string? NextMatchId { get; set; }
}
