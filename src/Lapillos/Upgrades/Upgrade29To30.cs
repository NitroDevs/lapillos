using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>
/// The step from version 29 of the database to 30, which keeps Assets with a journey (ADR 0024): it adds the tables
/// <c>JourneyAssets</c> and <c>Associations</c>, with the SQL EF Core writes for the migration <c>Version30</c>, the same
/// SQL that makes a new database's tables, and changes no row. Existing Sections' pictures stay where they are.
/// </summary>
public sealed class Upgrade29To30 : DatabaseStep
{
    public override int From => 29;

    public override Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct) =>
        MigrateAsync(connection, transaction, "Version30", ct);
}
