using System.IO.Compression;

using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>
/// A copy of the database as it stood at one moment, written with SQLite's <c>VACUUM INTO</c> while the server goes on
/// writing, read back whole by SQLite, and compressed with gzip. Decompressed, it is a database on its own, which the
/// server puts back when it is left in the database's folder as <c>restore.db.gz</c>. The copies kept off the computer and
/// the backup an admin downloads are both made here.
/// </summary>
/// <param name="workFolder">Where a copy is made before it goes anywhere: the system's folder for temporary files, unless a
/// test gives one of its own.</param>
public sealed class DatabaseCopy(DatabaseFile database, DatabaseGate gate, string? workFolder = null)
{
    /// <summary>Where a copy is made, and where a download waits while it is sent.</summary>
    public string WorkFolder { get; } = workFolder ?? Path.GetTempPath();

    /// <summary>Writes a compressed, checked copy of the database to <paramref name="compressed"/>.</summary>
    /// <exception cref="DatabaseCopyFailedCheckException">SQLite didn't read the copy back whole.</exception>
    public async Task MakeAsync(string compressed, CancellationToken ct)
    {
        // The copy before it is compressed is as big as the database, so it goes in a folder of its own that is deleted
        // whatever happens, the request cancelled or the disk full.
        // Readable by the server's own user only, as the database is: SQLite writes the snapshot with the usual umask,
        // so the folder is what keeps other users on the computer out of it.
        string path = Path.Combine(WorkFolder, $"lapillos-snapshot-{Guid.NewGuid():N}");
        var folder = OperatingSystem.IsWindows()
            ? Directory.CreateDirectory(path)
            : Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        try
        {
            string snapshot = Path.Combine(folder.FullName, "lapillos.db");
            await SnapshotAsync(snapshot, ct);
            await CheckAsync(snapshot, ct);

            await using var source = File.OpenRead(snapshot);
            await using var target = new FileStream(compressed, OwnerOnly(FileMode.CreateNew, FileAccess.Write));
            await using var gzip = new GZipStream(target, CompressionLevel.SmallestSize);
            await source.CopyToAsync(gzip, ct);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    /// <summary>
    /// How a copy's file is opened: made readable by the server's own user only, as it may sit in the system's shared
    /// folder for temporary files.
    /// </summary>
    public static FileStreamOptions OwnerOnly(FileMode mode, FileAccess access, FileOptions options = FileOptions.None)
    {
        var opened = new FileStreamOptions { Mode = mode, Access = access, Options = options, BufferSize = 81920 };
        if (!OperatingSystem.IsWindows() && mode is FileMode.CreateNew or FileMode.Create)
        {
            opened.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        return opened;
    }

    /// <summary>
    /// Writes the database as it stands into <paramref name="snapshot"/>. Not while a database the server couldn't use is
    /// being deleted or renamed.
    /// </summary>
    private async Task SnapshotAsync(string snapshot, CancellationToken ct)
    {
        await gate.FileLock.WaitAsync(ct);
        try
        {
            await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = database.Path,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
            }.ToString());
            await connection.OpenAsync(ct);
            await using var vacuum = connection.CreateCommand();
            vacuum.CommandText = "VACUUM INTO $path";
            vacuum.Parameters.AddWithValue("$path", snapshot);
            await vacuum.ExecuteNonQueryAsync(ct);
        }
        finally
        {
            gate.FileLock.Release();
        }
    }

    /// <summary>A copy that SQLite doesn't read back whole is not kept.</summary>
    private static async Task CheckAsync(string snapshot, CancellationToken ct)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = snapshot,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        await connection.OpenAsync(ct);
        await using var check = connection.CreateCommand();
        check.CommandText = "PRAGMA quick_check";
        if (await check.ExecuteScalarAsync(ct) is not "ok")
        {
            throw new DatabaseCopyFailedCheckException();
        }
    }
}

