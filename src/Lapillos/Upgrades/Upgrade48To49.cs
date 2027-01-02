using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>Keeps which Section or Highlight an Ask makes a topic of, and the topic it became.</summary>
public sealed class Upgrade48To49 : DatabaseStep
{
    public override int From => 48;

    public override Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct) =>
        MigrateAsync(connection, transaction, "Version49", ct);
}
