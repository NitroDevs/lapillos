using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>
/// The step from version 37 of the database to 38, which keeps Map Assets (<see cref="MapDefinition"/>): it adds five columns
/// for what a map is to <c>JourneyAssets</c>, empty for every Asset there is, with the SQL EF Core writes for the migration
/// <c>Version38</c>.
/// </summary>
public sealed class Upgrade37To38 : DatabaseStep
{
    public override int From => 37;

    public override Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct) =>
        MigrateAsync(connection, transaction, "Version38", ct);
}
