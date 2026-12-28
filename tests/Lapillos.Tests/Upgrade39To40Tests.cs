using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Lapillos.Tests;

/// <summary>
/// The step from version 39 to 40, beyond what <see cref="DatabaseVersionTests"/> checks of every step: a journey that had
/// a public link keeps it, isn't on the Public list, and can be put there.
/// </summary>
public sealed class Upgrade39To40Tests : IDisposable
{
    private readonly string path = Path.Combine(Path.GetTempPath(), $"lapillos-{Guid.NewGuid()}.db");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (string file in new[] { path, path + "-wal", path + "-shm" })
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task A_version_39_database_comes_up_to_40_with_its_public_links_unlisted_and_can_list_one()
    {
        TestDatabases.Build(39, path);
        string link = Tokens.New(), listed = Tokens.New();
        await using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "UPDATE Journeys SET PublicToken = $token, PublicSince = '2026-12-16 04:00:00'";
            command.Parameters.AddWithValue("$token", link);
            Assert.Equal(1, await command.ExecuteNonQueryAsync());
        }

        await DatabaseUpgrades.BuiltIn.RunAsync(path, 39, _ => { }, default);

        await using (var db = Open())
        {
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            var journey = await db.Journeys.SingleAsync();
            Assert.Equal((link, null, null), (journey.PublicToken, journey.ListedToken, journey.ListedAt));
            journey.PutOnPublicList(listed, new(2026, 12, 27, 23, 0, 0, DateTimeKind.Utc));
            await db.SaveChangesAsync();
        }

        await using var after = Open();
        Assert.Equal(listed, (await after.Journeys.SingleAsync(j => j.ListedToken != null)).ListedToken);
    }

    [Fact]
    public async Task A_version_40_database_reads_its_listed_journey()
    {
        TestDatabases.Build(40, path);
        await DatabaseUpgrades.BuiltIn.RunAsync(path, 40, _ => { }, default);

        await using var db = Open();
        var journey = await db.Journeys.Include(j => j.Concepts).SingleAsync(j => j.ListedToken != null);
        Assert.Equal("Ash", journey.Root.Name);
        Assert.NotEqual(journey.PublicToken, journey.ListedToken);
        Assert.True(journey.ListedAt > journey.PublicSince);
    }

    private LapillosDb Open() =>
        new(new DbContextOptionsBuilder<LapillosDb>().UseSqlite($"Data Source={path};Pooling=False").Options);
}
