using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

using SQLitePCL;

namespace Lapillos;

/// <summary>
/// The version of what Lapillos keeps: the layout of its database and the shape of the journey files it exports. One
/// number for both, so that a database and a journey file can each be told apart from what this build reads. The database
/// carries it in SQLite's <c>user_version</c>, and a journey file as its <c>version</c>.
/// </summary>
public static class DataVersion
{
    /// <summary>
    /// Goes up with every change to the database's tables or to the journey file's shape. It goes on from the journey
    /// file's own versions, 5 to 7, so that a file exported before keeps meaning what it did. Version 8 is the first that
    /// stamps the database. Version 9 keeps each Section's Sources in a table of their own and gives every Passage the same
    /// fields whatever its Source. Version 10 can tie a Concept to an item of an explorable Source, such as a project in a
    /// code repository. Version 11 keeps People, their Invites and Sessions, and gives each journey a Person as its owner.
    /// Version 12 keeps the sign-in links an admin copies, and lets a removed Person's address be given to someone else.
    /// Version 13 records which Person asked for each call to the AI. Version 14 lets an owner share a journey with
    /// everyone, to read or to change, and keeps each Person's own visits and reading place in it. Version 15 keeps each
    /// journey's public link, and version 16 each Person's passkeys. Version 17 keeps when a journey was archived, and version 18 each Concept's other names.
    /// Version 19 keeps a Section's sound, film and documents, and version 20 each Person's default Sources.
    /// Version 21 keeps each journey's goal, in the database and in its file, and version 22 who locked it for editing.
    /// Version 23 keeps each Person's Chats, in the database only, and version 24 the Passages each reply in them cites.
    /// Version 25 keeps which journey was started from which Concept's Chat, in the database only. Version 26 keeps each
    /// journey's Loose topics and Bridges, in the database and in its file. Version 27 gives each Section an id, a
    /// visibility and the agent that wrote it, in the database and in its file. Version 28 keeps how each journey began and
    /// who made each Highlight, in the database only. Version 29 lets a Bridge end on a Concept, with the reader's steer,
    /// in the database and in its file. Version 30 keeps Assets with a journey, each linked with the Concepts it supports
    /// (ADR 0024), in the database and in its file. Version 31 keeps Diagram Assets, with their Mermaid text and where each
    /// was found, in the database and in its file. Version 32 keeps each Person's choice to keep their Inline Diagrams as
    /// Diagram Assets as they write, in the database only. Version 33 keeps which Section each was carried from, unchanged,
    /// into a new Version, in the database only. Version 34 keeps PDFs as Document Assets, in the journey file only: the
    /// database keeps them in the rows and folder it keeps images in. Version 35 keeps Diagrams from a Person's Chat as
    /// Diagram Assets whose origin is <see cref="AssetOrigin.Chat"/>, in the database and in its file, in the tables of 34.
    /// Version 36 keeps the web pages readers add to a Concept (<see cref="LinkedPage"/>), in the database and in its file.
    /// Version 37 keeps the names of the Concepts merged into each Concept, in both. Version 38 keeps each Person's Chat
    /// about a whole journey, which is at no Concept, with the topics its replies suggested, and which reply in a Chat a
    /// Loose topic was kept from, in the database only. Version 39 keeps Map Assets, a place, a point
    /// or an area each (<see cref="MapDefinition"/>), in both.
    /// Version 40 keeps which journeys their owners put on the Public list, in the database only.
    /// Version 41 keeps the plan a journey is being written from (<see cref="JourneyPlan"/>), in the database only.
    /// Version 42 keeps each Concept's Dated Events and each journey's Eras (<see cref="DatedEvent"/>, ADR 0037), in both.
    /// Version 43 lets a Concept be tied to a film, show, person or the like in Films and TV, in both, in the tables of 42.
    /// Version 44 keeps Wikipedia links for Bridge Hops.
    /// Version 45 keeps Hop assessments and runtime settings.
    /// Version 46 keeps what each Person asks their own agent for (<see cref="Ask"/>, ADR 0043), in the database only.
    /// Version 47 keeps the reader's Question and PDF choices and when the agent wrote for the Ask.
    /// Version 48 drops what was marked personal, in both (ADR 0045): all of a journey shows wherever the journey does.
    /// Version 49 keeps which part of a text an Ask makes a topic of, and that topic (ADR 0046), in the database only.
    /// Version 50 keeps the Bridge an Ask is for, and the one it made (ADR 0048), in the database only.
    /// </summary>
    public const int Current = 50;
}

/// <summary>Why the server can't use the database it found.</summary>
public enum DatabaseProblem
{
    /// <summary>Made before databases had a version.</summary>
    Unstamped,
    /// <summary>An older version, with no upgrade from it.</summary>
    Older,
    /// <summary>Made by a newer build than this one.</summary>
    Newer,
    /// <summary>Not a database SQLite can read.</summary>
    Unreadable,
    /// <summary>An older version with a way up, whose upgrade failed. It is as it was, and a restart tries again.</summary>
    UpgradeFailed,
    /// <summary>
    /// A version this build reads or upgrades, whose migrations in EF Core's history aren't the ones this build has for
    /// it: most likely made or upgraded by a build of a branch whose version was renumbered before it merged (ADR 0023).
    /// </summary>
    OtherMigrations,
}

