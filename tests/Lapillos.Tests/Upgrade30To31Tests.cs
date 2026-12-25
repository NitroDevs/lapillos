using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Lapillos.Tests;

/// <summary>
/// The step from version 30 to 31, beyond what <see cref="DatabaseVersionTests"/> checks of every step: an uploaded image
/// comes through as it was, and a version 31 database reads a Diagram Asset with where it was found.
/// </summary>
public sealed class Upgrade30To31Tests : IDisposable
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
    public async Task A_version_30_database_comes_up_to_31_with_its_image_and_no_Diagram()
    {
        TestDatabases.Build(30, path);

        await DatabaseUpgrades.BuiltIn.RunAsync(path, 30, _ => { }, default);

        await using var db = Open();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        var image = await db.Assets.SingleAsync();
        Assert.Equal((AssetKind.Image, AssetOrigin.Upload, null, null, null), (image.Kind, image.Origin, image.Text, image.Derivation, image.FromSectionId));
    }

    [Fact]
    public async Task A_version_31_database_reads_its_Diagram_and_where_it_was_found()
    {
        TestDatabases.Build(31, path);
        await DatabaseUpgrades.BuiltIn.RunAsync(path, 31, _ => { }, default);

        await using var db = Open();
        var diagram = await db.Assets.Include(a => a.Associations).ThenInclude(x => x.Concept).SingleAsync(a => a.Kind == AssetKind.Diagram);
        Assert.Equal((AssetOrigin.Extraction, "flowchart LR\nA[Lava] --> B[Pumice]", 2, 3), (diagram.Origin, diagram.Text, diagram.FromSectionId, diagram.FromConceptId));
        Assert.Equal(new AssetDerivation("Pumice", 0, 1, "scripted", "Scripted", null, new DateTime(2026, 12, 16, 3, 48, 30, DateTimeKind.Unspecified), false), diagram.Derivation);
        Assert.Equal(["Pumice"], diagram.Associations.Select(a => a.Concept.Name));
    }

    private LapillosDb Open() =>
        new(new DbContextOptionsBuilder<LapillosDb>().UseSqlite($"Data Source={path};Pooling=False").Options);
}
