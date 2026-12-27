using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>
/// The step from version 36 of the database to 37, which keeps the names of the Concepts merged into each Concept: it adds
/// the column <c>MergedNames</c>, empty for every Concept, with the SQL EF Core writes for the migration <c>Version37</c>.
/// A Concept merged away before this isn't known by its name, which is among the kept one's other names only.
/// </summary>
public sealed class Upgrade36To37 : DatabaseStep
{
    public override int From => 36;

    public override Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct) =>
        MigrateAsync(connection, transaction, "Version37", ct);
}
