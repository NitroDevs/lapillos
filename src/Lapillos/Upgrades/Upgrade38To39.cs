using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>
/// The step from version 38 of the database to 39, which keeps the journeys their owners put on the Public list: it adds
/// the columns <c>ListedToken</c> and <c>ListedAt</c>, empty for every journey, with the SQL EF Core writes for the
/// migration <c>Version39</c>. A journey with a public link isn't listed until its owner says so.
/// </summary>
public sealed class Upgrade38To39 : DatabaseStep
{
    public override int From => 38;

    public override Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct) =>
        MigrateAsync(connection, transaction, "Version39", ct);
}
