using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>
/// The step from version 32 of the database to 33, which records the Section each one was carried from, unchanged, into a
/// new Version (issue 91): it adds <c>CarriedFromId</c> to <c>Sections</c>, with the SQL EF Core writes for the migration
/// <c>Version33</c>, and fills it for Sections kept before. A Section carried into a new Version is copied whole, so one of
/// a later Version with the same Concept, place, text, model and time of writing as one of an earlier Version is that
/// Section, carried. Writing afresh gives a new time of writing, so it never matches.
/// </summary>
public sealed class Upgrade32To33 : DatabaseStep
{
    public override int From => 32;

    public override async Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct)
    {
        await MigrateAsync(connection, transaction, "Version33", ct);
        await ExecuteAsync(connection, transaction, """
            UPDATE "Sections" AS "n" SET "CarriedFromId" = (
                SELECT "o"."Id" FROM "Sections" AS "o"
                -- Each column compared on its own, so that its index narrows the search.
                WHERE ("o"."EarlierConceptId" = coalesce("n"."ConceptId", "n"."EarlierConceptId")
                    OR "o"."ConceptId" = coalesce("n"."ConceptId", "n"."EarlierConceptId"))
                  AND "o"."Version" < "n"."Version" AND "o"."Position" = "n"."Position" AND "o"."Text" = "n"."Text"
                  AND "o"."Model" = "n"."Model" AND "o"."WrittenAt" = "n"."WrittenAt"
                ORDER BY "o"."Version" DESC LIMIT 1)
            WHERE "n"."Version" > 1;
            """, ct);
    }
}
