using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Lapillos.Tests;

/// <summary>
/// The backup an admin downloads from the running app: a compressed copy of the database, checked by SQLite, in one file with
/// the files of its Assets (<see cref="AssetBackupTests"/>), that the server puts back when it is left in the database's
/// folder as <c>restore.tar</c>.
/// </summary>
public sealed partial class DatabaseBackupTests : IAsyncDisposable
{
    private const string Backup = "/api/admin/database/backup";
    private const string Links = "http://127.0.0.1";

    // Each test's own folder for the copies being made, so that what is left behind is this test's alone.
    private readonly string work = Directory.CreateTempSubdirectory("lapillos-backup-tests-").FullName;
    private readonly LogRecorder logs = new();
    private readonly List<RunningApp> apps = [];
    private readonly List<HttpClient> clients = [];
    private readonly List<string> files = [];

    public async ValueTask DisposeAsync()
    {
        foreach (var client in clients)
        {
            client.Dispose();
        }

        foreach (var app in apps)
        {
            await app.DisposeAsync();
        }

        SqliteConnection.ClearAllPools();
        foreach (string file in files.SelectMany(f => new[] { f, f + "-wal", f + "-shm", Path.ChangeExtension(f, ".model-choice.json") }))
        {
            File.Delete(file);
        }

        Directory.Delete(work, recursive: true);
    }

    [GeneratedRegex(@"^lapillos-[0-9a-f-]+-v(\d+)-(\d{8}-\d{6})Z\.tar$")]
    private static partial Regex BackupName();

    [Fact]
    public async Task An_admin_downloads_the_whole_database_compressed_and_named_for_its_version_and_when_it_was_made()
    {
        var app = await StartAsync();
        Assert.Equal(HttpStatusCode.OK, (await app.Client.PostAsJsonAsync("/api/journeys", new { concept = "Lava" })).StatusCode);
        var before = DateTimeOffset.UtcNow.AddSeconds(-1);

        using var response = await app.Client.GetAsync(Backup);
        byte[] backup = await response.Content.ReadAsByteArrayAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/x-tar", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var name = BackupName().Match(response.Content.Headers.ContentDisposition?.FileNameStar ?? "");
        Assert.True(name.Success, response.Content.Headers.ContentDisposition?.ToString());
        Assert.Equal(DataVersion.Current.ToString(System.Globalization.CultureInfo.InvariantCulture), name.Groups[1].Value);
        var madeAt = DateTimeOffset.ParseExact(name.Groups[2].Value, "yyyyMMdd-HHmmss",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal);
        Assert.InRange(madeAt, before, DateTimeOffset.UtcNow);

        string database = await DecompressAsync(backup);
        Assert.Equal("ok", await ReadAsync(database, "PRAGMA integrity_check"));
        Assert.Equal((long)DataVersion.Current, await ReadAsync(database, "PRAGMA user_version"));
        Assert.Equal(1L, await ReadAsync(database, "SELECT COUNT(*) FROM Journeys"));
    }

    [Fact]
    public async Task Nothing_made_for_a_download_is_left_once_it_has_been_sent()
    {
        var app = await StartAsync();

        using (var response = await app.Client.GetAsync(Backup))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            await response.Content.ReadAsByteArrayAsync();
        }

