using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lapillos.Tests;

/// <summary>
/// Putting a backup back from the running app (ADR 0027): it is checked first and changes nothing, and once it is confirmed
/// the server starts again in the same process with the backup in the database's place.
/// </summary>
public sealed class DatabaseRestoreTests : IAsyncDisposable
{
    private const string Backup = "/api/admin/database/backup";
    private const string Restore = "/api/admin/database/restore";

    private readonly string work = Directory.CreateTempSubdirectory("lapillos-restore-tests-").FullName;
    private readonly LogRecorder logs = new();
    private readonly CookieContainer cookies = new();
    private readonly Channel<WebApplication> starts = Channel.CreateUnbounded<WebApplication>();
    private Task running = Task.CompletedTask;
    private WebApplication? app;
    private HttpClient client = new();

    private string DatabasePath => Path.Combine(work, "data", "lapillos.db");

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        client.Dispose();
        Directory.Delete(work, recursive: true);
    }

    [Fact]
    public async Task A_backup_put_back_replaces_every_journey_and_can_be_undone()
    {
        await StartAsync();
        await JourneyAsync("Lava");
        byte[] backup = await client.GetByteArrayAsync(Backup);
        await JourneyAsync("Basalt");

        var preview = await StageAsync(backup);

        Assert.Equal((DataVersion.Current, 1, 1, true), (preview.Version, preview.Journeys, preview.People, preview.StaysAdmin));
        Assert.NotNull(preview.LastChanged);
        // Nothing has changed yet.
        Assert.Equal(["Basalt", "Lava"], await JourneysAsync());

        await ConfirmAsync(preview.Id);

        Assert.Equal(["Lava"], await JourneysAsync());
        Assert.Equal(["lapillos.db", (await ReplacedAsync()).Single().Name], Databases());

        // The database it replaced goes back the same way.
        using var response = await client.PostAsJsonAsync(Restore + "/replaced", new { (await ReplacedAsync()).Single().Name });
        var undo = (await response.Content.ReadFromJsonAsync<RestorePreview>())!;
        Assert.Equal(2, undo.Journeys);
        await ConfirmAsync(undo.Id);

        Assert.Equal(["Basalt", "Lava"], await JourneysAsync());
        Assert.Equal(2, (await ReplacedAsync()).Count);
    }

    [Fact]
    public async Task Images_come_back_with_the_journey_and_a_backup_without_them_says_so()
    {
        await StartAsync();
        string journey = await JourneyAsync("Lava");
        byte[] image = Images.Png;
        string asset = await AddAsync(journey, image);
        byte[] backup = await client.GetByteArrayAsync(Backup);
        Assert.True((await client.DeleteAsync($"/api/journeys/{journey}")).IsSuccessStatusCode);

        var alone = await StageAsync(await DatabaseInAsync(backup));
        Assert.Equal((1, 1), (alone.Files, alone.FilesMissing));

        var whole = await StageAsync(backup);
        Assert.Equal((1, 0), (whole.Files, whole.FilesMissing));
        // Only the backup checked last can be put back.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsync($"{Restore}/{alone.Id}", null)).StatusCode);
        await ConfirmAsync(whole.Id);

        var store = app!.Services.GetRequiredService<AssetStore>();
        Assert.Equal(image, await store.ReadAsync(Guid.Parse(journey), Guid.Parse(asset), CancellationToken.None));
    }

    [Fact]
    public async Task A_database_on_its_own_and_one_from_an_older_version_are_taken_too()
    {
        int older = DatabaseUpgrades.First;
        string old = Path.Combine(work, "old.db");
        TestDatabases.Build(older, old);
        await StartAsync();

        var preview = await StageAsync(await File.ReadAllBytesAsync(old));
        Assert.Equal(older, preview.Version);
        await ConfirmAsync(preview.Id);

        Assert.Equal(preview.Journeys, (await JourneysAsync()).Count);
        var status = await client.GetFromJsonAsync<JsonElement>("/api/database");
        Assert.Equal(DataVersion.Current, status.GetProperty("version").GetInt32());
    }

    [Fact]
    public async Task What_isnt_a_whole_backup_is_refused_and_nothing_is_left_of_it()
    {
        await StartAsync();
        string journey = await JourneyAsync("Lava");
        await AddAsync(journey, Images.Png);
        byte[] backup = await client.GetByteArrayAsync(Backup);
        var entries = await EntriesAsync(backup);
        string newer = Path.Combine(work, "newer.db");
        await File.WriteAllBytesAsync(newer, await UncompressedAsync(entries[0].Content));
        await using (var connection = new SqliteConnection($"Data Source={newer};Pooling=false"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version = 9999";
            await command.ExecuteNonQueryAsync();
        }

        await RefusedAsync("isn't a whole", []);
        await RefusedAsync("isn't a whole", Encoding.UTF8.GetBytes("Not a backup"));
        await RefusedAsync("isn't a whole", backup[..(backup.Length / 2)]);
        await RefusedAsync("isn't a whole", entries[0].Content[..(entries[0].Content.Length / 2)]);
        // A file whose bytes aren't those the list says, one the list doesn't name, and one from outside the folder.
        await RefusedAsync("isn't a whole", Tar([entries[0], entries[1], (entries[2].Name, [1, 2, 3])]));
        await RefusedAsync("isn't a whole", Tar([.. entries, ($"assets/{Guid.NewGuid():N}/{Guid.NewGuid():N}", [1])]));
        await RefusedAsync("isn't a whole", Tar([.. entries, ("../lapillos.db", [1])]));
        // Files its own list names, but not its database: another in one's place, one more, one twice, and one too large.
        await RefusedAsync("isn't a whole", Listed([entries[0], (entries[2].Name, [1, 2, 3])]));
        await RefusedAsync("isn't a whole", Listed([entries[0], entries[2], ($"assets/{Guid.NewGuid():N}/{Guid.NewGuid():N}", [1])]));
        await RefusedAsync("isn't a whole", Tar([.. entries, entries[2]]));
        await RefusedAsync("isn't a whole", Listed([entries[0], (entries[2].Name, new byte[AssetLimits.MaxBytes + 1])]));
        await RefusedAsync("made by a newer Lapillos", await File.ReadAllBytesAsync(newer));

        Assert.Equal(["Lava"], await JourneysAsync());
        Assert.Equal(["lapillos.db"], Databases());
        NothingUnpacked();

        async Task RefusedAsync(string why, byte[] file)
        {
            using var response = await client.PostAsync(Restore, new ByteArrayContent(file));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            var said = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(DatabaseRestoreEndpoints.Refused, said.GetProperty("code").GetString());
            Assert.Contains(why, said.GetProperty("message").GetString());
        }
    }

    [Fact]
    public async Task A_backup_not_wanted_after_all_leaves_nothing_on_the_disk()
    {
        await StartAsync();
        await AddAsync(await JourneyAsync("Lava"), Images.Png);
        var preview = await StageAsync(await client.GetByteArrayAsync(Backup));
        Assert.True(Directory.Exists(DatabasePath + ".restoring"));

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Restore}/{Guid.NewGuid()}")).StatusCode);
        Assert.True(Directory.Exists(DatabasePath + ".restoring"));
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Restore}/{preview.Id}")).StatusCode);

        NothingUnpacked();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsync($"{Restore}/{preview.Id}", null)).StatusCode);
    }

    [Fact]
    public async Task Files_an_undo_needs_stay_when_their_journey_is_deleted_until_its_database_goes()
    {
        await StartAsync("--Database:KeepBeforeUpgrade", "2");
        byte[] empty = await client.GetByteArrayAsync(Backup);
        string journey = await JourneyAsync("Lava");
        string asset = await AddAsync(journey, Images.Png);
        byte[] backup = await client.GetByteArrayAsync(Backup);
        await ConfirmAsync((await StageAsync(backup)).Id);
        var store = app!.Services.GetRequiredService<AssetStore>();

        Assert.True((await client.DeleteAsync($"/api/journeys/{journey}")).IsSuccessStatusCode);
        Assert.True(File.Exists(store.PathOf(Guid.Parse(journey), Guid.Parse(asset))));
        using (var response = await client.PostAsJsonAsync(Restore + "/replaced", new { (await ReplacedAsync()).Single().Name }))
        {
            var undo = (await response.Content.ReadFromJsonAsync<RestorePreview>())!;
            Assert.Equal((1, 1, 0), (undo.Journeys, undo.Files, undo.FilesMissing));
        }

        // Another two, and no database that is left names it.
        await ConfirmAsync((await StageAsync(empty)).Id);
        await ConfirmAsync((await StageAsync(empty)).Id);
        var until = DateTime.UtcNow.AddSeconds(20);
        while (File.Exists(store.PathOf(Guid.Parse(journey), Guid.Parse(asset))) && DateTime.UtcNow < until)
        {
            await Task.Delay(50);
        }

        Assert.False(File.Exists(store.PathOf(Guid.Parse(journey), Guid.Parse(asset))));
    }

    [Fact]
    public async Task While_a_backup_waits_the_files_it_counts_on_stay_and_damaged_ones_are_said_to_be_missing()
    {
        await StartAsync();
        string journey = await JourneyAsync("Lava");
        string asset = await AddAsync(journey, Images.Png);
        byte[] database = await DatabaseInAsync(await client.GetByteArrayAsync(Backup));
        string image = app!.Services.GetRequiredService<AssetStore>().PathOf(Guid.Parse(journey), Guid.Parse(asset));

        byte[] bytes = await File.ReadAllBytesAsync(image);
        await File.WriteAllBytesAsync(image, new byte[bytes.Length]);
        Assert.Equal(1, (await StageAsync(database)).FilesMissing);
        await File.WriteAllBytesAsync(image, bytes);

        var preview = await StageAsync(database);
        Assert.Equal(0, preview.FilesMissing);
        Assert.True((await client.DeleteAsync($"/api/journeys/{journey}")).IsSuccessStatusCode);
        Assert.True(File.Exists(image));

        Assert.True((await client.DeleteAsync($"{Restore}/{preview.Id}")).IsSuccessStatusCode);
        Assert.False(File.Exists(image));
    }

    [Fact]
    public async Task A_file_deleted_while_a_backup_waits_goes_once_it_is_confirmed_unless_the_backup_needs_it()
    {
        await StartAsync();
        string kept = await JourneyAsync("Lava");
        string keptAsset = await AddAsync(kept, Images.Png);
        byte[] whole = await client.GetByteArrayAsync(Backup);
        string gone = await JourneyAsync("Basalt");
        string goneAsset = await AddAsync(gone, Images.Png);
        var store = app!.Services.GetRequiredService<AssetStore>();
        long used = store.UsedBytes();

        await StageAsync(whole);
        // What was unpacked takes nothing from what may be added meanwhile.
        Assert.Equal(used, store.UsedBytes());
        var preview = await StageAsync(await DatabaseInAsync(whole));
        foreach (string journey in new[] { kept, gone })
        {
            Assert.True((await client.DeleteAsync($"/api/journeys/{journey}")).IsSuccessStatusCode);
        }

        await ConfirmAsync(preview.Id);

        Assert.True(File.Exists(store.PathOf(Guid.Parse(kept), Guid.Parse(keptAsset))));
        Assert.False(File.Exists(store.PathOf(Guid.Parse(gone), Guid.Parse(goneAsset))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_backup_that_cant_be_put_in_place_leaves_the_database_as_it_was(bool damaged)
    {
        await StartAsync();
        await AddAsync(await JourneyAsync("Lava"), Images.Png);
        var preview = await StageAsync(await client.GetByteArrayAsync(Backup));
        await JourneyAsync("Basalt");
        string kept = await ConfirmAndCutOffAsync(preview.Id);
        if (damaged)
        {
            await File.WriteAllTextAsync(Path.Combine(DatabasePath + ".restore-ready", "restore.json"), "{");
        }
        else
        {
            // Something else has the name the database is to be kept under.
            Directory.CreateDirectory(Path.Combine(work, "data", kept));
        }

        await StartAsync();

        Assert.Equal(["Basalt", "Lava"], await JourneysAsync());
        Assert.Empty(await ReplacedAsync());
        Assert.False(Directory.Exists(DatabasePath + ".restore-ready"));
        NothingUnpacked();
        if (!damaged)
        {
            var restored = (await client.GetFromJsonAsync<JsonElement>("/api/database")).GetProperty("restored");
            Assert.Equal((preview.Id, false), (restored.GetProperty("id").GetGuid(), restored.GetProperty("done").GetBoolean()));
        }
    }

    [Fact]
    public async Task A_backup_no_admin_could_sign_in_to_is_refused()
    {
        // Passkeys need a name, not a number.
        await StartAsync("--SignIn:Mode", "Links", "--SignIn:PublicUrl", "http://localhost");
        await PostAsync(client, "/api/invites/accept",
            new { token = logs.Newest("SetupLink")!.Split('#')[1], name = "Ada", email = "ada@example.com" });
        // In the backup someone else is the admin, and Ada isn't.
        string other = Path.Combine(work, "other.db");
        await File.WriteAllBytesAsync(other, await UncompressedAsync(await DatabaseInAsync(await client.GetByteArrayAsync(Backup))));
        var bea = new Person { Id = Guid.NewGuid(), Name = "Bea", Email = "bea@example.com", Role = PersonRole.Admin };
        await ChangeAsync(async db =>
        {
            await db.People.ExecuteUpdateAsync(s => s.SetProperty(p => p.Role, PersonRole.Reader));
            db.Add(bea);
        });

        using (var refused = await client.PostAsync(Restore, new ByteArrayContent(await File.ReadAllBytesAsync(other))))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
            Assert.Contains("No admin in that backup could sign in", await refused.Content.ReadAsStringAsync());
        }

        await ChangeAsync(db =>
        {
            db.Add(Made("https://elsewhere.example", 1));
            return Task.CompletedTask;
        });
        // A passkey works only at the host it was made at.
        using (var refused = await client.PostAsync(Restore, new ByteArrayContent(await File.ReadAllBytesAsync(other))))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        }

        await ChangeAsync(db =>
        {
            db.Add(Made("http://localhost", 2));
            return Task.CompletedTask;
        });
        Assert.False((await StageAsync(await File.ReadAllBytesAsync(other))).StaysAdmin);

        Passkey Made(string origin, byte id) => new()
        {
            Id = Guid.NewGuid(),
            PersonId = bea.Id,
            CredentialId = [id],
            PublicKey = [2],
            ClientDataJson = JsonSerializer.SerializeToUtf8Bytes(new { type = "webauthn.create", origin }),
        };

        async Task ChangeAsync(Func<LapillosDb, Task> change)
        {
            await using var db = new LapillosDb(new DbContextOptionsBuilder<LapillosDb>().UseSqlite($"Data Source={other};Pooling=False").Options);
            await change(db);
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task The_admin_who_asks_stays_signed_in_and_every_other_session_and_invite_in_the_backup_ends()
    {
        await StartAsync("--SignIn:Mode", "Links", "--SignIn:PublicUrl", "http://127.0.0.1");
        await PostAsync(client, "/api/invites/accept",
            new { token = logs.Newest("SetupLink")!.Split('#')[1], name = "Ada", email = "ada@example.com" });
        string used = await InviteAsync(), unused = await InviteAsync();
        var readers = new CookieContainer();
        using (var reader = NewClient(readers))
        {
            await PostAsync(reader, "/api/invites/accept", new { token = used, name = "Bea", email = "bea@example.com" });
            using var refused = await reader.PostAsync(Restore, new ByteArrayContent([1]));
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        var preview = await StageAsync(await client.GetByteArrayAsync(Backup));
        Assert.True(preview.StaysAdmin);
        await ConfirmAsync(preview.Id);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Restore)).StatusCode);
        using var again = NewClient(readers);
        Assert.Equal(HttpStatusCode.Unauthorized, (await again.GetAsync("/api/journeys")).StatusCode);
        using var late = NewClient(new CookieContainer());
        Assert.False((await late.PostAsJsonAsync("/api/invites/accept", new { token = unused, name = "Cy", email = "cy@example.com" })).IsSuccessStatusCode);

        async Task<string> InviteAsync() =>
            (await PostAsync(client, "/api/admin/invites", new { role = "reader" })).GetProperty("link").GetString()!.Split('#')[1];
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_start_cut_off_while_putting_a_backup_back_is_gone_on_with(bool movedAside)
    {
        await StartAsync();
        await JourneyAsync("Lava");
        var preview = await StageAsync(await client.GetByteArrayAsync(Backup));
        await JourneyAsync("Basalt");
        string kept = await ConfirmAndCutOffAsync(preview.Id);
        string ready = DatabasePath + ".restore-ready";
        if (movedAside)
        {
            MoveAside(Path.Combine(work, "data", kept));
        }

        await StartAsync();

        Assert.Equal(["Lava"], await JourneysAsync());
        Assert.Equal(kept, (await ReplacedAsync()).Single().Name);
        Assert.False(Directory.Exists(ready));
    }

    [Fact]
    public async Task With_the_database_moved_aside_and_the_way_on_damaged_the_server_doesnt_start_with_an_empty_one()
    {
        await StartAsync();
        await JourneyAsync("Lava");
        string kept = Path.Combine(work, "data", await ConfirmAndCutOffAsync((await StageAsync(await client.GetByteArrayAsync(Backup))).Id));
        MoveAside(kept);
        string ready = DatabasePath + ".restore-ready";
        await File.WriteAllTextAsync(Path.Combine(ready, "restore.json"), "{");

        await Assert.ThrowsAnyAsync<JsonException>(() => StartAsync());

        running = Task.CompletedTask;
        Assert.False(File.Exists(DatabasePath));
        Assert.True(File.Exists(kept));
        Assert.True(File.Exists(Path.Combine(ready, "lapillos.db")));
    }

    /// <summary>As the start does before it puts the backup in place.</summary>
    private void MoveAside(string kept)
    {
        foreach (string part in new[] { "", "-wal", "-shm" }.Where(part => File.Exists(DatabasePath + part)))
        {
            File.Move(DatabasePath + part, kept + part);
        }
    }

    /// <summary>Confirms a backup, and then the power goes, before the server starts again.</summary>
    /// <returns>The name the database is to be kept under.</returns>
    private async Task<string> ConfirmAndCutOffAsync(Guid id)
    {
        await using (var scope = app!.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            await app.Services.GetRequiredService<DatabaseRestore>().ConfirmAsync(
                id, await SignIn.OwnerAsync(db, CancellationToken.None), db, CancellationToken.None);
        }

        await StopAsync();
        using var about = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(DatabasePath + ".restore-ready", "restore.json")));
        return about.RootElement.GetProperty("KeptAs").GetString()!;
    }

    private async Task StartAsync(params string[] settings)
    {
        running = LapillosApp.RunAsync(
            [
                "--urls", "http://127.0.0.1:0", "--AllowedHosts", "127.0.0.1", "--LanguageModel", "Scripted",
                "--Wikipedia:Scripted", "true", "--Database:Path", DatabasePath, "--Logging:LogLevel:Default", "Warning", .. settings,
            ],
            s => s.AddSingleton<ILoggerProvider>(logs), a => starts.Writer.TryWrite(a));
        await StartedAsync();
    }

    /// <summary>Waits for the server to start, which on a free port is at another address each time.</summary>
    private async Task StartedAsync()
    {
        var next = starts.Reader.ReadAsync().AsTask();
        // The server ending instead says why.
        if (await Task.WhenAny(next, running).WaitAsync(TimeSpan.FromSeconds(60)) == running)
        {
            await running;
        }

        app = await next;
        client.Dispose();
        client = NewClient(cookies);
    }

    private async Task StopAsync()
    {
        if (!running.IsCompleted)
        {
            await app!.StopAsync();
        }

        await running;
        SqliteConnection.ClearAllPools();
    }

    private HttpClient NewClient(CookieContainer with)
    {
        var made = new HttpClient(new HttpClientHandler { CookieContainer = with }) { BaseAddress = new Uri(app!.Urls.Single()) };
        made.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        return made;
    }

    private async Task<RestorePreview> StageAsync(byte[] backup)
    {
        using var response = await client.PostAsync(Restore, new ByteArrayContent(backup));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<RestorePreview>())!;
    }

    private async Task ConfirmAsync(Guid id)
    {
        using var response = await client.PostAsync($"{Restore}/{id}", null);
        Assert.True(response.StatusCode == HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync());
        await StartedAsync();
        var restored = (await client.GetFromJsonAsync<JsonElement>("/api/database")).GetProperty("restored");
        Assert.Equal((id, true), (restored.GetProperty("id").GetGuid(), restored.GetProperty("done").GetBoolean()));
    }

    private async Task<List<ReplacedDatabase>> ReplacedAsync() => (await client.GetFromJsonAsync<List<ReplacedDatabase>>(Restore))!;

    private string[] Databases() =>
        [.. Directory.GetFiles(Path.Combine(work, "data"), "*.db").Select(f => Path.GetFileName(f)).OrderBy(f => f.Length)];

    private async Task<string> JourneyAsync(string concept) =>
        (await PostAsync(client, "/api/journeys", new { concept })).GetProperty("id").GetString()!;

    private async Task<List<string>> JourneysAsync()
    {
        await using var scope = app!.Services.CreateAsyncScope();
        return [.. (await scope.ServiceProvider.GetRequiredService<LapillosDb>().Journeys
            .Select(j => j.Concepts.OrderBy(c => c.Id).First().Name).ToListAsync()).Order(StringComparer.Ordinal)];
    }

    private async Task<string> AddAsync(string journey, byte[] image)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(image);
        file.Headers.ContentType = new("image/png");
        form.Add(file, "file", "lava.png");
        var added = await client.PostAsync($"/api/journeys/{journey}/assets", form);
        Assert.True(added.IsSuccessStatusCode, await added.Content.ReadAsStringAsync());
        return (await added.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
    }

    private static async Task<JsonElement> PostAsync(HttpClient by, string address, object body)
    {
        var response = await by.PostAsJsonAsync(address, body);
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<byte[]> DatabaseInAsync(byte[] backup) => (await EntriesAsync(backup))[0].Content;

    private static async Task<byte[]> UncompressedAsync(byte[] compressed)
    {
        await using var gzip = new GZipStream(new MemoryStream(compressed), CompressionMode.Decompress);
        using var read = new MemoryStream();
        await gzip.CopyToAsync(read);
        return read.ToArray();
    }

    private static async Task<List<(string Name, byte[] Content)>> EntriesAsync(byte[] backup)
    {
        await using var tar = new TarReader(new MemoryStream(backup));
        var entries = new List<(string, byte[])>();
        while (await tar.GetNextEntryAsync() is { } entry)
        {
            using var read = new MemoryStream();
            await (entry.DataStream ?? Stream.Null).CopyToAsync(read);
            entries.Add((entry.Name, read.ToArray()));
        }

        return entries;
    }

    private void NothingUnpacked()
    {
        Assert.False(Directory.Exists(DatabasePath + ".restoring"));
        Assert.False(Directory.Exists(app!.Services.GetRequiredService<AssetStore>().Unpacked));
    }

    /// <summary>A backup whose list names just the files it holds, whatever its database says.</summary>
    private static byte[] Listed((string Name, byte[] Content)[] entries) => Tar([
        .. entries,
        ("assets.sha256", Encoding.UTF8.GetBytes(string.Concat(entries.Where(e => e.Name.StartsWith("assets/", StringComparison.Ordinal))
            .Select(e => $"{AssetStore.Hash(e.Content)}  {e.Name["assets/".Length..]}\n")))),
    ]);

    private static byte[] Tar(IEnumerable<(string Name, byte[] Content)> entries)
    {
        using var made = new MemoryStream();
        using (var tar = new TarWriter(made, TarEntryFormat.Ustar, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                tar.WriteEntry(new UstarTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(content) });
            }
        }

        return made.ToArray();
    }
}
