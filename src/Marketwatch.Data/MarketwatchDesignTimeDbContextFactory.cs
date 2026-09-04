using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Marketwatch.Data;

/// <summary>
/// Used exclusively by the EF Core command line tooling ("dotnet ef migrations add"). The runtime
/// database path comes from configuration; migrations only need a valid provider.
/// </summary>
public sealed class MarketwatchDesignTimeDbContextFactory : IDesignTimeDbContextFactory<MarketwatchDbContext>
{
    public MarketwatchDbContext CreateDbContext(string[] args)
    {
        DbContextOptions<MarketwatchDbContext> options =
            new DbContextOptionsBuilder<MarketwatchDbContext>()
                .UseSqlite("Data Source=marketwatch-design.db")
                .Options;

        return new MarketwatchDbContext(options);
    }
}
