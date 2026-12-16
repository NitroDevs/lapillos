using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>
/// The step from version 28 of the database to 29, which lets a Bridge end on a Concept (ADR 0020): it adds
/// <c>Bridges.ToId</c>, a Concept that leaves the Bridge when deleted, and <c>Bridges.Why</c>, the reader's steer, and
/// changes no row. It runs the SQL EF Core writes for the migration <c>BridgesBetweenConcepts</c>, the same SQL that makes
/// a new database's tables, with the rebuild of the Bridges table SQLite needs to add a foreign key. The rebuild drops the
/// old table, which is why steps run with foreign keys off: with them on, every stone's <c>BridgeId</c> would be cleared.
/// </summary>
public sealed class Upgrade28To29 : DatabaseStep
{
    public override int From => 28;

    public override Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct) =>
        MigrateAsync(connection, transaction, "BridgesBetweenConcepts", ct);
}
