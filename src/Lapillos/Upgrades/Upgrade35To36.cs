using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>
/// The step from version 35 of the database to 36, which keeps the web pages readers add to a Concept: it adds the empty
/// table <c>LinkedPages</c>, with the SQL EF Core writes for the migration <c>Version36</c>.
/// </summary>
public sealed class Upgrade35To36 : DatabaseStep
{
    public override int From => 35;

    public override Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct) =>
        MigrateAsync(connection, transaction, "Version36", ct);
}
