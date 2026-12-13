using System.Net;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lapillos.Tests;

/// <summary>
/// Who each request is, in each sign-in mode: None mode's owner, and Links mode's setup link, sessions and cookie.
/// Access mode's are in <see cref="CloudflareAccessTests"/>.
/// </summary>
public sealed class SignInTests : IAsyncDisposable
{
    private const string Links = "http://127.0.0.1";

    private readonly LogRecorder logs = new();
    private readonly Clock clock = new();
    private readonly List<RunningApp> apps = [];
    private readonly List<HttpClient> clients = [];
    private readonly string folder = Directory.CreateTempSubdirectory("lapillos-sign-in-").FullName;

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

        Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public async Task With_no_sign_in_everyone_is_the_one_admin_named_by_the_reader_name_setting()
    {
        var app = await StartAsync("--Reader:Name", "Ada");

        var status = await GetJsonAsync(app.Client, "/api/sign-in");
        var me = await GetJsonAsync(app.Client, "/api/me");
        var started = await (await app.Client.PostAsJsonAsync("/api/journeys", new { concept = "Lava" })).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal("none", status.GetProperty("mode").GetString());
        Assert.Equal("Ada", status.GetProperty("person").GetProperty("name").GetString());
        Assert.Equal(People.Owner, me.GetProperty("id").GetGuid());
        Assert.Equal("admin", me.GetProperty("role").GetString());
        Assert.Equal(JsonValueKind.Null, me.GetProperty("email").ValueKind);
        Assert.Equal("Ada", started.GetProperty("reader").GetString());
        Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync("/api/admin/costs")).StatusCode);
        Assert.Null(logs.Newest("SetupLink"));
    }

    [Fact]
    public async Task A_name_given_in_the_app_is_kept_over_the_setting()
    {
        string database = Path.Combine(folder, "lapillos.db");
        var app = await StartAsync("--Reader:Name", "Ada", "--Database:Path", database);

        var renamed = await app.Client.PutAsJsonAsync("/api/me", new { name = "  Ada Lovelace " });
        var empty = await app.Client.PutAsJsonAsync("/api/me", new { name = " " });
        await app.DisposeAsync();
        apps.Remove(app);
        var again = await StartAsync("--Reader:Name", "Someone else", "--Database:Path", database);

        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal("nameInvalid", await CodeAsync(empty));
        Assert.Equal("Ada Lovelace", (await GetJsonAsync(again.Client, "/api/me")).GetProperty("name").GetString());
    }

    [Fact]
    public async Task With_no_sign_in_there_are_no_links_to_use()
    {
        var app = await StartAsync();

        var looked = await app.Client.PostAsJsonAsync("/api/invites/look", new { token = new string('a', 43) });

        Assert.Equal(HttpStatusCode.NotFound, looked.StatusCode);
        Assert.Equal("linkUnknown", await CodeAsync(looked));
        Assert.Equal("[]", await app.Client.GetStringAsync("/api/me/sessions"));
    }

    [Fact]
    public async Task Health_answers_without_a_session_and_says_nothing_else()
    {
        var app = await StartAsync(Mode("Links"));

        var health = await app.Client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal("Healthy", await health.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task With_links_nobody_gets_in_without_a_session()
    {
        var app = await StartAsync(Mode("Links"));

        var refused = await app.Client.GetAsync("/api/journeys");
        var written = await app.Client.PostAsJsonAsync("/api/journeys", new { concept = "Lava" });
        var status = await GetJsonAsync(app.Client, "/api/sign-in");

        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Equal("signedOut", await CodeAsync(refused));
        Assert.Equal("Lapillos", refused.Headers.WwwAuthenticate.Single().Scheme);
        Assert.True(refused.Headers.CacheControl?.NoStore);
        Assert.Equal(HttpStatusCode.Unauthorized, written.StatusCode);
        Assert.Equal("links", status.GetProperty("mode").GetString());
        Assert.Equal(JsonValueKind.Null, status.GetProperty("person").ValueKind);
        // The web app is served to everyone: only the api needs a session.
        Assert.NotEqual(HttpStatusCode.Unauthorized, (await app.Client.GetAsync("/")).StatusCode);
    }

    [Fact]
    public async Task The_setup_link_in_the_log_makes_the_first_admin_and_signs_them_in()
    {
        var app = await StartAsync(Mode("Links"));
        string? link = logs.Newest("SetupLink");
        string token = link!.Split('#')[1];

        var looked = await GetJsonAsync(app.Client, "/api/invites/look", new { token });
        var noEmail = await app.Client.PostAsJsonAsync("/api/invites/accept", new { token, name = "Ada" });
        var accepted = await app.Client.PostAsJsonAsync("/api/invites/accept", new { token, name = "Ada", email = "ada@example.com" });
        var me = await GetJsonAsync(app.Client, "/api/me");

        Assert.StartsWith($"{Links}/setup#", link);
        Assert.True(looked.GetProperty("setup").GetBoolean());
        Assert.Equal("admin", looked.GetProperty("role").GetString());
        Assert.Equal("emailInvalid", await CodeAsync(noEmail));
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        string cookie = accepted.Headers.GetValues("Set-Cookie").Single();
        Assert.StartsWith("lapillos=", cookie);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("max-age=2592000", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(People.Owner, me.GetProperty("id").GetGuid());
        Assert.Equal("ada@example.com", me.GetProperty("email").GetString());
        Assert.False(me.GetProperty("emailConfirmed").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync("/api/admin/costs")).StatusCode);
    }

    [Fact]
    public async Task The_setup_link_works_once_even_when_two_take_it_at_the_same_time()
    {
        var app = await StartAsync(Mode("Links"));
        string token = SetupToken();
        var other = NewClient(app);

        var both = await Task.WhenAll(
            app.Client.PostAsJsonAsync("/api/invites/accept", new { token, name = "Ada", email = "ada@example.com" }),
            other.PostAsJsonAsync("/api/invites/accept", new { token, name = "Bea", email = "bea@example.com" }));
        var later = await NewClient(app).PostAsJsonAsync("/api/invites/accept", new { token, name = "Cy", email = "cy@example.com" });

        Assert.Single(both, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(both, r => r.StatusCode == HttpStatusCode.Gone);
        Assert.Equal(HttpStatusCode.Gone, later.StatusCode);
        Assert.Equal("linkUsed", await CodeAsync(later));
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        Assert.Single(db.People);
        Assert.Single(db.Sessions);
    }

    [Fact]
    public async Task Each_start_replaces_the_setup_link_until_an_admin_can_sign_in()
    {
        string database = Path.Combine(folder, "lapillos.db");
        var first = await StartAsync(Mode("Links", "--Database:Path", database));
        string before = SetupToken();
        await first.DisposeAsync();
        apps.Remove(first);

        var app = await StartAsync(Mode("Links", "--Database:Path", database));
        var replaced = await app.Client.PostAsJsonAsync("/api/invites/accept", new { token = before, name = "Ada", email = "ada@example.com" });
        var accepted = await app.Client.PostAsJsonAsync("/api/invites/accept", new { token = SetupToken(), name = "Ada", email = "ada@example.com" });
        await app.DisposeAsync();
        apps.Remove(app);
        string? signedUp = logs.Newest("SetupLink");
        await StartAsync(Mode("Links", "--Database:Path", database));

        Assert.Equal("linkRevoked", await CodeAsync(replaced));
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        // With an admin who can sign in, no new setup link is made.
        Assert.Equal(signedUp, logs.Newest("SetupLink"));
    }

    [Fact]
    public async Task What_the_owner_made_with_no_sign_in_stays_theirs_once_they_take_the_setup_link()
    {
        string database = Path.Combine(folder, "lapillos.db");
        var open = await StartAsync("--Database:Path", database);
        var made = await (await open.Client.PostAsJsonAsync("/api/journeys", new { concept = "Lava" })).Content.ReadFromJsonAsync<JsonElement>();
        await open.DisposeAsync();
        apps.Remove(open);

        var app = await StartAsync(Mode("Links", "--Database:Path", database));
        await app.Client.PostAsJsonAsync("/api/invites/accept", new { token = SetupToken(), name = "Ada", email = "ada@example.com" });

        var library = await GetJsonAsync(app.Client, "/api/journeys");
        Assert.Equal(1, library.GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync($"/api/journeys/{made.GetProperty("id").GetGuid()}")).StatusCode);
    }

    [Fact]
    public async Task A_reader_cant_change_settings_model_keys_or_sources_or_see_costs()
    {
        var app = await StartAsync(Mode("Links"));
        await app.Client.PostAsJsonAsync("/api/invites/accept", new { token = SetupToken(), name = "Ada", email = "ada@example.com" });
        var reader = await AcceptReaderInviteAsync(app, "Bea", "bea@example.com");

        var me = await GetJsonAsync(reader, "/api/me");
        var costs = await reader.GetAsync("/api/admin/costs");
        var switched = await reader.PutAsJsonAsync("/api/models/current", new { provider = "scripted" });
        var tested = await reader.PostAsync("/api/models/gemini/test", null);
        var updated = await reader.PostAsync("/api/sources/git/repositories/NitroDevs/lapillos/update", null);
        var started = await reader.PostAsJsonAsync("/api/journeys", new { concept = "Lava" });

        Assert.Equal("reader", me.GetProperty("role").GetString());
        foreach (var refused in new[] { costs, switched, tested, updated })
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Equal("adminOnly", await CodeAsync(refused));
        }
        Assert.True(started.IsSuccessStatusCode);
        // Each Person sees only their own journeys.
        Assert.Equal(0, (await GetJsonAsync(app.Client, "/api/journeys")).GetProperty("total").GetInt32());
        Assert.Equal(1, (await GetJsonAsync(reader, "/api/journeys")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Signing_out_ends_the_session_and_the_cookie()
    {
        var app = await StartAsync(Mode("Links"));
        await app.Client.PostAsJsonAsync("/api/invites/accept", new { token = SetupToken(), name = "Ada", email = "ada@example.com" });

        var signedOut = await app.Client.PostAsync("/api/sign-out", null);

        Assert.Equal(HttpStatusCode.NoContent, signedOut.StatusCode);
        Assert.Contains("max-age=0", signedOut.Headers.GetValues("Set-Cookie").Single(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.Client.GetAsync("/api/me")).StatusCode);
        await using var scope = app.Services.CreateAsyncScope();
        Assert.Empty(scope.ServiceProvider.GetRequiredService<LapillosDb>().Sessions);
    }

    [Fact]
    public async Task Devices_are_listed_and_can_be_signed_out_from_another()
    {
        var app = await StartAsync(Mode("Links"));
        app.Client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Gecko/20100101 Firefox/140.0");
        await app.Client.PostAsJsonAsync("/api/invites/accept", new { token = SetupToken(), name = "Ada", email = "ada@example.com" });
        var phone = await SignInAgainAsync(app, People.Owner, "Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) Version/18.0 Mobile Safari/604.1");

        var sessions = (await GetJsonAsync(app.Client, "/api/me/sessions")).EnumerateArray().ToList();
        var current = sessions.Single(s => s.GetProperty("current").GetBoolean());
        var other = sessions.Single(s => !s.GetProperty("current").GetBoolean());
        var ended = await app.Client.DeleteAsync($"/api/me/sessions/{other.GetProperty("id").GetGuid()}");
        var phoneSignedOut = await phone.DeleteAsync($"/api/me/sessions/{current.GetProperty("id").GetGuid()}");

        Assert.Equal("Firefox on Windows", current.GetProperty("device").GetString());
        Assert.Equal("Safari on iPhone", other.GetProperty("device").GetString());
        Assert.Equal(HttpStatusCode.NoContent, ended.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, phoneSignedOut.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task A_session_in_use_is_renewed_and_one_left_runs_out()
    {
        var app = await StartAsync(Mode("Links"));
        await app.Client.PostAsJsonAsync("/api/invites/accept", new { token = SetupToken(), name = "Ada", email = "ada@example.com" });

        clock.Now += TimeSpan.FromHours(2);
        var soon = await app.Client.GetAsync("/api/me");
        clock.Now += TimeSpan.FromDays(25);
        var renewed = await app.Client.GetAsync("/api/me");
        clock.Now += TimeSpan.FromDays(29);
        var stillIn = await app.Client.GetAsync("/api/me");
        clock.Now += TimeSpan.FromDays(31);
        var runOut = await app.Client.GetAsync("/api/me");

        Assert.False(soon.Headers.Contains("Set-Cookie"));
        Assert.Contains("max-age=2592000", renewed.Headers.GetValues("Set-Cookie").Single(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.OK, stillIn.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, runOut.StatusCode);
        Assert.Equal("signedOut", await CodeAsync(runOut));
    }

    [Fact]
    public async Task A_removed_person_is_signed_out()
    {
        var app = await StartAsync(Mode("Links"));
        await app.Client.PostAsJsonAsync("/api/invites/accept", new { token = SetupToken(), name = "Ada", email = "ada@example.com" });
        var reader = await AcceptReaderInviteAsync(app, "Bea", "bea@example.com");
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var bea = db.People.Single(p => p.Name == "Bea");
            bea.RemovedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await reader.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task An_invite_for_an_address_taken_by_someone_else_is_refused()
    {
        var app = await StartAsync(Mode("Links"));
        await app.Client.PostAsJsonAsync("/api/invites/accept", new { token = SetupToken(), name = "Ada", email = "ada@example.com" });
        string token = await AddInviteAsync(app, PersonRole.Reader);

        var taken = await NewClient(app).PostAsJsonAsync("/api/invites/accept", new { token, name = "Bea", email = "ADA@example.com" });
        var unknown = await NewClient(app).PostAsJsonAsync("/api/invites/accept", new { token = Tokens.New(), name = "Bea" });
        var accepted = await NewClient(app).PostAsJsonAsync("/api/invites/accept", new { token, name = "Bea" });

        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        Assert.Equal("emailTaken", await CodeAsync(taken));
        Assert.Equal("linkUnknown", await CodeAsync(unknown));
        // Refused, the invite was not used up: without an address, a reader needs none.
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }

    [Fact]
    public async Task An_invite_that_has_run_out_says_so()
    {
        var app = await StartAsync(Mode("Links"));
        string token = await AddInviteAsync(app, PersonRole.Reader);
        clock.Now += TimeSpan.FromDays(8);

        var looked = await app.Client.PostAsJsonAsync("/api/invites/look", new { token });

        Assert.Equal(HttpStatusCode.Gone, looked.StatusCode);
        Assert.Equal("linkExpired", await CodeAsync(looked));
    }

    [Theory]
    [InlineData("--SignIn:Mode", "Everyone", "SignIn:Mode is \"Everyone\"")]
    [InlineData("--SignIn:Mode", "1", "SignIn:Mode is \"1\"")]
    [InlineData("--Access:Enabled", "true", "Access:Enabled is replaced by SignIn:Mode")]
    [InlineData("--SignIn:Mode", "Links", "SignIn:PublicUrl is not set")]
    [InlineData("--SignIn:SessionDays", "0", "SignIn:SessionDays is \"0\"")]
    public async Task Sign_in_settings_that_cant_be_used_stop_the_server_starting(string setting, string value, string message)
    {
        var refused = await Assert.ThrowsAsync<SettingsException>(() => StartAsync(setting, value));

        Assert.Contains(message, refused.Message);
    }

    [Theory]
    [InlineData("https://lapillos.example.com/app", null, "with no path after it")]
    [InlineData("lapillos.example.com", null, "with no path after it")]
    [InlineData("http://lapillos.example.com", null, "over plain HTTP")]
    [InlineData("http://lapillos.example.com", "true", null)]
    [InlineData("https://lapillos.example.com/", null, null)]
    public async Task Links_go_over_https_unless_plain_http_is_allowed(string publicUrl, string? allowHttp, string? message)
    {
        string[] settings = ["--SignIn:Mode", "Links", "--SignIn:PublicUrl", publicUrl, .. allowHttp is null ? [] : new[] { "--SignIn:AllowHttp", allowHttp }];

        if (message is null)
        {
            await StartAsync(settings);
            Assert.StartsWith($"{publicUrl.TrimEnd('/')}/setup#", logs.Newest("SetupLink"));
        }
        else
        {
            Assert.Contains(message, (await Assert.ThrowsAsync<SettingsException>(() => StartAsync(settings))).Message);
        }
    }

    [Fact]
    public async Task Over_https_the_cookie_is_secure_and_kept_to_the_host()
    {
        var app = await StartAsync("--SignIn:Mode", "Links", "--SignIn:PublicUrl", "https://lapillos.example.com");

        var accepted = await app.Client.PostAsJsonAsync("/api/invites/accept", new { token = SetupToken(), name = "Ada", email = "ada@example.com" });

        string cookie = accepted.Headers.GetValues("Set-Cookie").Single();
        Assert.StartsWith("__Host-lapillos=", cookie);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", cookie, StringComparison.OrdinalIgnoreCase);
    }

    private static string[] Mode(string mode, params string[] more) => ["--SignIn:Mode", mode, "--SignIn:PublicUrl", Links, .. more];

    private async Task<RunningApp> StartAsync(params string[] settings)
    {
        var app = await RunningApp.StartAsync(
            s => s.AddSingleton<TimeProvider>(clock).AddSingleton<ILoggerProvider>(logs), settings);
        apps.Add(app);
        return app;
    }

    private string SetupToken() => logs.Newest("SetupLink")!.Split('#')[1];

    /// <param name="cookies">Whether it keeps the cookies it is given, as a browser does.</param>
    private HttpClient NewClient(RunningApp app, bool cookies = true)
    {
        var client = new HttpClient(new HttpClientHandler { UseCookies = cookies }) { BaseAddress = app.Client.BaseAddress };
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        clients.Add(client);
        return client;
    }

    /// <summary>An invite put straight in the database, as an admin's would be.</summary>
    private async Task<string> AddInviteAsync(RunningApp app, PersonRole role)
    {
        string token = Tokens.New();
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        var now = clock.GetUtcNow().UtcDateTime;
        db.Invites.Add(new Invite
        {
            Id = Guid.CreateVersion7(),
            TokenHash = Tokens.Hash(token),
            Role = role,
            CreatedById = People.Owner,
            CreatedAt = now,
            ExpiresAt = now.AddDays(7),
        });
        await db.SaveChangesAsync();
        return token;
    }

    private async Task<HttpClient> AcceptReaderInviteAsync(RunningApp app, string name, string email)
    {
        string token = await AddInviteAsync(app, PersonRole.Reader);
        var client = NewClient(app);
        var accepted = await client.PostAsJsonAsync("/api/invites/accept", new { token, name, email });
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        return client;
    }

    /// <summary>A second device for the same Person, as a sign-in link will make, with its own cookie.</summary>
    private async Task<HttpClient> SignInAgainAsync(RunningApp app, Guid personId, string userAgent)
    {
        var client = NewClient(app, cookies: false);
        client.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        string token = Tokens.New();
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        var now = clock.GetUtcNow().UtcDateTime;
        db.Sessions.Add(new Session
        {
            Id = Guid.CreateVersion7(),
            PersonId = personId,
            TokenHash = Tokens.Hash(token),
            Device = People.Device(userAgent),
            CreatedAt = now,
            LastSeenAt = now.AddMinutes(-1),
            ExpiresAt = now.AddDays(30),
            HowSignedIn = HowSignedIn.CopiedLink,
        });
        await db.SaveChangesAsync();
        client.DefaultRequestHeaders.Add("Cookie", $"{SignInSettings.PlainCookie}={token}");
        return client;
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string address, object? body = null)
    {
        var response = body is null ? await client.GetAsync(address) : await client.PostAsJsonAsync(address, body);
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
