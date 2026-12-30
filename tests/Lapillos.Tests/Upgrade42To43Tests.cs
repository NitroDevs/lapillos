using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Lapillos.Tests;

/// <summary>
/// The step from version 42 to 43, beyond what <see cref="DatabaseVersionTests"/> checks of every step: no table changes,
/// and a Concept can be tied to an item of Films and TV in the columns other ties are kept in.
/// </summary>
public sealed class Upgrade42To43Tests : IDisposable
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
    public async Task A_version_42_database_comes_up_to_43_as_it_was()
    {
        TestDatabases.Build(42, path);
        var before = TestDatabases.Rows(path);

        await DatabaseUpgrades.BuiltIn.RunAsync(path, 42, _ => { }, default);

        await using var db = Open();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        // Later versions add tables of their own.
        Assert.Equal(before, TestDatabases.Rows(path).Where(t => before.ContainsKey(t.Key)).ToDictionary());
    }

    [Fact]
    public async Task A_version_43_database_reads_a_tie_to_a_film()
    {
        TestDatabases.Build(43, path);
        await DatabaseUpgrades.BuiltIn.RunAsync(path, 43, _ => { }, default);

        await using var db = Open();
        Assert.True(await db.Set<Concept>().AnyAsync(c => c.AnchorSourceId == FilmsTvSource.Id && c.AnchorKey == "wikidata:Q184843"));
    }

    private LapillosDb Open() =>
        new(new DbContextOptionsBuilder<LapillosDb>().UseSqlite($"Data Source={path};Pooling=False").Options);
}
