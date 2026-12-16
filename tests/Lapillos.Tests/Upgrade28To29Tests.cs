using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Lapillos.Tests;

/// <summary>
/// The step from version 28 to 29, run on a version 28 database made from <c>Databases/v28.sql</c>: it leaves the tables
/// of a new version 29 database, keeps every row, and leaves EF Core nothing to do.
/// </summary>
public sealed class Upgrade28To29Tests : IDisposable
{
    private readonly string path = Path.Combine(Path.GetTempPath(), $"lapillos-{Guid.NewGuid()}.db");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (string file in new[] { path, path + "-wal", path + "-shm" })
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task The_version_files_have_the_tables_of_their_versions()
    {
        foreach (int version in new[] { 28, 29 })
        {
            string file = Path.Combine(Path.GetTempPath(), $"lapillos-v{version}-{Guid.NewGuid()}.db");
            try
            {
                await MakeAsync(file, version);
                Assert.Equal(DatabaseVersionTests.Layouts[version], DatabaseVersionTests.Layout(file));
            }
            finally
            {
                SqliteConnection.ClearAllPools();
                File.Delete(file);
            }
        }
    }

    [Fact]
    public async Task A_version_28_database_comes_up_to_29_with_its_Bridges()
    {
        await MakeAsync(path, 28);

        await using (var connection = Open(foreignKeys: false))
        {
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync();
            await Upgrade28To29.RunAsync(connection, transaction);
            await transaction.CommitAsync();
        }

        Assert.Equal(DatabaseVersionTests.Layouts[29], DatabaseVersionTests.Layout(path));

        await using var db = new LapillosDb(new DbContextOptionsBuilder<LapillosDb>().UseSqlite($"Data Source={path};Pooling=False").Options);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        var bridge = await db.Set<Bridge>().Include(b => b.From).Include(b => b.To).SingleAsync();
        Assert.Equal(("Lava", null, null), (bridge.From.Name, bridge.To, bridge.Why));
        // Dropping the old table with foreign keys on would have cleared these.
        var stones = await db.Set<Concept>().Where(c => c.BridgeId != null).OrderBy(c => c.Id).Select(c => c.Name).ToListAsync();
        Assert.Equal(["Basalt", "Giant's Causeway"], stones);
    }

    [Fact]
    public async Task The_step_refuses_to_run_with_foreign_keys_on()
    {
        await MakeAsync(path, 28);

        await using var connection = Open(foreignKeys: true);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => Upgrade28To29.RunAsync(connection, transaction));
    }

    [Fact]
    public async Task A_version_29_database_reads_its_Bridge_between_two_Concepts()
    {
        await MakeAsync(path, 29);

        await using var db = new LapillosDb(new DbContextOptionsBuilder<LapillosDb>().UseSqlite($"Data Source={path};Pooling=False").Options);
        var bridge = await db.Set<Bridge>().Include(b => b.To).SingleAsync(b => b.To != null);

        Assert.Equal(("Pumice", "By way of volcanic glass"), (bridge.To!.Name, bridge.Why));
    }

    private static async Task MakeAsync(string file, int version)
    {
        await using var connection = new SqliteConnection($"Data Source={file};Pooling=False");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Databases", $"v{version}.sql"));
        await command.ExecuteNonQueryAsync();
    }

    private SqliteConnection Open(bool foreignKeys)
    {
        var connection = new SqliteConnection($"Data Source={path};Pooling=False;Foreign Keys={foreignKeys}");
        connection.Open();
        return connection;
    }
}
