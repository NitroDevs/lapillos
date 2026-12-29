using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Tokens;

namespace Lapillos.Tests;

/// <summary>
/// The server with Access on, as deployed. Cloudflare can't be reached from tests, so keys made here stand in for the
/// team's, published by a stand-in for its certs address.
/// </summary>
public sealed class CloudflareAccessTests : IAsyncDisposable
{
    private const string Team = "lapillos.cloudflareaccess.com";
    private const string Issuer = $"https://{Team}";
    private const string Audience = "4714c1358e65fe4b408ad6d432a5f878f08194bdb4752441fd56faefa9b2b6f2";
    private const string Email = "reader@example.com";

    private readonly RsaSecurityKey key = NewKey("key-1");
    private readonly PublishedKeys published = new();
    private readonly Clock clock = new();
    private readonly string webRoot = Path.Combine(Path.GetTempPath(), $"lapillos-web-{Guid.NewGuid()}");
    private readonly LogRecorder logs = new();
    private RunningApp? started;

    public CloudflareAccessTests() => published.Keys.Add(key);

    public async ValueTask DisposeAsync()
    {
        if (started is not null)
        {
            await started.DisposeAsync();
        }

        if (Directory.Exists(webRoot))
        {
            Directory.Delete(webRoot, recursive: true);
        }
    }

    [Fact]
    public async Task A_request_through_access_is_let_in()
    {
        var app = await StartAsync();

        Assert.Equal(HttpStatusCode.OK, (await GetAsync(app, "/api/journeys", Token(key))).StatusCode);
        Assert.Equal([$"{Issuer}/cdn-cgi/access/certs"], published.Addresses.Distinct());
    }

    [Fact]
    public async Task Every_request_needs_the_token_and_writes_nothing_without_it()
    {
        var app = await StartAsync();

        foreach (string? address in new[] { "/api/journeys", "/api/search?q=lava", "/api/nothing" })
        {
            await AssertSignInAgainAsync(await GetAsync(app, address, token: null));
        }

        foreach (string? address in new[] { "/", "/journeys", "/nothing" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(app, address, token: null)).StatusCode);
        }

        await AssertSignInAgainAsync(await app.Client.PostAsJsonAsync("/api/journeys", new { concept = "Lava" }));

