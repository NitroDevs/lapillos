using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>
/// The step from version 41 of the database to 42, which keeps what a journey's Timeline shows (ADR 0037): it adds the
/// tables <c>DatedEvents</c> and <c>Eras</c>, empty, with the SQL EF Core writes for the migration <c>Version42</c>. No
/// journey from before has either until an agent dates it.
/// </summary>
public sealed class Upgrade41To42 : DatabaseStep
{
    public override int From => 41;

    public override Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct) =>
        MigrateAsync(connection, transaction, "Version42", ct);
}
