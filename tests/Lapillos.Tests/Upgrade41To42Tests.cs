using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Lapillos.Tests;

/// <summary>
/// The step from version 41 to 42, beyond what <see cref="DatabaseVersionTests"/> checks of every step: no journey from
/// before dates anything, and what one dates goes with it.
/// </summary>
public sealed class Upgrade41To42Tests : IDisposable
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
    public async Task A_version_41_database_comes_up_to_42_with_no_Events_or_Eras()
    {
        TestDatabases.Build(41, path);

        await DatabaseUpgrades.BuiltIn.RunAsync(path, 41, _ => { }, default);

        await using var db = Open();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.False(await db.Set<DatedEvent>().AnyAsync());
        Assert.False(await db.Set<Era>().AnyAsync());
    }

    [Fact]
    public async Task A_version_42_database_reads_its_Events_and_Eras_which_go_with_their_journey()
    {
        TestDatabases.Build(42, path);
        await DatabaseUpgrades.BuiltIn.RunAsync(path, 42, _ => { }, default);

        await using var db = Open();
        var journey = await db.Journeys.Include(j => j.Concepts).ThenInclude(c => c.Events).Include(j => j.Eras).SingleAsync(j => j.Eras.Count > 0);
        var dated = journey.Concepts.SelectMany(c => c.Events).OrderBy(e => e.Id).ToList();
        Assert.Equal([("Pompeii is buried", "0079-08-24?", Visibility.Public), ("A visit to Etna", "2026-05", Visibility.Personal)], dated.Select(e => (e.Name, e.Date, e.Visibility)));
        Assert.Equal(("the scripted model", "Claude Code"), (dated[0].Quote, dated[0].Agent?.Name));
        Assert.Equal(["Antiquity", "Today"], journey.Eras.OrderBy(e => e.Id).Select(e => e.Name));

        await db.Journeys.Where(j => j.Id == journey.Id).ExecuteDeleteAsync();
        Assert.False(await db.Set<DatedEvent>().AnyAsync());
        Assert.False(await db.Set<Era>().AnyAsync());
    }

    private LapillosDb Open() =>
        new(new DbContextOptionsBuilder<LapillosDb>().UseSqlite($"Data Source={path};Pooling=False").Options);
}
