using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>
/// The step from version 41 of the database to 42, which lets a Concept be tied to an item of Films and TV (ADR 0037). The
/// tie is kept as any other is, in <c>Concepts</c>, so no table changes and no row does: the version goes up because a
/// build of 41 refuses a journey file with such a tie. It records the empty migration <c>Version42</c>, as every version
/// has its own (ADR 0021).
/// </summary>
public sealed class Upgrade41To42 : DatabaseStep
{
    public override int From => 41;

    public override Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct) =>
        MigrateAsync(connection, transaction, "Version42", ct);
}
