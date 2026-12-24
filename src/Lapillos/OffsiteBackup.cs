using System.Globalization;
using System.Text.RegularExpressions;

namespace Lapillos;

/// <summary>
/// Copies of the database and its journeys' Asset files kept off the computer it runs on, in S3-compatible storage such as Cloudflare R2. Set in the
/// section <c>Backup</c>. Off unless <c>Backup:Enabled</c> is true.
/// </summary>
public class BackupSettings
{
    public bool Enabled { get; set; }

    /// <summary>The storage's S3 address, such as <c>https://&lt;account id&gt;.r2.cloudflarestorage.com</c>.</summary>
    public string? Endpoint { get; set; }

    public string? Bucket { get; set; }

    /// <summary>The storage's region. R2 has only <c>auto</c>.</summary>
    public string Region { get; set; } = "auto";

    public string? AccessKeyId { get; set; }

    public string? SecretAccessKey { get; set; }

    /// <summary>Put before each copy's name, as a folder in the bucket.</summary>
    public string Prefix { get; set; } = "lapillos/";

    /// <summary>How often a copy is made.</summary>
    public TimeSpan Every { get; set; } = TimeSpan.FromDays(1);

    /// <summary>How many copies are kept. Older ones are deleted.</summary>
    public int Keep { get; set; } = 14;

    /// <summary>What stops the copies being made, when they are on.</summary>
    public IEnumerable<string> Problems()
    {
        if (!Enabled)
        {
            yield break;
        }

        if (string.IsNullOrWhiteSpace(Endpoint))
        {
            yield return "Backup:Endpoint is not set. It is the storage's S3 address, such as https://<account id>.r2.cloudflarestorage.com.";
        }
        else if (!Uri.TryCreate(Endpoint, UriKind.Absolute, out var endpoint) || endpoint.Scheme != Uri.UriSchemeHttps
            || endpoint.Query.Length > 0 || endpoint.UserInfo.Length > 0)
        {
            yield return $"Backup:Endpoint \"{Endpoint}\" is not an https address, such as https://<account id>.r2.cloudflarestorage.com.";
        }

        if (string.IsNullOrWhiteSpace(Bucket))
        {
            yield return "Backup:Bucket is not set. It is the name of the bucket to keep the copies in.";
        }

        if (string.IsNullOrWhiteSpace(Region))
        {
            yield return "Backup:Region is empty. For R2 it is auto.";
        }

        if (string.IsNullOrWhiteSpace(AccessKeyId))
        {
            yield return "Backup:AccessKeyId is not set. It comes with the storage's API token.";
        }

        if (string.IsNullOrWhiteSpace(SecretAccessKey))
        {
            yield return "Backup:SecretAccessKey is not set. It comes with the storage's API token.";
        }

        if (Every < TimeSpan.FromHours(1))
        {
            yield return $"Backup:Every is {Every}, less than an hour, as 01:00:00.";
        }

        if (Keep < 1)
        {
            yield return $"Backup:Keep is {Keep}. At least one copy has to be kept.";
        }
    }
}

