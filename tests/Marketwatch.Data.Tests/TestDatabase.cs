using Marketwatch.Data;
using Microsoft.EntityFrameworkCore;

namespace Marketwatch.Data.Tests;

/// <summary>
/// A real SQLite file in a temporary directory. Deliberately not the in-memory provider: the point of
/// these tests is to prove that the migrations, converters and indexes behave on the provider the
/// application actually ships with.
/// </summary>
public sealed class TestDatabase : IAsyncDisposable, IDbContextFactory<MarketwatchDbContext>
{
    private readonly string _directory;
    private readonly DbContextOptions<MarketwatchDbContext> _options;

    public TestDatabase()
    {
        _directory = Path.Combine(Path.GetTempPath(), "marketwatch-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        FilePath = Path.Combine(_directory, "test.db");

        _options = new DbContextOptionsBuilder<MarketwatchDbContext>()
            .UseSqlite($"Data Source={FilePath}")
            .Options;
    }

    public string FilePath { get; }

    public MarketwatchDbContext CreateDbContext() => new(_options);

    public async Task MigrateAsync()
    {
        await using MarketwatchDbContext context = CreateDbContext();
        await context.Database.MigrateAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await Task.Yield();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temp file must never fail a test run.
        }
    }
}
