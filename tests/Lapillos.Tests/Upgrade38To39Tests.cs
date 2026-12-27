using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Lapillos.Tests;

/// <summary>
/// The step from version 38 to 39, beyond what <see cref="DatabaseVersionTests"/> checks of every step: no Asset there is
/// becomes a map, and a journey can keep one, with every part of it.
/// </summary>
public sealed class Upgrade38To39Tests : IDisposable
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
    public async Task A_version_38_database_comes_up_to_39_with_its_Assets_as_they_were_and_can_keep_a_map()
    {
        TestDatabases.Build(38, path);
        await DatabaseUpgrades.BuiltIn.RunAsync(path, 38, _ => { }, default);

        var map = new MapDefinition("Mount Etna, Sicily", 37.7510042, 14.9934349, 12, "ChIJaTe5DMzzFhMRR0XvLkQ0AAA");
        Guid id;
        await using (var db = Open())
        {
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            var assets = await db.Assets.ToListAsync();
            Assert.Equal(4, assets.Count);
            Assert.All(assets, a => Assert.Null(a.Map));
            var added = new JourneyAsset
            {
                JourneyId = assets[0].JourneyId,
                PersonId = assets[0].PersonId,
                Kind = AssetKind.Map,
                Title = "Mount Etna",
                MediaType = MapDefinition.MediaType,
                Map = map,
            };
            id = added.Id;
            db.Assets.Add(added);
            await db.SaveChangesAsync();
        }

        await using var after = Open();
        Assert.Equal(map, (await after.Assets.SingleAsync(a => a.Id == id)).Map);
    }

    [Fact]
    public async Task A_version_39_database_reads_its_map()
    {
        TestDatabases.Build(39, path);
        await DatabaseUpgrades.BuiltIn.RunAsync(path, 39, _ => { }, default);

        await using var db = Open();
        var map = await db.Assets.SingleAsync(a => a.Kind == AssetKind.Map);
        Assert.Equal(("Mount Etna", new MapDefinition("Mount Etna, Sicily", 37.7510042, 14.9934349, 12)), (map.Title, map.Map));
    }

    private LapillosDb Open() =>
        new(new DbContextOptionsBuilder<LapillosDb>().UseSqlite($"Data Source={path};Pooling=False").Options);
}
