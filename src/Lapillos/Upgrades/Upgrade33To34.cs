using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>
/// The step from version 33 of the database to 34, which keeps PDFs as Document Assets (issue 92). The database keeps
/// them as it keeps images, in <c>JourneyAssets</c> and the folder beside it, so no table changes and no row does: the
/// version goes up because a journey file of 34 may hold a Document, which a build of 33 can't import. It records the
/// empty migration <c>Version34</c>, as every version has its own (ADR 0021).
/// </summary>
public sealed class Upgrade33To34 : DatabaseStep
{
    public override int From => 33;

    public override Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct) =>
        MigrateAsync(connection, transaction, "Version34", ct);
}
