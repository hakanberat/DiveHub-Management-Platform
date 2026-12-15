using DiveHub.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace DiveHub.Tests;

internal sealed class TestDatabase : IAsyncDisposable
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");

    public async Task InitializeAsync()
    {
        await connection.OpenAsync();
        await using var db = CreateContext();
        await db.Database.EnsureCreatedAsync();
    }

    public DiveHubDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<DiveHubDbContext>()
            .UseSqlite(connection)
            .EnableSensitiveDataLogging()
            .Options;
        return new DiveHubDbContext(options);
    }

    public async ValueTask DisposeAsync() => await connection.DisposeAsync();
}
