using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Lapillos.Tests;

/// <summary>
/// The step from version 33 to 34, beyond what <see cref="DatabaseVersionTests"/> checks of every step: no table
/// changes, and a Document Asset is read from the rows images are kept in.
/// </summary>
public sealed class Upgrade33To34Tests : IDisposable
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
    public async Task A_version_33_database_comes_up_to_34_as_it_was()
    {
        TestDatabases.Build(33, path);
        var before = TestDatabases.Rows(path);

        await DatabaseUpgrades.BuiltIn.RunAsync(path, 33, _ => { }, default);

        await using var db = Open();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        // Later versions add tables of their own.
        Assert.Equal(before, TestDatabases.Rows(path).Where(t => before.ContainsKey(t.Key)).ToDictionary());
    }

    [Fact]
    public async Task A_version_34_database_reads_a_PDF_as_a_Document_Asset()
    {
        TestDatabases.Build(34, path);
        await DatabaseUpgrades.BuiltIn.RunAsync(path, 34, _ => { }, default);

        await using var db = Open();
        var document = await db.Assets.SingleAsync(a => a.Kind == AssetKind.Document);
        Assert.Equal(("application/pdf", "Field notes on lava", 0, 0), (document.MediaType, document.Title, document.Width, document.Height));
    }

    private LapillosDb Open() =>
        new(new DbContextOptionsBuilder<LapillosDb>().UseSqlite($"Data Source={path};Pooling=False").Options);
}
