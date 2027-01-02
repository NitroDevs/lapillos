using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>Keeps the Bridge an Ask is for, and the one the agent built.</summary>
public sealed class Upgrade49To50 : DatabaseStep
{
    public override int From => 49;

    public override Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct) =>
        MigrateAsync(connection, transaction, "Version50", ct);
}
