using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>
/// The step from version 45 of the database to 46, which keeps what each Person asks their own agent for: it adds the
/// table <c>Asks</c>, empty, with the SQL EF Core writes for the migration <c>Version46</c>.
/// </summary>
public sealed class Upgrade45To46 : DatabaseStep
{
    public override int From => 45;

    public override Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct) =>
        MigrateAsync(connection, transaction, "Version46", ct);
}
