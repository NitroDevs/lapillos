using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Lapillos.Tests;

/// <summary>
/// The step from version 35 to 36, beyond what <see cref="DatabaseVersionTests"/> checks of every step: a new empty table
/// for the pages readers add to a Concept, which go with the Concept.
/// </summary>
public sealed class Upgrade35To36Tests : IDisposable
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
    public async Task A_version_35_database_comes_up_to_36_with_no_pages_and_can_keep_one()
    {
        TestDatabases.Build(35, path);
        await DatabaseUpgrades.BuiltIn.RunAsync(path, 35, _ => { }, default);

        await using var db = new LapillosDb(new DbContextOptionsBuilder<LapillosDb>().UseSqlite($"Data Source={path};Pooling=False").Options);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.False(await db.Set<LinkedPage>().AnyAsync());

        var concept = await db.Set<Concept>().FirstAsync(c => c.Name == "Pumice");
        concept.Pages.Add(new("https://example.com/", "Example", DateTime.UtcNow));
        await db.SaveChangesAsync();
        await db.Set<Concept>().Where(c => c.Id == concept.Id).ExecuteDeleteAsync();
        Assert.False(await db.Set<LinkedPage>().AnyAsync());
    }
}