/// <summary>
/// Makes a copy of the database once each <see cref="BackupSettings.Every"/>, puts it in the bucket with the Asset files it
/// names, and deletes all but the newest <see cref="BackupSettings.Keep"/>. The copy is made by <see cref="DatabaseCopy"/>, as
/// the backup an admin downloads is.
/// </summary>
/// <remarks>
/// An Asset's file goes in the bucket once, named for the SHA-256 of its bytes, however many copies need it (ADR 0025).
/// Each copy has a list of the files it needs beside it, by which a file no copy kept needs any more is found and deleted.
/// The copy of the database goes in last, so that one in the bucket always has its files there too.
/// </remarks>
public sealed partial class OffsiteBackup(
    BackupSettings settings, StorageBucket bucket, DatabaseCopy copy, AssetStore store, DatabaseGate gate, TimeProvider time,
    ILogger<OffsiteBackup> log)
    : BackgroundService
{
    /// <summary>The key, among the services, of what sends requests to the storage.</summary>
    public const string Storage = "backup-storage";

    /// <summary>How long a failed copy waits before it is tried again, at most.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromHours(1);

    /// <summary>How long after the server starts the first look at the bucket waits, so that starting isn't slowed.</summary>
    public static readonly TimeSpan FirstLookAfter = TimeSpan.FromMinutes(1);

    private const string CopyEnd = ".db.gz";
    private const string ListEnd = ".files.sha256";

    // Copies are named for when they were made, so that the newest sorts last: lapillos-20261213-045254Z.db.gz, and beside
    // each its list of files, lapillos-20261213-045254Z.files.sha256.
    [GeneratedRegex(@"^lapillos-(\d{8}-\d{6})Z(\.db\.gz|\.files\.sha256)$")]
    private static partial Regex CopyName();

    /// <summary>
    /// Where an Asset's file is in the bucket. In a folder of its own, which no rule of the storage's that deletes old copies
    /// by the start of their names, <c>lapillos/lapillos-</c>, reaches.
    /// </summary>
    public static string AssetKey(BackupSettings settings, string sha256) => $"{settings.Prefix}assets/{sha256}";

    [GeneratedRegex("^assets/[0-9a-f]{64}$")]
    private static partial Regex AssetName();

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        log.LogInformation("Copies of the database and Asset files are kept in {Bucket} at {Endpoint}, every {Every}, the newest {Keep}",
            settings.Bucket, settings.Endpoint, settings.Every, settings.Keep);
        var wait = FirstLookAfter;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(wait, time, stop);
                wait = await RunAsync(stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                wait = settings.Every < RetryAfter ? settings.Every : RetryAfter;
                log.LogError(e, "The database couldn't be copied to {Bucket}. It is tried again in {Wait}", settings.Bucket, wait);
            }
        }
    }

    /// <summary>
    /// Makes a copy if the newest in the bucket is due for another, and deletes the copies no longer kept.
    /// </summary>
    /// <returns>How long until the next copy is due.</returns>
    public async Task<TimeSpan> RunAsync(CancellationToken ct)
    {
        var inBucket = await bucket.ListAsync(settings.Prefix, ct);
        var copies = CopiesIn(inBucket);
        var now = time.GetUtcNow();
        // Counted from the newest copy in the bucket, rather than from when the server started, so that a server
        // restarted often doesn't make a copy each time.
        if (copies.LastOrDefault(c => c.End == CopyEnd) is { } newest && newest.MadeAt + settings.Every - now is { Ticks: > 0 } left)
        {
            return left;
        }
        // A database the server holds isn't opened, even to copy it: it is as it was when the copies before were made.
        if (gate.IsHeld)
        {
            log.LogInformation("No copy of the database is made while Lapillos waits for it to be deleted or renamed");
            return RetryAfter;
        }

        var files = inBucket.Where(f => AssetName().IsMatch(f.Key[settings.Prefix.Length..])).ToDictionary(f => f.Key, f => f.Size);
        var needed = await BackUpAsync(files, ct);
        try
        {
            await DeleteOldAsync(copies, [.. files.Keys.Except(needed)], ct);
        }
        catch (Exception e) when (e is HttpRequestException or InvalidDataException)
        {
            // The copy was made, so this is not a failure to copy: it is said, and tried again next time.
            log.LogWarning("Old copies, or files only they need, couldn't all be deleted from {Bucket}: {Reason}", settings.Bucket, e.Message);
        }

        return settings.Every;
    }

    /// <summary>
    /// Makes a copy now and puts it in the bucket: first the Asset files it needs that aren't there yet, then the list of
    /// them, then the database. Cut off at any point, it leaves the copies before it whole, and what was put isn't put again.
    /// </summary>
    /// <param name="there">The Asset files in the bucket, by key, with their sizes.</param>
    /// <returns>The keys of the Asset files the copy needs.</returns>
    private async Task<HashSet<string>> BackUpAsync(Dictionary<string, long> there, CancellationToken ct)
    {
        var folder = copy.NewFolder();
        // Files deleted from now on wait, so that every file the copy of the database names can still be read.
        using var held = store.HoldDeletes();
        try
        {
            string compressed = Path.Combine(folder.FullName, "lapillos.db.gz");
            var files = await copy.MakeAsync(compressed, ct);
            string name = settings.Prefix + $"lapillos-{time.GetUtcNow():yyyyMMdd-HHmmss}Z";

            var needed = new HashSet<string>(StringComparer.Ordinal);
            var kept = new List<AssetFileName>();
            int put = 0;
            foreach (var file in files)
            {
                string key = AssetKey(settings, file.Sha256);
                if (!needed.Contains(key) && !(there.TryGetValue(key, out long size) && size == file.Size))
                {
                    if (!await store.IsWholeAsync(file, ct))
                    {
                        continue;
                    }

                    await bucket.PutAsync(key, store.PathOf(file.JourneyId, file.AssetId), "application/octet-stream", ct);
                    put++;
                }

                needed.Add(key);
                kept.Add(file);
            }

            string list = Path.Combine(folder.FullName, "files.sha256");
            await File.WriteAllBytesAsync(list, AssetFiles.List(kept), ct);
            await bucket.PutAsync(name + ListEnd, list, "text/plain", ct);
            await bucket.PutAsync(name + CopyEnd, compressed, "application/gzip", ct);
            log.LogInformation(
                "Copied the database to {Bucket}/{Key}: {Size:N0} bytes, with {Files} Asset files, {New} of them new to the bucket",
                settings.Bucket, name + CopyEnd, new FileInfo(compressed).Length, kept.Count, put);
            if (kept.Count < files.Count)
            {
                log.LogWarning("The copy {Key} is without {Missing} Asset files, which are missing or damaged in {Folder}: {Paths}",
                    name + CopyEnd, files.Count - kept.Count, store.Folder, string.Join(", ", files.Except(kept).Take(20).Select(f => f.Path)));
            }

            return needed;
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private sealed record InBucket(string Key, DateTimeOffset MadeAt, string End);

    /// <summary>The copies and their lists, oldest first. Only what this makes: anything else in the folder is left alone.</summary>
    private List<InBucket> CopiesIn(IReadOnlyList<StoredFile> files) =>
        [.. files
            .Select(f => (f.Key, Match: CopyName().Match(f.Key[settings.Prefix.Length..])))
            .Where(f => f.Match.Success)
            .Select(f => new InBucket(f.Key, DateTimeOffset.ParseExact(
                f.Match.Groups[1].Value, "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal), f.Match.Groups[2].Value))
            .OrderBy(f => f.MadeAt)];

    /// <summary>
    /// Deletes the copies past the newest <see cref="BackupSettings.Keep"/>, with their lists, then the Asset files no copy
    /// that is left needs.
    /// </summary>
    /// <param name="before">What was in the bucket before the copy just made, which counts as one kept.</param>
    /// <param name="unneeded">The Asset files in the bucket that the copy just made doesn't need.</param>
    private async Task DeleteOldAsync(List<InBucket> before, IReadOnlyList<string> unneeded, CancellationToken ct)
    {
        var kept = before.Where(c => c.End == CopyEnd).TakeLast(settings.Keep - 1).ToList();
        // A list left by a copy that was cut off goes once it is older than every copy kept.
        var old = before.Where(c => kept.Count == 0 || c.MadeAt < kept[0].MadeAt).ToList();
        // The database first, so that a copy is never left without its list, which would take its files for unneeded.
        foreach (var gone in old.OrderBy(c => c.MadeAt).ThenBy(c => c.End, StringComparer.Ordinal))
        {
            await bucket.DeleteAsync(gone.Key, ct);
        }

        if (unneeded.Count == 0)
        {
            return;
        }

        var needed = new HashSet<string>(StringComparer.Ordinal);
        var lists = before.Where(c => c.End == ListEnd).Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        foreach (string list in kept.Select(c => c.Key[..^CopyEnd.Length] + ListEnd))
        {
            // As for a copy made before copies had lists: what it needs isn't known, so nothing goes until the copy does.
            if (!lists.Contains(list))
            {
                log.LogInformation("No Asset files are deleted from {Bucket} while a copy kept there has no list of its files, {List}",
                    settings.Bucket, list);
                return;
            }

            byte[] files = await bucket.GetAsync(list, ct)
                ?? throw new InvalidDataException($"{list} was there, and can't be read now.");
            needed.UnionWith(AssetFiles.HashesIn(files).Select(sha256 => AssetKey(settings, sha256)));
        }

        foreach (string key in unneeded.Where(key => !needed.Contains(key)))
        {
            await bucket.DeleteAsync(key, ct);
        }
    }
}

/// <summary>Where the database is.</summary>
public record DatabaseFile(string Path);

public static class OffsiteBackupServices
{
    public static BackupSettings BackupSettings(this IConfiguration config) =>
        config.GetSection("Backup").Get<BackupSettings>() ?? new();

    public static IServiceCollection AddOffsiteBackup(this IServiceCollection services, BackupSettings settings)
    {
        services.AddSingleton(settings);
        if (!settings.Enabled)
        {
            return services;
        }

        services.AddKeyedSingleton<HttpMessageHandler>(OffsiteBackup.Storage, (_, _) => new SocketsHttpHandler { AllowAutoRedirect = false });
        services.AddSingleton(s => new StorageBucket(
            new HttpClient(s.GetRequiredKeyedService<HttpMessageHandler>(OffsiteBackup.Storage), disposeHandler: false)
            {
                Timeout = TimeSpan.FromMinutes(10),
            },
            new Uri(settings.Endpoint!), settings.Bucket!, settings.Region, settings.AccessKeyId!, settings.SecretAccessKey!,
            s.GetRequiredService<TimeProvider>()));
        services.AddSingleton<OffsiteBackup>();
        return services.AddHostedService(s => s.GetRequiredService<OffsiteBackup>());
    }
}