        var library = await GetAsync(app, "/api/journeys", Token(key));
        Assert.Equal(0, (await library.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task A_public_link_and_the_files_its_page_needs_are_let_in_without_the_token()
    {
        var app = await StartAsync();
        var journey = await (await SendAsync(app, HttpMethod.Post, "/api/journeys", new { concept = "Lava" }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var on = await SendAsync(app, HttpMethod.Put, $"/api/journeys/{journey.GetProperty("id").GetString()}/public", new { });
        string link = (await on.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("link").GetString()!;
        Assert.StartsWith("https://lapillos.example.com/p/", link);
        string token = link[(link.LastIndexOf('/') + 1)..];

        Assert.Equal(HttpStatusCode.OK, (await GetAsync(app, $"/api/public/{token}", token: null)).StatusCode);
        var page = await GetAsync(app, $"/p/{token}", token: null);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal("noindex", page.Headers.GetValues("X-Robots-Tag").Single());
        Assert.Equal("no-referrer", page.Headers.GetValues("Referrer-Policy").Single());
        foreach (string file in new[] { "/favicon.svg", "/manifest.webmanifest", "/icons/180.png" })
        {
            Assert.Equal(HttpStatusCode.OK, (await GetAsync(app, file, token: null)).StatusCode);
        }

        // So is the Public list, and the page that shows it, as nobody signed out of Access reaches the root.
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(app, "/api/public/journeys", token: null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(app, "/p", token: null)).StatusCode);

        // Nothing else is: not the rest of the api, the app's own pages, or a path that only starts like a public one.
        await AssertSignInAgainAsync(await GetAsync(app, "/api/journeys", token: null));
        await AssertSignInAgainAsync(await GetAsync(app, $"/api/publicx/{token}", token: null));
        foreach (string address in new[] { "/", "/journeys", $"/px/{token}" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(app, address, token: null)).StatusCode);
        }
    }

    [Fact]
    public async Task An_api_request_whose_sign_in_has_run_out_is_told_to_sign_in_again()
    {
        var app = await StartAsync();

        var response = await GetAsync(app, "/api/journeys", Token(key, expires: DateTime.UtcNow.AddMinutes(-5)));

        await AssertSignInAgainAsync(response);
    }

    [Fact]
    public async Task A_page_whose_sign_in_has_run_out_is_refused_as_before()
    {
        var app = await StartAsync();

        var response = await GetAsync(app, "/", Token(key, expires: DateTime.UtcNow.AddMinutes(-5)));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync());
    }

    public static TheoryData<string, Func<RsaSecurityKey, string>> RefusedTokens => new()
    {
        { "expired, and signed with a key the team never published", _ => Token(NewKey("key-1"), expires: DateTime.UtcNow.AddMinutes(-5)) },
        { "expired, and for another Access application", k => Token(k, audience: "another-application", expires: DateTime.UtcNow.AddMinutes(-5)) },
        { "for another Access application", k => Token(k, audience: "another-application") },
        { "without an audience", k => Token(k, audience: null) },
        { "from another team", k => Token(k, issuer: "https://someone-else.cloudflareaccess.com") },
        { "not signed", k => Token(null) },
        { "not a token", _ => "not.a.token" },
        { "signed with a key that has the team key's name", _ => Token(NewKey("key-1")) },
        { "signed with a key the team never published", _ => Token(NewKey("key-unknown")) },
        { "signed with a shared secret", _ => HmacToken() },
    };

    [Theory]
    [MemberData(nameof(RefusedTokens))]
    public async Task A_token_that_access_didnt_issue_for_this_app_is_refused(string what, Func<RsaSecurityKey, string> token)
    {
        var app = await StartAsync();

        var response = await GetAsync(app, "/api/journeys", token(key));

        Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"A token {what} was answered {response.StatusCode}.");
        Assert.Equal(AccessRefusal.AccessRefused, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_token_with_one_audience_rather_than_a_list_is_let_in()
    {
        var app = await StartAsync();

        Assert.Equal(HttpStatusCode.OK, (await GetAsync(app, "/api/journeys", Token(key, audienceList: false))).StatusCode);
    }

    [Fact]
    public async Task A_new_signing_key_is_read_when_a_token_is_signed_with_it()
    {
        var app = await StartAsync();
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(app, "/api/journeys", Token(key))).StatusCode);
        var rotated = NewKey("key-2");
        published.Keys.Add(rotated);
        clock.Now += TimeSpan.FromSeconds(31);

        Assert.Equal(HttpStatusCode.OK, (await GetAsync(app, "/api/journeys", Token(rotated))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(app, "/api/journeys", Token(rotated))).StatusCode);
        Assert.Equal(2, published.Addresses.Count);
    }

    [Fact]
    public async Task Tokens_signed_with_unknown_keys_cant_have_the_keys_read_again_and_again()
    {
        var app = await StartAsync();

        for (int i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(app, "/api/journeys", Token(NewKey($"made-up-{i}")))).StatusCode);
            clock.Now += TimeSpan.FromSeconds(5);
        }

