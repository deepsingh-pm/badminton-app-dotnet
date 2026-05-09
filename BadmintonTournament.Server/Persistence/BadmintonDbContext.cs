using BadmintonTournament.Server.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace BadmintonTournament.Server.Persistence;

// EF Core context for the badminton scoring database. SQLite-backed.
//
// The schema is normalized for SQL but a few small list-shaped fields
// (Tournament.Bracket, Game.Servers) live in JSON columns alongside the
// parent row — the spec calls these out explicitly. Indexes match the
// v1 SqliteExporter set, so analytical queries that worked against the
// derived-export DB still work against the primary DB.
//
// No FK constraints are configured between tables — the persistence layer
// wipes-and-rewrites the entire state in one transaction, so referential
// integrity is enforced at the application layer. Skipping FKs preserves
// the v1 JSON-master semantics, which tolerated orphan-match references
// during in-flight tournament edits.
public sealed class BadmintonDbContext : DbContext
{
    public BadmintonDbContext(DbContextOptions<BadmintonDbContext> options) : base(options) { }

    public DbSet<PlayerEntity> Players => Set<PlayerEntity>();
    public DbSet<TournamentEntity> Tournaments => Set<TournamentEntity>();
    public DbSet<GroupEntity> Groups => Set<GroupEntity>();
    public DbSet<GroupTeamEntity> GroupTeams => Set<GroupTeamEntity>();
    public DbSet<TeamEntity> Teams => Set<TeamEntity>();
    public DbSet<TeamPlayerEntity> TeamPlayers => Set<TeamPlayerEntity>();
    public DbSet<MatchEntity> Matches => Set<MatchEntity>();
    public DbSet<GameEntity> Games => Set<GameEntity>();
    public DbSet<MetaEntity> Meta => Set<MetaEntity>();
    public DbSet<LiveEntity> Live => Set<LiveEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Indexes mirror the v1 SqliteExporter set so analytical queries
        // (Wasp3D ODBC scenes, ad-hoc SQL) keep their planned paths.
        modelBuilder.Entity<PlayerEntity>()
            .HasIndex(p => p.CountryCode).HasDatabaseName("IX_Players_CountryCode");

        modelBuilder.Entity<GroupEntity>()
            .HasIndex(g => g.TournamentId).HasDatabaseName("IX_Groups_TournamentId");

        modelBuilder.Entity<TeamEntity>()
            .HasIndex(t => t.TournamentId).HasDatabaseName("IX_Teams_TournamentId");

        modelBuilder.Entity<MatchEntity>(b =>
        {
            b.HasIndex(m => m.TournamentId).HasDatabaseName("IX_Matches_TournamentId");
            b.HasIndex(m => m.Complete).HasDatabaseName("IX_Matches_Complete");
            b.HasIndex(m => m.Stage).HasDatabaseName("IX_Matches_Stage");
            b.HasIndex(m => m.WinnerTeamId).HasDatabaseName("IX_Matches_WinnerTeamId");
        });

        modelBuilder.Entity<GameEntity>()
            .HasIndex(g => g.MatchId).HasDatabaseName("IX_Games_MatchId");
    }
}
