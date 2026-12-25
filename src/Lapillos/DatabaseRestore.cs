using System.Formats.Tar;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>What is in a backup that is ready to be put back, for the admin to confirm.</summary>
/// <param name="Id">Names it when it is confirmed.</param>
/// <param name="Version">The data version it was made with. It has been upgraded to this build's already.</param>
/// <param name="Journeys">How many journeys it holds, everyone's together.</param>
/// <param name="People">How many People can use Lapillos in it.</param>
/// <param name="LastChanged">When a journey in it last changed, or nothing when it has none.</param>
/// <param name="Files">How many images and PDFs its journeys have.</param>
/// <param name="FilesMissing">How many of those are neither in the backup nor on the server.</param>
/// <param name="StaysAdmin">Whether the one who asks is an admin in it too.</param>
/// <param name="SignsOut">Whether everyone else has to sign in again. Cloudflare Access keeps its own sign-ins, and None has none.</param>
public record RestorePreview(
    Guid Id, int Version, int Journeys, int People, DateTime? LastChanged, int Files, int FilesMissing, bool StaysAdmin,
    bool SignsOut);

/// <summary>A database a restore replaced, kept beside the one in use, which can be put back in its turn.</summary>
public record ReplacedDatabase(string Name, DateTime At, long Size);

/// <summary>How the last restore went, said once the server has started again.</summary>
/// <param name="Id">The <see cref="RestorePreview.Id"/> that was confirmed.</param>
/// <param name="Done">False when the backup couldn't be moved into place, and the database is as it was.</param>
public record DatabaseRestored(Guid Id, bool Done);

/// <summary>Why a backup can't be put back, said for the admin. Nothing has changed.</summary>
public sealed class RestoreRefusedException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Stops the server so that it starts again in the same process (<see cref="LapillosApp.RunAsync"/>), with nothing in memory
/// from before and no file open. It needs nothing outside to start it, so it works the same in a container and on a desk.
/// </summary>
public sealed class ServerRestart(IHostApplicationLifetime lifetime, BackgroundWork work)
{
    private volatile bool asked;

    public bool Asked => asked;

    public void Ask()
    {
        asked = true;
        work.Stop();
        lifetime.StopApplication();
    }
}