/// <summary>What the server does at startup when it can't use the database: set by <c>Database:WhenUnsupported</c>.</summary>
public enum WhenUnsupported
{
    /// <summary>Leaves the database as it is, and answers the api only with the database's status until someone chooses.</summary>
    Hold,
    /// <summary>Deletes it and starts a new one.</summary>
    Delete,
    /// <summary>Keeps it beside the new one under a name with its version and the time, and starts a new one.</summary>
    Rename,
}

/// <summary>What the database file holds, as far as the version check goes.</summary>
/// <param name="Version">Its <c>user_version</c>, or nothing when it can't be read.</param>
/// <param name="UpgradeFailure">When an upgrade of it failed, which step and why.</param>
/// <param name="Migrations">When its migrations aren't this build's for its version, which they are.</param>
public record DatabaseFound(
    bool Empty, int? Version, DatabaseProblem? Problem, DatabaseUpgradeFailure? UpgradeFailure = null,
    DatabaseMigrationsFound? Migrations = null);

/// <summary>The migrations EF Core recorded in a database, against those this build has for its version.</summary>
/// <param name="Recorded">The ids recorded in it, oldest first.</param>
/// <param name="Expected">The ids this build records for a database of that version, oldest first.</param>
/// <param name="Unreadable">When EF Core's history couldn't be read, why.</param>
public record DatabaseMigrationsFound(string[] Recorded, string[] Expected, string? Unreadable = null);

/// <summary>Why an upgrade of the database failed, for the logs and the reader.</summary>
/// <param name="Step">The version the step that failed starts from: it goes to the next.</param>
/// <param name="Reason">What went wrong, as the step or SQLite said it.</param>
public record DatabaseUpgradeFailure(int Step, string Reason, DateTime At);

/// <summary>What became of a database the server couldn't use.</summary>
/// <param name="Action"><c>deleted</c> or <c>renamed</c>.</param>
/// <param name="Version">The version it had, when it could be read.</param>
/// <param name="RenamedTo">The file name it was given, beside the new one.</param>
/// <param name="AtStartup">True when <c>Database:WhenUnsupported</c> chose, rather than a request.</param>
public record DatabaseReplaced(string Action, int? Version, DatabaseProblem Problem, string? RenamedTo, DateTime At, bool AtStartup);

/// <summary>The database the server uses, or the one it holds back from.</summary>
/// <param name="State"><c>ready</c>, or <c>held</c> while the api waits for a choice.</param>
/// <param name="File">The database's file name, which a request to delete or rename it must confirm.</param>
/// <param name="Version">The version of the database in the file, when it could be read.</param>
/// <param name="SupportedVersion">The version this build reads and writes.</param>
/// <param name="Problem">Why it is held.</param>
/// <param name="Message">The same, said for the reader.</param>
/// <param name="Size">The held file's size, in bytes.</param>
/// <param name="ModifiedAt">When the held file was last written.</param>
/// <param name="Replaced">The database set aside or deleted since the server started, if one was.</param>
/// <param name="UpgradeFailure">When the problem is a failed upgrade, which step failed and why.</param>
public record DatabaseStatus(
    string State, string File, int? Version, int SupportedVersion, DatabaseProblem? Problem, string? Message, long? Size,
    DateTime? ModifiedAt, DatabaseReplaced? Replaced, bool CodeRequired = false, DatabaseUpgradeFailure? UpgradeFailure = null,
    DatabaseRestored? Restored = null);

/// <summary>A request to delete or rename the held database.</summary>
/// <param name="Confirm">The database's file name, as <see cref="DatabaseStatus.File"/> gives it.</param>
/// <param name="Code">With sign-in on, the code the server printed in its log when it held the database.</param>
public record DatabaseChoiceRequest(string? Confirm, string? Code = null);

