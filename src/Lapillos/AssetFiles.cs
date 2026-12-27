using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>An Asset's file, as its row in the database names it: where it is, and what its bytes must be.</summary>
/// <param name="Sha256">The SHA-256 of its bytes, in lower-case hex.</param>
public sealed record AssetFileName(Guid JourneyId, Guid AssetId, long Size, string Sha256)
{
    /// <summary>Its path in the Asset folder, and in a backup's, with <c>/</c> on every system.</summary>
    public string Path => string.Create(CultureInfo.InvariantCulture, $"{JourneyId:N}/{AssetId:N}");
}

/// <summary>Which files a database's Assets need, and the list of them a backup carries.</summary>
public static partial class AssetFiles
{
    /// <summary>
    /// The file of every image and PDF the database in <paramref name="database"/> holds a row for. A Diagram and a Map are
    /// whole in their rows, and have none (<see cref="AssetKinds.HasFile"/>).
    /// </summary>
    public static async Task<IReadOnlyList<AssetFileName>> NamedByAsync(string database, CancellationToken ct)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = database,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        await connection.OpenAsync(ct);
        await using var command = connection.CreateCommand();
        // The kinds of AssetKinds.Defined, by the names the database keeps them by.
        command.CommandText = "SELECT JourneyId, Id, Size, Sha256 FROM JourneyAssets WHERE Kind NOT IN ('Diagram', 'Map') ORDER BY Id";
        await using var rows = await command.ExecuteReaderAsync(ct);
        var files = new List<AssetFileName>();
        while (await rows.ReadAsync(ct))
        {
            files.Add(new(rows.GetGuid(0), rows.GetGuid(1), rows.GetInt64(2), rows.GetString(3)));
        }

        return files;
    }

    /// <summary>
    /// The files, one on a line, as <c>sha256sum</c> writes them and checks them from inside the Asset folder: its SHA-256,
    /// two spaces and its path.
    /// </summary>
    public static byte[] List(IEnumerable<AssetFileName> files) =>
        Encoding.UTF8.GetBytes(string.Concat(files.Select(f => $"{f.Sha256}  {f.Path}\n")));

    [GeneratedRegex(@"\A(?:[0-9a-f]{64}  [0-9a-f]{32}/[0-9a-f]{32}\n)*\z", RegexOptions.NonBacktracking)]
    private static partial Regex WholeList();

    /// <summary>The SHA-256 of each file in a list <see cref="List"/> wrote.</summary>
    /// <exception cref="InvalidDataException">It isn't such a list, whole to its last line, so what it names isn't known.</exception>
    public static IReadOnlyList<string> HashesIn(byte[] list)
    {
        string text = Encoding.UTF8.GetString(list);
        return WholeList().IsMatch(text)
            ? [.. text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line[..64])]
            : throw new InvalidDataException("The list of a copy's Asset files isn't whole.");
    }
}

/// <summary>
/// When the server starts, checks that the file of every image and PDF in the database is on the disk, and says so when
/// some aren't, as after a database was put back without its files. With copies kept in a bucket, it gets them back from
/// there: that is how the files of a copy of the database from the bucket are put back (ADR 0025).
/// </summary>
/// <param name="bucket">The bucket copies are kept in, when they are on.</param>
public sealed class AssetFileCheck(
    AssetStore store, DatabaseFile database, DatabaseGate gate, BackupSettings settings, TimeProvider time,
    ILogger<AssetFileCheck> log, StorageBucket? bucket = null)
    : BackgroundService
{
    /// <summary>The most missing files named one by one in the log.</summary>
    private const int Named = 20;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        // A database the server holds isn't opened, and one started in its place has no Assets.
        while (!stop.IsCancellationRequested && !gate.IsHeld)
        {
            try
            {
                await RunAsync(stop);
                return;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                log.LogError(e, "The files of journeys' Assets couldn't all be checked or put back. It is tried again in {Wait}",
                    OffsiteBackup.RetryAfter);
            }

            try
            {
                await Task.Delay(OffsiteBackup.RetryAfter, time, stop);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>Finds the files that are missing, puts back those the bucket has, and says which are still missing.</summary>
    /// <returns>Those still missing.</returns>
    public async Task<IReadOnlyList<AssetFileName>> RunAsync(CancellationToken ct)
    {
        // An Asset deleted meanwhile loses its file afterwards, so that none is put back for good after its row has gone.
        using var held = store.HoldDeletes();
        var files = await AssetFiles.NamedByAsync(database.Path, ct);
        List<AssetFileName> missing = [.. files.Where(f => !store.Has(f.JourneyId, f.AssetId, f.Size))];
        if (missing.Count == 0)
        {
            return missing;
        }

        if (bucket is not null)
        {
            log.LogWarning("{Missing} of {All} Asset files aren't in {Folder}. Getting them from {Bucket}",
                missing.Count, files.Count, store.Folder, settings.Bucket);
            int before = missing.Count;
            missing = await GetAsync(bucket, missing, ct);
            log.LogInformation("Put back {Count} Asset files from {Bucket}", before - missing.Count, settings.Bucket);
            if (missing.Count == 0)
            {
                return missing;
            }
        }

        log.LogWarning(
            "{Missing} of {All} Asset files, in {Journeys} journeys, are missing or cut short in {Folder}{Bucket}. Their images and PDFs " +
            "can't be shown, and an export goes without them. If a database was put back without its files, put back a backup " +
            "that holds both: see docs/backups.md. Missing: {Files}{More}",
            missing.Count, files.Count, missing.Select(f => f.JourneyId).Distinct().Count(), store.Folder,
            bucket is null ? "" : ", and not in the bucket either", string.Join(", ", missing.Take(Named).Select(f => f.Path)),
            missing.Count > Named ? ", and more" : "");
        return missing;
    }

    private async Task<List<AssetFileName>> GetAsync(StorageBucket from, List<AssetFileName> missing, CancellationToken ct)
    {
        var still = new List<AssetFileName>();
        foreach (var file in missing)
        {
            if (await from.GetAsync(OffsiteBackup.AssetKey(settings, file.Sha256), ct) is { } bytes && AssetStore.Hash(bytes) == file.Sha256)
            {
                await store.SaveAsync(file.JourneyId, file.AssetId, bytes, ct);
            }
            else
            {
                still.Add(file);
            }
        }

        return still;
    }
}
