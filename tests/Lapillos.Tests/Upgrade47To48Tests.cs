using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Lapillos.Tests;

/// <summary>
/// The step from version 47 to 48, beyond what <see cref="DatabaseVersionTests"/> checks of every step: what was marked
/// personal stays, with nothing to tell it from the rest, and a token stays only where its agent read all of it before.
/// </summary>
public sealed class Upgrade47To48Tests : IDisposable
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
    public async Task What_was_marked_personal_stays_and_loses_its_mark()
    {
        TestDatabases.Build(47, path);
        await ExecuteAsync("""
            UPDATE "Sections" SET "Visibility" = 'Personal' WHERE "Id" IN (1, 2);
            UPDATE "Passages" SET "Visibility" = 'Personal';
            UPDATE "JourneyAssets" SET "Visibility" = 'Personal', "FromPersonal" = CASE WHEN "FromPersonal" IS NULL THEN NULL ELSE 1 END;
            UPDATE "DatedEvents" SET "Visibility" = 'Personal';
            UPDATE "Concepts" SET "HopEvidence" = '{"sourceId":"zotero","title":"A survey","quote":"It cools.","personal":true}' WHERE "Id" = 7;
            UPDATE "Concepts" SET "HopEvidence" = '{"sourceId":"git","title":"plan.md","quote":"It cools.","personal":true}' WHERE "Id" = 6;
            UPDATE "Concepts" SET "HopEvidence" = '{"sourceId":"wikipedia","title":"Ash","quote":"It falls.","personal":true}' WHERE "Id" = 5;
            UPDATE "Concepts" SET "HopEvidence" = '{"sourceId":null,"title":null,"quote":null,"personal":true}' WHERE "Id" = 4;
            UPDATE "Bridges" SET "ClosingEvidence" = '{"sourceId":"wikipedia","title":"Ash","quote":"It falls.","personal":false}';
            """);
        string[] before = [.. await RowsAsync()];

        await DatabaseUpgrades.BuiltIn.RunAsync(path, 47, _ => { }, default);

        Assert.Equal(before, await RowsAsync());
        await using var db = Open();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        // Only what came from a Source of somebody's own still says so, as of a folder nothing else does.
        HopEvidence[] kept = [new(null, null, null), new("wikipedia", "Ash", "It falls."), new("git", "plan.md", "It cools.", true), new("zotero", "A survey", "It cools.", true)];
        Assert.Equal(kept, (await db.Set<Concept>().Where(c => c.Id >= 4 && c.Id <= 7).OrderBy(c => c.Id).ToListAsync()).Select(c => c.HopEvidence));
        Assert.All(await db.Set<Bridge>().ToListAsync(), b => Assert.Equal(new HopEvidence("wikipedia", "Ash", "It falls."), b.ClosingEvidence));
        Assert.Equal(0L, await ScalarAsync("""
            SELECT (SELECT count(*) FROM "Concepts" WHERE "HopEvidence" LIKE '%personal%') + (SELECT count(*) FROM "Bridges" WHERE "ClosingEvidence" LIKE '%personal%')
            """));
    }

    [Fact]
    public async Task Only_a_token_of_an_admins_that_included_personal_text_goes_on()
    {
        TestDatabases.Build(47, path);
        await ExecuteAsync("""DELETE FROM "AgentTokens";""");
        var admin = Guid.Parse("019b1a00-0000-7000-8000-000000000001");
        var reader = Guid.CreateVersion7();
        await ExecuteAsync($"""
            UPDATE "People" SET "Role" = 'Admin' WHERE "Id" = '{Id(admin)}';
            INSERT INTO "People" ("Id", "Name", "EmailConfirmed", "Role", "CreatedAt") VALUES ('{Id(reader)}', 'Grace', 0, 'Reader', '2026-12-20 10:00:00');
            """);
        foreach (var (name, person, personal) in new[] { ("whole", admin, 1), ("plain", admin, 0), ("hers", reader, 1) })
        {
            var id = Guid.CreateVersion7();
            await ExecuteAsync($"""
                INSERT INTO "AgentTokens" ("Id", "PersonId", "Name", "TokenHash", "Access", "IncludesPersonal", "CreatedAt", "ExpiresAt")
                VALUES ('{Id(id)}', '{Id(person)}', '{name}', '{name}', 'Write', {personal}, '2026-12-20 10:00:00', '2027-03-20 10:00:00');
                INSERT INTO "ModelCalls" ("At", "Provider", "Model", "InputTokens", "CachedInputTokens", "OutputTokens", "ReasoningTokens", "AgentTokenId")
                VALUES ('2026-12-20 10:00:00', 'p', '{name}', 1, 0, 1, 0, '{Id(id)}');
                """);
        }

        await DatabaseUpgrades.BuiltIn.RunAsync(path, 47, _ => { }, default);

        await using var db = Open();
        var kept = Assert.Single(await db.AgentTokens.ToListAsync());
        Assert.Equal(("whole", true), (kept.Name, kept.OwnSources));
        // What the others' agents cost is still known, and no longer whose it was.
        Assert.Equal([("hers", false), ("plain", false), ("whole", true)],
            (await db.ModelCalls.Where(c => c.Provider == "p" && c.InputTokens == 1 && (c.Model == "whole" || c.Model == "plain" || c.Model == "hers")).ToListAsync())
                .Select(c => (c.Model, c.AgentTokenId == kept.Id)).Order());
        Assert.Equal(0L, await ScalarAsync("""SELECT count(*) FROM pragma_foreign_key_check"""));
    }

    private static string Id(Guid id) => id.ToString().ToUpperInvariant();

    /// <summary>The words of everything that could be marked.</summary>
    private async Task<List<string>> RowsAsync()
    {
        await using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT 's' || "Id" || "Text" FROM "Sections" UNION ALL SELECT 'p' || "Id" || "Text" FROM "Passages"
            UNION ALL SELECT 'a' || "Id" || "Title" FROM "JourneyAssets" UNION ALL SELECT 'e' || "Id" || "Name" FROM "DatedEvents" ORDER BY 1
            """;
        await using var reader = await command.ExecuteReaderAsync();
        List<string> rows = [];
        while (await reader.ReadAsync())
        {
            rows.Add(reader.GetString(0));
        }

        Assert.NotEmpty(rows);
        return rows;
    }

    private async Task ExecuteAsync(string sql) => await ScalarAsync(sql);

    private async Task<object?> ScalarAsync(string sql)
    {
        await using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
#pragma warning disable CA2100 // The test's own words.
        command.CommandText = sql;
#pragma warning restore CA2100
        return await command.ExecuteScalarAsync();
    }

    private LapillosDb Open() =>
        new(new DbContextOptionsBuilder<LapillosDb>().UseSqlite($"Data Source={path};Pooling=False").Options);
}
