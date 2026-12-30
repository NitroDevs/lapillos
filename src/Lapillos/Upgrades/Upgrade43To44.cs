using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>Existing Hops have no Wikipedia check.</summary>
public sealed class Upgrade43To44 : DatabaseStep
{
    public override int From => 43;

    public override Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct) =>
        MigrateAsync(connection, transaction, "Version44", ct);
}
