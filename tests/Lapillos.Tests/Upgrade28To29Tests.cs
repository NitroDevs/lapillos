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
        // The kept version 28 database has no Bridge, and stays as it is on main (ADR 0023): add one to a Loose topic here.
        await using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO "Bridges" ("Id", "CreatedAt", "FromId", "JourneyId", "PersonId", "Reach", "Reader") VALUES ('5A1D0E2B-0000-4000-8000-000000000001', '2026-12-16 03:48:00', 1, '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0', '019B1A00-0000-7000-8000-000000000001', 'Middling', NULL);
                INSERT INTO "LooseTopics" ("Id", "Name", "NameKey", "Why", "PersonId", "Reader", "CreatedAt", "JourneyId") VALUES ('7C3E9F40-0000-4000-8000-000000000001', 'Giant''s Causeway', 'giant''s causeway', NULL, '019B1A00-0000-7000-8000-000000000001', NULL, '2026-12-16 03:48:00', '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0');
                INSERT INTO "Concepts" ("Id", "Name", "NameKey", "Why", "ParentId", "Origin", "Side", "Tone", "Summary", "OtherNames", "BridgeId", "HopLabel", "LooseTopicId", "SuggestedAt", "JourneyId") VALUES (7, 'Basalt', 'basalt', '', 1, 'Bridge', 1, 1, '', '[]', '5A1D0E2B-0000-4000-8000-000000000001', 'Lava cools into', NULL, '2026-12-16 03:48:00', '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0');
                INSERT INTO "Concepts" ("Id", "Name", "NameKey", "Why", "ParentId", "Origin", "Side", "Tone", "Summary", "OtherNames", "BridgeId", "HopLabel", "LooseTopicId", "SuggestedAt", "JourneyId") VALUES (8, 'Giant''s Causeway', 'giant''s causeway', '', 7, 'Loose', 1, 1, '', '[]', '5A1D0E2B-0000-4000-8000-000000000001', 'Basalt cools into columns of', '7C3E9F40-0000-4000-8000-000000000001', '2026-12-16 03:48:00', '01A27CF5-F9D0-7EA3-94A3-A052AC74A6E0');
                """;
            await command.ExecuteNonQueryAsync();
        }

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
        await DatabaseUpgrades.BuiltIn.RunAsync(path, 29, _ => { }, default);

        await using var db = Open();
        var bridge = await db.Set<Bridge>().Include(b => b.To).SingleAsync(b => b.To != null);

        Assert.Equal(("Pumice", "By way of volcanic glass"), (bridge.To!.Name, bridge.Why));
        Assert.NotNull(bridge.To.ExploredAt);
        // Its last Hop: the Cross-link from its last stone to where it ends.
        Assert.True(await db.Set<CrossLink>().AnyAsync(l => l.From.Name == "Volcanic glass" && l.To.Id == bridge.To.Id));
    }

    private LapillosDb Open() =>
        new(new DbContextOptionsBuilder<LapillosDb>().UseSqlite($"Data Source={path};Pooling=False").Options);
}
