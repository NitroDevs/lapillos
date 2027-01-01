using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>Keeps the words and selected documents of an agent Question.</summary>
public sealed class Upgrade46To47 : DatabaseStep
{
    public override int From => 46;

    public override Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct) =>
        MigrateAsync(connection, transaction, "Version47", ct);
}