/// <summary>
/// Opens the database at startup only when its version is one this build reads. A database with no file yet, or an empty
/// one, is made new and stamped with <see cref="DataVersion.Current"/>. One that is older is upgraded, when there is a
/// way up from its version; if the upgrade fails, the database is left as it was and the server is held. Any other is left exactly as it is, and the server is <em>held</em>: the api answers only
/// with the database's status, until the reader deletes the database or renames it, each time starting a new one.
/// </summary>
public sealed class DatabaseGate(
    DatabaseFile file, DatabaseUpgrades upgrades, TimeProvider time, ILogger<DatabaseGate> log)
{
    private static readonly string[] Parts = ["", "-wal", "-shm", "-journal"];

    /// <summary>
    /// macOS's <c>EWOULDBLOCK</c>, which .NET gives as the error's <c>HResult</c>. .NET takes a lock (<c>flock</c>) on each
    /// file it opens, and on macOS, unlike Linux, that lock conflicts with those SQLite takes (<c>fcntl</c>), so a database
    /// another program has to itself can't even be opened to read its header.
    /// </summary>
    private const int LockedOnMacOS = 35;

    private DatabaseFound? _held;

    /// <summary>Taken by whatever reads or replaces the file outside EF Core, such as a copy for a backup, so that it
    /// isn't deleted or renamed mid-read.</summary>
    public SemaphoreSlim FileLock { get; } = new(1, 1);

    public bool IsHeld => Volatile.Read(ref _held) is not null;

    public DatabaseReplaced? Replaced { get; private set; }

    /// <summary>How the restore the server started again for went, if that is why it started.</summary>
    public DatabaseRestored? Restored { get; internal set; }

    private string FileName => Path.GetFileName(file.Path);

    /// <summary>Makes, upgrades or opens the database, or holds the server, as described on the class.</summary>
    public async Task OpenAsync(WhenUnsupported when, CancellationToken ct)
    {
        await FileLock.WaitAsync(ct);
        try
        {
            FinishStoppedUpgrade();
            var found = Inspect(file.Path);
            if (found.Empty)
            {
                if (SetAsideAs(BeforeUpgrade).Select(f => f.Name).FirstOrDefault() is { } before)
                {
                    log.LogWarning("There is no database {File}, though {Kept}, from before an upgrade, is beside it. To use that one, " +
                        "stop Lapillos and give it that name", FileName, before);
                }

                DeleteParts(file.Path);
                await CreateAsync(ct);
                log.LogInformation("Made a new database, {File}, of version {Version}", FileName, DataVersion.Current);
            }
            else if (found.Version is int checkedVersion and >= DatabaseUpgrades.First and <= DataVersion.Current
                && CheckMigrations(file.Path, checkedVersion) is { } migrations)
            {
                // Held whatever Database:WhenUnsupported says, as no setting should delete it by itself: it may be the only
                // copy of a branch's work, and a build of that branch still reads it.
                var other = found with { Problem = DatabaseProblem.OtherMigrations, Migrations = migrations };
                Volatile.Write(ref _held, other);
                log.LogWarning("{Message} Lapillos is waiting for a decision. See GET /api/database.", Explain(other));
            }
            else if (found.Version == DataVersion.Current)
            {
                // In use as it is, but for how SQLite writes to it, below.
            }
            else if (found.Version is { } version && upgrades.CanUpgrade(version))
            {
                // A failed upgrade holds whatever Database:WhenUnsupported says: the database is one this build can
                // read once its step is fixed, never one to delete or set aside by itself.
                if (await UpgradeAsync(version, ct) is { } failed)
                {
                    Volatile.Write(ref _held, failed);
                    log.LogWarning("{Message} Lapillos is waiting: a build with the step fixed upgrades it when it starts, " +
                        "or it can be downloaded, renamed or deleted, as GET /api/database says.", Explain(failed));
                }
            }
            else if (when == WhenUnsupported.Hold)
            {
                Volatile.Write(ref _held, found);
                log.LogWarning("{Message} Lapillos is waiting for it to be deleted or renamed: GET /api/database says how. " +
                    "Database:WhenUnsupported can choose at startup instead.", Explain(found));
            }
            else
            {
                await ReplaceAsync(found, when == WhenUnsupported.Rename, atStartup: true, ct);
            }

            if (!IsHeld && !WritesAhead(file.Path))
            {
                await WriteAheadAsync(ct);
            }
        }
        finally
        {
            FileLock.Release();
        }
    }

    /// <summary>
    /// Whether SQLite writes to the database through a <c>-wal</c> file beside it, so that reading it, for a backup too,
    /// never holds up saving: bytes 18 and 19 of its header. EF Core sets this on the databases it makes, but a copy made
    /// for a backup is without it.
    /// </summary>
    private static bool WritesAhead(string path)
    {
        byte[] header = new byte[20];
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length && header[18] == 2 && header[19] == 2;
    }

    /// <summary>Has SQLite write through a <c>-wal</c> file from now on. The database works without, so a failure is only logged.</summary>
    private async Task WriteAheadAsync(CancellationToken ct)
    {
        try
        {
            await using var connection = new SqliteConnection(
                new SqliteConnectionStringBuilder { DataSource = file.Path, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
            await connection.OpenAsync(ct);
            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA journal_mode = WAL";
            // Where the file system can't share memory between programs, SQLite keeps the mode it had, and raises no error.
            if (await command.ExecuteScalarAsync(ct) is "wal")
            {
                log.LogInformation("The database {File} now writes ahead, so that reading it never holds up saving", FileName);
            }
            else
            {
                log.LogWarning("The database {File} can't write ahead where it is kept, so a long read may hold up saving", FileName);
            }
        }
        catch (SqliteException e)
        {
            log.LogWarning(e, "The database {File} couldn't be set to write ahead, so a long read may hold up saving", FileName);
        }
    }

    /// <summary>Deletes the held database, or renames it, and starts a new one.</summary>
    /// <returns>False when the server isn't held, and nothing was done.</returns>
    public async Task<bool> ChooseAsync(bool rename, CancellationToken ct)
    {
        await FileLock.WaitAsync(ct);
        try
        {
            if (Volatile.Read(ref _held) is not { } found)
            {
                return false;
            }

            await ReplaceAsync(found, rename, atStartup: false, ct);
            Volatile.Write(ref _held, null);
            return true;
        }
        finally
        {
            FileLock.Release();
        }
    }

    /// <summary>
    /// Copies the held database, with whichever of SQLite's own files are beside it, into one zip file, for the reader to
    /// keep before it is deleted or renamed: on a server elsewhere, a renamed database is out of their reach. The files
    /// are copied as they are, and the database is never opened.
    /// </summary>
    /// <returns>A file deleted once it is closed, and its name for the reader; or null when the server isn't held.</returns>
    public async Task<(FileStream Zip, string Name)?> CopyAsync(CancellationToken ct)
    {
        await FileLock.WaitAsync(ct);
        try
        {
            if (Volatile.Read(ref _held) is not { } found)
            {
                return null;
            }

            var zip = new FileStream(
                Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920,
                FileOptions.DeleteOnClose | FileOptions.Asynchronous);
            try
            {
                await using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
                {
                    foreach (string part in Parts)
                    {
                        if (!File.Exists(file.Path + part))
                        {
                            continue;
                        }

                        await using var entry = await archive.CreateEntry(FileName + part, CompressionLevel.Optimal).OpenAsync(ct);
                        await using var source = new FileStream(
                            file.Path + part, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        await source.CopyToAsync(entry, ct);
                    }
                }
                zip.Position = 0;
            }
            catch
            {
                await zip.DisposeAsync();
                throw;
            }
            string stem = Path.GetFileNameWithoutExtension(file.Path);
            return (zip, $"{stem}-{(found.Version is { } v ? $"v{v}" : "unreadable")}-{time.GetUtcNow():yyyyMMdd-HHmmss}Z.zip");
        }
        finally
        {
            FileLock.Release();
        }
    }

    public DatabaseStatus Status()
    {
        if (Volatile.Read(ref _held) is not { } found)
        {
            return new("ready", FileName, DataVersion.Current, DataVersion.Current, null, null, null, null, Replaced, Restored: Restored);
        }

        var info = new FileInfo(file.Path);
        return new("held", FileName, found.Version, DataVersion.Current, found.Problem, Explain(found),
            info.Exists ? info.Length : null, info.Exists ? info.LastWriteTimeUtc : null, Replaced, UpgradeFailure: found.UpgradeFailure);
    }

    /// <summary>
    /// Reads the version of the database in the file from SQLite's header, without opening it: opening it, even only to
    /// read, can leave SQLite's <c>-wal</c> and <c>-shm</c> files beside it. The version is set only when a database is
    /// made or upgraded, each time on a copy that is moved into place whole, so the header in the file is up to date with
    /// it, but for what a <c>-wal</c> file still holds (<see cref="WithChanges"/>).
    /// </summary>
    public static DatabaseFound Inspect(string path)
    {
        if (!File.Exists(path))
        {
            return new(true, null, null);
        }

        byte[] header = new byte[100];
        int read;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            read = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        }
        catch (IOException e) when (OperatingSystem.IsMacOS() && e.HResult == LockedOnMacOS)
        {
            throw KeptByAnother(path, e);
        }

        if (read == 0)
        {
            return new(true, null, null);
        }

        if (read < header.Length || !header.AsSpan(0, 16).SequenceEqual("SQLite format 3\0"u8))
        {
            return new(false, null, DatabaseProblem.Unreadable);
        }

        // https://www.sqlite.org/fileformat.html: the schema cookie at 40, which changes with every change to the tables,
        // and the user version at 60, both big-endian.
        uint schemaCookie = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(40));
        int version = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(60));
        if (HasChanges(path))
        {
            try
            {
                (schemaCookie, version) = WithChanges(path, Versions);
            }
            catch (SqliteException e) when (e.SqliteErrorCode is raw.SQLITE_BUSY)
            {
                // What it holds can't be known, so nothing is decided about it: the server doesn't start, and tries again when
                // it is started again.
                throw KeptByAnother(path, e);
            }
            catch (SqliteException) when (version != 0 || schemaCookie != 0)
            {
                // The header is what can be read. What is wrong shows when the migrations are looked at.
            }
            catch (SqliteException)
            {
                // All it holds may be beside it, so it isn't taken for an empty one.
                return new(false, null, DatabaseProblem.Unreadable);
            }
        }

        if (version == 0 && schemaCookie == 0)
        {
            return new(true, 0, null);
        }

        if (version == DataVersion.Current)
        {
            return new(false, version, null);
        }

        return new(false, version, version switch
        {
            0 => DatabaseProblem.Unstamped,
            > DataVersion.Current => DatabaseProblem.Newer,
            _ => DatabaseProblem.Older,
        });
    }

    private static InvalidOperationException KeptByAnother(string path, Exception e) => new(
        $"Another program has the database {Path.GetFileName(path)} to itself, so it can't be read. Stop it, then start Lapillos again.", e);

    /// <summary>Why the database can't be used, and what can be done, for the logs and the reader.</summary>
    public string Explain(DatabaseFound found) => found.Problem switch
    {
        DatabaseProblem.Unstamped =>
            $"The database {FileName} was made by Lapillos before databases had a version, and this build reads only version " +
            $"{DataVersion.Current}.",
        DatabaseProblem.Older =>
            $"The database {FileName} is version {found.Version}, and this build reads version {DataVersion.Current}, with no " +
            $"way to upgrade from {found.Version}.",
        DatabaseProblem.Newer =>
            $"The database {FileName} is version {found.Version}, made by a newer build of Lapillos than this one, which reads " +
            $"version {DataVersion.Current}.",
        DatabaseProblem.OtherMigrations =>
            $"The database {FileName} is version {found.Version}, but {MigrationsDetail(found.Migrations)} The database is as it was.",
        DatabaseProblem.UpgradeFailed =>
            $"The database {FileName} is version {found.Version}, and upgrading it to version {DataVersion.Current} failed at " +
            $"the step from version {found.UpgradeFailure?.Step} to {found.UpgradeFailure?.Step + 1}: {found.UpgradeFailure?.Reason} " +
            "The database is as it was.",
        _ => $"The file {FileName} isn't a database Lapillos can read.",
    };

    private static string MigrationsDetail(DatabaseMigrationsFound? migrations) => migrations switch
    {
        null => "its migrations couldn't be checked.",
        { Unreadable: { } reason } => $"EF Core's history of its migrations couldn't be read: {reason}",
        _ => $"EF Core's history in it records {List(migrations.Recorded)}, where this build has {List(migrations.Expected)} " +
            "for that version. A branch whose version was renumbered before it merged may have made or upgraded this database.",
    };

    private static string List(string[] ids) => ids.Length == 0 ? "no migrations" : string.Join(", ", ids);

    /// <summary>
    /// Checks that EF Core's history in the database holds the migrations this build has for its version, and no others
    /// (ADR 0023). A version number is set when a branch merges, so a build of a branch can stamp a database with a number
    /// <c>main</c> later gives other tables; the history tells them apart, as each migration's id holds when it was made.
    /// Nothing in the database's folder is written.
    /// </summary>
    /// <returns>What was found, when it isn't what this build has; null when it is.</returns>
    internal static DatabaseMigrationsFound? CheckMigrations(string path, int version)
    {
        string[] expected = DatabaseMigrations.Expected(version);
        try
        {
            string[] recorded = RecordedMigrations(path);
            return recorded.SequenceEqual(expected, StringComparer.Ordinal) ? null : new(recorded, expected);
        }
        catch (SqliteException e)
        {
            return new([], expected, Reason(e));
        }
    }

    /// <summary>
    /// The ids EF Core recorded, read from the file as it is, as <see cref="Inspect"/> reads the version: as immutable,
    /// so that SQLite makes no <c>-shm</c> or <c>-wal</c> file beside a database it holds. The history is written when a
    /// database is made or upgraded, each time on a copy closed before it is moved into place, so it is in the file, but for
    /// what a <c>-wal</c> file still holds.
    /// </summary>
    private static string[] RecordedMigrations(string path) =>
        HasChanges(path) ? WithChanges(path, RecordedMigrations) : Read(path, immutable: true, RecordedMigrations);

    /// <summary>Whether SQLite's <c>-wal</c> file beside the database holds anything.</summary>
    private static bool HasChanges(string path) => new FileInfo(path + "-wal") is { Exists: true, Length: > 0 };

    /// <summary>
    /// Reads the database together with its <c>-wal</c> file. A server that stopped without closing its database leaves one,
    /// whose pages SQLite may have been moving into the database: the file alone can then look damaged, or of an earlier
    /// version, where the two together are whole.
    /// </summary>
    /// <remarks>
    /// SQLite usually shares an index of the <c>-wal</c> file with other programs in a <c>-shm</c> file, which it makes or
    /// writes again. With the database to itself, it keeps the index in memory and touches no file, as long as it doesn't
    /// move the changes into the database when it closes. Where another program has the database open, its <c>-shm</c> file
    /// is there and is shared.
    /// </remarks>
    private static T WithChanges<T>(string path, Func<SqliteConnection, T> read)
    {
        try
        {
            using var connection = new SqliteConnection(
                new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false, DefaultTimeout = 1 }.ToString());
            connection.Open();
            SqliteException.ThrowExceptionForRC(
                raw.sqlite3_db_config(connection.Handle, raw.SQLITE_DBCONFIG_NO_CKPT_ON_CLOSE, 1, out _), connection.Handle);
            using (var alone = connection.CreateCommand())
            {
                alone.CommandText = "PRAGMA locking_mode = EXCLUSIVE";
                alone.ExecuteNonQuery();
            }

            return read(connection);
        }
        catch (SqliteException e) when (e.SqliteErrorCode is raw.SQLITE_BUSY)
        {
            return Read(path, immutable: false, read);
        }
    }

    private static T Read<T>(string path, bool immutable, Func<SqliteConnection, T> read)
    {
        string uri = new Uri(Path.GetFullPath(path)).AbsoluteUri + (immutable ? "?immutable=1" : "");
        using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = uri, Mode = SqliteOpenMode.ReadOnly, Pooling = false, DefaultTimeout = 1 }.ToString());
        connection.Open();
        return read(connection);
    }

    private static (uint SchemaCookie, int Version) Versions(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT schema_version, user_version FROM pragma_schema_version, pragma_user_version";
        using var reader = command.ExecuteReader();
        reader.Read();
        return ((uint)reader.GetInt64(0), reader.GetInt32(1));
    }

    private static string[] RecordedMigrations(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = '__EFMigrationsHistory'";
        if (Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture) == 0)
        {
            return [];
        }

        command.CommandText = "SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId";
        using var reader = command.ExecuteReader();
        var ids = new List<string>();
        while (reader.Read())
        {
            ids.Add(reader.IsDBNull(0) ? "(NULL)" : reader.GetString(0));
        }

        return [.. ids];
    }

    private async Task ReplaceAsync(DatabaseFound found, bool rename, bool atStartup, CancellationToken ct)
    {
        SqliteConnection.ClearAllPools();
        string? renamedTo = null;
        if (rename && File.Exists(file.Path))
        {
            renamedTo = SetAside(found.Version);
            log.LogWarning("{Message} Renamed it {RenamedTo}, beside the new one.", Explain(found), renamedTo);
        }
        else if (!rename)
        {
            DeleteParts(file.Path);
            log.LogWarning("{Message} Deleted it.", Explain(found));
        }
        await CreateAsync(ct);
        Replaced = new(rename ? "renamed" : "deleted", found.Version, found.Problem!.Value, renamedTo,
            time.GetUtcNow().UtcDateTime, atStartup);
        log.LogInformation("Made a new database, {File}, of version {Version}", FileName, DataVersion.Current);
    }

    /// <summary>
    /// Makes the database beside the file, stamps it, and only then moves it into place, so that a database cut off
    /// halfway is never taken for a whole one.
    /// </summary>
    private async Task CreateAsync(CancellationToken ct)
    {
        string making = file.Path + ".making";
        DeleteParts(making);
        await using (var db = Open(making))
        {
            await db.Database.MigrateAsync(ct);
            // The owner is made with the database.
            await db.People.Where(p => p.Id == People.Owner)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.CreatedAt, time.GetUtcNow().UtcDateTime), ct);
            await StampAsync(db, DataVersion.Current, ct);
        }
        MoveParts(making, file.Path);
    }

    /// <summary>
    /// Upgrades a copy one version at a time, then puts it in the database's place, keeping the database it replaces
    /// beside it, named apart from one the reader renamed, as <see cref="BeforeUpgrade"/>. If anything fails, the copy is
    /// deleted, the database is as it was, and what failed is returned, for the server to hold.
    /// </summary>
    private async Task<DatabaseFound?> UpgradeAsync(int from, CancellationToken ct)
    {
        string upgrading = file.Path + ".upgrading";
        int step = from;
        try
        {
            DeleteParts(upgrading);
            // Nothing has the database open, so its files are copied as they are, and the database itself is never opened.
            foreach (string part in Parts.Where(part => File.Exists(file.Path + part)))
            {
                File.Copy(file.Path + part, upgrading + part);
            }

            log.LogInformation("Upgrading the database {File} from version {From} to {Version}", FileName, from, DataVersion.Current);
            await upgrades.RunAsync(upgrading, from, version =>
            {
                step = version;
                log.LogInformation("Upgrading the database from version {From} to {To}", version, version + 1);
            }, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            SqliteConnection.ClearAllPools();
            DeleteParts(upgrading);
            log.LogError(e, "Upgrading the database {File} failed at the step from version {From} to {To}. The database is as it was.",
                FileName, step, step + 1);
            return new(false, from, DatabaseProblem.UpgradeFailed, new(step, Reason(e), time.GetUtcNow().UtcDateTime));
        }
        catch
        {
            DeleteParts(upgrading);
            throw;
        }

        string kept = SetAside(from, BeforeUpgrade);
        MoveParts(upgrading, file.Path);
        log.LogInformation("Upgraded the database {File} from version {From} to {Version}. The database before is kept as {Kept}",
            FileName, from, DataVersion.Current, kept);
        return null;
    }

    /// <summary>
    /// Puts an upgraded copy in the database's place when the server stopped between the last two moves of an upgrade: the
    /// database is under its kept name, and nothing under its own. The copy is whole then, as nothing is moved before
    /// every step has worked. Without this, the start would make a new, empty database.
    /// </summary>
    private void FinishStoppedUpgrade()
    {
        string upgrading = file.Path + ".upgrading";
        if (File.Exists(file.Path) || !File.Exists(upgrading)
            || SetAsideAs(BeforeUpgrade).Select(f => f.Name).FirstOrDefault() is not { } kept)
        {
            return;
        }

        string keptPath = Path.Combine(Path.GetDirectoryName(file.Path)!, kept);
        // A later build may be the one that starts now, and goes on from here with an upgrade of its own.
        if (Inspect(upgrading).Version is not (int version and >= DatabaseUpgrades.First and <= DataVersion.Current)
            || Inspect(keptPath).Version is not { } before || before >= version
            || CheckMigrations(upgrading, version) is not null)
        {
            log.LogWarning("There is no database {File}. An upgrade left {Copy} beside it, which isn't whole, so it isn't used",
                FileName, Path.GetFileName(upgrading));
            return;
        }

        // SQLite's own files are moved after the database, so some may still be under its name. They belong to the one that
        // was kept: SQLite would write an old -wal into the new database.
        foreach (string part in Parts.Where(part => part.Length > 0 && File.Exists(file.Path + part)))
        {
            File.Move(file.Path + part, keptPath + part, overwrite: true);
        }

        MoveParts(upgrading, file.Path);
        log.LogWarning("Finished an upgrade of the database {File} to version {Version} that stopped as its files were moved. " +
            "The database before is kept as {Kept}", FileName, version, kept);
    }

    /// <summary>What went wrong, in a line: the status is open to everyone, so the whole exception goes only to the log.</summary>
    private static string Reason(Exception e)
    {
        string line = e.Message.ReplaceLineEndings("\n").Split('\n')[0].Trim();
        return line.Length > 300 ? line[..300] + "…" : line;
    }

    /// <summary>What ends the name of a database an upgrade set aside, before its extension, so that clearing old ones
    /// never takes a database the reader renamed.</summary>
    private const string BeforeUpgrade = "-before-upgrade";

    /// <summary>As <see cref="BeforeUpgrade"/>, for a database that a backup put back from the app replaced.</summary>
    private const string BeforeRestore = "-before-restore";

    /// <summary>
    /// Deletes the databases upgrades set aside, all but the newest <paramref name="keep"/>, and as many of those restores
    /// replaced, each with SQLite's own files beside it: each keeps one, on a disk that may be small. Never touches a
    /// database the reader renamed, which is named without either. Run once the server has started, after an upgrade has worked.
    /// </summary>
    public void ClearOldCopies(int keep)
    {
        ClearOldCopies(keep, BeforeUpgrade);
        ClearOldCopies(keep, BeforeRestore);
    }

    /// <summary>The databases restores replaced that are still there, the newest first.</summary>
    public IReadOnlyList<ReplacedDatabase> ReplacedByRestores() =>
        [.. SetAsideAs(BeforeRestore).Select(f => new ReplacedDatabase(f.Name, f.At, new FileInfo(Path.Combine(Path.GetDirectoryName(file.Path)!, f.Name)).Length))];

    /// <summary>The databases beside this one whose names end so, the newest first.</summary>
    private IEnumerable<(string Name, DateTime At)> SetAsideAs(string suffix)
    {
        string stem = Path.GetFileNameWithoutExtension(file.Path);
        string extension = Path.GetExtension(file.Path);
        var named = new Regex(
            $"^{Regex.Escape(stem)}-v\\d+-(?<at>\\d{{8}}-\\d{{6}})Z(?:-(?<n>\\d+))?" +
            $"{suffix}{Regex.Escape(extension)}$",
            RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        return Directory.EnumerateFiles(Path.GetDirectoryName(file.Path)!)
            .Select(Path.GetFileName)
            .Select(name => (Name: name!, Match: named.Match(name!)))
            .Where(f => f.Match.Success)
            .OrderByDescending(f => f.Match.Groups["at"].Value, StringComparer.Ordinal)
            .ThenByDescending(f => f.Match.Groups["n"].Success ? int.Parse(f.Match.Groups["n"].Value, CultureInfo.InvariantCulture) : 1)
            .Select(f => (f.Name, DateTime.ParseExact(f.Match.Groups["at"].Value, "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal)));
    }

    private void ClearOldCopies(int keep, string suffix)
    {
        string folder = Path.GetDirectoryName(file.Path)!;
        foreach (var (name, _) in SetAsideAs(suffix).Skip(keep))
        {
            try
            {
                DeleteParts(Path.Combine(folder, name));
                log.LogInformation("Deleted {Name}, a database kept from before an upgrade or a restore, as {Keep} newer ones are kept", name, keep);
            }
            catch (IOException e)
            {
                log.LogWarning(e, "Couldn't delete {Name}, a database kept from before an upgrade", name);
            }
            catch (UnauthorizedAccessException e)
            {
                log.LogWarning(e, "Couldn't delete {Name}, a database kept from before an upgrade", name);
            }
        }
    }

    /// <summary>Moves the database, with its other files, to a name beside it that says its version and when.</summary>
    /// <returns>The new file name.</returns>
    /// <param name="suffix">Ends the name before its extension, as <see cref="BeforeUpgrade"/> does.</param>
    private string SetAside(int? version, string suffix = "")
    {
        string name = NameAside(version, suffix);
        MoveParts(file.Path, Path.Combine(Path.GetDirectoryName(file.Path)!, name));
        return name;
    }

    /// <summary>The name the database in use is to be kept under when a backup replaces it.</summary>
    internal string NameForReplaced() => NameAside(DataVersion.Current, BeforeRestore);

    private string NameAside(int? version, string suffix)
    {
        string folder = Path.GetDirectoryName(file.Path)!;
        string stem = $"{Path.GetFileNameWithoutExtension(file.Path)}-{(version is { } v ? $"v{v}" : "unreadable")}-" +
            $"{time.GetUtcNow():yyyyMMdd-HHmmss}Z";
        string extension = Path.GetExtension(file.Path);
        string name = stem + suffix + extension;
        int n = 2;
        while (Parts.Any(part => File.Exists(Path.Combine(folder, name + part))))
        {
            name = $"{stem}-{n++}{suffix}{extension}";
        }

        return name;
    }

    /// <summary>A pragma takes no parameters, so the version, an int, is written into it.</summary>
#pragma warning disable EF1003, S2077 // An int, written with the invariant culture: nothing from outside.
    private static Task StampAsync(LapillosDb db, int version, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("PRAGMA user_version = " + version.ToString(CultureInfo.InvariantCulture), ct);
#pragma warning restore EF1003, S2077

    internal static LapillosDb Open(string path) => new(new DbContextOptionsBuilder<LapillosDb>()
        .UseSqlite(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()).Options);

    internal static void MoveParts(string from, string to)
    {
        foreach (string part in Parts.Where(part => File.Exists(from + part)))
        {
            File.Move(from + part, to + part, overwrite: true);
        }
    }

    private static void DeleteParts(string path)
    {
        foreach (string part in Parts)
        {
            File.Delete(path + part);
        }
    }
}

public static class DatabaseEndpoints
{
    /// <summary>The code an api request is refused with while the server is held.</summary>
    public const string Unsupported = "databaseVersionUnsupported";

    /// <summary>The code a request to delete or rename is refused with when the server isn't held.</summary>
    public const string NotHeld = "databaseNotHeld";

    /// <summary>The code a request to delete or rename is refused with when it doesn't confirm the file's name.</summary>
    public const string NotConfirmed = "confirmationRequired";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static WhenUnsupported WhenUnsupportedSetting(this IConfiguration config) =>
        Enum.TryParse<WhenUnsupported>(config["Database:WhenUnsupported"], ignoreCase: true, out var when) && Enum.IsDefined(when)
            ? when
            : WhenUnsupported.Hold;

    /// <summary>How many databases set aside by upgrades are kept, when <c>Database:KeepBeforeUpgrade</c> isn't set.</summary>
    public const int KeepBeforeUpgrade = 3;

    /// <summary><c>Database:KeepBeforeUpgrade</c>, or <see cref="KeepBeforeUpgrade"/>.</summary>
    public static int KeepBeforeUpgradeSetting(this IConfiguration config) =>
        int.TryParse(config["Database:KeepBeforeUpgrade"], NumberStyles.None, CultureInfo.InvariantCulture, out int keep) && keep >= 2
            ? keep
            : KeepBeforeUpgrade;

    /// <summary>What is wrong with <c>Database:WhenUnsupported</c> or <c>Database:KeepBeforeUpgrade</c>, if anything.</summary>
    public static IEnumerable<string> Problems(IConfiguration config)
    {
        string? value = config["Database:WhenUnsupported"];
        if (!string.IsNullOrEmpty(value)
            && (!Enum.TryParse<WhenUnsupported>(value, ignoreCase: true, out var when) || !Enum.IsDefined(when) || int.TryParse(value, out _)))
        {
            yield return $"Database:WhenUnsupported is \"{value}\". It is Hold, Delete or Rename.";
        }

        string? keep = config["Database:KeepBeforeUpgrade"];
        if (!string.IsNullOrEmpty(keep)
            && !(int.TryParse(keep, NumberStyles.None, CultureInfo.InvariantCulture, out int kept) && kept >= 2))
        {
            yield return $"Database:KeepBeforeUpgrade is \"{keep}\". It is a whole number, at least 2: an upgrade's database " +
                "before it, and the one before that, are always kept.";
        }
    }

    /// <summary>
    /// While the server is held, answers every api request but those to <c>/api/database</c> with 409 and the code
    /// <c>databaseVersionUnsupported</c>, with the database's status. Runs after Access's check and the refusal of
    /// requests from other sites, so that both protect the choice too. The web app's pages are still served, so that it
    /// can ask the reader.
    /// </summary>
    public static void UseDatabaseGate(this WebApplication app)
    {
        var gate = app.Services.GetRequiredService<DatabaseGate>();
        app.Use(async (http, next) =>
        {
            if (gate.IsHeld && http.Request.Path.StartsWithSegments("/api") && !http.Request.Path.StartsWithSegments("/api/database"))
            {
                var status = gate.Status();
                http.Response.StatusCode = StatusCodes.Status409Conflict;
                http.Response.Headers.CacheControl = "no-store";
                await http.Response.WriteAsJsonAsync(new { code = Unsupported, message = status.Message, database = status }, Json, http.RequestAborted);
                return;
            }
            await next(http);
        });
    }

    public static void MapDatabase(this IEndpointRouteBuilder app)
    {
        // Open to all: with sign-in on, nobody can be looked up while the database is held, so the choices check the
        // held database's code instead, and do nothing while the server uses its database.
        var database = app.MapGroup("/api/database").OpenToAll();
        database.MapGet("", (DatabaseGate gate, HeldDatabaseCode heldCode, HttpContext http) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            // Whether its choices need the code from the log, so that the web app can ask for it from the start.
            return Results.Json(gate.Status() with { CodeRequired = gate.IsHeld && heldCode.Needed }, Json);
        });
        database.MapGet("copy", async (string? code, DatabaseGate gate, HeldDatabaseCode heldCode, HttpContext http, CancellationToken ct) =>
        {
            if (gate.IsHeld && !heldCode.Accepts(code))
            {
                return CodeRequired("download");
            }

            if (await gate.CopyAsync(ct) is not var (zip, name))
            {
                return Results.Json(new { code = NotHeld, message = "Lapillos is using its database, so there is no held database to copy." },
                    Json, statusCode: StatusCodes.Status409Conflict);
            }

            http.Response.Headers.CacheControl = "no-store";
            return Results.File(zip, "application/zip", name);
        });
        database.MapPost("delete", (DatabaseChoiceRequest? request, DatabaseGate gate, HeldDatabaseCode code, SignInSetup setup,
            CancellationToken ct) => ChooseAsync(request, rename: false, gate, code, setup, ct));
        database.MapPost("rename", (DatabaseChoiceRequest? request, DatabaseGate gate, HeldDatabaseCode code, SignInSetup setup,
            CancellationToken ct) => ChooseAsync(request, rename: true, gate, code, setup, ct));
    }

    private static IResult CodeRequired(string what) => Results.Json(new
    {
        code = HeldDatabaseCode.Required,
        message = $"To {what} the database, give the code the server printed in its log when it held the database.",
    }, Json, statusCode: StatusCodes.Status403Forbidden);

    private static async Task<IResult> ChooseAsync(
        DatabaseChoiceRequest? request, bool rename, DatabaseGate gate, HeldDatabaseCode code, SignInSetup setup, CancellationToken ct)
    {
        var status = gate.Status();
        if (status.State != "held")
        {
            return Results.Json(new { code = NotHeld, message = "Lapillos is using its database, so there is nothing to choose." },
                Json, statusCode: StatusCodes.Status409Conflict);
        }

        if (!code.Accepts(request?.Code))
        {
            return CodeRequired(rename ? "rename" : "delete");
        }

        if (request?.Confirm != status.File)
        {
            return Results.Json(new
            {
                code = NotConfirmed,
                message = $"To {(rename ? "rename" : "delete")} the database, send its file name, {status.File}, as confirm.",
            }, Json, statusCode: StatusCodes.Status400BadRequest);
        }

        if (!await gate.ChooseAsync(rename, ct))
        {
            return Results.Json(new { code = NotHeld, message = "Lapillos is using its database, so there is nothing to choose." },
                Json, statusCode: StatusCodes.Status409Conflict);
        }
        // The new database has only the owner: name them, and make the setup link if sign-in needs one.
        await setup.PrepareAsync(ct);
        return Results.Json(gate.Status(), Json);
    }
}