        Assert.Single(published.Addresses);
    }

    [Fact]
    public async Task Keys_are_read_again_each_hour()
    {
        var app = await StartAsync();
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(app, "/api/journeys", Token(key))).StatusCode);

        clock.Now += TimeSpan.FromMinutes(61);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(app, "/api/journeys", Token(key))).StatusCode);

        Assert.Equal(2, published.Addresses.Count);
    }

    [Fact]
    public async Task Keys_read_before_are_kept_while_cloudflare_cant_be_reached()
    {
        var app = await StartAsync();
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(app, "/api/journeys", Token(key))).StatusCode);
        published.Unreachable = true;
        clock.Now += TimeSpan.FromMinutes(61);

        Assert.Equal(HttpStatusCode.OK, (await GetAsync(app, "/api/journeys", Token(key))).StatusCode);
        Assert.Equal(2, published.Addresses.Count);
    }

    [Fact]
    public async Task Keys_are_read_once_not_for_every_request()
    {
        var app = await StartAsync();

        for (int i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await GetAsync(app, "/api/journeys", Token(key))).StatusCode);
        }

        Assert.Single(published.Addresses);
    }

    [Fact]
    public async Task When_the_keys_cant_be_read_nobody_is_let_in()
    {
        published.Unreachable = true;
        var app = await StartAsync(becomeAdmin: false);

        var response = await GetAsync(app, "/api/journeys", Token(key));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(AccessRefusal.AccessUnavailable, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await GetAsync(app, "/", Token(key))).StatusCode);
    }

    [Theory]
    [InlineData(Email, HttpStatusCode.OK)]
    [InlineData("Reader@Example.com", HttpStatusCode.OK)]
    [InlineData("someone@example.com", HttpStatusCode.Forbidden)]
    public async Task Allowed_emails_narrow_who_access_lets_in(string email, HttpStatusCode expected)
    {
        var app = await StartAsync("--Access:AllowedEmails", $" other@example.com ; {Email}");

        Assert.Equal(expected, (await GetAsync(app, "/api/journeys", Token(key, email: email))).StatusCode);
    }

    [Fact]
    public async Task The_team_domain_may_be_copied_as_an_address()
    {
        var app = await StartAsync("--Access:TeamDomain", $"https://{Team}/");

        Assert.Equal(HttpStatusCode.OK, (await GetAsync(app, "/api/journeys", Token(key))).StatusCode);
    }

    [Fact]
    public async Task Requests_from_other_sites_are_still_refused_with_a_token()
    {
        var app = await StartAsync();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/journeys") { Content = JsonContent.Create(new { concept = "Lava" }) };
        request.Headers.Add(CloudflareAccess.TokenHeader, Token(key));
        request.Headers.Add("Sec-Fetch-Site", "cross-site");

        Assert.Equal(HttpStatusCode.Forbidden, (await app.Client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Requests_from_other_sites_without_a_token_are_refused_too()
    {
        var app = await StartAsync();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/journeys") { Content = JsonContent.Create(new { concept = "Lava" }) };
        request.Headers.Add("Sec-Fetch-Site", "cross-site");

        Assert.False((await app.Client.SendAsync(request)).IsSuccessStatusCode);
        var library = await GetAsync(app, "/api/journeys", Token(key));
        Assert.Equal(0, (await library.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task The_reader_is_the_person_with_the_email_access_signed_them_in_with()
    {
        var app = await StartAsync("--Reader:Name", "Someone else");
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/journeys") { Content = JsonContent.Create(new { concept = "Lava" }) };
        request.Headers.Add(CloudflareAccess.TokenHeader, Token(key));

        var journey = await (await app.Client.SendAsync(request)).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal("Ada", journey.GetProperty("reader").GetString());
        Assert.Equal("Ada", journey.GetProperty("concepts")[0].GetProperty("reader").GetString());
    }

    [Fact]
    public async Task Someone_access_lets_in_who_isnt_a_person_here_is_told_they_havent_been_invited()
    {
        var app = await StartAsync();

        var refused = await GetAsync(app, "/api/journeys", Token(key, email: "stranger@example.com"));
        var status = await GetAsync(app, "/api/sign-in", Token(key, email: "stranger@example.com"));

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("notInvited", (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        var said = await status.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("access", said.GetProperty("mode").GetString());
        Assert.Equal(JsonValueKind.Null, said.GetProperty("person").ValueKind);
        Assert.Equal("stranger@example.com", said.GetProperty("accessEmail").GetString());
    }

    [Fact]
    public async Task The_setup_link_binds_the_access_email_to_the_first_admin()
    {
        var app = await StartAsync(becomeAdmin: false);
        string? token = SetupToken();

        var accepted = await SendAsync(app, HttpMethod.Post, "/api/invites/accept", new { token, name = "Ada", email = "other@example.com" });
        var me = await (await GetAsync(app, "/api/me", Token(key))).Content.ReadFromJsonAsync<JsonElement>();
        var again = await SendAsync(app, HttpMethod.Post, "/api/invites/accept", new { token, name = "Ada" });

        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Equal(Email, me.GetProperty("email").GetString());
        Assert.True(me.GetProperty("emailConfirmed").GetBoolean());
        Assert.Equal("admin", me.GetProperty("role").GetString());
        Assert.Equal(HttpStatusCode.Gone, again.StatusCode);
        Assert.Equal("linkUsed", (await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_journey_file_is_imported_only_through_access()
    {
        var app = await StartAsync();
        string file = """{ "format": "lapillos-journey", "version": 6 }""";

        var refused = await app.Client.PostAsync("/api/journeys/import", new StringContent(file, System.Text.Encoding.UTF8, "application/json"));
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/journeys/import")
        {
            Content = new StringContent(file, System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add(CloudflareAccess.TokenHeader, Token(key));
        var read = await app.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        // Let in, it is read, and found incomplete.
        Assert.Equal(HttpStatusCode.BadRequest, read.StatusCode);
    }

    [Fact]
    public async Task A_held_database_is_deleted_only_by_someone_access_let_in_who_has_the_code_from_the_log()
    {
        Directory.CreateDirectory(webRoot);
        string database = Path.Combine(webRoot, "held.db");
        await using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={database};Pooling=false"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE Journeys (Id TEXT)";
            await command.ExecuteNonQueryAsync();
        }
        var app = await StartAsync(becomeAdmin: false, "--Database:Path", database);
        string? code = logs.Newest("HeldDatabaseCode");

        var refused = await app.Client.PostAsJsonAsync("/api/database/delete", new { confirm = "held.db", code });
        await AssertSignInAgainAsync(refused);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.Client.GetAsync("/api/database")).StatusCode);
        var status = await (await GetAsync(app, "/api/database", Token(key))).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("held", status.GetProperty("state").GetString());
        Assert.True(status.GetProperty("codeRequired").GetBoolean());
        var withoutCode = await SendAsync(app, HttpMethod.Post, "/api/database/delete", new { confirm = "held.db" });
        var wrongCode = await SendAsync(app, HttpMethod.Post, "/api/database/delete", new { confirm = "held.db", code = "AAAAAAAAAAAA" });
        Assert.Equal(HttpStatusCode.Forbidden, withoutCode.StatusCode);
        Assert.Equal("codeRequired", (await withoutCode.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, wrongCode.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(app, "/api/database/copy", Token(key))).StatusCode);

        var deleted = await SendAsync(app, HttpMethod.Post, "/api/database/delete", new { confirm = "held.db", code });

        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        var ready = await (await GetAsync(app, "/api/database", Token(key))).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(ready.GetProperty("codeRequired").GetBoolean());
        // The new database has no admin who can sign in, so a setup link is printed for it.
        Assert.NotNull(SetupToken());
    }

    [Fact]
    public async Task Without_access_no_token_is_needed()
    {
        await using var app = await RunningApp.StartAsync();

        Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync("/api/journeys")).StatusCode);
    }

    [Theory]
    [InlineData("Access:TeamDomain", "", "Access:TeamDomain is not set")]
    [InlineData("Access:TeamDomain", "http://lapillos.cloudflareaccess.com", "is not a domain")]
    [InlineData("Access:TeamDomain", "lapillos", "is not a domain")]
    [InlineData("Access:Audience", "", "Access:Audience is not set")]
    [InlineData("Access:AllowedEmails", "reader@example.com;reader", "\"reader\", which is not an email address")]
    public async Task Access_on_without_its_settings_stops_the_server_starting(string setting, string value, string message)
    {
        var refused = await Assert.ThrowsAsync<SettingsException>(() => StartAsync(becomeAdmin: false, $"--{setting}={value}"));

        Assert.Contains(message, refused.Message);
    }

    private Task<RunningApp> StartAsync(params string[] settings) => StartAsync(becomeAdmin: true, settings);

    /// <param name="becomeAdmin">Whether reader@example.com takes the setup link, as Ada, first.</param>
    private async Task<RunningApp> StartAsync(bool becomeAdmin, params string[] settings)
    {
        Directory.CreateDirectory(webRoot);
        await File.WriteAllTextAsync(Path.Combine(webRoot, "index.html"), "<!doctype html><title>Lapillos</title>");
        await File.WriteAllTextAsync(Path.Combine(webRoot, "favicon.svg"), "<svg/>");
        await File.WriteAllTextAsync(Path.Combine(webRoot, "manifest.webmanifest"), "{}");
        Directory.CreateDirectory(Path.Combine(webRoot, "icons"));
        await File.WriteAllBytesAsync(Path.Combine(webRoot, "icons", "180.png"), Images.Png);
        started = await RunningApp.StartAsync(
            s => s.AddKeyedSingleton<IDocumentRetriever>(CloudflareAccess.Certs, published).AddSingleton<TimeProvider>(clock)
                .AddSingleton<Microsoft.Extensions.Logging.ILoggerProvider>(logs),
            ["--webroot", webRoot, "--SignIn:Mode", "Access", "--SignIn:PublicUrl", "https://lapillos.example.com",
                "--Access:TeamDomain", Team, "--Access:Audience", Audience, .. settings]);
        if (becomeAdmin)
        {
            var accepted = await SendAsync(started, HttpMethod.Post, "/api/invites/accept", new { token = SetupToken(), name = "Ada" });
            Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        }
        return started;
    }

    /// <summary>The token in the newest setup link in the log, after its <c>#</c>.</summary>
    private string? SetupToken() => logs.Newest("SetupLink")?.Split('#')[1];

    private Task<HttpResponseMessage> SendAsync(RunningApp app, HttpMethod method, string address, object body)
    {
        var request = new HttpRequestMessage(method, address) { Content = JsonContent.Create(body) };
        request.Headers.Add(CloudflareAccess.TokenHeader, Token(key));
        return app.Client.SendAsync(request);
    }

    /// <summary>What the web app looks for to ask the reader to sign in again.</summary>
    private static async Task AssertSignInAgainAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("CloudflareAccess", response.Headers.WwwAuthenticate.Single().Scheme);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var refusal = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("signInExpired", refusal.GetProperty("code").GetString());
        Assert.Equal("Your sign-in has run out. Sign in again to go on.", refusal.GetProperty("message").GetString());
    }

    private static Task<HttpResponseMessage> GetAsync(RunningApp app, string address, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, address);
        if (token is not null)
        {
            request.Headers.Add(CloudflareAccess.TokenHeader, token);
        }

        return app.Client.SendAsync(request);
    }

    private static RsaSecurityKey NewKey(string id) => new(RSA.Create(2048)) { KeyId = id };

    /// <summary>A token as Access makes it: RS256, its audience a list holding the application's AUD tag.</summary>
    private static string Token(
        RsaSecurityKey? key, string? audience = Audience, bool audienceList = true, string issuer = Issuer,
        DateTime? expires = null, string email = Email)
    {
        var expiry = expires ?? DateTime.UtcNow.AddHours(1);
        var claims = new Dictionary<string, object> { ["email"] = email, ["type"] = "app", ["sub"] = "6a1bc9f1-0e1c-4f59-a3c2-2f6c0b1f0b6e" };
        if (audience is not null)
        {
            claims["aud"] = audienceList ? new[] { audience } : audience;
        }

        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Claims = claims,
            IssuedAt = expiry.AddHours(-2),
            NotBefore = expiry.AddHours(-2),
            Expires = expiry,
            SigningCredentials = key is null ? null : new SigningCredentials(key, SecurityAlgorithms.RsaSha256),
        });
    }

    private static string HmacToken() => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Issuer = Issuer,
        Audience = Audience,
        Claims = new Dictionary<string, object> { ["email"] = Email },
        Expires = DateTime.UtcNow.AddHours(1),
        SigningCredentials = new SigningCredentials(
            new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32)) { KeyId = "key-1" }, SecurityAlgorithms.HmacSha256),
    });

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>Stands in for the team's certs address, publishing keys as Cloudflare does.</summary>
    private sealed class PublishedKeys : IDocumentRetriever
    {
        public List<RsaSecurityKey> Keys { get; } = [];
        public List<string> Addresses { get; } = [];
        public bool Unreachable { get; set; }

        public Task<string> GetDocumentAsync(string address, CancellationToken cancel)
        {
            Addresses.Add(address);
            if (Unreachable)
            {
                throw new IOException("The certs address can't be reached.");
            }

            var keys = Keys.Select(k =>
            {
                var p = k.Rsa.ExportParameters(false);
                return new
                {
                    kid = k.KeyId,
                    kty = "RSA",
                    alg = "RS256",
                    use = "sig",
                    e = Base64UrlEncoder.Encode(p.Exponent),
                    n = Base64UrlEncoder.Encode(p.Modulus),
                };
            });
            // Cloudflare also publishes each key as a certificate, which the server doesn't need.
            return Task.FromResult(JsonSerializer.Serialize(new
            {
                keys,
                public_cert = new { kid = Keys[0].KeyId, cert = "-----BEGIN CERTIFICATE-----\nnot needed\n-----END CERTIFICATE-----" },
                public_certs = Keys.Select(k => new { kid = k.KeyId, cert = "not needed" }),
            }));
        }
    }
}