        await LeftNothingAsync();
    }

    [Fact]
    public async Task Nothing_made_for_a_download_is_left_when_the_download_is_cancelled()
    {
        var app = await StartAsync();
        // A database of some size, so that the download is still going when it is cancelled.
        await using (var connection = new SqliteConnection($"Data Source={app.Services.GetRequiredService<DatabaseFile>().Path}"))
        {
            await connection.OpenAsync();
            await using var fill = connection.CreateCommand();
            fill.CommandText = "CREATE TABLE Filler (Data BLOB); " +
                "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 400) " +
                "INSERT INTO Filler SELECT randomblob(65536) FROM n";
            await fill.ExecuteNonQueryAsync();
        }

        using (var response = await app.Client.GetAsync(Backup, HttpCompletionOption.ResponseHeadersRead))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            await using var body = await response.Content.ReadAsStreamAsync();
            await body.ReadExactlyAsync(new byte[1024]);
        }

        await LeftNothingAsync();
    }

    [Fact]
    public async Task A_backup_that_cant_be_made_says_what_to_do_and_leaves_nothing()
    {
        // Where the copy would be made is a file, so no folder can be made in it, as when the disk can't be written.
        string notAFolder = Path.Combine(work, "not-a-folder");
        await File.WriteAllTextAsync(notAFolder, "");
        var app = await StartAsync(s => s.Replace(ServiceDescriptor.Singleton(p => new DatabaseCopy(
            p.GetRequiredService<DatabaseFile>(), p.GetRequiredService<DatabaseGate>(), notAFolder))));

        using var response = await app.Client.GetAsync(Backup);
        var said = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(DatabaseBackup.Failed, said.GetProperty("code").GetString());
        Assert.Contains("free disk space", said.GetProperty("message").GetString());
        Assert.Equal([notAFolder], Directory.GetFileSystemEntries(work));
    }

    [Fact]
    public async Task What_a_server_that_was_killed_left_is_deleted_a_day_later()
    {
        var app = await StartAsync();
        string old = Path.Combine(work, $"lapillos-copy-{Guid.NewGuid():N}");
        string oldDownload = Path.Combine(work, $"lapillos-download-{Guid.NewGuid():N}.tar");
        string recent = Path.Combine(work, $"lapillos-copy-{Guid.NewGuid():N}");
        string other = Path.Combine(work, "lapillos-copy-of-mine");
        Directory.CreateDirectory(old);
        await File.WriteAllTextAsync(Path.Combine(old, "lapillos.db"), "left");
        await File.WriteAllTextAsync(oldDownload, "left");
        Directory.CreateDirectory(recent);
        Directory.CreateDirectory(other);
        foreach (string path in new[] { old, oldDownload, other })
        {
            Directory.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-2));
        }

        app.Services.GetRequiredService<DatabaseCopy>().NewFolder().Delete();

        Assert.Equal(new[] { recent, other }.Order(), Directory.GetFileSystemEntries(work).Order());
        Directory.Delete(recent);
        Directory.Delete(other);
    }

    [Fact]
    public async Task A_backup_is_readable_by_the_servers_user_only()
    {
        // Windows has no Unix file modes.
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var app = await StartAsync();
        string made = Path.Combine(work, "backup.tar");

        await app.Services.GetRequiredService<BackupArchive>().MakeAsync(made, CancellationToken.None);

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(made));
        File.Delete(made);
    }

    [Fact]
    public async Task Only_an_admin_downloads_a_backup()
    {
        var app = await StartAsync(null, "--SignIn:Mode", "Links", "--SignIn:PublicUrl", Links);
        var admin = app.Client;
        string token = logs.Newest("SetupLink")!.Split('#')[1];
        await PostJsonAsync(admin, "/api/invites/accept", new { token, name = "Ada", email = "ada@example.com" });
        var made = await PostJsonAsync(admin, "/api/admin/invites", new { role = "reader" });
        var reader = NewClient(app);
        await PostJsonAsync(reader, "/api/invites/accept",
            new { token = made.GetProperty("link").GetString()!.Split('#')[1], name = "Bea", email = "bea@example.com" });
        var nobody = NewClient(app);

        using var byReader = await reader.GetAsync(Backup);
        using var byNobody = await nobody.GetAsync(Backup);
        using var byAdmin = await admin.GetAsync(Backup);

        Assert.Equal(HttpStatusCode.Forbidden, byReader.StatusCode);
        Assert.Equal("adminOnly", (await byReader.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, byNobody.StatusCode);
        Assert.Equal(HttpStatusCode.OK, byAdmin.StatusCode);
        Assert.Equal("application/x-tar", byAdmin.Content.Headers.ContentType?.MediaType);
        await LeftNothingAsync();
    }

    [Fact]
    public async Task A_held_database_isnt_backed_up_here()
    {
        string held = Path.Combine(Path.GetTempPath(), $"lapillos-held-{Guid.NewGuid()}.db");
        files.Add(held);
        await using (var connection = new SqliteConnection($"Data Source={held};Pooling=false"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE Journeys (Id TEXT)";
            await command.ExecuteNonQueryAsync();
        }
        var app = await StartAsync(null, "--Database:Path", held);

        using var response = await app.Client.GetAsync(Backup);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.NotEqual("application/x-tar", response.Content.Headers.ContentType?.MediaType);
        Assert.Empty(Directory.GetFileSystemEntries(work));
    }

    [Fact]
    public async Task A_backup_made_while_journeys_are_being_written_is_whole_and_starts_a_server_of_its_own()
    {
        var app = await StartAsync();
        using var writing = new CancellationTokenSource();
        int started = 0;
        var writer = Task.Run(async () =>
        {
            while (!writing.IsCancellationRequested)
            {
                var response = await app.Client.PostAsJsonAsync("/api/journeys", new { concept = $"Lava {started}" }, CancellationToken.None);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Interlocked.Increment(ref started);
            }
        });
        // A writer that fails is awaited, so that its failure is reported rather than waited on.
        while (Volatile.Read(ref started) < 3 && !writer.IsCompleted)
        {
            await Task.Delay(10);
        }

        if (writer.IsCompleted)
        {
            await writer;
        }

        var backups = new List<byte[]>();
        for (int i = 0; i < 3; i++)
        {
            using var response = await app.Client.GetAsync(Backup);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            backups.Add(await response.Content.ReadAsByteArrayAsync());
        }
        await writing.CancelAsync();
        await writer;

        long counted = 0;
        foreach (byte[] backup in backups)
        {
            string database = await DecompressAsync(backup);
            Assert.Equal("ok", await ReadAsync(database, "PRAGMA integrity_check"));
            long journeys = (long)(await ReadAsync(database, "SELECT COUNT(*) FROM Journeys"))!;
            Assert.InRange(journeys, Math.Max(counted, 3), Volatile.Read(ref started));
            counted = journeys;
        }

        // Put back as the server's start does with restore.tar: the database in it, decompressed, as the database.
        string restored = await DecompressAsync(backups[^1]);
        var fromBackup = await StartAsync(null, "--Database:Path", restored);
        var listed = await fromBackup.Client.GetFromJsonAsync<JsonElement>("/api/journeys");
        Assert.Equal(counted, listed.GetProperty("total").GetInt32());
        using var again = await fromBackup.Client.GetAsync(Backup);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
    }

    private async Task<RunningApp> StartAsync(Action<IServiceCollection>? services = null, params string[] settings)
    {
        var app = await RunningApp.StartAsync(
            s =>
            {
                s.AddSingleton<ILoggerProvider>(logs);
                s.Replace(ServiceDescriptor.Singleton(p => new DatabaseCopy(
                    p.GetRequiredService<DatabaseFile>(), p.GetRequiredService<DatabaseGate>(), work)));
                services?.Invoke(s);
            },
            settings);
        apps.Add(app);
        return app;
    }

    private HttpClient NewClient(RunningApp app)
    {
        var client = new HttpClient { BaseAddress = app.Client.BaseAddress };
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        clients.Add(client);
        return client;
    }

    private static async Task<JsonElement> PostJsonAsync(HttpClient client, string address, object body)
    {
        var response = await client.PostAsJsonAsync(address, body);
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>The copy and the file sent are deleted once the response ends, which the server finishes on its own.</summary>
    private async Task LeftNothingAsync()
    {
        for (int i = 0; i < 100 && Directory.GetFileSystemEntries(work).Length > 0; i++)
        {
            await Task.Delay(50);
        }

        Assert.Empty(Directory.GetFileSystemEntries(work));
    }

    /// <summary>The database in a backup, decompressed into a file of its own.</summary>
    private async Task<string> DecompressAsync(byte[] backup)
    {
        await using var tar = new TarReader(new MemoryStream(backup));
        var entry = (await tar.GetNextEntryAsync())!;
        Assert.Equal("lapillos.db.gz", entry.Name);
        string file = Path.Combine(Path.GetTempPath(), $"lapillos-restored-{Guid.NewGuid()}.db");
        files.Add(file);
        await using var target = File.Create(file);
        await using var gzip = new GZipStream(entry.DataStream!, CompressionMode.Decompress);
        await gzip.CopyToAsync(target);
        return file;
    }

    private static async Task<object?> ReadAsync(string database, string query)
    {
        await using var connection = new SqliteConnection($"Data Source={database};Mode=ReadOnly;Pooling=false");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        return await command.ExecuteScalarAsync();
    }
}
