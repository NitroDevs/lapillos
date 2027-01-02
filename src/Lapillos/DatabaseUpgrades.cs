using System.Globalization;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Lapillos;

/// <summary>
/// One step from a version of the database to the next, as in ADR 0021. It is given the connection to a copy of the
/// database and the transaction it runs in, never <see cref="LapillosDb"/>: that is always the newest model, so a step
/// from 30 to 31, run in a chain from 28, would ask for columns that aren't there yet. A step reads and writes rows with
/// plain SQL and records of its own, and changes the tables with <see cref="MigrateAsync"/>, which runs the SQL EF Core
/// wrote for that version's migration, the same SQL that makes a new database. One class per step, named for the versions
/// it joins, such as <c>Upgrade28To29</c>, listed in <see cref="DatabaseUpgrades.BuiltIn"/>.
/// </summary>
public abstract class DatabaseStep
{
    /// <summary>The version it starts from. It ends at the next.</summary>
    public abstract int From { get; }

    /// <summary>
    /// Brings the copy from <see cref="From"/> to the next version. The server stamps the new version and commits the
    /// transaction afterwards, once SQLite finds no broken foreign key; if anything throws, nothing of the step is kept.
    /// Foreign keys aren't enforced meanwhile, as SQLite asks for a table that is made again.
    /// </summary>
    public abstract Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct);

    /// <summary>Runs the SQL of one of EF Core's migrations, named as in <c>src/Lapillos/Migrations</c>, such as
    /// <c>Version30</c>, and records it in EF Core's history as <c>MigrateAsync</c> would.</summary>
    protected static Task MigrateAsync(SqliteConnection connection, SqliteTransaction transaction, string migration, CancellationToken ct) =>
        ExecuteAsync(connection, transaction, DatabaseMigrations.Script(migration), ct);

    /// <summary>Runs one or more statements of SQL in the step's transaction.</summary>
    protected static async Task ExecuteAsync(SqliteConnection connection, SqliteTransaction transaction, string sql, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
#pragma warning disable CA2100 // SQL written in the code, by hand or by EF Core: nothing from outside.
        command.CommandText = sql;
#pragma warning restore CA2100
        await command.ExecuteNonQueryAsync(ct);
    }
}

/// <summary>The SQL of EF Core's migrations, one at a time, for the upgrade steps, and which belong to which version.</summary>
public static class DatabaseMigrations
{
    private const string VersionPrefix = "Version";

    private static readonly Lazy<string[]> AllIds = new(() =>
    {
        // Only for its migrations: nothing is connected to, and the model is never read.
        using var db = new LapillosDb(new DbContextOptionsBuilder<LapillosDb>().UseSqlite("Data Source=:memory:").Options);
        return [.. db.GetService<IMigrationsAssembly>().Migrations.Keys.Order(StringComparer.Ordinal)];
    });

    /// <summary>The ids of this build's migrations, oldest first, as EF Core runs them.</summary>
    public static IReadOnlyList<string> Ids => AllIds.Value;

    /// <summary>
    /// The first two migrations predate the VersionN convention (ADR 0023). Later names give the version directly.
    /// </summary>
    /// <param name="id">The migration's whole id, such as <c>20261216012159_CreateJourneys</c>.</param>
    public static int VersionOf(string id)
    {
        string name = id[(id.IndexOf('_', StringComparison.Ordinal) + 1)..];
        if (name == "BridgesBetweenConcepts")
        {
            return 29;
        }

        return name.StartsWith(VersionPrefix, StringComparison.Ordinal)
            && int.TryParse(name.AsSpan(VersionPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int version)
                ? version
                : DatabaseUpgrades.First;
    }

    /// <summary>The migrations a database of this version records in EF Core's history, made new or upgraded by this
    /// build, oldest first.</summary>
    public static string[] Expected(int version) => [.. Ids.Where(id => VersionOf(id) <= version)];

    /// <summary>
    /// The SQL of one migration, from the migration before it, without a transaction of its own, as the step runs it in
    /// its own. It ends by adding the migration to EF Core's history, so that a database brought up step by step has the
    /// same history as a new one.
    /// </summary>
    /// <param name="migration">The migration's name, such as <c>Version30</c>, or its whole id.</param>
    public static string Script(string migration)
    {
        // Only for its migrations: nothing is connected to, and the model is never read.
        using var db = new LapillosDb(new DbContextOptionsBuilder<LapillosDb>().UseSqlite("Data Source=:memory:").Options);
        var migrations = db.GetService<IMigrationsAssembly>();
        string id = migrations.FindMigrationId(migration)
            ?? throw new InvalidOperationException($"There is no migration {migration} in src/Lapillos/Migrations.");
        string[] ids = [.. migrations.Migrations.Keys.Order(StringComparer.Ordinal)];
        int at = Array.IndexOf(ids, id);
        string from = at == 0 ? Migration.InitialDatabase : ids[at - 1];
        return db.GetService<IMigrator>().GenerateScript(from, id, MigrationsSqlGenerationOptions.NoTransactions);
    }
}

/// <summary>
/// The upgrades this build can run, by the version each starts from: the step from version N to N+1 is under N. From
/// version 28, the first database kept (on Fly), every version that raises <see cref="DataVersion.Current"/> comes with
/// a step from the one before (ADR 0021). Versions before 28 have none.
/// </summary>
public sealed class DatabaseUpgrades
{
    /// <summary>The oldest version with a way up: the database deployed when they began to be kept.</summary>
    public const int First = 28;

