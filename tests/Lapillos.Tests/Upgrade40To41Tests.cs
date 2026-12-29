using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Lapillos.Tests;

/// <summary>
/// The step from version 40 to 41, beyond what <see cref="DatabaseVersionTests"/> checks of every step: no journey from
/// before has a plan, and one can be kept and goes with its journey.
/// </summary>
public sealed class Upgrade40To41Tests : IDisposable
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
    public async Task A_version_40_database_comes_up_to_41_with_no_plans_or_paraphrases()
    {
        TestDatabases.Build(40, path);
        await using (var before = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            await before.OpenAsync();
            await using var add = before.CreateCommand();
            add.CommandText = """
                INSERT INTO "Passages" ("SectionId", "Number", "Title", "Text", "RetrievedAt", "SourceId", "Presentation", "Visibility")
                SELECT "Id", 99, 'Lava', 'Molten rock.', '2026-12-01 00:00:00', 'wikipedia', 'Prose', 'Public' FROM "Sections" LIMIT 1
                """;
            Assert.Equal(1, await add.ExecuteNonQueryAsync());
        }

        await DatabaseUpgrades.BuiltIn.RunAsync(path, 40, _ => { }, default);

        await using var db = Open();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Empty(await db.Plans.ToListAsync());
        Assert.True(await db.Set<Passage>().AnyAsync());
        Assert.False(await db.Set<Passage>().AnyAsync(p => p.Paraphrased));
    }

    [Fact]
    public async Task A_version_41_database_reads_its_plan_which_goes_with_its_journey()
    {
        TestDatabases.Build(41, path);
        await DatabaseUpgrades.BuiltIn.RunAsync(path, 41, _ => { }, default);

        await using var db = Open();
        var plan = await db.Plans.SingleAsync();
        Assert.Equal((0.5m, "Pumice"), (plan.State.StopAt, plan.State.Stones[1].Name));
        await db.Journeys.Where(j => j.Id == plan.JourneyId).ExecuteDeleteAsync();
        Assert.False(await db.Plans.AnyAsync());
    }

    private LapillosDb Open() =>
        new(new DbContextOptionsBuilder<LapillosDb>().UseSqlite($"Data Source={path};Pooling=False").Options);
}