/// <summary>
/// Puts a backup back from the running app (ADR 0027). The backup is unpacked, checked and upgraded in a folder beside the
/// database, which goes on being used. Once an admin confirms, the folder is named ready and the server starts again, which
/// moves the backup into place before anything opens the database. What it replaces is kept beside it.
/// </summary>
public sealed partial class DatabaseRestore(
    DatabaseFile file, DatabaseCopy copy, DatabaseGate gate, DatabaseUpgrades upgrades, AssetStore store, SignInSettings signIn,
    EmailSettings email, CloudflareAccess access, BackgroundWork work, TimeProvider time, ILogger<DatabaseRestore> log)
{
    /// <summary>What is left free on a disk a backup is unpacked to, as the database in use writes to it meanwhile.</summary>
    private const long LeaveFree = 64L * 1024 * 1024;

    /// <summary>How long a checked backup waits to be confirmed. The one who sent it may have gone without a word.</summary>
    private static readonly TimeSpan WaitsFor = TimeSpan.FromHours(1);

    private const string Database = "lapillos.db";
    private const string About = "restore.json";

    private readonly SemaphoreSlim one = new(1, 1);
    private (RestorePreview Preview, Guid PersonId)? staged;
    private ITimer? expiry;

    /// <summary>While a backup waits, no file it counts on is deleted.</summary>
    private IDisposable? held;

    /// <summary>A backup being checked, or waiting to be confirmed. One left there is deleted when the server starts.</summary>
    private string Staging => file.Path + ".restoring";

    /// <summary>A confirmed backup, whole and checked, which the next start puts in place.</summary>
    private string Ready => file.Path + ".restore-ready";

    /// <summary>What a backup that is only a database brings.</summary>
    private static readonly Dictionary<string, string> NoFiles = [];

    private sealed record Confirmed(Guid Id, string KeptAs);

    [GeneratedRegex(@"\Aassets/([0-9a-f]{32})/([0-9a-f]{32})\z")]
    private static partial Regex AssetEntry();

    /// <summary>Checks a backup given by an admin, and makes it ready to be put back. Another one waiting is dropped.</summary>
    /// <param name="backup">A backup downloaded from the app, a copy from the bucket, or a database on its own.</param>
    /// <exception cref="RestoreRefusedException">It can't be put back, and why.</exception>
    public Task<RestorePreview> StageAsync(Stream backup, CurrentPerson me, CancellationToken ct) => StageAsync(me, async () =>
    {
        // Kept whole first, away from the database's disk where that is another, as what it is shows in its first bytes.
        var folder = copy.NewFolder();
        try
        {
            string whole = Path.Combine(folder.FullName, "upload");
            await WriteAsync(backup, whole, ct);
            return await UnpackAsync(whole, ct);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }, ct);

    /// <summary>As the other, for a database a restore replaced: the way to undo one.</summary>
    public Task<RestorePreview> StageReplacedAsync(string name, CurrentPerson me, CancellationToken ct) => StageAsync(me, async () =>
    {
        // Only a name that is listed, so that no other file can be asked for.
        if (gate.ReplacedByRestores().All(r => r.Name != name))
        {
            throw new RestoreRefusedException("That database isn't there any more.");
        }

        foreach (string part in new[] { "", "-wal", "-journal" })
        {
            string from = Path.Combine(Path.GetDirectoryName(file.Path)!, name) + part;
            if (File.Exists(from))
            {
                await using var source = File.OpenRead(from);
                await WriteAsync(source, Path.Combine(Staging, Database) + part, ct);
            }
        }

        return NoFiles;
    }, ct);

    private async Task<RestorePreview> StageAsync(CurrentPerson me, Func<Task<IReadOnlyDictionary<string, string>>> unpack, CancellationToken ct)
    {
        if (!await one.WaitAsync(0, ct))
        {
            throw new RestoreRefusedException("Another backup is being checked. Try again once it is done.");
        }

        try
        {
            if (Directory.Exists(Ready))
            {
                throw new RestoreRefusedException("A backup is being put back already.");
            }

            DropStaged();
            MakeFolder(Staging);
            var files = await unpack();
            held = store.HoldDeletes();
            var preview = await CheckAsync(files, me, ct);
            staged = (preview, me.Id);
            expiry = time.CreateTimer(
                state => _ = DiscardAsync(preview.Id, me.Id, CancellationToken.None), null, WaitsFor, Timeout.InfiniteTimeSpan);
            return preview;
        }
        catch (Exception e)
        {
            // One already confirmed isn't this one's to drop.
            if (!Directory.Exists(Ready))
            {
                DropStaged();
            }

            // What a file that isn't what it says it is runs into, wherever that shows.
            if (e is InvalidDataException or EndOfStreamException or SqliteException)
            {
                throw new RestoreRefusedException("That file isn't a whole Lapillos backup, so nothing was changed.", e);
            }

            throw;
        }
        finally
        {
            one.Release();
        }
    }

    /// <summary>Drops a backup that was checked and isn't wanted after all, so that it takes no room on the disk.</summary>
    public async Task DiscardAsync(Guid id, Guid personId, CancellationToken ct)
    {
        await one.WaitAsync(ct);
        try
        {
            if (staged is { } found && found.Preview.Id == id && found.PersonId == personId)
            {
                DropStaged();
            }
        }
        finally
        {
            one.Release();
        }
    }

    /// <summary>
    /// Has the store keep every file a database kept for an undo names, though its Asset or journey is deleted.
    /// </summary>
    /// <returns>False when one of them couldn't be read, so that what it needs isn't known.</returns>
    public async Task<bool> KeepFilesAsync(CancellationToken ct)
    {
        bool all = true;
        var kept = new HashSet<(Guid, Guid)>();
        foreach (string name in gate.ReplacedByRestores().Select(r => r.Name))
        {
            try
            {
                kept.UnionWith((await AssetFiles.NamedByAsync(Path.Combine(Path.GetDirectoryName(file.Path)!, name), ct))
                    .Select(f => (f.JourneyId, f.AssetId)));
            }
            catch (SqliteException e)
            {
                all = false;
                log.LogWarning(e, "{Name} couldn't be read, so its images and PDFs may go when their journeys are deleted", name);
            }
        }

        store.Kept = kept;
        return all;
    }

    /// <summary>
    /// Deletes the databases kept from before upgrades and restores, all but the newest <paramref name="keep"/> of each, and
    /// then the files that were kept only for those.
    /// </summary>
    public void ClearOldCopies(int keep)
    {
        var before = store.Kept;
        gate.ClearOldCopies(keep);
        if (before.Count == 0 || gate.IsHeld)
        {
            return;
        }

        // Before another restore, which waits for it: what the database in use needs is read here.
        work.Run(async () =>
        {
            await one.WaitAsync();
            try
            {
                // One confirmed already has said what it needs, and starts the server again, which clears these then.
                if (Directory.Exists(Ready) || !await KeepFilesAsync(CancellationToken.None))
                {
                    return;
                }

                var needed = (await AssetFiles.NamedByAsync(file.Path, CancellationToken.None)).Select(f => (f.JourneyId, f.AssetId)).ToHashSet();
                foreach (var (journeyId, assetId) in before.Where(f => !store.Kept.Contains(f) && !needed.Contains(f)))
                {
                    store.Delete(journeyId, assetId);
                }
            }
            catch (Exception e)
            {
                log.LogWarning(e, "Files kept for a database that has been deleted couldn't all be deleted");
            }
            finally
            {
                one.Release();
            }
        });
    }

    /// <summary>
    /// Makes the backup checked last the one the next start puts in place. Sessions, sign-in links and unused invites in it
    /// end, as some were ended since it was made, but for the session of the admin who asks.
    /// </summary>
    public async Task ConfirmAsync(Guid id, CurrentPerson me, LapillosDb live, CancellationToken ct)
    {
        await one.WaitAsync(ct);
        try
        {
            if (staged is not { } found || found.Preview.Id != id || found.PersonId != me.Id || !Directory.Exists(Staging))
            {
                throw new RestoreRefusedException("That backup isn't ready any more. Choose it again.");
            }

            var session = found.Preview.StaysAdmin && me.SessionId is { } sessionId
                ? await live.Sessions.AsNoTracking().SingleOrDefaultAsync(s => s.Id == sessionId, ct)
                : null;
            var now = time.GetUtcNow().UtcDateTime;
            await using (var db = DatabaseGate.Open(Path.Combine(Staging, Database)))
            {
                await db.Sessions.ExecuteDeleteAsync(ct);
                await db.SignInLinks.Where(l => l.UsedAt == null).ExecuteDeleteAsync(ct);
                await db.Invites.Where(i => i.UsedAt == null && i.RevokedAt == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(i => i.RevokedAt, now), ct);
                if (session is not null)
                {
                    db.Sessions.Add(session);
                    await db.SaveChangesAsync(ct);
                }
            }

            // Named now, so that a start cut off halfway goes on with the same name.
            await File.WriteAllTextAsync(Path.Combine(Staging, About),
                JsonSerializer.Serialize(new Confirmed(id, gate.NameForReplaced())), ct);
            var needed = (await AssetFiles.NamedByAsync(Path.Combine(Staging, Database), ct)).Select(f => (f.JourneyId, f.AssetId));
            Directory.Move(Staging, Ready);
            staged = null;
            expiry?.Dispose();
            // Files deleted while it waited go now, as the next start knows nothing of them, but for those the backup needs.
            store.Kept = store.Kept.Concat(needed).ToHashSet();
            held?.Dispose();
            held = null;
            log.LogWarning("{Person} is putting a backup of version {Version} back. Lapillos starts again to do it", me.Id, found.Preview.Version);
        }
        finally
        {
            one.Release();
        }
    }

    /// <summary>
    /// When the server starts, before anything opens the database: moves a confirmed backup into place. Each step is done
    /// again safely if the last start was cut off. One that can't be moved is dropped, and the database is as it was.
    /// </summary>
    public async Task FinishAsync(CancellationToken ct)
    {
        Delete(Staging);
        string about = Path.Combine(Ready, About);
        if (!File.Exists(about))
        {
            // Its last step was to delete itself.
            Delete(Ready);
            Delete(store.Unpacked);
            return;
        }

        Confirmed confirmed;
        try
        {
            confirmed = JsonSerializer.Deserialize<Confirmed>(await File.ReadAllTextAsync(about, ct))!;
        }
        // With the database moved aside already, starting would make an empty one: the error stops the server instead.
        catch (JsonException e) when (File.Exists(file.Path))
        {
            log.LogError(e, "The backup to put back wasn't whole on the disk, so the database is as it was");
            Delete(Ready);
            Delete(store.Unpacked);
            return;
        }

        string kept = Path.Combine(Path.GetDirectoryName(file.Path)!, confirmed.KeptAs);
        string database = Path.Combine(Ready, Database);
        try
        {
            // Files are only added: none changes once written, and the database being replaced still needs its own.
            foreach (string asset in Directory.Exists(store.Unpacked) ? Directory.GetFiles(store.Unpacked, "*", SearchOption.AllDirectories) : [])
            {
                store.Take(asset, Guid.ParseExact(Path.GetFileName(Path.GetDirectoryName(asset)!), "N"),
                    Guid.ParseExact(Path.GetFileName(asset), "N"));
            }

            if (File.Exists(database))
            {
                await WhenLetGoAsync(() => DatabaseGate.MoveParts(file.Path, kept), ct);
                File.Move(database, file.Path);
            }

            gate.Restored = new(confirmed.Id, Done: true);
            log.LogWarning("Put a backup back. The database it replaced is kept as {Kept}", confirmed.KeptAs);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (!File.Exists(file.Path))
            {
                DatabaseGate.MoveParts(kept, file.Path);
            }

            gate.Restored = new(confirmed.Id, Done: false);
            log.LogError(e, "The backup couldn't be put back. The database is as it was");
        }

        File.Delete(about);
        Delete(Ready);
        Delete(store.Unpacked);
    }

    /// <summary>Text still being written when the server stopped may hold the database open for a moment, on Windows.</summary>
    private static async Task WhenLetGoAsync(Action move, CancellationToken ct)
    {
        for (int tries = 1; tries < 20; tries++)
        {
            SqliteConnection.ClearAllPools();
            try
            {
                move();
                return;
            }
            catch (IOException)
            {
                await Task.Delay(250, ct);
            }
        }

        move();
    }

    /// <summary>Unpacks a backup into <see cref="Staging"/>, whichever kind its first bytes say it is.</summary>
    /// <returns>The SHA-256 of each Asset file in it, by its path.</returns>
    private async Task<IReadOnlyDictionary<string, string>> UnpackAsync(string backup, CancellationToken ct)
    {
        string database = Path.Combine(Staging, Database);
        await using var stream = File.OpenRead(backup);
        byte[] start = new byte[262];
        int read = await stream.ReadAtLeastAsync(start, start.Length, throwOnEndOfStream: false, ct);
        stream.Position = 0;
        if (start.AsSpan(0, read).StartsWith("SQLite format 3\0"u8))
        {
            await WriteAsync(stream, database, ct);
        }
        else if (start.AsSpan(0, read).StartsWith((ReadOnlySpan<byte>)[0x1f, 0x8b]))
        {
            await DecompressAsync(stream, database, ct);
        }
        else if (start.AsSpan(0, read).EndsWith("ustar"u8))
        {
            return await UnpackTarAsync(stream, database, ct);
        }
        else
        {
            throw new InvalidDataException("Neither a database, a compressed one nor a tar.");
        }

        return NoFiles;
    }

    /// <summary>Unpacks only what <see cref="BackupArchive"/> puts in one, and checks each file against its list.</summary>
    private async Task<IReadOnlyDictionary<string, string>> UnpackTarAsync(Stream stream, string database, CancellationToken ct)
    {
        await using var tar = new TarReader(stream);
        byte[]? list = null;
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.Ordinal);
        while (await tar.GetNextEntryAsync(cancellationToken: ct) is { } entry)
        {
            if (entry.EntryType is not TarEntryType.RegularFile)
            {
                throw new InvalidDataException("The backup holds something that isn't a file.");
            }

            if (!names.Add(entry.Name))
            {
                throw new InvalidDataException("The backup holds a file twice.");
            }

            // An empty file has no stream.
            var content = entry.DataStream ?? Stream.Null;
            if (entry.Name == "lapillos.db.gz")
            {
                await DecompressAsync(content, database, ct);
            }
            else if (entry.Name == "assets.sha256" && list is null && entry.Length <= 64 * 1024 * 1024)
            {
                using var read = new MemoryStream();
                await content.CopyToAsync(read, ct);
                list = read.ToArray();
            }
            else if (AssetEntry().Match(entry.Name) is { Success: true } asset && entry.Length <= AssetLimits.MaxBytes)
            {
                string folder = Path.Combine(store.Unpacked, asset.Groups[1].Value);
                MakeFolder(folder);
                string path = Path.Combine(folder, asset.Groups[2].Value);
                await WriteAsync(content, path, ct);
                await using var written = File.OpenRead(path);
                hashes.Add($"{asset.Groups[1].Value}/{asset.Groups[2].Value}",
                    Convert.ToHexStringLower(await System.Security.Cryptography.SHA256.HashDataAsync(written, ct)));
            }
            else
            {
                throw new InvalidDataException("The backup holds something a backup from the app doesn't.");
            }
        }

        // The list names every file in the backup, each with the hash its bytes must have.
        // Its length is checked first, as splitting one of many short lines would take far more memory than the list.
        string listed = System.Text.Encoding.UTF8.GetString(list ?? throw new InvalidDataException("The backup has no list of its files."));
        if (listed.Length != hashes.Sum(h => h.Value.Length + h.Key.Length + 3) || !listed.Split('\n', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal)
            .SequenceEqual(hashes.Select(h => $"{h.Value}  {h.Key}").Order(StringComparer.Ordinal), StringComparer.Ordinal))
        {
            throw new InvalidDataException("The backup's files aren't those its list names.");
        }

        return hashes;
    }

    private static async Task DecompressAsync(Stream compressed, string to, CancellationToken ct)
    {
        await using var gzip = new GZipStream(compressed, CompressionMode.Decompress, leaveOpen: true);
        await WriteAsync(gzip, to, ct);
    }

    /// <summary>Writes a new file, a piece at a time, as long as the disk has room for it and more.</summary>
    private static async Task WriteAsync(Stream from, string to, CancellationToken ct)
    {
        var disk = new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(Path.GetFullPath(to))! : Path.GetDirectoryName(to)!);
        await using var file = new FileStream(to, DatabaseCopy.OwnerOnly(FileMode.CreateNew, FileAccess.Write));
        byte[] piece = new byte[1024 * 1024];
        int read;
        while ((read = await from.ReadAtLeastAsync(piece, piece.Length, throwOnEndOfStream: false, ct)) > 0)
        {
            if (disk.AvailableFreeSpace < LeaveFree + read)
            {
                throw new RestoreRefusedException(
                    "There isn't enough free disk space where Lapillos runs to unpack that backup, so nothing was changed.");
            }

            await file.WriteAsync(piece.AsMemory(0, read), ct);
        }
    }

    /// <summary>Checks the database in <see cref="Staging"/>, upgrades it to this build's version, and says what is in it.</summary>
    /// <param name="given">The SHA-256 of each Asset file that came with it, by its path.</param>
    private async Task<RestorePreview> CheckAsync(IReadOnlyDictionary<string, string> given, CurrentPerson me, CancellationToken ct)
    {
        string database = Path.Combine(Staging, Database);
        if (!File.Exists(database))
        {
            throw new InvalidDataException("The backup holds no database.");
        }

        await using (var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = database, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString()))
        {
            await connection.OpenAsync(ct);
            // Into one file, whatever it was, as its version is read from that file.
            await RunAsync(connection, "PRAGMA journal_mode = DELETE", ct);
            if (await RunAsync(connection, "PRAGMA quick_check", ct) is not "ok"
                || await RunAsync(connection, "PRAGMA foreign_key_check", ct) is not null)
            {
                throw new InvalidDataException("The database failed SQLite's check.");
            }
        }

        var found = DatabaseGate.Inspect(database);
        if (found.Empty || found.Version is not { } version || found.Problem is DatabaseProblem.Unstamped or DatabaseProblem.Unreadable)
        {
            throw new RestoreRefusedException("That database isn't one a version of Lapillos can be told from, so nothing was changed.");
        }

        if (version > DataVersion.Current)
        {
            throw new RestoreRefusedException(
                $"That backup is version {version}, made by a newer Lapillos than this one, which reads version {DataVersion.Current}. " +
                "Update Lapillos first, then put it back.");
        }

        if ((version < DataVersion.Current && !upgrades.CanUpgrade(version)) || DatabaseGate.CheckMigrations(database, version) is not null)
        {
            throw new RestoreRefusedException($"That backup is version {version}, from a build of Lapillos this one can't upgrade from.");
        }

        try
        {
            await upgrades.RunAsync(database, version, _ => { }, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "A backup of version {Version} couldn't be upgraded, so it wasn't put back", version);
            throw new RestoreRefusedException(
                $"That backup is version {version}, and upgrading it to version {DataVersion.Current} failed, so nothing was changed. " +
                "The server's log says why.", e);
        }

        int files = 0, came = 0, missing = 0;
        foreach (var asset in await AssetFiles.NamedByAsync(database, ct))
        {
            files++;
            if (given.TryGetValue(asset.Path, out string? hash))
            {
                came++;
                if (hash != asset.Sha256)
                {
                    throw new InvalidDataException("A file in the backup isn't the one its database names.");
                }
            }
            else if (!await store.IsWholeAsync(asset, ct))
            {
                missing++;
            }
        }

        if (came != given.Count)
        {
            throw new InvalidDataException("The backup holds files its database doesn't name.");
        }

        await using var db = DatabaseGate.Open(database);
        var people = await db.People.AsNoTracking().Where(p => p.RemovedAt == null).ToListAsync(ct);
        if (people.TrueForAll(p => p.Role != PersonRole.Admin))
        {
            throw new RestoreRefusedException("Nobody in that backup is an admin, so nobody could look after Lapillos. Nothing was changed.");
        }

        bool staysAdmin = signIn.Mode == SignInMode.None || people.Exists(p => p.Role == PersonRole.Admin
            && (signIn.Mode == SignInMode.Access ? p.Email == me.Email : p.Id == me.Id));
        if (!staysAdmin && !await CanAdminSignInAsync(db, ct))
        {
            throw new RestoreRefusedException(
                "No admin in that backup could sign in here. " + (signIn.Mode == SignInMode.Access
                    ? "Access:AllowedEmails names none of them. Add one there first"
                    : "None has a passkey that works here, and Lapillos can't send sign-in links by email. Set up email first") +
                ", or put back a backup in which you are an admin. Nothing was changed.");
        }

        return new(Guid.NewGuid(), version, await db.Journeys.CountAsync(ct), people.Count,
            await db.Journeys.MaxAsync(j => (DateTime?)j.UpdatedAt, ct), files, missing, staysAdmin, signIn.Mode == SignInMode.Links);
    }

    /// <summary>Whether an admin has a way in with every session ended. With no email for any, the next start prints a setup link.</summary>
    private async Task<bool> CanAdminSignInAsync(LapillosDb db, CancellationToken ct)
    {
        var admins = db.People.Where(p => p.RemovedAt == null && p.Role == PersonRole.Admin);
        var emails = await admins.Where(p => p.Email != null).Select(p => p.Email!).ToListAsync(ct);
        if (emails.Count == 0)
        {
            return true;
        }

        if (signIn.Mode == SignInMode.Access)
        {
            return access.Emails.Count == 0 || emails.Exists(access.Emails.Contains);
        }

        return email.Enabled || (Passkeys.Usable(signIn)
            && (await db.Passkeys.AsNoTracking().Where(k => admins.Any(p => p.Id == k.PersonId)).ToListAsync(ct))
                .Exists(k => Passkeys.IsFor(signIn, k)));
    }

    private static async Task<object?> RunAsync(SqliteConnection connection, string pragma, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
#pragma warning disable CA2100 // SQL written in the code: nothing from outside.
        command.CommandText = pragma;
#pragma warning restore CA2100
        return await command.ExecuteScalarAsync(ct);
    }

    /// <summary>Readable by the server's own user only, as the database is.</summary>
    private static void MakeFolder(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path);
        }
        else
        {
            Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>Drops the backup being checked or waiting, if there is one.</summary>
    private void DropStaged()
    {
        staged = null;
        expiry?.Dispose();
        Delete(Staging);
        Delete(store.Unpacked);
        held?.Dispose();
        held = null;
    }

    private static void Delete(string folder)
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}

