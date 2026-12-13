using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;

using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>
/// Copies of the database kept off the computer it runs on, in S3-compatible storage such as Cloudflare R2. Set in the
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
/// Makes a copy of the database once each <see cref="BackupSettings.Every"/>, puts it in the bucket, and deletes all
/// but the newest <see cref="BackupSettings.Keep"/>. The copy is made with SQLite's <c>VACUUM INTO</c>, which writes the
/// database as it stood at one moment while the server goes on writing, and is compressed with gzip.
/// </summary>
public sealed partial class OffsiteBackup(
    BackupSettings settings, StorageBucket bucket, DatabaseFile database, DatabaseGate gate, TimeProvider time,
    ILogger<OffsiteBackup> log)
    : BackgroundService
{
    /// <summary>The key, among the services, of what sends requests to the storage.</summary>
    public const string Storage = "backup-storage";

    /// <summary>How long a failed copy waits before it is tried again, at most.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromHours(1);

    /// <summary>How long after the server starts the first look at the bucket waits, so that starting isn't slowed.</summary>
    public static readonly TimeSpan FirstLookAfter = TimeSpan.FromMinutes(1);

    // Copies are named for when they were made, so that the newest sorts last: lapillos-20261213-045254Z.db.gz.
    [GeneratedRegex(@"^lapillos-(\d{8}-\d{6})Z\.db\.gz$")]
    private static partial Regex CopyName();

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        log.LogInformation("Copies of the database are kept in {Bucket} at {Endpoint}, every {Every}, the newest {Keep}",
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
        var copies = await CopiesAsync(ct);
        var now = time.GetUtcNow();
        // Counted from the newest copy in the bucket, rather than from when the server started, so that a server
        // restarted often doesn't make a copy each time.
        if (copies.Count > 0 && copies[^1].MadeAt + settings.Every - now is { Ticks: > 0 } left)
        {
            return left;
        }
        // A database the server holds isn't opened, even to copy it: it is as it was when the copies before were made.
        if (gate.IsHeld)
        {
            log.LogInformation("No copy of the database is made while Lapillos waits for it to be deleted or renamed");
            return RetryAfter;
        }

        string made = await BackUpAsync(ct);
        await DeleteOldAsync([.. copies.Select(c => c.Key), made], ct);
        return settings.Every;
    }

    /// <summary>Makes a copy now and puts it in the bucket.</summary>
    /// <returns>The copy's key.</returns>
    public async Task<string> BackUpAsync(CancellationToken ct)
    {
        var folder = Directory.CreateTempSubdirectory("lapillos-backup-");
        try
        {
            string snapshot = Path.Combine(folder.FullName, "lapillos.db");
            await SnapshotAsync(snapshot, ct);
            await CheckAsync(snapshot, ct);

            string compressed = snapshot + ".gz";
            await using (var source = File.OpenRead(snapshot))
            await using (var target = File.Create(compressed))
            await using (var gzip = new GZipStream(target, CompressionLevel.SmallestSize))
            {
                await source.CopyToAsync(gzip, ct);
            }

            string key = settings.Prefix + $"lapillos-{time.GetUtcNow():yyyyMMdd-HHmmss}Z.db.gz";
            await bucket.PutAsync(key, compressed, "application/gzip", ct);
            log.LogInformation("Copied the database to {Bucket}/{Key}: {Size:N0} bytes", settings.Bucket, key, new FileInfo(compressed).Length);
            return key;
        }
        finally
        {
            folder.Delete(recursive: true);
        }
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

    /// <summary>A copy that SQLite doesn't read back whole is not put in the bucket.</summary>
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
            throw new InvalidOperationException("The copy of the database failed SQLite's check.");
        }
    }

    private async Task<List<(string Key, DateTimeOffset MadeAt)>> CopiesAsync(CancellationToken ct) =>
        [.. (await bucket.ListAsync(settings.Prefix, ct))
            .Select(f => (f.Key, Match: CopyName().Match(f.Key[settings.Prefix.Length..])))
            // Only the copies this makes: anything else in the folder is left alone.
            .Where(f => f.Match.Success)
            .Select(f => (f.Key, MadeAt: DateTimeOffset.ParseExact(
                f.Match.Groups[1].Value, "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal)))
            .OrderBy(f => f.MadeAt)];

    private async Task DeleteOldAsync(IReadOnlyList<string> keys, CancellationToken ct)
    {
        foreach (string? old in keys.Distinct().Order(StringComparer.Ordinal).SkipLast(settings.Keep))
        {
            try
            {
                await bucket.DeleteAsync(old, ct);
            }
            catch (HttpRequestException e)
            {
                // The copy was made, so this is not a failure to copy: it is said, and tried again next time.
                log.LogWarning("An old copy, {Key}, couldn't be deleted from {Bucket}: {Reason}", old, settings.Bucket, e.Message);
            }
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