/// <summary>A copy of the database that SQLite didn't read back whole.</summary>
public sealed class DatabaseCopyFailedCheckException()
    : InvalidOperationException("The copy of the database failed SQLite's check.");

/// <summary>
/// The backup an admin downloads from the running app, before an upgrade, with no access to the computer it runs on and
/// no storage to set up. It holds every Person and journey, private ones too. The copies kept off the computer go on as
/// they were, on their own schedule.
/// </summary>
public static class DatabaseBackup
{
    public const string Failed = "backupFailed";
    public const string FailedCheck = "backupFailedCheck";
    public const string Held = "backupDatabaseHeld";

    public static void MapDatabaseBackup(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/admin").AdminOnly();

        // A GET, so that it reads as the download it is. Another site's page can't ask for it, as the api refuses them,
        // and the file goes to the admin's own browser.
        admin.MapGet("database/backup", async (
            DatabaseCopy copy, DatabaseFile database, DatabaseGate gate, CurrentPerson me, TimeProvider time, HttpContext http,
            ILogger<DatabaseCopy> log, CancellationToken ct) =>
        {
            // Neither the backup nor a refusal is kept by a browser or anything between it and the server.
            http.Response.Headers.CacheControl = "no-store";
            // The gate answers for every admin route while the database is held, so this is for a hold that begins
            // between the two. The held database's own download is on its page.
            if (gate.IsHeld)
            {
                return SignIn.Problem(StatusCodes.Status409Conflict, Held,
                    "Lapillos isn't using its database, so there is nothing to back up. Its page offers the held database to download.");
            }

            string made = Path.Combine(copy.WorkFolder, $"lapillos-download-{Guid.NewGuid():N}.db.gz");
            var now = time.GetUtcNow();
            try
            {
                await copy.MakeAsync(made, ct);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                DeleteIfMade(made);
                if (e is DatabaseCopyFailedCheckException)
                {
                    log.LogError("A backup of the database for {Person} failed SQLite's check, so it wasn't downloaded", me.Id);
                    return SignIn.Problem(StatusCodes.Status500InternalServerError, FailedCheck,
                        "The backup was made, but SQLite couldn't read it back whole, so it wasn't downloaded. The database " +
                        "itself may be damaged: keep the newest backup you have, and look at the server's log before upgrading.");
                }

                log.LogError(e, "A backup of the database for {Person} couldn't be made", me.Id);
                return SignIn.Problem(StatusCodes.Status500InternalServerError, Failed,
                    "Lapillos couldn't make a backup. A backup needs free disk space about the size of the database: check " +
                    "the disk, then try again. The server's log says why.");
            }
            catch
            {
                DeleteIfMade(made);
                throw;
            }

            FileStream? stream = null;
            try
            {
                // Deleted once it has been sent, or the download cancelled or failed: the file goes when the stream closes.
                stream = new FileStream(made, DatabaseCopy.OwnerOnly(FileMode.Open, FileAccess.Read,
                    FileOptions.DeleteOnClose | FileOptions.Asynchronous));
                // Said in the log, as it holds every Person's private journeys: who asked for it, by their id.
                log.LogInformation("Made a backup of the database for {Person} to download: {Size:N0} bytes", me.Id, stream.Length);
                string stem = Path.GetFileNameWithoutExtension(database.Path);
                return Results.File(stream, "application/gzip", $"{stem}-v{DataVersion.Current}-{now:yyyyMMdd-HHmmss}Z.db.gz");
            }
            catch
            {
                // Until the response owns the stream, nothing else deletes the backup.
                if (stream is not null)
                {
                    await stream.DisposeAsync();
                }

                DeleteIfMade(made);
                throw;
            }
        });
    }

    // File.Delete refuses a file whose folder is gone, which is how some failures leave it.
    private static void DeleteIfMade(string file)
    {
        if (File.Exists(file))
        {
            File.Delete(file);
        }
    }
}
