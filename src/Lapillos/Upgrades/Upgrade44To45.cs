using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>Existing Hops have no assessments. Paid checks start disabled.</summary>
public sealed class Upgrade44To45 : DatabaseStep
{
    public override int From => 44;

    public override Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct) =>
        MigrateAsync(connection, transaction, "Version45", ct);
}
