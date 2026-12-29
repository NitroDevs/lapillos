using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>
/// The step from version 40 of the database to 41, which keeps the plan a journey is being written from, and whether a
/// Passage is an agent's paraphrase: it adds the table <c>JourneyPlans</c>, empty, and <c>Passages.Paraphrased</c>, with
/// the SQL EF Core writes for the migration <c>Version41</c>. A plan begun before was kept only in a browser's tab, so its
/// journey is one like any other. No Passage from before says it is a paraphrase, so none is marked.
/// </summary>
public sealed class Upgrade40To41 : DatabaseStep
{
    public override int From => 40;

    public override Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct) =>
        MigrateAsync(connection, transaction, "Version41", ct);
}
