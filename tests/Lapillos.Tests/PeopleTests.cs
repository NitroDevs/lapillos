using System.Net;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lapillos.Tests;

/// <summary>
/// What an admin does with invites and People, the sign-in links an admin copies, what a reader may use of personal
/// Sources, and the header the server asks for on changes once sign-in is on.
/// </summary>
public sealed class PeopleTests : IAsyncDisposable
{
    private const string Links = "http://127.0.0.1";

    private readonly LogRecorder logs = new();
    private readonly Clock clock = new();
    private readonly List<RunningApp> apps = [];
    private readonly List<HttpClient> clients = [];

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
    }

    [Fact]
    public async Task An_admin_makes_an_invite_and_sees_it_used()
    {
        var app = await StartWithAdminAsync();

        var made = await GetJsonAsync(app.Client, "/api/admin/invites", new { role = "reader", note = "  Mum ", days = 3 });
        string link = made.GetProperty("link").GetString()!;
        var invite = made.GetProperty("invite");
        var listed = await GetJsonAsync(app.Client, "/api/admin/invites");
        var reader = NewClient(app);
        await GetJsonAsync(reader, "/api/invites/accept", new { token = link.Split('#')[1], name = "Bea" });
        var used = (await GetJsonAsync(app.Client, "/api/admin/invites"))[0];

        Assert.StartsWith($"{Links}/invite#", link);
        Assert.False(made.GetProperty("sent").GetBoolean());
        Assert.Equal(("reader", "Mum", "open", "Ada"),
            (invite.GetProperty("role").GetString(), invite.GetProperty("note").GetString(), invite.GetProperty("state").GetString(),
                invite.GetProperty("createdBy").GetProperty("name").GetString()));
        Assert.Equal(clock.Now.UtcDateTime.AddDays(3), invite.GetProperty("expiresAt").GetDateTime());
        // The setup link that made the first admin isn't an admin's invite, so isn't listed.
        Assert.Equal(1, listed.GetArrayLength());
        Assert.Equal(("used", "Bea"), (used.GetProperty("state").GetString(), used.GetProperty("usedBy").GetProperty("name").GetString()));
        Assert.Equal("reader", (await GetJsonAsync(reader, "/api/me")).GetProperty("role").GetString());
    }

    [Fact]
    public async Task An_invite_copied_again_gets_a_new_link_and_the_old_one_stops_working()
    {
        var app = await StartWithAdminAsync();
        var made = await GetJsonAsync(app.Client, "/api/admin/invites", new { role = "admin" });
        var id = made.GetProperty("invite").GetProperty("id").GetGuid();
        string old = made.GetProperty("link").GetString()!.Split('#')[1];

        var again = await GetJsonAsync(app.Client, $"/api/admin/invites/{id}/link", new { });
        string token = again.GetProperty("link").GetString()!.Split('#')[1];
        var oldLooked = await app.Client.PostAsJsonAsync("/api/invites/look", new { token = old });
        var looked = await GetJsonAsync(app.Client, "/api/invites/look", new { token });

        Assert.NotEqual(old, token);
        Assert.Equal(id, again.GetProperty("invite").GetProperty("id").GetGuid());
        Assert.Equal("linkUnknown", await CodeAsync(oldLooked));
        Assert.Equal("admin", looked.GetProperty("role").GetString());
    }

    [Fact]
    public async Task A_revoked_invite_cant_be_used_or_copied_and_a_used_one_cant_be_revoked()
    {
        var app = await StartWithAdminAsync();
        var revoked = await GetJsonAsync(app.Client, "/api/admin/invites", new { role = "reader" });
        var revokedId = revoked.GetProperty("invite").GetProperty("id").GetGuid();
        var used = await GetJsonAsync(app.Client, "/api/admin/invites", new { role = "reader" });
        await GetJsonAsync(NewClient(app), "/api/invites/accept", new { token = used.GetProperty("link").GetString()!.Split('#')[1], name = "Bea" });
        var usedId = used.GetProperty("invite").GetProperty("id").GetGuid();

        var first = await app.Client.DeleteAsync($"/api/admin/invites/{revokedId}");
        var second = await app.Client.DeleteAsync($"/api/admin/invites/{revokedId}");
        var accepted = await NewClient(app).PostAsJsonAsync("/api/invites/accept",
            new { token = revoked.GetProperty("link").GetString()!.Split('#')[1], name = "Cy" });
        var copied = await app.Client.PostAsync($"/api/admin/invites/{revokedId}/link", null);
        var usedRevoked = await app.Client.DeleteAsync($"/api/admin/invites/{usedId}");
        var usedCopied = await app.Client.PostAsync($"/api/admin/invites/{usedId}/link", null);
        var unknown = await app.Client.DeleteAsync($"/api/admin/invites/{Guid.NewGuid()}");
        var states = (await GetJsonAsync(app.Client, "/api/admin/invites")).EnumerateArray()
            .ToDictionary(i => i.GetProperty("id").GetGuid(), i => i.GetProperty("state").GetString());

        Assert.Equal((HttpStatusCode.NoContent, HttpStatusCode.NoContent), (first.StatusCode, second.StatusCode));
        Assert.Equal("linkRevoked", await CodeAsync(accepted));
        Assert.Equal((HttpStatusCode.Gone, "linkRevoked"), (copied.StatusCode, await CodeAsync(copied)));
        Assert.Equal((HttpStatusCode.Gone, "linkUsed"), (usedRevoked.StatusCode, await CodeAsync(usedRevoked)));
        Assert.Equal("linkUsed", await CodeAsync(usedCopied));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(("revoked", "used"), (states[revokedId], states[usedId]));
    }

    [Fact]
    public async Task An_invite_that_ran_out_is_listed_as_expired()
    {
        var app = await StartWithAdminAsync();
        var made = await GetJsonAsync(app.Client, "/api/admin/invites", new { role = "reader", days = 1 });
        clock.Now += TimeSpan.FromDays(2);

        var listed = (await GetJsonAsync(app.Client, "/api/admin/invites"))[0];
        var copied = await app.Client.PostAsync($"/api/admin/invites/{made.GetProperty("invite").GetProperty("id").GetGuid()}/link", null);

        Assert.Equal("expired", listed.GetProperty("state").GetString());
        Assert.Equal("linkExpired", await CodeAsync(copied));
    }

    [Theory]
    [InlineData(null, null, null, null, "roleInvalid")]
    [InlineData("owner", null, null, null, "roleInvalid")]
    [InlineData("reader", 0, null, null, "daysInvalid")]
    [InlineData("reader", 31, null, null, "daysInvalid")]
    [InlineData("reader", null, "x", null, "noteInvalid")]
    [InlineData("reader", null, null, "not an address", "emailInvalid")]
    [InlineData("reader", null, null, "ADA@example.com", "emailTaken")]
    public async Task An_invite_that_cant_be_made_says_why(string? role, int? days, string? note, string? email, string code)
    {
        var app = await StartWithAdminAsync();

        var response = await app.Client.PostAsJsonAsync("/api/admin/invites",
            new { role, days, note = note is null ? null : new string('x', 101), email });

        Assert.Equal(code, await CodeAsync(response));
        Assert.Equal(0, (await GetJsonAsync(app.Client, "/api/admin/invites")).GetArrayLength());
    }

    [Fact]
    public async Task Only_admins_see_or_change_invites_and_people()
    {
        var app = await StartWithAdminAsync();
        var reader = await AddReaderAsync(app, "Bea", "bea@example.com");
        var readerId = (await GetJsonAsync(reader, "/api/me")).GetProperty("id").GetGuid();

        var refused = new[]
        {
            await reader.GetAsync("/api/admin/invites"),
            await reader.PostAsJsonAsync("/api/admin/invites", new { role = "admin" }),
            await reader.GetAsync("/api/admin/people"),
            await reader.PutAsJsonAsync($"/api/admin/people/{readerId}", new { role = "admin" }),
            await reader.PostAsync($"/api/admin/people/{readerId}/sign-in-link", null),
            await reader.DeleteAsync($"/api/admin/people/{People.Owner}"),
        };

        foreach (var response in refused)
        {
            Assert.Equal((HttpStatusCode.Forbidden, "adminOnly"), (response.StatusCode, await CodeAsync(response)));
        }

        Assert.Equal("reader", (await GetJsonAsync(reader, "/api/me")).GetProperty("role").GetString());
    }

    [Fact]
    public async Task With_no_sign_in_there_are_no_invites_or_sign_in_links_to_make()
    {
        var app = await StartAsync();

        var invite = await app.Client.PostAsJsonAsync("/api/admin/invites", new { role = "reader" });
        var link = await app.Client.PostAsync($"/api/admin/people/{People.Owner}/sign-in-link", null);
        var people = await GetJsonAsync(app.Client, "/api/admin/people");

        Assert.Equal((HttpStatusCode.Conflict, "notInThisMode"), (invite.StatusCode, await CodeAsync(invite)));
        Assert.Equal((HttpStatusCode.Conflict, "notInThisMode"), (link.StatusCode, await CodeAsync(link)));
        Assert.Equal(People.Owner, Assert.Single(people.EnumerateArray()).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task People_are_listed_with_their_sessions_and_journeys()
    {
        var app = await StartWithAdminAsync();
        var reader = await AddReaderAsync(app, "Bea", "bea@example.com");
        await GetJsonAsync(reader, "/api/journeys", new { concept = "Lava" });
        await GetJsonAsync(reader, "/api/journeys", new { concept = "Ash" });

        var people = await GetJsonAsync(app.Client, "/api/admin/people");

        Assert.Equal(["Ada", "Bea"], people.EnumerateArray().Select(p => p.GetProperty("name").GetString()));
        var bea = people[1];
        Assert.Equal(("bea@example.com", "reader", 1, 2, false),
            (bea.GetProperty("email").GetString(), bea.GetProperty("role").GetString(), bea.GetProperty("sessions").GetInt32(),
                bea.GetProperty("journeys").GetInt32(), bea.GetProperty("removed").GetBoolean()));
        Assert.Equal(clock.Now.UtcDateTime, bea.GetProperty("lastSeenAt").GetDateTime());
    }

    [Fact]
    public async Task An_admin_changes_a_persons_role_name_and_address_but_the_last_admin_stays_one()
    {
        var app = await StartWithAdminAsync();
        var reader = await AddReaderAsync(app, "Bea", "bea@example.com");
        var bea = (await GetJsonAsync(reader, "/api/me")).GetProperty("id").GetGuid();

        var lastAdmin = await app.Client.PutAsJsonAsync($"/api/admin/people/{People.Owner}", new { role = "reader" });
        var promoted = await PutJsonAsync(app.Client, $"/api/admin/people/{bea}", new { role = "admin", name = " Beatrice ", email = "B@Example.com" });
        var taken = await app.Client.PutAsJsonAsync($"/api/admin/people/{bea}", new { email = "ada@example.com" });
        var badRole = await app.Client.PutAsJsonAsync($"/api/admin/people/{bea}", new { role = "owner" });
        var demoted = await PutJsonAsync(reader, $"/api/admin/people/{People.Owner}", new { role = "reader" });
        var lastAgain = await reader.PutAsJsonAsync($"/api/admin/people/{bea}", new { role = "reader" });
        var unknown = await reader.PutAsJsonAsync($"/api/admin/people/{Guid.NewGuid()}", new { name = "Cy" });

        Assert.Equal((HttpStatusCode.Conflict, "lastAdmin"), (lastAdmin.StatusCode, await CodeAsync(lastAdmin)));
        Assert.Equal(("admin", "Beatrice", "B@Example.com", false),
            (promoted.GetProperty("role").GetString(), promoted.GetProperty("name").GetString(), promoted.GetProperty("email").GetString(),
                promoted.GetProperty("emailConfirmed").GetBoolean()));
        Assert.Equal((HttpStatusCode.Conflict, "emailTaken"), (taken.StatusCode, await CodeAsync(taken)));
        Assert.Equal("roleInvalid", await CodeAsync(badRole));
        Assert.Equal("reader", demoted.GetProperty("role").GetString());
        Assert.Equal((HttpStatusCode.Conflict, "lastAdmin"), (lastAgain.StatusCode, await CodeAsync(lastAgain)));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        // Ada is now a reader.
        var adaNow = await app.Client.GetAsync("/api/admin/people");
        Assert.Equal((HttpStatusCode.Forbidden, "adminOnly"), (adaNow.StatusCode, await CodeAsync(adaNow)));
    }

    [Fact]
    public async Task A_removed_person_loses_sign_in_keeps_their_journeys_and_their_address_can_be_invited_again()
    {
        var app = await StartWithAdminAsync();
        var reader = await AddReaderAsync(app, "Bea", "bea@example.com");
        var bea = (await GetJsonAsync(reader, "/api/me")).GetProperty("id").GetGuid();
        await GetJsonAsync(reader, "/api/journeys", new { concept = "Lava" });
        string link = (await GetJsonAsync(app.Client, $"/api/admin/people/{bea}/sign-in-link", new { })).GetProperty("link").GetString()!;

        var removed = await app.Client.DeleteAsync($"/api/admin/people/{bea}");
        var again = await app.Client.DeleteAsync($"/api/admin/people/{bea}");
        var changed = await app.Client.PutAsJsonAsync($"/api/admin/people/{bea}", new { name = "Bea" });
        var self = await app.Client.DeleteAsync($"/api/admin/people/{People.Owner}");
        var signedIn = await NewClient(app).PostAsJsonAsync("/api/sign-in/link", new { token = link.Split('#')[1] });
        var listed = (await GetJsonAsync(app.Client, "/api/admin/people"))[1];
        var invited = await GetJsonAsync(app.Client, "/api/admin/invites", new { role = "reader", email = "bea@example.com" });
        var newcomer = NewClient(app);
        await GetJsonAsync(newcomer, "/api/invites/accept", new { token = invited.GetProperty("link").GetString()!.Split('#')[1], name = "Bea" });

        Assert.Equal((HttpStatusCode.NoContent, HttpStatusCode.NoContent), (removed.StatusCode, again.StatusCode));
        Assert.Equal(HttpStatusCode.Unauthorized, (await reader.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, changed.StatusCode);
        Assert.Equal((HttpStatusCode.Conflict, "lastAdmin"), (self.StatusCode, await CodeAsync(self)));
        Assert.Equal("linkUnknown", await CodeAsync(signedIn));
        Assert.Equal((true, 1, 0), (listed.GetProperty("removed").GetBoolean(), listed.GetProperty("journeys").GetInt32(), listed.GetProperty("sessions").GetInt32()));
        Assert.NotEqual(bea, (await GetJsonAsync(newcomer, "/api/me")).GetProperty("id").GetGuid());
        Assert.Equal(0, (await GetJsonAsync(newcomer, "/api/journeys")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task A_copied_sign_in_link_signs_its_person_in_once_within_a_day()
    {
        var app = await StartWithAdminAsync();
        var reader = await AddReaderAsync(app, "Bea", "bea@example.com");
        var bea = (await GetJsonAsync(reader, "/api/me")).GetProperty("id").GetGuid();

        var copied = await GetJsonAsync(app.Client, $"/api/admin/people/{bea}/sign-in-link", new { });
        string token = copied.GetProperty("link").GetString()!.Split('#')[1];
        var device = NewClient(app);
        var signedIn = await GetJsonAsync(device, "/api/sign-in/link", new { token });
        var twice = await NewClient(app).PostAsJsonAsync("/api/sign-in/link", new { token });
        string late = (await GetJsonAsync(app.Client, $"/api/admin/people/{bea}/sign-in-link", new { })).GetProperty("link").GetString()!;
        clock.Now += TimeSpan.FromHours(25);
        var expired = await NewClient(app).PostAsJsonAsync("/api/sign-in/link", new { token = late.Split('#')[1] });
        var unknown = await NewClient(app).PostAsJsonAsync("/api/sign-in/link", new { token = Tokens.New() });
        var nobody = await app.Client.PostAsync($"/api/admin/people/{Guid.NewGuid()}/sign-in-link", null);

        Assert.StartsWith($"{Links}/sign-in#", copied.GetProperty("link").GetString());
        Assert.Equal(clock.Now.UtcDateTime.AddHours(-1), copied.GetProperty("expiresAt").GetDateTime());
        Assert.Equal(bea, signedIn.GetProperty("id").GetGuid());
        Assert.Equal(bea, (await GetJsonAsync(device, "/api/me")).GetProperty("id").GetGuid());
        Assert.Equal((HttpStatusCode.Gone, "linkUsed"), (twice.StatusCode, await CodeAsync(twice)));
        Assert.Equal((HttpStatusCode.Gone, "linkExpired"), (expired.StatusCode, await CodeAsync(expired)));
        Assert.Equal("linkUnknown", await CodeAsync(unknown));
        Assert.Equal(HttpStatusCode.NotFound, nobody.StatusCode);
        // Taking the link doesn't confirm the address: only an emailed one would.
        Assert.False((await GetJsonAsync(device, "/api/me")).GetProperty("emailConfirmed").GetBoolean());
    }

    [Fact]
    public async Task An_admin_signs_a_person_out_everywhere()
    {
        var app = await StartWithAdminAsync();
        var reader = await AddReaderAsync(app, "Bea", "bea@example.com");
        var bea = (await GetJsonAsync(reader, "/api/me")).GetProperty("id").GetGuid();

        var signedOut = await app.Client.PostAsync($"/api/admin/people/{bea}/sign-out", null);

        Assert.Equal(HttpStatusCode.NoContent, signedOut.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await reader.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task With_sign_in_on_a_change_must_come_from_the_app()
    {
        var app = await StartWithAdminAsync();
        using var plain = new HttpClient { BaseAddress = app.Client.BaseAddress };

        var change = await plain.PostAsJsonAsync("/api/invites/look", new { token = Tokens.New() });
        var read = await plain.GetAsync("/api/sign-in");
        var none = await StartAsync();
        using var noSignIn = new HttpClient { BaseAddress = none.Client.BaseAddress };
        var started = await noSignIn.PostAsJsonAsync("/api/journeys", new { concept = "Lava" });

        Assert.Equal((HttpStatusCode.Forbidden, "requestRefused"), (change.StatusCode, await CodeAsync(change)));
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        // With no sign-in there is no cookie to borrow, so nothing more is asked of a change.
        Assert.Equal(HttpStatusCode.OK, started.StatusCode);
    }

    [Fact]
    public async Task A_reader_doesnt_see_or_use_personal_sources_unless_one_is_open_to_everyone()
    {
        var app = await StartWithAdminAsync("--Zotero:Scripted", "true");
        var reader = await AddReaderAsync(app, "Bea", "bea@example.com");

        string?[] adminSources = Ids(await GetJsonAsync(app.Client, "/api/sources"));
        string?[] readerSources = Ids(await GetJsonAsync(reader, "/api/sources"));
        var journey = await GetJsonAsync(reader, "/api/journeys", new { concept = "Lava", useZotero = true });
        var items = await reader.GetAsync("/api/sources/zotero/items");

        Assert.Contains("zotero", adminSources);
        Assert.DoesNotContain("zotero", readerSources);
        Assert.Contains("wikipedia", readerSources);
        Assert.False(journey.GetProperty("useZotero").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, items.StatusCode);

        var open = await StartWithAdminAsync("--Zotero:Scripted", "true", "--Sources:zotero:Everyone", "true");
        var everyone = await AddReaderAsync(open, "Bea", "bea@example.com");
        var opened = await GetJsonAsync(everyone, "/api/journeys", new { concept = "Lava", useZotero = true });

        Assert.Contains("zotero", Ids(await GetJsonAsync(everyone, "/api/sources")));
        Assert.True(opened.GetProperty("useZotero").GetBoolean());
    }

    [Fact]
    public async Task A_reader_cant_make_a_personal_source_their_default_and_each_person_has_their_own()
    {
        var app = await StartWithAdminAsync("--Zotero:Scripted", "true");
        var reader = await AddReaderAsync(app, "Bea", "bea@example.com");

        var saved = await reader.PutAsJsonAsync("/api/me/default-sources", new { sources = new[] { "zotero", "wikipedia" } });
        var adminSaved = await app.Client.PutAsJsonAsync("/api/me/default-sources", new { sources = new[] { "zotero" } });

        Assert.Equal(["wikipedia"], Defaults(await saved.Content.ReadFromJsonAsync<JsonElement>()));
        Assert.Equal(["zotero"], Defaults(await adminSaved.Content.ReadFromJsonAsync<JsonElement>()));
        Assert.Equal(["wikipedia"], Defaults(await GetJsonAsync(reader, "/api/sources")));
        Assert.Equal(["zotero"], Defaults(await GetJsonAsync(app.Client, "/api/sources")));
        var journey = await GetJsonAsync(reader, "/api/journeys", new { concept = "Lava" });
        Assert.Equal(["wikipedia"], journey.GetProperty("sources").EnumerateArray().Select(s => s.GetString()!));
    }

    private static string[] Defaults(JsonElement json) => [.. json.GetProperty("defaults").EnumerateArray().Select(s => s.GetString()!)];

    [Fact]
    public void A_reader_may_use_public_repositories_but_not_folders_on_the_servers_disk_unless_git_is_open_to_everyone()
    {
        var reader = new SourceGrant(false, new HashSet<string>());
        var open = new SourceGrant(false, new HashSet<string> { "git" });

        Assert.True(reader.MayUse("git"));
        Assert.True(reader.MayUseItem("git", "NitroDevs/lapillos:project:src/Lapillos/Lapillos.csproj"));
        Assert.False(reader.MayUseItem("git", "~/example:project:src/Example/Example.csproj"));
        Assert.True(open.MayUseItem("git", "~/example"));
        Assert.True(reader.MayUse("wikipedia"));
        Assert.False(reader.MayUse("zotero"));
        // A Source this build doesn't know is taken to be personal.
        Assert.False(reader.MayUse("someday"));
        Assert.True(SourceGrant.Everything.MayUseItem("zotero", "ABC"));
    }

    [Fact]
    public async Task A_setting_that_opens_a_source_must_be_true_or_false()
    {
        var error = await Assert.ThrowsAsync<SettingsException>(() => StartAsync("--Sources:zotero:Everyone", "yes"));

        Assert.Contains("Sources:zotero:Everyone", error.Message);
    }

    private static string?[] Ids(JsonElement sources) =>
        [.. sources.GetProperty("sources").EnumerateArray().Select(s => s.GetProperty("id").GetString())];

    private async Task<RunningApp> StartAsync(params string[] settings)
    {
        var app = await RunningApp.StartAsync(
            s => s.AddSingleton<TimeProvider>(clock).AddSingleton<ILoggerProvider>(logs), settings);
        apps.Add(app);
        return app;
    }

    /// <summary>A server in Links mode whose own client is Ada, the first admin, signed in through the setup link.</summary>
    private async Task<RunningApp> StartWithAdminAsync(params string[] more)
    {
        var app = await StartAsync(["--SignIn:Mode", "Links", "--SignIn:PublicUrl", Links, .. more]);
        string token = logs.Newest("SetupLink")!.Split('#')[1];
        await GetJsonAsync(app.Client, "/api/invites/accept", new { token, name = "Ada", email = "ada@example.com" });
        return app;
    }

    private async Task<HttpClient> AddReaderAsync(RunningApp app, string name, string email)
    {
        var made = await GetJsonAsync(app.Client, "/api/admin/invites", new { role = "reader" });
        var client = NewClient(app);
        await GetJsonAsync(client, "/api/invites/accept", new { token = made.GetProperty("link").GetString()!.Split('#')[1], name, email });
        return client;
    }

    private HttpClient NewClient(RunningApp app)
    {
        var client = new HttpClient { BaseAddress = app.Client.BaseAddress };
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        clients.Add(client);
        return client;
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string address, object? body = null)
    {
        var response = body is null ? await client.GetAsync(address) : await client.PostAsJsonAsync(address, body);
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<JsonElement> PutJsonAsync(HttpClient client, string address, object body)
    {
        var response = await client.PutAsJsonAsync(address, body);
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
