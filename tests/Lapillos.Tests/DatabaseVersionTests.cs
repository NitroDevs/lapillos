using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Lapillos.Tests;

/// <summary>
/// The version stamped on the database and on journey files, and what the server does with a database of a version it
/// doesn't read: nothing to the file, until the reader deletes or renames it.
/// </summary>
public sealed class DatabaseVersionTests : IAsyncDisposable
{
    /// <summary>The version a step behind this build's, for the upgrade tests.</summary>
    private const int Behind = DataVersion.Current - 1;

    /// <summary>
    /// The layout of a new database at each version, as a hash of SQLite's own record of its tables. A change to the
    /// tables has to come with a new <see cref="DataVersion.Current"/>, or a database made before it would be taken for one
    /// of the new layout. From version 12, line endings are read as \n first, so the hash is the same on Windows; the
    /// earlier ones were recorded without that.
    /// </summary>
    internal static readonly Dictionary<int, string> Layouts = new()
    {
        [8] = "762A3B59CADF9D1DB18F10CB953D1C8FC474060BAEDD7217EEAAA56E59388EBE",
        [9] = "004CF7F531A6ABA94E79D3C911A366BFBEAF473487DF3134DDD1DC5C643D0453",
        [10] = "0A18D2A795ACD57FF1D1406EBBFEFE93A163D439466B5985833EF81C39940C66",
        [11] = "FC9B59CC38CD0BA1F6085C9D45101288915846170EAB866CF7D543C9FE9B7E01",
        [12] = "8DF9D0AD7D3928A2E1FB4F94E5308ECE439DAEAE58EC5E5D8AB95D5BA9F5B835",
        [13] = "01D5FBF020AD21CED6170666FAAF718D2DE299DC1A6A9E4D687B8E95183D32F8",
        [14] = "3376FF3A61F5BB28AFEE496AE9072B8BC6B3BE0DDB25CF3FC9CA67FC5D8E6587",
        [15] = "C845E494515E585C82B1375C184AC7242C067B38BBA3882577F5058F214A6CFD",
        [16] = "5FDB8F52A04B5A429FE5E8F6AA50A471259DA9233C4335BA9B8A80A15B5DF059",
        [17] = "9524DC2AFCBA05D8176A3996359D8168B45F45FC338579E2010562642F7A247D",
        [18] = "916F8CE3070982F05A8DF96204E0A7CBF002F4C9A0BF967952C41863B224DEFE",
        [19] = "F0F2C0B3B167AC75B6D79D303D84F29D6C7694A13A46BCB92E3859F1D151D833",
        [20] = "786DE89E4037E37C08B7D1B0B904D4ACBE7AFEB08C400CF637ABEAB920C4A991",
        [21] = "4BF9107930DD1299CB8F854B52B7B65B8FF8623471C28105EBC09CCC61441EF1",
        [22] = "9F36B2B2EFB387102DD5DCD89441B179D1F0617E4DFAD12542C3CB0A56791E7D",
        [23] = "372DEEC2ECDC1E5F8712DABFB272BC6849D90AB3777B7008F495A83D0F583C8D",
        [24] = "DCADABACA2BC47E0AEA6CBDC4CA64861279364676BBFE6C06B54D2DA1EB0E410",
        [25] = "0DB6C4A5C55AFEB9EB14CBCA397B86BF757161DFCA3B0DE7745AC2EFBF1BC1E4",
        [26] = "5C4A663DD82E43AF36E0417A5362283F1D7030329D29F43AB6CC0EE287DDE368",
        [27] = "1C2E1587C96E7553BCD6612A90D14930568CAA8E060D119D6A0C14E280F3C56B",
        [28] = "FEE3188BFC3AA6540DBA11420D32A9733BFBA0B9585D7459BB5E49F4700326EF",
        [29] = "ABB318EA49799F701D32CE81D13CB0140E38DEC2E71E1CA97A34E019E078B0D4",
        [30] = "A88DB707ED8A497EDA06D49EE6E43E041FDC6B1DA686EB5A7A670C3E12A075B2",
        [31] = "15378D894E6B76D6CE51E23B0FC571F0ED22C08265389702A17121C6565AA0EB",
        [32] = "41EA3803A3E53FBDAA146AD6CFB854D257C26F35C0FA00EAE2018691750FC044",
        [33] = "580C7D22BBB3A2430630B6AD99229ACE966823D9DD712D01EC9EF198096155BD",
        // No table changed: the file may hold Document Assets.
        [34] = "580C7D22BBB3A2430630B6AD99229ACE966823D9DD712D01EC9EF198096155BD",
        // No table changed: a Diagram Asset may come from a Chat.
        [35] = "580C7D22BBB3A2430630B6AD99229ACE966823D9DD712D01EC9EF198096155BD",
        // LinkedPages.
        [36] = "D34BB030E5050750B63C30C826F50100D8BA7968261519B404A76C70AC8C2240",
        // Concepts.MergedNames.
        [37] = "402A14A1F3E8F05CC78A0CAA9217AB9FF914AB278839DB86D24C91540988C51A",
        // Chats.ConceptId may be empty, ChatEntries.Suggested and LeftOut, LooseTopics.FromReplyId.
        [38] = "E750D93836ADDAAD0FA0F22A8E39A8C003F498A91EDA45424AE429A4FA074CDB",
        // JourneyAssets' five columns for a map.
        [39] = "D2248BFBC9CCD4C16611524C1B0347DB778D50A6D38940F09096304B61D1B192",
        // Journeys.ListedToken and ListedAt.
        [40] = "FE2AC5951220E665517F5B090C017FC4B0914BDBCE9FD32A1D545DE466606740",
        // JourneyPlans, and whether a Passage is paraphrased.
        [41] = "41E0EC1379282F75C5C39F3ABCABCF7604AAD4784506AC99602956FDF71FCE59",
        // DatedEvents and Eras.
        [42] = "D292A87D043923A264B04BCAAE3607F2B12EC2BF3559EE34C39BED2760F8D24C",
        // No table changed: a Concept may be tied to an item of Films and TV.
        [43] = "D292A87D043923A264B04BCAAE3607F2B12EC2BF3559EE34C39BED2760F8D24C",
        [44] = "65066E78352595CD59CBD0529847C4439C76EF8ACFC925D5861F90274212D815",
        [45] = "9C827EAEBFC8B3C830ADFD9AF9CE42A5F0281FB9788107A774735EA9898676F0",
        [46] = "67C32C15A9A884F3BA4E9A8F5BA1F1AC7AFA2E8D244255CD07426E03EF667A27",
        [47] = "ABB654DA1015A54C6F02D92224D1C15595CB8DB33DF2BB6D28396EA5E740E582",
        [48] = "AFEDC4EA5A15DADC73928B220A96C8F507188F45392053432BAD5195487A84AB",
        // Asks.SectionId, Start and TopicId.
        [49] = "1992723B0A47953BA7BE2A951B9D2F5C891CB473F4073BFB34FF0F74D0D1EEA8",
        // Asks.LooseTopicId, Reach, ReplacingId and BridgeId.
        [50] = "84D8FD1AB539471C24501501A2D17BBB7B7BE66F484C98397D0D176FAF6BC530",
    };

