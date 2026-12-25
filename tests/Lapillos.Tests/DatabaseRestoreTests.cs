using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lapillos.Tests;

/// <summary>
/// Putting a backup back from the running app (ADR 0026): it is checked first and changes nothing, and once it is confirmed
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
        await RefusedAsync("made by a newer Lapillos", await File.ReadAllBytesAsync(newer));

        Assert.Equal(["Lava"], await JourneysAsync());
        Assert.Equal(["lapillos.db"], Databases());
        Assert.False(Directory.Exists(DatabasePath + ".restoring"));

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
        // Confirmed, and then the power goes, before the server starts again.
        await using (var scope = app!.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            await app.Services.GetRequiredService<DatabaseRestore>().ConfirmAsync(
                preview.Id, await SignIn.OwnerAsync(db, CancellationToken.None), db, CancellationToken.None);
        }

        await StopAsync();
        string ready = DatabasePath + ".restore-ready";
        string kept = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(ready, "restore.json"))).RootElement.GetProperty("KeptAs").GetString()!;
        if (movedAside)
        {
            foreach (string part in new[] { "", "-wal", "-shm" }.Where(part => File.Exists(DatabasePath + part)))
            {
                File.Move(DatabasePath + part, Path.Combine(work, "data", kept) + part);
            }
        }

        await StartAsync();

        Assert.Equal(["Lava"], await JourneysAsync());
        Assert.Equal(kept, (await ReplacedAsync()).Single().Name);
        Assert.False(Directory.Exists(ready));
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
        return [.. scope.ServiceProvider.GetRequiredService<LapillosDb>().Journeys
            .Select(j => j.Concepts.OrderBy(c => c.Id).First().Name).ToList().Order(StringComparer.Ordinal)];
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
