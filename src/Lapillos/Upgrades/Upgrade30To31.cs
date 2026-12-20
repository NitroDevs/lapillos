using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>
/// The step from version 30 of the database to 31, which keeps Diagram Assets (ADR 0024): it adds to <c>JourneyAssets</c>
/// a Diagram's Mermaid text and where an extracted Asset was found, with the SQL EF Core writes for the migration
/// <c>Version31</c>, and changes no row. Every Asset kept before is an uploaded image, with none of them.
/// </summary>
public sealed class Upgrade30To31 : DatabaseStep
{
    public override int From => 30;

    public override Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct) =>
        MigrateAsync(connection, transaction, "Version31", ct);
}