    private readonly string folder = Directory.CreateTempSubdirectory("lapillos-version-").FullName;
    private readonly List<RunningApp> apps = [];

    private string Database => Path.Combine(folder, "lapillos.db");

    public async ValueTask DisposeAsync()
    {
        foreach (var app in apps)
        {
            await app.DisposeAsync();
        }

        SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public async Task A_new_database_is_stamped_with_the_version_this_build_reads()
    {
        var app = await StartAsync();

        Assert.Equal(DataVersion.Current, UserVersion(Database));
        var status = await StatusAsync(app);
        Assert.Equal("ready", status.GetProperty("state").GetString());
        Assert.Equal(DataVersion.Current, status.GetProperty("version").GetInt32());
        Assert.Equal(DataVersion.Current, status.GetProperty("supportedVersion").GetInt32());
        Assert.Equal("lapillos.db", status.GetProperty("file").GetString());
        Assert.Equal(["lapillos.db"], Files());
    }

    [Fact]
    public async Task An_empty_file_is_made_into_a_new_database()
    {
        await File.WriteAllBytesAsync(Database, []);

        var app = await StartAsync();

        Assert.Equal("ready", (await StatusAsync(app)).GetProperty("state").GetString());
        Assert.Equal(DataVersion.Current, UserVersion(Database));
    }

    [Fact]
    public async Task A_database_of_this_version_is_used_as_it_is()
    {
        var first = await StartAsync();
        Assert.Equal(HttpStatusCode.OK, (await first.Client.PostAsJsonAsync("/api/journeys", new { concept = "Lava" })).StatusCode);
        await first.DisposeAsync();
        apps.Remove(first);

        var again = await StartAsync();

        var library = await again.Client.GetFromJsonAsync<JsonElement>("/api/journeys");
        Assert.Contains("Lava", library.GetRawText());
    }

    [Fact]
    public async Task A_change_to_the_tables_comes_with_a_new_version()
    {
        await MakeAndStopAsync();

        string layout = Layout(Database);

        Assert.True(Layouts.TryGetValue(DataVersion.Current, out string? known) && known == layout,
            $"The database's tables are not those of version {DataVersion.Current}. If they changed, raise DataVersion.Current, " +
            $"and add the new version to {nameof(Layouts)} with the hash {layout}.");
    }

    [Theory]
    [InlineData(0, "unstamped", "before databases had a version")]
    // Older than any with a way up, and newer than this build: neither changes when the version is raised.
    [InlineData(DatabaseUpgrades.First - 1, "older", "is version 27, and this build reads version")]
    [InlineData(DataVersion.Current + 1, "newer", "made by a newer build")]
    public async Task A_database_of_another_version_is_left_as_it_is_and_the_api_waits(int version, string problem, string message)
    {
        MakeDatabase(Database, version);
        string before = Fingerprint();

        var app = await StartAsync();

        var refused = await app.Client.GetAsync("/api/journeys");
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var body = await refused.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("databaseVersionUnsupported", body.GetProperty("code").GetString());
        Assert.Contains(message, body.GetProperty("message").GetString());
        Assert.Equal(problem, body.GetProperty("database").GetProperty("problem").GetString());

        var status = await StatusAsync(app);
        Assert.Equal("held", status.GetProperty("state").GetString());
        Assert.Equal(version, status.GetProperty("version").GetInt32());
        Assert.Equal(DataVersion.Current, status.GetProperty("supportedVersion").GetInt32());
        Assert.Equal(problem, status.GetProperty("problem").GetString());
        Assert.Equal(new FileInfo(Database).Length, status.GetProperty("size").GetInt64());
        // With no sign-in, its choices need no code.
        Assert.False(status.GetProperty("codeRequired").GetBoolean());
        Assert.Equal(before, Fingerprint());
    }

    [Fact]
    public async Task A_file_that_isnt_a_database_is_held_too()
    {
        await File.WriteAllTextAsync(Database, "not a database, but long enough for SQLite to look at its header and refuse it");
        string before = Fingerprint();

        var app = await StartAsync();

        var status = await StatusAsync(app);
        Assert.Equal("held", status.GetProperty("state").GetString());
        Assert.Equal("unreadable", status.GetProperty("problem").GetString());
        Assert.Equal(JsonValueKind.Null, status.GetProperty("version").ValueKind);
        Assert.Equal(HttpStatusCode.Conflict, (await app.Client.GetAsync("/api/admin/costs")).StatusCode);
        Assert.Equal(before, Fingerprint());
    }

    [Fact]
    public async Task While_held_every_api_request_but_the_databases_waits_and_the_web_app_is_still_served()
    {
        MakeDatabase(Database, 0);
        string web = Directory.CreateDirectory(Path.Combine(folder, "web")).FullName;
        await File.WriteAllTextAsync(Path.Combine(web, "index.html"), "<!doctype html><title>Lapillos</title>");

        var app = await StartAsync("--webroot", web);

        Assert.Equal(HttpStatusCode.Conflict, (await app.Client.PostAsJsonAsync("/api/journeys", new { concept = "Lava" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await app.Client.GetAsync("/api/models")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await app.Client.GetAsync("/api/search?q=lava")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await app.Client.GetAsync("/api/public/journeys")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync("/api/database")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync("/")).StatusCode);
    }

    [Fact]
    public async Task Deleting_starts_a_new_database_once_the_file_name_is_confirmed()
    {
        MakeDatabase(Database, 0);
        var app = await StartAsync();

        foreach (object? confirm in new object?[] { null, new { }, new { confirm = "" }, new { confirm = "other.db" }, new { confirm = "LAPILLOS.DB" } })
        {
            var refused = confirm is null
                ? await app.Client.PostAsync("/api/database/delete", null)
                : await app.Client.PostAsJsonAsync("/api/database/delete", confirm);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("confirmationRequired", (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
            Assert.Equal(0, UserVersion(Database));
        }

        var deleted = await app.Client.PostAsJsonAsync("/api/database/delete", new { confirm = "lapillos.db" });

        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        var status = await deleted.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ready", status.GetProperty("state").GetString());
        var replaced = status.GetProperty("replaced");
        Assert.Equal("deleted", replaced.GetProperty("action").GetString());
        Assert.Equal(0, replaced.GetProperty("version").GetInt32());
        Assert.Equal("unstamped", replaced.GetProperty("problem").GetString());
        Assert.False(replaced.GetProperty("atStartup").GetBoolean());
        Assert.Equal(DataVersion.Current, UserVersion(Database));
        Assert.Equal(["lapillos.db"], Files());
        Assert.Equal(HttpStatusCode.OK, (await app.Client.PostAsJsonAsync("/api/journeys", new { concept = "Lava" })).StatusCode);
    }

    [Fact]
    public async Task Renaming_keeps_the_old_database_beside_the_new_one_with_its_version_and_the_time()
    {
        const int Newer = DataVersion.Current + 1;
        MakeDatabase(Database, Newer);
        string before = Hash(Database);
        var clock = new Clock();
        var app = await StartAsync(s => s.AddSingleton<TimeProvider>(clock));

        var renamed = await app.Client.PostAsJsonAsync("/api/database/rename", new { confirm = "lapillos.db" });

        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        var replaced = (await renamed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("replaced");
        Assert.Equal("renamed", replaced.GetProperty("action").GetString());
        Assert.Equal($"lapillos-v{Newer}-20261213-054634Z.db", replaced.GetProperty("renamedTo").GetString());
        Assert.Equal([$"lapillos-v{Newer}-20261213-054634Z.db", "lapillos.db"], Files());
        Assert.Equal(before, Hash(Path.Combine(folder, $"lapillos-v{Newer}-20261213-054634Z.db")));
        Assert.Equal(DataVersion.Current, UserVersion(Database));
        Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync("/api/journeys")).StatusCode);
    }

    [Fact]
    public async Task A_held_database_can_be_downloaded_as_it_is_to_keep_it_elsewhere()
    {
        MakeDatabase(Database, 7);
        string before = Fingerprint();
        var app = await StartAsync(s => s.AddSingleton<TimeProvider>(new Clock()));

        var copy = await app.Client.GetAsync("/api/database/copy");

        Assert.Equal(HttpStatusCode.OK, copy.StatusCode);
        Assert.Equal("application/zip", copy.Content.Headers.ContentType?.MediaType);
        Assert.Equal("lapillos-v7-20261213-054634Z.zip", copy.Content.Headers.ContentDisposition?.FileNameStar);
        using var zip = new ZipArchive(await copy.Content.ReadAsStreamAsync());
        var entry = Assert.Single(zip.Entries);
        Assert.Equal("lapillos.db", entry.FullName);
        using var copied = new MemoryStream();
        await using (var opened = await entry.OpenAsync())
        {
            await opened.CopyToAsync(copied);
        }

        Assert.Equal(Hash(Database), Convert.ToHexString(SHA256.HashData(copied.ToArray())));
        Assert.Equal(before, Fingerprint());

        await app.Client.PostAsJsonAsync("/api/database/delete", new { confirm = "lapillos.db" });
        Assert.Equal(HttpStatusCode.Conflict, (await app.Client.GetAsync("/api/database/copy")).StatusCode);
    }

    [Fact]
    public async Task A_name_already_taken_gets_a_number()
    {
        var clock = new Clock();
        await File.WriteAllTextAsync(Path.Combine(folder, "lapillos-v0-20261213-054634Z.db"), "kept from before");
        MakeDatabase(Database, 0);
        var app = await StartAsync(s => s.AddSingleton<TimeProvider>(clock));

        var renamed = await app.Client.PostAsJsonAsync("/api/database/rename", new { confirm = "lapillos.db" });

        Assert.Equal("lapillos-v0-20261213-054634Z-2.db",
            (await renamed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("replaced").GetProperty("renamedTo").GetString());
        Assert.Equal("kept from before", await File.ReadAllTextAsync(Path.Combine(folder, "lapillos-v0-20261213-054634Z.db")));
    }

    [Theory]
    [InlineData("delete")]
    [InlineData("rename")]
    public async Task A_database_in_use_is_never_deleted_or_renamed(string choice)
    {
        var app = await StartAsync();
        Assert.Equal(HttpStatusCode.OK, (await app.Client.PostAsJsonAsync("/api/journeys", new { concept = "Lava" })).StatusCode);

        var refused = await app.Client.PostAsJsonAsync($"/api/database/{choice}", new { confirm = "lapillos.db" });

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("databaseNotHeld", (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(["lapillos.db"], Files());
        Assert.Contains("Lava", (await app.Client.GetFromJsonAsync<JsonElement>("/api/journeys")).GetRawText());
    }

    [Theory]
    [InlineData("delete")]
    [InlineData("rename")]
    public async Task Another_sites_page_cant_choose(string choice)
    {
        MakeDatabase(Database, 0);
        string before = Fingerprint();
        var app = await StartAsync();
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/database/{choice}")
        {
            Content = JsonContent.Create(new { confirm = "lapillos.db" }),
        };
        request.Headers.TryAddWithoutValidation("Sec-Fetch-Site", "cross-site");

        Assert.Equal(HttpStatusCode.Forbidden, (await app.Client.SendAsync(request)).StatusCode);
        Assert.Equal(before, Fingerprint());
        Assert.Equal("held", (await StatusAsync(app)).GetProperty("state").GetString());
    }

    [Fact]
    public async Task The_setting_can_delete_at_startup_for_a_server_with_no_one_to_ask()
    {
        MakeDatabase(Database, 0);

        var app = await StartAsync("--Database:WhenUnsupported", "Delete");

        var status = await StatusAsync(app);
        Assert.Equal("ready", status.GetProperty("state").GetString());
        Assert.Equal("deleted", status.GetProperty("replaced").GetProperty("action").GetString());
        Assert.True(status.GetProperty("replaced").GetProperty("atStartup").GetBoolean());
        Assert.Equal(["lapillos.db"], Files());
        Assert.Equal(DataVersion.Current, UserVersion(Database));
    }

    [Fact]
    public async Task The_setting_can_rename_at_startup_for_a_server_with_no_one_to_ask()
    {
        MakeDatabase(Database, 7);
        var clock = new Clock();

        var app = await StartAsync(s => s.AddSingleton<TimeProvider>(clock), "--Database:WhenUnsupported", "rename");

        var status = await StatusAsync(app);
        Assert.Equal("ready", status.GetProperty("state").GetString());
        Assert.Equal("lapillos-v7-20261213-054634Z.db", status.GetProperty("replaced").GetProperty("renamedTo").GetString());
        Assert.Equal(["lapillos-v7-20261213-054634Z.db", "lapillos.db"], Files());
        Assert.Equal(7, UserVersion(Path.Combine(folder, "lapillos-v7-20261213-054634Z.db")));
    }

    [Fact]
    public async Task The_setting_leaves_a_database_of_this_version_alone()
    {
        var first = await StartAsync();
        Assert.Equal(HttpStatusCode.OK, (await first.Client.PostAsJsonAsync("/api/journeys", new { concept = "Lava" })).StatusCode);
        await first.DisposeAsync();
        apps.Remove(first);

        var app = await StartAsync("--Database:WhenUnsupported", "Delete");

        Assert.Equal(JsonValueKind.Null, (await StatusAsync(app)).GetProperty("replaced").ValueKind);
        Assert.Contains("Lava", (await app.Client.GetFromJsonAsync<JsonElement>("/api/journeys")).GetRawText());
    }

    [Theory]
    [InlineData("Remove")]
    [InlineData("1")]
    public async Task A_setting_that_isnt_one_of_the_three_stops_the_server(string value)
    {
        var refused = await Assert.ThrowsAsync<SettingsException>(() => StartAsync("--Database:WhenUnsupported", value));

        Assert.Contains($"Database:WhenUnsupported is \"{value}\". It is Hold, Delete or Rename.", refused.Message);
    }

    [Fact]
    public async Task An_older_database_with_a_way_up_is_upgraded_on_a_copy_and_kept_as_it_was()
    {
        // A database of this layout, stamped as the version before, stands in for one a step behind.
        await MakeAndStopAsync();
        SetUserVersion(Database, Behind);
        string before = Hash(Database);
        var ran = new List<int>();
        var upgrades = new DatabaseUpgrades([new Step(Behind, async (connection, transaction, ct) =>
        {
            ran.Add(Behind);
            // Run on the copy, not the database itself, in a transaction.
            Assert.EndsWith(".upgrading", connection.DataSource);
            Assert.Same(connection, transaction.Connection);
            await Task.CompletedTask;
        })]);
        var clock = new Clock();

        var app = await StartAsync(s => s.AddSingleton(upgrades).AddSingleton<TimeProvider>(clock));

        Assert.Equal([Behind], ran);
        Assert.Equal("ready", (await StatusAsync(app)).GetProperty("state").GetString());
        Assert.Equal(DataVersion.Current, UserVersion(Database));
        // Named apart from a database the reader renamed, so that clearing old copies never takes one.
        Assert.Equal([$"lapillos-v{Behind}-20261213-054634Z-before-upgrade.db", "lapillos.db"], Files());
        Assert.Equal(before, Hash(Path.Combine(folder, $"lapillos-v{Behind}-20261213-054634Z-before-upgrade.db")));
        Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync("/api/journeys")).StatusCode);
    }

    [Fact]
    public async Task An_upgrade_that_stopped_between_its_last_two_moves_is_finished_when_the_server_starts()
    {
        string kept = $"lapillos-v{Behind}-20261213-054634Z-before-upgrade.db";
        await MakeAndStopAsync();
        SqliteConnection.ClearAllPools();
        Change(Database, "CREATE TABLE Upgraded (Text TEXT)");
        File.Move(Database, Database + ".upgrading");
        File.Copy(Database + ".upgrading", Path.Combine(folder, kept));
        SetUserVersion(Path.Combine(folder, kept), Behind);
        string before = Hash(Path.Combine(folder, kept));
        // Stopped before the old database's own log was moved after it.
        await File.WriteAllTextAsync(Database + "-wal", "the old log");

        var app = await StartAsync();

        Assert.Equal("ready", (await StatusAsync(app)).GetProperty("state").GetString());
        Assert.Equal([kept, kept + "-wal", "lapillos.db"], Files());
        Assert.Equal(before, Hash(Path.Combine(folder, kept)));
        Assert.Equal("the old log", await File.ReadAllTextAsync(Path.Combine(folder, kept + "-wal")));
        Change(Database, "INSERT INTO Upgraded VALUES ('still here')");
    }

    [Fact]
    public async Task A_copy_whose_upgrade_isnt_whole_never_takes_the_databases_place()
    {
        string kept = $"lapillos-v{Behind}-20261213-054634Z-before-upgrade.db";
        await MakeAndStopAsync();
        SqliteConnection.ClearAllPools();
        SetUserVersion(Database, Behind);
        File.Move(Database, Path.Combine(folder, kept));
        await File.WriteAllTextAsync(Database + ".upgrading", "half a copy");
        string before = Hash(Path.Combine(folder, kept));

        var app = await StartAsync();

        Assert.Equal("ready", (await StatusAsync(app)).GetProperty("state").GetString());
        Assert.Equal(before, Hash(Path.Combine(folder, kept)));
        Assert.Equal("half a copy", await File.ReadAllTextAsync(Database + ".upgrading"));
    }

    [Fact]
    public async Task Each_step_is_stamped_as_it_commits_and_its_changes_are_kept()
    {
        await MakeAndStopAsync();
        SetUserVersion(Database, Behind - 1);
        var seen = new List<int>();
        var upgrades = new DatabaseUpgrades(
        [
            new Step(Behind - 1, (connection, transaction, ct) =>
                ExecuteAsync(connection, transaction, "CREATE TABLE StepNotes (Note TEXT); INSERT INTO StepNotes VALUES ('first');", ct)),
            new Step(Behind, async (connection, transaction, ct) =>
            {
                seen.Add(Convert.ToInt32(await ScalarAsync(connection, transaction, "PRAGMA user_version", ct), CultureInfo.InvariantCulture));
                await ExecuteAsync(connection, transaction, "INSERT INTO StepNotes VALUES ('second');", ct);
            }),
        ]);

        await StartAsync(s => s.AddSingleton(upgrades));

        // The second step saw the first's version stamped.
        Assert.Equal([Behind], seen);
        Assert.Equal(DataVersion.Current, UserVersion(Database));
        SqliteConnection.ClearAllPools();
        await using var connection = new SqliteConnection($"Data Source={Database};Mode=ReadOnly;Pooling=false");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT group_concat(Note, ',') FROM StepNotes";
        Assert.Equal("first,second", await command.ExecuteScalarAsync());
    }

    [Fact]
    public async Task A_failed_upgrade_leaves_the_database_as_it_was_and_holds_until_a_build_with_the_step_fixed()
    {
        await MakeAndStopAsync();
        SetUserVersion(Database, Behind - 1);
        string before = Fingerprint();
        var upgrades = new DatabaseUpgrades(
        [
            new Step(Behind - 1, (connection, transaction, ct) => ExecuteAsync(connection, transaction, "CREATE TABLE StepNotes (Note TEXT);", ct)),
            new Step(Behind, (_, _, _) => throw new InvalidOperationException("The upgrade broke\nwith more on a second line")),
        ]);

        // Even with the setting that deletes a database this build can't read: this one it can, once the step is fixed.
        var app = await StartAsync(s => s.AddSingleton(upgrades), "--Database:WhenUnsupported", "Delete");

        Assert.Equal(before, Fingerprint());
        var status = await StatusAsync(app);
        Assert.Equal("held", status.GetProperty("state").GetString());
        Assert.Equal("upgradeFailed", status.GetProperty("problem").GetString());
        Assert.Equal(Behind - 1, status.GetProperty("version").GetInt32());
        Assert.Equal(Behind, status.GetProperty("upgradeFailure").GetProperty("step").GetInt32());
        Assert.Equal("The upgrade broke", status.GetProperty("upgradeFailure").GetProperty("reason").GetString());
        Assert.Contains($"failed at the step from version {Behind} to {DataVersion.Current}: The upgrade broke", status.GetProperty("message").GetString());
        Assert.Equal(JsonValueKind.Null, status.GetProperty("replaced").ValueKind);
        Assert.Equal(HttpStatusCode.Conflict, (await app.Client.GetAsync("/api/journeys")).StatusCode);
        // It can be downloaded as it is.
        Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync("/api/database/copy")).StatusCode);
        await app.DisposeAsync();
        apps.Remove(app);

        var fixedUp = new DatabaseUpgrades(
        [
            new Step(Behind - 1, (connection, transaction, ct) => ExecuteAsync(connection, transaction, "CREATE TABLE StepNotes (Note TEXT);", ct)),
            new Step(Behind, (_, _, _) => Task.CompletedTask),
        ]);
        var again = await StartAsync(s => s.AddSingleton(fixedUp));

        Assert.Equal("ready", (await StatusAsync(again)).GetProperty("state").GetString());
        Assert.Equal(DataVersion.Current, UserVersion(Database));
    }

    [Fact]
    public async Task A_step_that_leaves_a_broken_foreign_key_fails()
    {
        await MakeAndStopAsync();
        SetUserVersion(Database, Behind);
        string before = Fingerprint();
        var upgrades = new DatabaseUpgrades([new Step(Behind, (connection, transaction, ct) =>
            ExecuteAsync(connection, transaction,
                $"INSERT INTO Sessions (Id, PersonId, TokenHash, Device, CreatedAt, LastSeenAt, ExpiresAt, HowSignedIn) " +
                $"VALUES ('{Guid.NewGuid()}', '{Guid.NewGuid()}', 'x', 'd', '2026-12-16', '2026-12-16', '2026-12-17', 'Invite');", ct))]);

        var app = await StartAsync(s => s.AddSingleton(upgrades));

        var status = await StatusAsync(app);
        Assert.Equal("upgradeFailed", status.GetProperty("problem").GetString());
        Assert.Contains("Sessions", status.GetProperty("upgradeFailure").GetProperty("reason").GetString());
        Assert.Equal(before, Fingerprint());
    }

    [Fact]
    public void Upgrades_must_reach_this_version_one_step_at_a_time()
    {
        var upgrades = new DatabaseUpgrades([new Step(Behind - 1, (_, _, _) => Task.CompletedTask), new Step(Behind, (_, _, _) => Task.CompletedTask)]);

        Assert.True(upgrades.CanUpgrade(Behind));
        Assert.True(upgrades.CanUpgrade(Behind - 1));
        Assert.False(upgrades.CanUpgrade(Behind - 2));
        Assert.False(upgrades.CanUpgrade(0));
        Assert.False(upgrades.CanUpgrade(DataVersion.Current));
        Assert.False(DatabaseUpgrades.None.CanUpgrade(Behind));
        Assert.Throws<ArgumentException>(() => new DatabaseUpgrades([new Step(Behind, (_, _, _) => Task.CompletedTask), new Step(Behind, (_, _, _) => Task.CompletedTask)]));
    }

    [Fact]
    public void From_the_first_kept_version_every_version_has_a_step_up_in_this_build()
    {
        for (int version = DatabaseUpgrades.First; version < DataVersion.Current; version++)
        {
            Assert.True(DatabaseUpgrades.BuiltIn.Steps.ContainsKey(version),
                $"There is no step from version {version} to {version + 1} in DatabaseUpgrades.BuiltIn. From version " +
                $"{DatabaseUpgrades.First}, every new version comes with one (docs/adr/0021).");
        }

        Assert.All(DatabaseUpgrades.BuiltIn.Steps.Keys, from => Assert.InRange(from, DatabaseUpgrades.First, DataVersion.Current - 1));
    }

    [Fact]
    public async Task Each_migrations_sql_run_in_turn_makes_a_new_databases_tables()
    {
        // What the upgrade steps run, one migration at a time, has to make what EF Core makes for a new database, or an
        // upgraded database would differ from a new one.
        await MakeAndStopAsync();
        string scripted = Path.Combine(folder, "scripted.db");
        await using (var connection = new SqliteConnection($"Data Source={scripted};Pooling=false"))
        {
            await connection.OpenAsync();
            // EF Core makes its lock table before the first migration, outside any; the steps start from databases that have it.
            string lockTable;
            await using (var made = new SqliteConnection($"Data Source={Database};Mode=ReadOnly;Pooling=false"))
            {
                await made.OpenAsync();
                await using var read = made.CreateCommand();
                read.CommandText = "SELECT sql FROM sqlite_master WHERE name = '__EFMigrationsLock'";
                lockTable = (string)(await read.ExecuteScalarAsync())!;
            }

            await using (var command = connection.CreateCommand())
            {
                command.CommandText = lockTable;
                await command.ExecuteNonQueryAsync();
            }

            await using var db = new LapillosDb(new DbContextOptionsBuilder<LapillosDb>().UseSqlite("Data Source=:memory:").Options);
            foreach (string migration in db.Database.GetMigrations())
            {
                await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync();
                await ExecuteAsync(connection, transaction, DatabaseMigrations.Script(migration), default);
                await transaction.CommitAsync();
            }
        }

        Assert.Equal(Layout(Database), Layout(scripted));
        Assert.Equal(Migrations(Database), Migrations(scripted));
    }

    [Fact]
    public async Task Each_kept_database_from_the_first_kept_version_upgrades_to_this_one_with_its_rows()
    {
        int[] kept = TestDatabases.Versions();
        Assert.Equal(DatabaseUpgrades.First, kept[0]);
        Assert.Equal([.. Enumerable.Range(DatabaseUpgrades.First, DataVersion.Current - DatabaseUpgrades.First + 1)], kept);

        // EF Core's history, as a new database has it, so that a migration added later starts from the right one.
        string[] migrations;
        await using (var db = new LapillosDb(new DbContextOptionsBuilder<LapillosDb>().UseSqlite("Data Source=:memory:").Options))
        {
            migrations = [.. db.Database.GetMigrations()];
        }

        foreach (int version in kept)
        {
            string path = Path.Combine(folder, $"kept-v{version}.db");
            TestDatabases.Build(version, path);
            // The file holds what that version's tables were.
            Assert.Equal(Layouts[version], Layout(path));
            Assert.Equal(version, UserVersion(path));
            var rowsBefore = TestDatabases.Rows(path);

            if (version < DataVersion.Current)
            {
                await DatabaseUpgrades.BuiltIn.RunAsync(path, version, _ => { }, default);
            }

            Assert.Equal(DataVersion.Current, UserVersion(path));
            Assert.Equal(Layouts[DataVersion.Current], Layout(path));
            Assert.Equal(migrations, MigrationIds(path));
            var rowsAfter = TestDatabases.Rows(path);
            foreach (var (table, count) in rowsBefore.Where(r => rowsAfter.ContainsKey(r.Key)))
            {
                Assert.True(rowsAfter[table] == count,
                    $"The table {table} had {count} rows at version {version}, and {rowsAfter[table]} once upgraded.");
            }

            // And this build reads it.
            SqliteConnection.ClearAllPools();
            File.Move(path, Database, overwrite: true);
            var app = await StartAsync();
            Assert.Equal("ready", (await StatusAsync(app)).GetProperty("state").GetString());
            Assert.Contains("Lava", (await app.Client.GetFromJsonAsync<JsonElement>("/api/journeys")).GetRawText());
            await app.DisposeAsync();
            apps.Remove(app);
            SqliteConnection.ClearAllPools();
            File.Delete(Database);
        }
    }

    [Fact]
    public void The_database_on_Fly_records_the_migrations_this_build_has_for_the_first_kept_version()
    {
        // The database deployed on Fly is version 28, made by CreateJourneys, as Databases/v28.sql is: if the check of
        // its migrations didn't let it through, the next deploy would hold.
        Assert.Equal(["20261216012159_CreateJourneys"], DatabaseMigrations.Expected(DatabaseUpgrades.First));
        Assert.Empty(DatabaseMigrations.Expected(DatabaseUpgrades.First - 1));
        Assert.Equal(DatabaseMigrations.Ids.ToArray(), DatabaseMigrations.Expected(DataVersion.Current));
    }

    [Fact]
    public async Task The_kept_database_of_the_first_kept_version_passes_the_check_of_its_migrations()
    {
        TestDatabases.Build(DatabaseUpgrades.First, Database);

        var app = await StartAsync();

        Assert.Equal("ready", (await StatusAsync(app)).GetProperty("state").GetString());
        Assert.Contains("Lava", (await app.Client.GetFromJsonAsync<JsonElement>("/api/journeys")).GetRawText());
    }

    [Fact]
    public async Task A_version_28_database_with_another_migration_is_held_before_any_upgrade()
    {
        TestDatabases.Build(28, Database);
        Change(Database, "UPDATE __EFMigrationsHistory SET MigrationId = '20261215000000_OtherBranch'");
        string before = Fingerprint();

        var app = await StartAsync("--Database:WhenUnsupported", "Delete");

        var status = await StatusAsync(app);
        Assert.Equal("held", status.GetProperty("state").GetString());
        Assert.Equal("otherMigrations", status.GetProperty("problem").GetString());
        Assert.Equal(28, status.GetProperty("version").GetInt32());
        Assert.Equal(before, Fingerprint());
    }

    [Theory]
    // A branch's migration, as a build of a branch leaves it when its version is renumbered before it merges.
    [InlineData("INSERT INTO __EFMigrationsHistory VALUES ('20261217000000_OtherBranch', '11.0.1')", "20261217000000_OtherBranch")]
    // The first migration made again, as before databases were kept.
    [InlineData("UPDATE __EFMigrationsHistory SET MigrationId = '20261215000000_CreateJourneys' WHERE MigrationId = '20261216012159_CreateJourneys'", "20261215000000_CreateJourneys")]
    [InlineData("DROP TABLE __EFMigrationsHistory; CREATE TABLE __EFMigrationsHistory (MigrationId TEXT); INSERT INTO __EFMigrationsHistory VALUES (NULL)", "(NULL)")]
    // No history at all.
    [InlineData("DROP TABLE __EFMigrationsHistory", "records no migrations")]
    // A history table that exists but can't be read.
    [InlineData("ALTER TABLE __EFMigrationsHistory RENAME COLUMN MigrationId TO OtherId", null)]
    public async Task A_database_whose_migrations_arent_this_builds_is_held_as_it_is(string change, string? recorded)
    {
        await MakeAndStopAsync();
        Change(Database, change);
        string before = Fingerprint();

        // Even with the setting that deletes a database this build can't read: it may be the only copy of a branch's work.
        var app = await StartAsync("--Database:WhenUnsupported", "Delete");

        Assert.Equal(before, Fingerprint());
        var status = await StatusAsync(app);
        Assert.Equal("held", status.GetProperty("state").GetString());
        Assert.Equal("otherMigrations", status.GetProperty("problem").GetString());
        Assert.Equal(DataVersion.Current, status.GetProperty("version").GetInt32());
        string? message = status.GetProperty("message").GetString();
        if (recorded is null)
        {
            Assert.Contains("couldn't be read", message);
            Assert.Contains("MigrationId", message);
            Assert.DoesNotContain("renumbered", message);
        }
        else
        {
            Assert.Contains(recorded, message);
            Assert.Contains("20261216012159_CreateJourneys", message);
        }
        Assert.Equal(JsonValueKind.Null, status.GetProperty("replaced").ValueKind);
        Assert.Equal(HttpStatusCode.Conflict, (await app.Client.GetAsync("/api/journeys")).StatusCode);

        // Renaming keeps it, and the new database passes.
        var renamed = await app.Client.PostAsJsonAsync("/api/database/rename", new { confirm = "lapillos.db" });
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        var replaced = (await renamed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("replaced");
        Assert.Equal("otherMigrations", replaced.GetProperty("problem").GetString());
        Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync("/api/journeys")).StatusCode);
    }

    [Fact]
    public void Each_migration_maps_to_the_version_it_makes()
    {
        var ids = DatabaseMigrations.Ids;
        Assert.EndsWith("_CreateJourneys", ids[0]);
        Assert.Equal(["20261216012159_CreateJourneys", "20261216032134_BridgesBetweenConcepts"], DatabaseMigrations.Expected(29));
        // Every version, including the current one, needs its own migration in order (ADR 0021).
        Assert.Equal(Enumerable.Range(DatabaseUpgrades.First, DataVersion.Current - DatabaseUpgrades.First + 1),
            ids.Select(DatabaseMigrations.VersionOf));
    }

    [Fact]
    public async Task This_versions_kept_database_is_written_from_the_one_before()
    {
        if (File.Exists(TestDatabases.PathOf(DataVersion.Current)))
        {
            return;
        }

        // A new version: its kept database is the one before, upgraded by its step, for the test above.
        int newest = TestDatabases.Versions().Max();
        string path = Path.Combine(folder, "next.db");
        TestDatabases.Build(newest, path);
        await DatabaseUpgrades.BuiltIn.RunAsync(path, newest, _ => { }, default);
        await File.WriteAllTextAsync(TestDatabases.PathOf(DataVersion.Current), TestDatabases.Write(path));

        Assert.Fail($"Wrote tests/Lapillos.Tests/Databases/v{DataVersion.Current}.sql from v{newest}.sql, upgraded. Add rows to any " +
            "new table, then commit it.");
    }

    [Fact]
    public async Task Databases_set_aside_by_upgrades_are_cleared_but_the_newest_and_those_renamed_are_kept()
    {
        string[] beforeUpgrades =
        [
            "lapillos-v28-20261216-030000Z-before-upgrade.db", "lapillos-v29-20261220-030000Z-before-upgrade.db",
            "lapillos-v30-20270101-030000Z-before-upgrade.db", "lapillos-v30-20270101-030000Z-2-before-upgrade.db",
        ];
        foreach (string name in beforeUpgrades)
        {
            await File.WriteAllTextAsync(Path.Combine(folder, name), name);
        }

        await File.WriteAllTextAsync(Path.Combine(folder, "lapillos-v28-20261216-030000Z-before-upgrade.db-wal"), "wal");
        await File.WriteAllTextAsync(Path.Combine(folder, "lapillos-v7-20261213-054634Z.db"), "renamed by the reader");
        await File.WriteAllTextAsync(Path.Combine(folder, "other-v28-20261216-030000Z-before-upgrade.db"), "another database's");

        await StartAsync("--Database:KeepBeforeUpgrade", "2");

        Assert.Equal(
        [
            "lapillos-v30-20270101-030000Z-2-before-upgrade.db", "lapillos-v30-20270101-030000Z-before-upgrade.db",
            "lapillos-v7-20261213-054634Z.db", "lapillos.db", "other-v28-20261216-030000Z-before-upgrade.db",
        ], Files());
    }

    [Fact]
    public async Task Three_set_aside_by_upgrades_are_kept_unless_set()
    {
        foreach (string name in new[] { "20261216", "20261217", "20261218", "20261219" })
        {
            await File.WriteAllTextAsync(Path.Combine(folder, $"lapillos-v28-{name}-030000Z-before-upgrade.db"), name);
        }

        await StartAsync();

        Assert.DoesNotContain("lapillos-v28-20261216-030000Z-before-upgrade.db", Files());
        Assert.Equal(3, Files().Count(f => f.EndsWith("-before-upgrade.db", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("1")]
    [InlineData("none")]
    [InlineData("-3")]
    public async Task Keeping_fewer_than_two_stops_the_server(string value)
    {
        var refused = await Assert.ThrowsAsync<SettingsException>(() => StartAsync("--Database:KeepBeforeUpgrade", value));

        Assert.Contains($"Database:KeepBeforeUpgrade is \"{value}\"", refused.Message);
    }

    [Fact]
    public async Task A_journey_file_carries_the_same_version_and_one_of_version_7_is_still_read()
    {
        var app = await StartAsync();
        var started = await (await app.Client.PostAsJsonAsync("/api/journeys", new { concept = "Basalt" })).Content.ReadFromJsonAsync<JsonElement>();
        var file = JsonNode.Parse(await app.Client.GetByteArrayAsync($"/api/journeys/{started.GetProperty("id").GetString()}/export"))!;
        Assert.Equal(DataVersion.Current, (int)file["version"]!);

        file["version"] = 7;
        var imported = await app.Client.PostAsync("/api/journeys/import",
            new ByteArrayContent(Encoding.UTF8.GetBytes(file.ToJsonString())) { Headers = { ContentType = new("application/json") } });

        Assert.Equal(HttpStatusCode.OK, imported.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_database_left_with_changes_beside_it_is_read_with_them(bool another)
    {
        await MakeAndStopAsync();
        // SQLite moves the pages of the -wal file into the database in order: page 1, which says the new size, comes first.
        // This is the folder as a server that stopped right after it leaves it.
        string whole = Path.Combine(folder, "whole.db");
        await using (var connection = new SqliteConnection($"Data Source={Database};Pooling=false"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA wal_autocheckpoint = 0; CREATE TABLE Extra (Text TEXT); " +
                "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 500) INSERT INTO Extra SELECT printf('%.*c', 400, 'x') FROM n;" +
                (another ? "INSERT INTO __EFMigrationsHistory VALUES ('20261217000000_OtherBranch', '11.0.1')" : "");
            await command.ExecuteNonQueryAsync();
            foreach (string part in new[] { "", "-wal" })
            {
                File.Copy(Database + part, whole + part);
                File.Copy(Database + part, whole + ".left" + part);
            }
        }

        Change(whole, "PRAGMA wal_checkpoint(TRUNCATE)");
        byte[] first = (await File.ReadAllBytesAsync(whole))[..4096];
        File.Delete(whole);
        File.Move(whole + ".left", Database, overwrite: true);
        File.Move(whole + ".left-wal", Database + "-wal", overwrite: true);
        await using (var into = File.OpenWrite(Database))
        {
            await into.WriteAsync(first);
        }

        // As left by a server that stopped at once, where SQLite would write it again.
        await File.WriteAllBytesAsync(Database + "-shm", new byte[32768]);
        string before = Fingerprint();
        var app = await StartAsync();

        var status = await StatusAsync(app);
        if (another)
        {
            // Held for what its -wal file says, and left as it was, with no file more.
            Assert.Equal("otherMigrations", status.GetProperty("problem").GetString());
            Assert.Contains("20261217000000_OtherBranch", status.GetProperty("message").GetString());
            Assert.Equal(before, Fingerprint());
        }
        else
        {
            Assert.Equal("ready", status.GetProperty("state").GetString());
            using var scope = app.Services.CreateScope();
            Assert.Equal(500, await scope.ServiceProvider.GetRequiredService<LapillosDb>().Database
                .SqlQuery<int>($"SELECT count(*) AS Value FROM Extra").SingleAsync());
        }
    }

    [Fact]
    public async Task A_database_whose_version_is_still_beside_it_is_read_as_that_version()
    {
        await MakeAndStopAsync();
        Change(Database, $"PRAGMA user_version = {DataVersion.Current - 1}");
        string left = Path.Combine(folder, "left.db");
        await using (var connection = new SqliteConnection($"Data Source={Database};Pooling=false"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"PRAGMA wal_autocheckpoint = 0; PRAGMA user_version = {DataVersion.Current}";
            await command.ExecuteNonQueryAsync();
            File.Copy(Database, left);
            File.Copy(Database + "-wal", left + "-wal");
        }

        File.Move(left, Database, overwrite: true);
        File.Move(left + "-wal", Database + "-wal", overwrite: true);

        var app = await StartAsync();

        Assert.Equal("ready", (await StatusAsync(app)).GetProperty("state").GetString());
    }

    [Fact]
    public async Task Nothing_is_decided_about_a_database_while_another_program_keeps_what_is_beside_it_from_being_read()
    {
        // An empty database: its first page, with no tables and no version.
        Change(Database, "PRAGMA journal_mode = WAL");
        await File.WriteAllBytesAsync(Database + "-wal", new byte[64]);
        Assert.Equal(new DatabaseFound(true, 0, null), DatabaseGate.Inspect(Database));

        // Its only table is beside it, and another program keeps the database to itself.
        File.Delete(Database + "-wal");
        await using var other = new SqliteConnection($"Data Source={Database};Pooling=false");
        await other.OpenAsync();
        await using var command = other.CreateCommand();
        command.CommandText = "PRAGMA locking_mode = EXCLUSIVE; BEGIN IMMEDIATE; CREATE TABLE Extra (Text TEXT); COMMIT";
        await command.ExecuteNonQueryAsync();

        // Its header alone is that of an empty database.
        var refused = Assert.Throws<InvalidOperationException>(() => DatabaseGate.Inspect(Database));
        Assert.StartsWith("Another program has the database", refused.Message);
    }

    [Fact]
    public async Task An_upgrade_fails_when_another_connection_keeps_it_from_being_written_whole()
    {
        await MakeAndStopAsync();
        await using var reader = new SqliteConnection($"Data Source={Database};Pooling=false");
        await reader.OpenAsync();
        await using var command = reader.CreateCommand();
        command.CommandText = "BEGIN; SELECT count(*) FROM Journeys";
        await command.ExecuteScalarAsync();
        Change(Database, "PRAGMA wal_autocheckpoint = 0; CREATE TABLE Extra (Text TEXT)");

        // With no step to run, it only moves everything into the database's own file.
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(
            () => DatabaseUpgrades.BuiltIn.RunAsync(Database, DataVersion.Current, _ => { }, default));
        Assert.StartsWith("Every step worked", failure.Message);
    }

    [Fact]
    public async Task A_database_put_back_from_a_backup_writes_ahead_again()
    {
        await MakeAndStopAsync();
        string copy = Path.Combine(folder, "copy.db");
        Change(Database, $"VACUUM INTO '{copy}'");
        File.Move(copy, Database, overwrite: true);
        Assert.Equal("delete", JournalMode(Database));

        var app = await StartAsync();

        Assert.Equal("ready", (await StatusAsync(app)).GetProperty("state").GetString());
        Assert.Equal("wal", JournalMode(Database));
    }

    private static string? JournalMode(string path)
    {
        using var connection = new SqliteConnection($"Data Source={path};Pooling=false");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode";
        return (string?)command.ExecuteScalar();
    }

    private Task<RunningApp> StartAsync(params string[] settings) => StartAsync(null, settings);

    private async Task<RunningApp> StartAsync(Action<IServiceCollection>? services, params string[] settings)
    {
        var app = await RunningApp.StartAsync(services, ["--Database:Path", Database, .. settings]);
        apps.Add(app);
        return app;
    }

    /// <summary>Starts the server once, so that it makes a new database, and stops it.</summary>
    private async Task MakeAndStopAsync()
    {
        var app = await StartAsync();
        await app.DisposeAsync();
        apps.Remove(app);
    }

    private static async Task<JsonElement> StatusAsync(RunningApp app) =>
        await app.Client.GetFromJsonAsync<JsonElement>("/api/database");

    /// <summary>
    /// The files in the database's folder, but for the choice of model, which isn't the database's, and SQLite's own files
    /// beside the database in use.
    /// </summary>
    private string[] Files() =>
        [.. Directory.GetFiles(folder).Select(f => Path.GetFileName(f))
            .Where(f => !f.EndsWith(".model-choice.json") && f is not ("lapillos.db-wal" or "lapillos.db-shm"))
            .Order(StringComparer.Ordinal)];

    /// <summary>Every file in the folder, with when it was written and its content, so that nothing can change unseen.</summary>
    private string Fingerprint()
    {
        SqliteConnection.ClearAllPools();
        return string.Join(";", Directory.GetFiles(folder).Order(StringComparer.Ordinal)
            .Where(f => !f.EndsWith(".model-choice.json"))
            .Select(f => $"{Path.GetFileName(f)}={File.GetLastWriteTimeUtc(f):O}={Hash(f)}"));
    }

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    /// <summary>A database with a table, as an earlier or later build might leave it, stamped with this version.</summary>
    private static void MakeDatabase(string path, int version)
    {
        using var connection = new SqliteConnection($"Data Source={path};Pooling=false");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE Journeys (Id TEXT PRIMARY KEY, Name TEXT); INSERT INTO Journeys VALUES ('1', 'Lava');";
        command.ExecuteNonQuery();
        command.CommandText = $"PRAGMA user_version = {version}";
        command.ExecuteNonQuery();
    }

    /// <summary>Stamps a database with a version. From the first kept version, it also leaves EF Core's history with only
    /// the migrations of that version, as the server checks them.</summary>
    private static void SetUserVersion(string path, int version)
    {
        using var connection = new SqliteConnection($"Data Source={path};Pooling=false");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA user_version = {version}";
        command.ExecuteNonQuery();
        if (version >= DatabaseUpgrades.First)
        {
            command.CommandText = "DELETE FROM __EFMigrationsHistory WHERE MigrationId > $last";
            command.Parameters.AddWithValue("$last", DatabaseMigrations.Expected(version)[^1]);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>Runs SQL on a database, outside the server.</summary>
    private static void Change(string path, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={path};Pooling=false");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static int UserVersion(string path)
    {
        using var connection = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=false");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    /// <summary>A hash of the tables. EF Core writes the SQL that makes a table with the system's line endings, so the
    /// same tables read \r\n on Windows and \n elsewhere: each becomes \n, to give one hash everywhere.</summary>
    internal static string Layout(string path)
    {
        using var connection = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=false");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT type, name, tbl_name, sql FROM sqlite_master ORDER BY type, name";
        using var reader = command.ExecuteReader();
        var all = new StringBuilder();
        while (reader.Read())
        {
            all.Append(reader.GetString(0)).Append('|').Append(reader.GetString(1)).Append('|').Append(reader.GetString(2)).Append('|')
                .Append(reader.IsDBNull(3) ? "" : reader.GetString(3).ReplaceLineEndings("\n")).Append('\n');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(all.ToString())));
    }

    /// <summary>The migrations EF Core has recorded as run.</summary>
    private static string Migrations(string path)
    {
        using var connection = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=false");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT group_concat(MigrationId || ' ' || ProductVersion, ';') FROM (SELECT * FROM __EFMigrationsHistory ORDER BY MigrationId)";
        return (string)command.ExecuteScalar()!;
    }

    private static string[] MigrationIds(string path)
    {
        using var connection = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=false");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId";
        using var reader = command.ExecuteReader();
        var ids = new List<string>();
        while (reader.Read())
        {
            ids.Add(reader.GetString(0));
        }

        return [.. ids];
    }

    private static async Task ExecuteAsync(SqliteConnection connection, SqliteTransaction transaction, string sql, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(ct);
    }

    private static async Task<object?> ScalarAsync(SqliteConnection connection, SqliteTransaction transaction, string sql, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(ct);
    }

    /// <summary>A step for the tests, from what it is given to do.</summary>
    private sealed class Step(int from, Func<SqliteConnection, SqliteTransaction, CancellationToken, Task> run) : DatabaseStep
    {
        public override int From => from;

        public override Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct) =>
            run(connection, transaction, ct);
    }

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 13, 5, 46, 34, TimeSpan.Zero);
    }
}