/// <summary>Putting a backup back, for admins: check one, see what is in it, and confirm.</summary>
public static class DatabaseRestoreEndpoints
{
    /// <summary>The code a backup that can't be put back is refused with. Its message says why.</summary>
    public const string Refused = "restoreRefused";

    /// <summary>The name of a database to put back, from the list of those restores replaced.</summary>
    public record ReplacedRequest(string? Name);

    public static void MapRestore(this IEndpointRouteBuilder app)
    {
        var restore = app.MapGroup("/api/admin/database/restore").AdminOnly();
        restore.MapGet("", (DatabaseGate gate) => gate.ReplacedByRestores());
        // The file itself is the body. It may be as large as the disk has room for.
        restore.MapPost("", (HttpContext http, DatabaseRestore restore, CurrentPerson me, CancellationToken ct) =>
            AnswerAsync(async () => Results.Ok(await restore.StageAsync(http.Request.Body, me, ct))))
            .WithMetadata(new DisableRequestSizeLimitAttribute());
        restore.MapPost("replaced", (ReplacedRequest request, DatabaseRestore restore, CurrentPerson me, CancellationToken ct) =>
            AnswerAsync(async () => Results.Ok(await restore.StageReplacedAsync(request.Name ?? "", me, ct))));
        restore.MapDelete("{id:guid}", async (Guid id, DatabaseRestore restore, CurrentPerson me) =>
        {
            await restore.DiscardAsync(id, me.Id, CancellationToken.None);
            return Results.NoContent();
        });
        restore.MapPost("{id:guid}", (Guid id, DatabaseRestore restore, ServerRestart restart, CurrentPerson me, LapillosDb db, HttpContext http) =>
            AnswerAsync(async () =>
            {
                // Not given up when the browser goes: once begun, it is finished.
                await restore.ConfirmAsync(id, me, db, CancellationToken.None);
                http.Response.OnCompleted(() =>
                {
                    restart.Ask();
                    return Task.CompletedTask;
                });
                return Results.Accepted();
            }));
    }

    private static async Task<IResult> AnswerAsync(Func<Task<IResult>> answer)
    {
        try
        {
            return await answer();
        }
        catch (RestoreRefusedException e)
        {
            return SignIn.Problem(StatusCodes.Status422UnprocessableEntity, Refused, e.Message);
        }
    }
}
