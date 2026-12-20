using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Lapillos.Tests;

/// <summary>
/// The step from version 32 to 33, beyond what <see cref="DatabaseVersionTests"/> checks of every step: a Section carried
/// unchanged into a later Version is found to be carried from the one it copies, and one written afresh isn't.
/// </summary>
public sealed class Upgrade32To33Tests : IDisposable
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
    public async Task A_version_32_database_comes_up_to_33_knowing_which_Sections_were_carried()
    {
        TestDatabases.Build(32, path);
        await using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            // Pumice's text (Section 2) becomes Version 1; Version 2 carries it unchanged beside a second Section written
            // then, and Version 3 is written afresh.
            command.CommandText = """
                UPDATE "Sections" SET "EarlierConceptId" = 3, "ConceptId" = NULL WHERE "Id" = 2;
                INSERT INTO "Sections" ("Id", "Position", "Text", "Model", "Provider", "Version", "WrittenAt", "Visibility", "EarlierConceptId")
                SELECT 10, "Position", "Text", "Model", "Provider", 2, "WrittenAt", "Visibility", 3 FROM "Sections" WHERE "Id" = 2;
                INSERT INTO "Sections" ("Id", "Position", "Text", "Model", "Version", "WrittenAt", "Visibility", "EarlierConceptId")
                VALUES (11, 1, 'More about Pumice.', 'claude-opus', 2, '2026-12-17 10:00:00', 'Public', 3);
                INSERT INTO "Sections" ("Id", "Position", "Text", "Model", "Version", "WrittenAt", "Visibility", "ConceptId")
                SELECT 12, "Position", "Text", "Model", 3, '2026-12-18 10:00:00', "Visibility", 3 FROM "Sections" WHERE "Id" = 2;
                """;
            await command.ExecuteNonQueryAsync();
        }

        await DatabaseUpgrades.BuiltIn.RunAsync(path, 32, _ => { }, default);

        await using var db = Open();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        var carried = await db.Set<Section>().OrderBy(s => s.Id).Select(s => new { s.Id, s.CarriedFromId }).ToListAsync();
        Assert.Equal([(1, null), (2, null), (10, 2), (11, null), (12, null)], carried.Select(s => (s.Id, s.CarriedFromId)));
    }

    [Fact]
    public async Task A_version_33_database_reads_the_Section_its_text_was_carried_from()
    {
        TestDatabases.Build(33, path);

        await using var db = Open();
        Assert.Equal(2, await db.Set<Section>().Where(s => s.Id == 3).Select(s => s.CarriedFromId).SingleAsync());
        var copies = await SectionCopies.OfConceptAsync(db, 3);
        Assert.Equal([2, 3], copies.With(3).Order());
        Assert.Equal(copies.Of(2), copies.Of(3));
    }

    private LapillosDb Open() =>
        new(new DbContextOptionsBuilder<LapillosDb>().UseSqlite($"Data Source={path};Pooling=False").Options);
}
