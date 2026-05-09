using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace BadmintonTournament.Server.Persistence;

// Design-time factory used exclusively by `dotnet ef migrations add` /
// `dotnet ef database update`. Runtime construction of the DbContext goes
// through MasterStateRepository, which builds DbContextOptions from the
// resolved connection string in PersistenceOptions — that path doesn't
// touch this factory.
//
// The factory points at a sibling SQLite file relative to the project
// directory; the actual file is never created by the design-time tools
// (they only need a configured provider to compile the model).
public sealed class BadmintonDbContextFactory : IDesignTimeDbContextFactory<BadmintonDbContext>
{
    public BadmintonDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<BadmintonDbContext>()
            .UseSqlite("Data Source=design-time.db")
            .Options;
        return new BadmintonDbContext(options);
    }
}
