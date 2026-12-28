using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Lapillos.Tests;

/// <summary>
/// The step from version 34 to 35, beyond what <see cref="DatabaseVersionTests"/> checks of every step: no table
/// changes, and a Diagram from a Chat is read from the rows other Diagrams are kept in.
/// </summary>
public sealed class Upgrade34To35Tests : IDisposable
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
    public async Task A_version_34_database_comes_up_to_35_as_it_was()
    {
        TestDatabases.Build(34, path);
        var before = TestDatabases.Rows(path);

        await DatabaseUpgrades.BuiltIn.RunAsync(path, 34, _ => { }, default);

        await using var db = Open();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        // Later versions add tables of their own.
        Assert.Equal(before, TestDatabases.Rows(path).Where(t => before.ContainsKey(t.Key)).ToDictionary());
    }

    [Fact]
    public async Task A_version_35_database_reads_a_Diagram_from_a_Chat()
    {
        TestDatabases.Build(35, path);
        await DatabaseUpgrades.BuiltIn.RunAsync(path, 35, _ => { }, default);

        await using var db = Open();
        var diagram = await db.Assets.SingleAsync(a => a.Origin == AssetOrigin.Chat);
        Assert.Equal((AssetKind.Diagram, "Lava", null), (diagram.Kind, diagram.Derivation!.ConceptName, diagram.FromSectionId));
    }

    private LapillosDb Open() =>
        new(new DbContextOptionsBuilder<LapillosDb>().UseSqlite($"Data Source={path};Pooling=False").Options);
}
