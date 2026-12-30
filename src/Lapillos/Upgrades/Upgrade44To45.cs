using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>
/// The step from version 44 of the database to 45, which keeps what each Person asks their own agent for: it adds the
/// table <c>Asks</c>, empty, with the SQL EF Core writes for the migration <c>Version45</c>.
/// </summary>
public sealed class Upgrade44To45 : DatabaseStep
{
    public override int From => 44;

    public override Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct) =>
        MigrateAsync(connection, transaction, "Version45", ct);
}
