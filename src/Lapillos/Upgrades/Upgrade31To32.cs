using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>
/// The step from version 31 of the database to 32, which keeps each Person's choice to keep their Inline Diagrams as
/// Diagram Assets as they write them (issue 58): it adds <c>AutomaticDiagramExtraction</c> to <c>People</c>, off for
/// everyone, with the SQL EF Core writes for the migration <c>Version32</c>, and changes no other row.
/// </summary>
public sealed class Upgrade31To32 : DatabaseStep
{
    public override int From => 31;

    public override Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct) =>
        MigrateAsync(connection, transaction, "Version32", ct);
}
