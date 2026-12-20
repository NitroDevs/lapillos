using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Lapillos.Tests;

/// <summary>
/// The step from version 29 to 30, beyond what <see cref="DatabaseVersionTests"/> checks of every step: a version 30
/// database reads its Assets and the Concepts each supports.
/// </summary>
public sealed class Upgrade29To30Tests : IDisposable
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
    public async Task A_version_29_database_comes_up_to_30_with_no_Assets()
    {
        TestDatabases.Build(29, path);

        await DatabaseUpgrades.BuiltIn.RunAsync(path, 29, _ => { }, default);

        await using var db = Open();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Empty(await db.Assets.ToListAsync());
        Assert.NotEmpty(await db.Journeys.ToListAsync());
    }

    [Fact]
    public async Task A_version_30_database_reads_its_Asset_and_the_Concepts_it_supports()
    {
        TestDatabases.Build(30, path);
        // Read with this build's model, which is of a later version.
        await DatabaseUpgrades.BuiltIn.RunAsync(path, 30, _ => { }, default);

        await using var db = Open();
        var asset = await db.Assets.Include(a => a.Associations.OrderBy(x => x.Id)).ThenInclude(x => x.Concept).SingleAsync();
        Assert.Equal(("Lava flow at night", Visibility.Personal), (asset.Title, asset.Visibility));
        Assert.Equal(["Lava", "Pumice"], asset.Associations.Select(a => a.Concept.Name));
    }

    private LapillosDb Open() =>
        new(new DbContextOptionsBuilder<LapillosDb>().UseSqlite($"Data Source={path};Pooling=False").Options);
}
