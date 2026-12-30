using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lapillos.Tests;

/// <summary>
/// The files of journeys' Assets in backups (ADR 0025): with the database in the backup an admin downloads, and once each in
/// the bucket, from the same moment as the database, and put back whole.
/// </summary>
public sealed class AssetBackupTests : IAsyncLifetime
{
    private const string Backup = "/api/admin/database/backup";

    private readonly string work = Directory.CreateTempSubdirectory("lapillos-asset-backup-tests-").FullName;
    private readonly OffsiteBackupTests.FakeStorage storage = new();
    private readonly OffsiteBackupTests.Clock clock = new();
    private readonly LogRecorder logs = new();
    private readonly List<RunningApp> apps = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var app in apps)
        {
            await app.DisposeAsync();
        }

        SqliteConnection.ClearAllPools();
        Directory.Delete(work, recursive: true);
    }

    [Fact]
    public async Task A_downloaded_backup_put_back_on_an_empty_disk_brings_every_file_back_byte_for_byte()
    {
        // deploy/restore.sh runs in the container, on Linux, before the server starts.
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var app = await StartAsync("before");
        string journey = await JourneyAsync(app);
        var kept = new Dictionary<string, byte[]>
        {
            [await AddAsync(app, journey, Images.Png)] = Images.Png,
            [await AddAsync(app, journey, Images.PngOf(300_000))] = Images.PngOf(300_000),
            // The same image twice is two Assets, each with its own file.
            [await AddAsync(app, journey, Images.Png)] = Images.Png,
            [await AddAsync(app, await JourneyAsync(app), Images.Gif)] = Images.Gif,
        };

        byte[] backup = await app.Client.GetByteArrayAsync(Backup);
        await StopAsync(app);
        string after = Path.Combine(work, "after");
        Directory.CreateDirectory(after);
        await File.WriteAllBytesAsync(Path.Combine(after, "restore.tar"), backup);
        await RestoreAsync(Path.Combine(after, "lapillos.db"));

        var restored = await StartAsync("after");
        Assert.Equal(kept.Count, await SameFilesAsync("before", "after"));
        Assert.Equal(Images.PngOf(300_000), await restored.Client.GetByteArrayAsync($"/api/journeys/{journey}/assets/{kept.Keys.ElementAt(1)}/file"));
        Assert.Empty(await Check(restored).RunAsync(CancellationToken.None));
        Assert.Equal(["lapillos-assets", "lapillos.db"], Entries(after));
    }

    [Fact]
    public async Task A_backup_holds_the_files_as_they_were_when_its_database_was_copied()
    {
        var app = await StartAsync("data");
        string journey = await JourneyAsync(app);
        string deleted = await AddAsync(app, journey, Images.Png);
        var store = app.Services.GetRequiredService<AssetStore>();
        string file = store.PathOf(Guid.Parse(journey), Guid.Parse(deleted));

        // As a backup does: from before the database is copied until its files are read.
        using (store.HoldDeletes())
        {
            using (store.HoldDeletes())
            {
                Assert.Equal(HttpStatusCode.OK, (await app.Client.DeleteAsync($"/api/journeys/{journey}/assets/{deleted}")).StatusCode);
                Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync($"/api/journeys/{journey}/assets/{deleted}/file")).StatusCode);
            }

            // Two backups at once: the file goes only when both are done.
            Assert.True(File.Exists(file));
        }

        Assert.False(File.Exists(file));

        string whole = await AddAsync(app, journey, Images.Gif);
        Assert.Equal(HttpStatusCode.OK, (await app.Client.DeleteAsync($"/api/journeys/{journey}/assets/{whole}")).StatusCode);
        Assert.False(File.Exists(store.PathOf(Guid.Parse(journey), Guid.Parse(whole))));
    }

    [Fact]
    public async Task Backups_made_while_Assets_come_and_go_each_hold_every_file_their_database_names()
    {
        var app = await StartAsync("data");
        string journey = await JourneyAsync(app);
        using var changing = new CancellationTokenSource();
        int changes = 0;
        var changer = Task.Run(async () =>
        {
            while (!changing.IsCancellationRequested)
            {
                string added = await AddAsync(app, journey, Images.PngOf(100_000 + changes));
                if (changes++ % 3 != 0)
                {
                    Assert.Equal(HttpStatusCode.OK, (await app.Client.DeleteAsync($"/api/journeys/{journey}/assets/{added}")).StatusCode);
                }

                if (changes % 60 == 0)
                {
                    // Room for more: a journey keeps 50.
                    await app.Client.DeleteAsync($"/api/journeys/{journey}");
                    journey = await JourneyAsync(app);
                }
            }
        });

        for (int i = 0; i < 8; i++)
        {
            string path = Path.Combine(work, $"backup-{i}.tar");
            await app.Services.GetRequiredService<BackupArchive>().MakeAsync(path, CancellationToken.None);
            string into = Path.Combine(work, $"backup-{i}");
            Directory.CreateDirectory(into);
            await TarFile.ExtractToDirectoryAsync(path, into, overwriteFiles: false);
            string database = Path.Combine(into, "lapillos.db");
            await using (var gzip = new GZipStream(File.OpenRead(database + ".gz"), CompressionMode.Decompress))
            await using (var target = File.Create(database))
            {
                await gzip.CopyToAsync(target);
            }

            var named = await AssetFiles.NamedByAsync(database, CancellationToken.None);
            foreach (var file in named)
            {
                Assert.Equal(file.Sha256, AssetStore.Hash(await File.ReadAllBytesAsync(Path.Combine(into, "assets", file.Path))));
            }

            Assert.Equal(AssetFiles.List(named), await File.ReadAllBytesAsync(Path.Combine(into, "assets.sha256")));
        }

        await changing.CancelAsync();
        await changer;
        Assert.True(changes > 0);
    }

    [Fact]
    public async Task Files_are_kept_and_counted_while_others_go()
    {
        // As when a backup ends, and the deletes it held back go while a reader adds an image, or one being put back is dropped.
        var store = new AssetStore(Path.Combine(work, "busy"));
        var journey = Guid.CreateVersion7();
        byte[] bytes = new byte[10];
        using var ending = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        await Task.WhenAll(Task.Run(ChangeAsync), Task.Run(ChangeAsync), Task.Run(UnpackAndDrop), Task.Run(() =>
        {
            while (!ending.IsCancellationRequested)
            {
                Assert.True(store.UsedBytes() >= 0);
            }
        }));
        Assert.Equal(0, store.UsedBytes());

        async Task ChangeAsync()
        {
            while (!ending.IsCancellationRequested)
            {
                var id = Guid.CreateVersion7();
                await store.SaveAsync(journey, id, bytes, CancellationToken.None);
                Assert.True(store.Has(journey, id, bytes.Length));
                store.Delete(journey, id);
            }
        }

        void UnpackAndDrop()
        {
            while (!ending.IsCancellationRequested)
            {
                string folder = Path.Combine(store.Unpacked, journey.ToString("N"));
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(Path.Combine(folder, "file"), bytes);
                Directory.Delete(store.Unpacked, recursive: true);
            }
        }
    }

    [Fact]
    public async Task A_file_goes_in_the_bucket_once_however_many_copies_need_it()
    {
        var app = await StartAsync("data", bucket: true);
        string journey = await JourneyAsync(app);
        await AddAsync(app, journey, Images.Png);
        await AddAsync(app, journey, Images.Png);
        await AddAsync(app, journey, Images.Gif);

        await Offsite(app).RunAsync(CancellationToken.None);

        Assert.Equal(
            new[] { Images.Png, Images.Gif }.Select(b => $"lapillos/assets/{AssetStore.Hash(b)}").Order(StringComparer.Ordinal),
            storage.Assets.Select(f => f.Key));
        Assert.All(storage.Assets, f => Assert.EndsWith(AssetStore.Hash(f.Value), f.Key));
        // The database last, so that a copy that is there has its files there too.
        Assert.EndsWith(".db.gz", storage.Requests[^1].Address);

        storage.Requests.Clear();
        clock.Now += TimeSpan.FromDays(1);
        await Offsite(app).RunAsync(CancellationToken.None);

        Assert.Equal(["GET", "PUT", "PUT"], storage.Requests.Select(r => r.Method));
        Assert.Equal(2, storage.Copies.Count());
    }

    [Fact]
    public async Task A_file_is_deleted_from_the_bucket_with_the_last_copy_that_needs_it()
    {
        var app = await StartAsync("data", bucket: true, "--Backup:Keep", "2");
        string journey = await JourneyAsync(app);
        string going = await AddAsync(app, journey, Images.Gif);
        await AddAsync(app, journey, Images.Png);
        await Offsite(app).RunAsync(CancellationToken.None);
        Assert.Equal(HttpStatusCode.OK, (await app.Client.DeleteAsync($"/api/journeys/{journey}/assets/{going}")).StatusCode);

        clock.Now += TimeSpan.FromDays(1);
        await Offsite(app).RunAsync(CancellationToken.None);
        Assert.Equal(2, storage.Assets.Count());

        clock.Now += TimeSpan.FromDays(1);
        await Offsite(app).RunAsync(CancellationToken.None);
        Assert.Equal($"lapillos/assets/{AssetStore.Hash(Images.Png)}", Assert.Single(storage.Assets).Key);
        Assert.Equal(2, storage.Copies.Count());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task No_file_is_deleted_from_the_bucket_while_a_copys_list_cant_be_read_or_is_gone(bool gone)
    {
        var app = await StartAsync("data", bucket: true, "--Backup:Keep", "2");
        string journey = await JourneyAsync(app);
        string going = await AddAsync(app, journey, Images.Gif);
        await Offsite(app).RunAsync(CancellationToken.None);
        await app.Client.DeleteAsync($"/api/journeys/{journey}/assets/{going}");
        string list = storage.Files.Keys.Single(k => k.EndsWith(".files.sha256", StringComparison.Ordinal));
        if (gone)
        {
            storage.Files.Remove(list);
        }
        else
        {
            storage.Files[list] = storage.Files[list][..^1];
        }

        clock.Now += TimeSpan.FromDays(1);
        Assert.Equal(TimeSpan.FromDays(1), await Offsite(app).RunAsync(CancellationToken.None));

        Assert.Single(storage.Assets);
        Assert.Equal(2, storage.Copies.Count());
    }

    [Fact]
    public async Task A_copy_cut_off_at_any_request_leaves_the_copies_before_it_whole_and_is_finished_by_the_next()
    {
        var app = await StartAsync("data", bucket: true);
        string journey = await JourneyAsync(app);
        await AddAsync(app, journey, Images.Png);
        await Offsite(app).RunAsync(CancellationToken.None);
        await AddAsync(app, journey, Images.Gif);
        await AddAsync(app, journey, Images.WebP);
        clock.Now += TimeSpan.FromDays(1);

        // At the listing, then at the first file, the second and the database: each try goes on from the one before.
        for (int cut = 1; cut <= 4; cut++)
        {
            int request = 0;
            storage.Before = (_, _) =>
            {
                if (++request == cut)
                {
                    throw new HttpRequestException("The connection was cut off.");
                }
            };
            await Assert.ThrowsAsync<HttpRequestException>(() => Offsite(app).RunAsync(CancellationToken.None));
            storage.Before = null;
            Assert.Single(storage.Copies);
            await EveryCopyIsWholeAsync();
            clock.Now += TimeSpan.FromHours(1);
        }

        storage.Requests.Clear();
        await Offsite(app).RunAsync(CancellationToken.None);

        // The files were put by the tries before it.
        Assert.Equal(["GET", "PUT", "PUT"], storage.Requests.Select(r => r.Method));
        Assert.Equal(2, storage.Copies.Count());
        await EveryCopyIsWholeAsync();
        Assert.Equal(["lapillos-assets", "lapillos.db"], Entries(Path.Combine(work, "data")));
    }

    [Fact]
    public async Task A_copy_of_the_database_put_back_alone_gets_its_files_from_the_bucket_when_the_server_starts()
    {
        var app = await StartAsync("before", bucket: true);
        string journey = await JourneyAsync(app);
        string image = await AddAsync(app, journey, Images.PngOf(200_000));
        await AddAsync(app, journey, Images.Gif);
        await Offsite(app).RunAsync(CancellationToken.None);
        await StopAsync(app);
        await PutBackAloneAsync(storage.Copies.Single().Value, "after");

        var restored = await StartAsync("after", bucket: true);
        var store = restored.Services.GetRequiredService<AssetStore>();
        var named = await AssetFiles.NamedByAsync(Path.Combine(work, "after", "lapillos.db"), CancellationToken.None);
        for (int i = 0; i < 200 && !named.All(f => store.Has(f.JourneyId, f.AssetId, f.Size)); i++)
        {
            await Task.Delay(50);
        }

        Assert.Equal(2, await SameFilesAsync("before", "after"));
        Assert.Equal(Images.PngOf(200_000), await restored.Client.GetByteArrayAsync($"/api/journeys/{journey}/assets/{image}/file"));
    }

    [Fact]
    public async Task Files_the_bucket_doesnt_have_whole_are_said_to_be_missing()
    {
        var app = await StartAsync("data", bucket: true);
        string journey = await JourneyAsync(app);
        string damaged = await AddAsync(app, journey, Images.Png);
        await AddAsync(app, journey, Images.Gif);
        await Offsite(app).RunAsync(CancellationToken.None);
        storage.Files[$"lapillos/assets/{AssetStore.Hash(Images.Png)}"] = Images.WebP;
        // Cut short, as by a full disk or a crash.
        var store = app.Services.GetRequiredService<AssetStore>();
        await File.WriteAllBytesAsync(store.PathOf(Guid.Parse(journey), Guid.Parse(damaged)), []);
        Directory.GetFiles(store.Folder, "*", SearchOption.AllDirectories).Where(f => new FileInfo(f).Length > 0).ToList().ForEach(File.Delete);

        var missing = Assert.Single(await Check(app).RunAsync(CancellationToken.None));

        Assert.Equal(Guid.Parse(damaged), missing.AssetId);
        Assert.Contains(missing.Path, logs.Newest("Files"));
        Assert.Equal(2, (await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{journey}/assets")).GetArrayLength());
    }

    [Fact]
    public async Task A_database_put_back_without_its_files_is_said_in_the_log_and_still_backed_up()
    {
        var app = await StartAsync("before");
        string journey = await JourneyAsync(app);
        string lost = await AddAsync(app, journey, Images.Png);
        string compressed = Path.Combine(work, "alone.db.gz");
        await app.Services.GetRequiredService<DatabaseCopy>().MakeAsync(compressed, CancellationToken.None);
        await StopAsync(app);
        await PutBackAloneAsync(await File.ReadAllBytesAsync(compressed), "after");

        var restored = await StartAsync("after");
        for (int i = 0; i < 100 && logs.Newest("Files") is null; i++)
        {
            await Task.Delay(50);
        }

        Assert.Equal($"{Guid.Parse(journey):N}/{Guid.Parse(lost):N}", logs.Newest("Files"));
        Assert.Equal(["lapillos.db.gz", "assets.sha256"], await NamesInAsync(await restored.Client.GetByteArrayAsync(Backup)));
        Assert.Equal("1", logs.Newest("Missing"));
    }

    [Fact]
    public void A_list_of_files_is_what_sha256sum_reads_and_nothing_looser()
    {
        var file = new AssetFileName(Guid.Parse("0190a000-0000-7000-8000-000000000001"), Guid.Parse("0190a000-0000-7000-8000-000000000002"), 3, new string('a', 64));

        byte[] list = AssetFiles.List([file]);

        Assert.Equal($"{new string('a', 64)}  0190a000000070008000000000000001/0190a000000070008000000000000002\n", Encoding.UTF8.GetString(list));
        Assert.Equal([file.Sha256], AssetFiles.HashesIn(list));
        Assert.Empty(AssetFiles.HashesIn([]));
        foreach (string other in new[] { "<html>", new string('A', 64) + "  a/b", new string('a', 64), new string('a', 63) + "  a/bcd",
            // Cut off in a line's path, or before its end.
            Encoding.UTF8.GetString(list)[..^1], Encoding.UTF8.GetString(list)[..80] })
        {
            Assert.Throws<InvalidDataException>(() => AssetFiles.HashesIn(Encoding.UTF8.GetBytes(other)));
        }
    }

    private async Task<RunningApp> StartAsync(string folder, bool bucket = false, params string[] settings)
    {
        Directory.CreateDirectory(Path.Combine(work, folder));
        var app = await RunningApp.StartAsync(
            s =>
            {
                s.AddSingleton<ILoggerProvider>(logs);
                if (bucket)
                {
                    s.AddKeyedSingleton<HttpMessageHandler>(OffsiteBackup.Storage, storage).AddSingleton<TimeProvider>(clock);
                }
            },
            ["--Database:Path", Path.Combine(work, folder, "lapillos.db"),
                .. bucket
                    ? (string[])["--Backup:Enabled", "true", "--Backup:Endpoint", "https://0123456789abcdef.r2.cloudflarestorage.com",
                        "--Backup:Bucket", "lapillos-backups", "--Backup:AccessKeyId", "backup-key", "--Backup:SecretAccessKey", "backup-secret"]
                    : [],
                .. settings]);
        apps.Add(app);
        return app;
    }

    private async Task StopAsync(RunningApp app)
    {
        apps.Remove(app);
        await app.DisposeAsync();
    }

    private static OffsiteBackup Offsite(RunningApp app) => app.Services.GetRequiredService<OffsiteBackup>();

    private static AssetFileCheck Check(RunningApp app) => app.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<AssetFileCheck>().Single();

    private static async Task<string> JourneyAsync(RunningApp app)
    {
        var response = await app.Client.PostAsJsonAsync("/api/journeys", new { concept = "Lava" });
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
    }

    private static async Task<string> AddAsync(RunningApp app, string journey, byte[] image)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(image);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(file, "file", "lava.png");
        var added = await app.Client.PostAsync($"/api/journeys/{journey}/assets", form);
        Assert.True(added.StatusCode == HttpStatusCode.Created, await added.Content.ReadAsStringAsync());
        return (await added.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
    }

    /// <summary>What is in a folder, without what a running server keeps beside its database.</summary>
    private static IEnumerable<string> Entries(string folder) =>
        Directory.GetFileSystemEntries(folder).Select(e => Path.GetFileName(e))
            .Where(n => !n.EndsWith("-wal", StringComparison.Ordinal) && !n.EndsWith("-shm", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);

    /// <summary>Checks that two servers' Asset folders hold the same files with the same bytes.</summary>
    /// <returns>How many.</returns>
    private async Task<int> SameFilesAsync(string one, string other)
    {
        var (first, second) = (await ReadAsync(one), await ReadAsync(other));
        Assert.Equal(first.Keys, second.Keys);
        Assert.All(first, f => Assert.Equal(f.Value, second[f.Key]));
        return first.Count;

        async Task<SortedDictionary<string, byte[]>> ReadAsync(string folder)
        {
            var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
            string assets = Path.Combine(work, folder, "lapillos-assets");
            foreach (string file in Directory.GetFiles(assets, "*", SearchOption.AllDirectories))
            {
                files[Path.GetRelativePath(assets, file)] = await File.ReadAllBytesAsync(file);
            }

            return files;
        }
    }

    /// <summary>Every copy in the bucket has each file its database names, with the bytes it names.</summary>
    private async Task EveryCopyIsWholeAsync()
    {
        foreach (var (key, copy) in storage.Copies.ToList())
        {
            string folder = $"check-{Guid.NewGuid():N}";
            await PutBackAloneAsync(copy, folder);
            var named = await AssetFiles.NamedByAsync(Path.Combine(work, folder, "lapillos.db"), CancellationToken.None);
            Assert.NotEmpty(named);
            Assert.All(named, f => Assert.Equal(f.Sha256, AssetStore.Hash(storage.Files[$"lapillos/assets/{f.Sha256}"])));
            Assert.Equal(AssetFiles.List(named), storage.Files[key.Replace(".db.gz", ".files.sha256", StringComparison.Ordinal)]);
        }
    }

    private async Task PutBackAloneAsync(byte[] compressed, string folder)
    {
        Directory.CreateDirectory(Path.Combine(work, folder));
        await using var gzip = new GZipStream(new MemoryStream(compressed), CompressionMode.Decompress);
        await using var target = File.Create(Path.Combine(work, folder, "lapillos.db"));
        await gzip.CopyToAsync(target);
    }

    private static async Task<List<string>> NamesInAsync(byte[] archive)
    {
        await using var tar = new TarReader(new MemoryStream(archive));
        var names = new List<string>();
        while (await tar.GetNextEntryAsync() is { } entry)
        {
            names.Add(entry.Name);
        }

        return names;
    }

    /// <summary>Runs the script the container runs before the server starts.</summary>
    private static async Task RestoreAsync(string database)
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Lapillos.slnx")))
        {
            root = Path.GetDirectoryName(root)!;
        }

        using var script = Process.Start(new ProcessStartInfo("bash", [Path.Combine(root, "deploy", "restore.sh"), database]) { RedirectStandardError = true })!;
        string said = await script.StandardError.ReadToEndAsync();
        await script.WaitForExitAsync();
        Assert.True(script.ExitCode == 0, said);
    }
}
