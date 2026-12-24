using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>
/// The step from version 34 of the database to 35, which keeps Diagrams from a Person's Chat as Diagram Assets whose
/// origin is <see cref="AssetOrigin.Chat"/>. They are kept as any Diagram Asset is, in <c>JourneyAssets</c>, so no table
/// changes and no row does: the version goes up because a build of 34 can read neither such a row nor a journey file with
/// one. It records the empty migration <c>Version35</c>, as every version has its own (ADR 0021).
/// </summary>
public sealed class Upgrade34To35 : DatabaseStep
{
    public override int From => 34;

    public override Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct) =>
        MigrateAsync(connection, transaction, "Version35", ct);
}
