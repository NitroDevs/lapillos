using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Lapillos.Tests;

/// <summary>
/// The step from version 31 to 32, beyond what <see cref="DatabaseVersionTests"/> checks of every step: every Person comes
/// through with Diagrams kept by hand only, and a version 32 database reads who chose to keep them as they write.
/// </summary>
public sealed class Upgrade31To32Tests : IDisposable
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
    public async Task A_version_31_database_comes_up_to_32_with_automatic_Extraction_off_for_everyone()
    {
        TestDatabases.Build(31, path);

        await DatabaseUpgrades.BuiltIn.RunAsync(path, 31, _ => { }, default);

        await using var db = Open();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        var people = await db.People.ToListAsync();
        Assert.Equal(2, people.Count);
        Assert.All(people, p => Assert.False(p.AutomaticDiagramExtraction));
    }

    [Fact]
    public async Task A_version_32_database_reads_who_keeps_Diagrams_as_they_write()
    {
        TestDatabases.Build(32, path);

        await using var db = Open();
        Assert.Equal(["Robin"], await db.People.Where(p => p.AutomaticDiagramExtraction).Select(p => p.Name).ToListAsync());
    }

    private LapillosDb Open() =>
        new(new DbContextOptionsBuilder<LapillosDb>().UseSqlite($"Data Source={path};Pooling=False").Options);
}
