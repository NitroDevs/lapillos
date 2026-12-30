using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>
/// The step from version 42 of the database to 43, which lets a Concept be tied to an item of Films and TV (ADR 0038). The
/// tie is kept as any other is, in <c>Concepts</c>, so no table changes and no row does: the version goes up because a
/// build of 42 refuses a journey file with such a tie. It records the empty migration <c>Version43</c>, as every version
/// has its own (ADR 0021).
/// </summary>
public sealed class Upgrade42To43 : DatabaseStep
{
    public override int From => 42;

    public override Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct) =>
        MigrateAsync(connection, transaction, "Version43", ct);
}
