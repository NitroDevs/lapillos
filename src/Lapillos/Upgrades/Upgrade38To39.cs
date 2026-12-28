using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>
/// The step from version 38 of the database to 39, which keeps Map Assets (<see cref="MapDefinition"/>): it adds five columns
/// for what a map is to <c>JourneyAssets</c>, empty for every Asset there is, with the SQL EF Core writes for the migration
/// <c>Version39</c>.
/// </summary>
public sealed class Upgrade38To39 : DatabaseStep
{
    public override int From => 38;

    public override Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct) =>
        MigrateAsync(connection, transaction, "Version39", ct);
}
