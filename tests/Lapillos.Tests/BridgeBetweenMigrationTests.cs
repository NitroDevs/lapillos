using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Lapillos.Tests;

/// <summary>
/// Version 29's change to the tables is a step of its own after the migration that made version 28, adding to the
/// Bridges table and changing nothing else, so that a version 28 database, with its journeys, can be brought up to it.
/// </summary>
public sealed class BridgeBetweenMigrationTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 16, 3, 0, 0, DateTimeKind.Utc);

    private readonly string path = Path.Combine(Path.GetTempPath(), $"lapillos-{Guid.NewGuid()}.db");
    private readonly ServiceProvider services;

    public BridgeBetweenMigrationTests() => services = new ServiceCollection()
        .AddDbContext<LapillosDb>(o => o.UseSqlite($"Data Source={path};Pooling=False"))
        .BuildServiceProvider();

    public void Dispose()
    {
        services.Dispose();
        SqliteConnection.ClearAllPools();
        foreach (string file in new[] { path, path + "-wal", path + "-shm" })
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task A_version_28_database_keeps_its_Bridges_when_the_version_29_step_is_run()
    {
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            await db.GetService<IMigrator>().MigrateAsync("20261216012159_CreateJourneys");
            // As version 28 stored them: a journey of the first admin's, with Lava explored and a Bridge from it.
            var journey = Guid.NewGuid();
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO Journeys (Id, OwnerId, StartedAt, UpdatedAt, Sources, Sharing, Began_Way) VALUES ({0}, {1}, {2}, {2}, '[]', 'Private', 'Home')",
                journey, new Guid("019b1a00-0000-7000-8000-000000000001"), Now);
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO Concepts (Id, Name, NameKey, Why, Origin, Side, Tone, Summary, OtherNames, SuggestedAt, ExploredAt, JourneyId) VALUES (1, 'Lava', 'lava', '', 'Start', 0, 0, '', '[]', {0}, {0}, {1})",
                Now, journey);
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO Bridges (Id, JourneyId, FromId, PersonId, Reader, Reach, CreatedAt) VALUES ({0}, {1}, 1, NULL, 'Ada', 'Middling', {2})",
                Guid.NewGuid(), journey, Now);
        }

        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            Assert.Equal(["20261216032134_BridgesBetweenConcepts"], await db.Database.GetPendingMigrationsAsync());

            await db.Database.MigrateAsync();

            var kept = await db.Database.SqlQueryRaw<BridgeRow>("SELECT Reader, ToId, Why FROM Bridges").ToListAsync();
            Assert.Equal([new BridgeRow("Ada", null, null)], kept);
        }
    }

    private sealed record BridgeRow(string? Reader, int? ToId, string? Why);
}
