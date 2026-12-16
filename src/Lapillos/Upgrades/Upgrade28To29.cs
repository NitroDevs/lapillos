using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>
/// The step from version 28 of the database to 29, which lets a Bridge end on a Concept (ADR 0020): it adds
/// <c>Bridges.ToId</c>, a Concept that leaves the Bridge when deleted, and <c>Bridges.Why</c>, the reader's steer, and
/// changes no row. Its SQL is the SQL EF Core writes for the migration <c>BridgesBetweenConcepts</c>, which makes the same
/// tables in a new database, with the table rebuild SQLite needs to add a foreign key; it records that migration as run,
/// so that EF Core finds nothing to do afterwards.
/// </summary>
/// <remarks>
/// It reads and writes with plain SQL, as the EF Core model is always the newest. Not run by any build yet: the upgrades
/// that run steps like it come with the work on keeping the database across versions.
/// </remarks>
public static class Upgrade28To29
{
    /// <summary>The version it starts from.</summary>
    public const int From = 28;

    private const string Sql = """
        ALTER TABLE "Bridges" ADD "ToId" INTEGER NULL;

        ALTER TABLE "Bridges" ADD "Why" TEXT NULL;

        CREATE INDEX "IX_Bridges_ToId" ON "Bridges" ("ToId");

        CREATE TABLE "ef_temp_Bridges" (
            "Id" TEXT NOT NULL CONSTRAINT "PK_Bridges" PRIMARY KEY,
            "CreatedAt" TEXT NOT NULL,
            "FromId" INTEGER NOT NULL,
            "JourneyId" TEXT NOT NULL,
            "PersonId" TEXT NULL,
            "Reach" TEXT NOT NULL,
            "Reader" TEXT NULL,
            "ToId" INTEGER NULL,
            "Why" TEXT NULL,
            CONSTRAINT "FK_Bridges_Concepts_FromId" FOREIGN KEY ("FromId") REFERENCES "Concepts" ("Id") ON DELETE CASCADE,
            CONSTRAINT "FK_Bridges_Concepts_ToId" FOREIGN KEY ("ToId") REFERENCES "Concepts" ("Id") ON DELETE SET NULL,
            CONSTRAINT "FK_Bridges_Journeys_JourneyId" FOREIGN KEY ("JourneyId") REFERENCES "Journeys" ("Id") ON DELETE CASCADE,
            CONSTRAINT "FK_Bridges_People_PersonId" FOREIGN KEY ("PersonId") REFERENCES "People" ("Id") ON DELETE RESTRICT
        );

        INSERT INTO "ef_temp_Bridges" ("Id", "CreatedAt", "FromId", "JourneyId", "PersonId", "Reach", "Reader", "ToId", "Why")
        SELECT "Id", "CreatedAt", "FromId", "JourneyId", "PersonId", "Reach", "Reader", "ToId", "Why"
        FROM "Bridges";

        DROP TABLE "Bridges";

        ALTER TABLE "ef_temp_Bridges" RENAME TO "Bridges";

        CREATE INDEX "IX_Bridges_FromId" ON "Bridges" ("FromId");

        CREATE INDEX "IX_Bridges_JourneyId" ON "Bridges" ("JourneyId");

        CREATE INDEX "IX_Bridges_PersonId" ON "Bridges" ("PersonId");

        CREATE INDEX "IX_Bridges_ToId" ON "Bridges" ("ToId");

        INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
        VALUES ('20261216032134_BridgesBetweenConcepts', '11.0.1');
        """;

    /// <summary>
    /// Runs the step in the transaction given. Foreign keys must be off on the connection, as SQLite asks for a table
    /// rebuild: dropping the old Bridges table with them on would clear every stone's <c>BridgeId</c>. It checks the
    /// keys before it returns, and throws if any is broken.
    /// </summary>
    public static async Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct = default)
    {
        if (await ScalarAsync(connection, transaction, "PRAGMA foreign_keys", ct) != 0)
        {
            throw new InvalidOperationException("The step from version 28 needs foreign keys off, to rebuild the Bridges table.");
        }

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = Sql;
            await command.ExecuteNonQueryAsync(ct);
        }

        if (await ScalarAsync(connection, transaction, "SELECT count(*) FROM pragma_foreign_key_check", ct) != 0)
        {
            throw new InvalidOperationException("The step from version 28 left a foreign key broken.");
        }
    }

    private static async Task<long> ScalarAsync(SqliteConnection connection, SqliteTransaction transaction, string sql, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync(ct));
    }
}