    private readonly Dictionary<int, DatabaseStep> steps;

    public DatabaseUpgrades(IEnumerable<DatabaseStep> steps)
    {
        DatabaseStep[] all = [.. steps];
        if (all.GroupBy(step => step.From).FirstOrDefault(same => same.Count() > 1) is { } twice)
        {
            throw new ArgumentException($"Two steps start from version {twice.Key}.", nameof(steps));
        }

        this.steps = all.ToDictionary(step => step.From);
    }

    /// <summary>The steps this build runs. Add each new one here.</summary>
    public static DatabaseUpgrades BuiltIn { get; } = new([new Upgrade28To29(), new Upgrade29To30(), new Upgrade30To31(), new Upgrade31To32(), new Upgrade32To33(), new Upgrade33To34(), new Upgrade34To35(), new Upgrade35To36(), new Upgrade36To37(), new Upgrade37To38(), new Upgrade38To39(), new Upgrade39To40(), new Upgrade40To41(), new Upgrade41To42(), new Upgrade42To43(), new Upgrade43To44(), new Upgrade44To45(), new Upgrade45To46(), new Upgrade46To47(), new Upgrade47To48(), new Upgrade48To49(), new Upgrade49To50()]);

    public static DatabaseUpgrades None { get; } = new([]);

    public IReadOnlyDictionary<int, DatabaseStep> Steps => steps;

    /// <summary>Whether a database of this version can be brought to <see cref="DataVersion.Current"/>. A database with
    /// no version was made before versions, so nothing says what is in it.</summary>
    public bool CanUpgrade(int from)
    {
        if (from is < 1 or >= DataVersion.Current)
        {
            return false;
        }

        for (int version = from; version < DataVersion.Current; version++)
        {
            if (!steps.ContainsKey(version))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Runs the steps from <paramref name="from"/> in turn on the database at <paramref name="path"/>, each in a
    /// transaction of its own that also stamps the version it reaches, so that a database cut off between two steps says
    /// which version it holds. Foreign keys are checked before each commit.
    /// </summary>
    /// <param name="ranStep">Told the version each step starts from, before it runs, so that a failure can name it.</param>
    public async Task RunAsync(string path, int from, Action<int> ranStep, CancellationToken ct)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        await connection.OpenAsync(ct);
        // Outside a transaction, where SQLite takes it: a table made again would otherwise break the keys that point at it.
        await RunAsync(connection, null, "PRAGMA foreign_keys = OFF", ct);
        for (int version = from; version < DataVersion.Current; version++)
        {
            ranStep(version);
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct);
            await steps[version].RunAsync(connection, transaction, ct);
            await CheckForeignKeysAsync(connection, transaction, version, ct);
            // A pragma takes no parameters, so the version, an int, is written into it.
            await RunAsync(connection, transaction, "PRAGMA user_version = " + (version + 1).ToString(CultureInfo.InvariantCulture), ct);
            await transaction.CommitAsync(ct);
        }

        // Everything into the database's own file, from which the next start reads the version. A disk too full for it fails
        // the upgrade here, while the database before is still in place.
        await using var checkpoint = connection.CreateCommand();
        checkpoint.CommandText = "PRAGMA wal_checkpoint(TRUNCATE)";
        long kept;
        try
        {
            kept = Convert.ToInt64(await checkpoint.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
        }
        catch (SqliteException e)
        {
            // No step is at fault, so that nobody looks for what is wrong in the last one.
            throw new InvalidOperationException($"Every step worked, but the upgraded database couldn't be written whole: {e.Message}", e);
        }

        // SQLite answers 1 rather than failing when another connection kept it from finishing.
        if (kept != 0)
        {
            throw new InvalidOperationException(
                "Every step worked, but the upgraded database couldn't be written whole, as another program has it open.");
        }
    }

    private static async Task CheckForeignKeysAsync(SqliteConnection connection, SqliteTransaction transaction, int version, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "PRAGMA foreign_key_check";
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (await reader.ReadAsync(ct))
        {
            throw new InvalidOperationException(
                $"The step from version {version} left a row in {reader.GetString(0)} that points at a row of {reader.GetString(2)} that isn't there.");
        }
    }

    private static async Task RunAsync(SqliteConnection connection, SqliteTransaction? transaction, string sql, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
#pragma warning disable CA2100 // SQL written in the code: nothing from outside.
        command.CommandText = sql;
#pragma warning restore CA2100
        await command.ExecuteNonQueryAsync(ct);
    }
}
