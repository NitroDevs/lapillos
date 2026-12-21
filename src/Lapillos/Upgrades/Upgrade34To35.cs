using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>
/// The step from version 34 of the database to 35, which lets a journey file name an image or PDF by a reference to where
/// its file is, as an agent's export does (issue 86). No table changes and no row does: the version goes up because a
/// file of 35 may hold such a reference, which a build of 34 would take for a missing file. It records the empty
/// migration <c>Version35</c>, as every version has its own (ADR 0021).
/// </summary>
public sealed class Upgrade34To35 : DatabaseStep
{
    public override int From => 34;

    public override Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct) =>
        MigrateAsync(connection, transaction, "Version35", ct);
}
