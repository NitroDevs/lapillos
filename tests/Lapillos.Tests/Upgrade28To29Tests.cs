using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Lapillos.Tests;

/// <summary>
/// The step from version 28 to 29 on the kept version 28 database, beyond what <see cref="DatabaseVersionTests"/> checks
/// of every step: the rebuild of the Bridges table keeps each stone on its Bridge, and a version 29 database reads a
/// Bridge between two Concepts.
/// </summary>
public sealed class Upgrade28To29Tests : IDisposable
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
    public async Task A_version_28_database_comes_up_to_29_with_its_Bridges_and_their_stones()
    {
        TestDatabases.Build(28, path);

        await DatabaseUpgrades.BuiltIn.RunAsync(path, 28, _ => { }, default);

        await using var db = Open();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        var bridge = await db.Set<Bridge>().Include(b => b.From).SingleAsync(b => b.To == null);
        Assert.Equal(("Lava", null), (bridge.From.Name, bridge.Why));
        // Dropping the old table with foreign keys on would have cleared these.
        var stones = await db.Set<Concept>().Where(c => c.BridgeId == bridge.Id).OrderBy(c => c.Id).Select(c => c.Name).ToListAsync();
        Assert.Equal(["Basalt", "Giant's Causeway"], stones);
    }

    [Fact]
    public async Task A_version_29_database_reads_its_Bridge_between_two_Concepts()
    {
        TestDatabases.Build(29, path);

        await using var db = Open();
        var bridge = await db.Set<Bridge>().Include(b => b.To).SingleAsync(b => b.To != null);

        Assert.Equal(("Pumice", "By way of volcanic glass"), (bridge.To!.Name, bridge.Why));
    }

    private LapillosDb Open() =>
        new(new DbContextOptionsBuilder<LapillosDb>().UseSqlite($"Data Source={path};Pooling=False").Options);
}
