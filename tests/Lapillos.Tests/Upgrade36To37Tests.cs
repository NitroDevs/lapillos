using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Lapillos.Tests;

/// <summary>
/// The step from version 36 to 37, beyond what <see cref="DatabaseVersionTests"/> checks of every step: no Concept has a
/// merged name yet, and each can keep some.
/// </summary>
public sealed class Upgrade36To37Tests : IDisposable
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
    public async Task A_version_36_database_comes_up_to_37_with_no_merged_names_and_can_keep_one()
    {
        TestDatabases.Build(36, path);
        await DatabaseUpgrades.BuiltIn.RunAsync(path, 36, _ => { }, default);

        await using (var db = Open())
        {
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            var concepts = await db.Set<Concept>().ToListAsync();
            Assert.All(concepts, c => Assert.Empty(c.MergedNames));
            concepts.First(c => c.Name == "Pumice").MergedNames.Add("Pumice stone");
            await db.SaveChangesAsync();
        }

        await using var after = Open();
        Assert.Equal(["Pumice stone"], (await after.Set<Concept>().FirstAsync(c => c.Name == "Pumice")).MergedNames);
    }

    private LapillosDb Open() =>
        new(new DbContextOptionsBuilder<LapillosDb>().UseSqlite($"Data Source={path};Pooling=False").Options);
}
