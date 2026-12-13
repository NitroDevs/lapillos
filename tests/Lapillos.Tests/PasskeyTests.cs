using System.Buffers.Binary;
using System.Buffers.Text;
using System.Formats.Cbor;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lapillos.Tests;

/// <summary>
/// Passkeys in Links mode: adding one while signed in, signing in with it, and what is refused. A passkey made here in
/// software stands in for a browser and its authenticator, answering as they would.
/// </summary>
public sealed class PasskeyTests : IAsyncDisposable
{
    private const string Site = "http://localhost";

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
    public async Task A_Person_adds_a_passkey_and_signs_in_with_it_on_another_device()
    {
        var app = await StartWithAdminAsync();
        var status = await GetJsonAsync(app.Client, "/api/sign-in");
        Assert.True(status.GetProperty("passkeys").GetBoolean());

        var options = await PostJsonAsync(app.Client, "/api/me/passkeys/options");
        var creation = options.GetProperty("options");
        Assert.Equal("localhost", creation.GetProperty("rp").GetProperty("id").GetString());
        Assert.Equal("ada@example.com", creation.GetProperty("user").GetProperty("name").GetString());
        Assert.Equal("Ada", creation.GetProperty("user").GetProperty("displayName").GetString());
        Assert.Equal("required", creation.GetProperty("authenticatorSelection").GetProperty("residentKey").GetString());

        var key = new SoftwarePasskey();
        var added = await AddAsync(app.Client, key, options);
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        var view = await added.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, view.GetProperty("lastUsedAt").ValueKind);

        var phone = NewClient(app);
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync("/api/me")).StatusCode);
        var signedIn = await SignInAsync(phone, key);
        Assert.Equal(HttpStatusCode.OK, signedIn.StatusCode);
        Assert.Equal("Ada", (await signedIn.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("name").GetString());
        Assert.Equal("Ada", (await GetJsonAsync(phone, "/api/me")).GetProperty("name").GetString());
        Assert.Equal(2, (await GetJsonAsync(phone, "/api/me/sessions")).GetArrayLength());

        var listed = Assert.Single((await GetJsonAsync(phone, "/api/me/passkeys")).EnumerateArray());
        Assert.Equal(view.GetProperty("id").GetString(), listed.GetProperty("id").GetString());
        Assert.NotEqual(JsonValueKind.Null, listed.GetProperty("lastUsedAt").ValueKind);
    }

    [Fact]
    public async Task Each_request_is_answered_once_from_this_site_with_its_own_challenge()
    {
        var app = await StartWithAdminAsync();
        var key = new SoftwarePasskey();
        Assert.Equal(HttpStatusCode.Created, (await AddAsync(app.Client, key, await PostJsonAsync(app.Client, "/api/me/passkeys/options"))).StatusCode);
        var phone = NewClient(app);

        var options = await PostJsonAsync(phone, "/api/sign-in/passkey/options");
        object answer = key.Sign(options.GetProperty("options"), Site);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(phone, "/api/sign-in/passkey", Request(options, answer))).StatusCode);
        await AssertRefusedAsync(await PostAsync(phone, "/api/sign-in/passkey", Request(options, answer)));

        var other = await PostJsonAsync(phone, "/api/sign-in/passkey/options");
        await AssertRefusedAsync(await PostAsync(phone, "/api/sign-in/passkey", Request(other, key.Sign(other.GetProperty("options"), "https://elsewhere.example.com"))));

        var third = await PostJsonAsync(phone, "/api/sign-in/passkey/options");
        await AssertRefusedAsync(await PostAsync(phone, "/api/sign-in/passkey", Request(third, key.Sign(options.GetProperty("options"), Site))));

        await AssertRefusedAsync(await PostAsync(phone, "/api/sign-in/passkey", new { ceremony = "made-up", credential = answer }));
        await AssertRefusedAsync(await SignInAsync(phone, key.Forged()));
    }

    [Fact]
    public async Task A_passkey_nobody_has_and_a_removed_Persons_get_the_same_answer()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var beaId = (await GetJsonAsync(bea, "/api/me")).GetProperty("id").GetGuid();
        var beas = new SoftwarePasskey();
        Assert.Equal(HttpStatusCode.Created, (await AddAsync(bea, beas, await PostJsonAsync(bea, "/api/me/passkeys/options"))).StatusCode);

        await AssertRefusedAsync(await SignInAsync(NewClient(app), new SoftwarePasskey()));
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(NewClient(app), beas)).StatusCode);

        (await app.Client.DeleteAsync($"/api/admin/people/{beaId}")).EnsureSuccessStatusCode();
        await AssertRefusedAsync(await SignInAsync(NewClient(app), beas));
    }

    [Fact]
    public async Task A_copied_passkey_whose_counter_goes_back_is_refused()
    {
        var app = await StartWithAdminAsync();
        var key = new SoftwarePasskey { Counter = 5 };
        Assert.Equal(HttpStatusCode.Created, (await AddAsync(app.Client, key, await PostJsonAsync(app.Client, "/api/me/passkeys/options"))).StatusCode);
        key.Counter = 9;
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(NewClient(app), key)).StatusCode);

        key.Counter = 7;

        await AssertRefusedAsync(await SignInAsync(NewClient(app), key));
    }

    [Fact]
    public async Task A_session_adds_passkeys_only_soon_after_signing_in_and_a_passkey_sign_in_counts()
    {
        var app = await StartWithAdminAsync();
        var key = new SoftwarePasskey();
        Assert.Equal(HttpStatusCode.Created, (await AddAsync(app.Client, key, await PostJsonAsync(app.Client, "/api/me/passkeys/options"))).StatusCode);

        clock.Now += TimeSpan.FromMinutes(11);
        foreach (var refused in new[] { await app.Client.PostAsync("/api/me/passkeys/options", null), await PostAsync(app.Client, "/api/me/passkeys", new { }) })
        {
            Assert.Equal((HttpStatusCode.Forbidden, "signInAgain"), (refused.StatusCode, await CodeAsync(refused)));
        }

        var phone = NewClient(app);
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(phone, key)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await AddAsync(phone, new SoftwarePasskey(), await PostJsonAsync(phone, "/api/me/passkeys/options"))).StatusCode);
    }

    [Fact]
    public async Task A_request_to_add_one_is_the_sessions_own_and_the_same_passkey_isnt_added_twice()
    {
        var app = await StartWithAdminAsync();
        var key = new SoftwarePasskey();
        var options = await PostJsonAsync(app.Client, "/api/me/passkeys/options");
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");

        await AssertRefusedAsync(await AddAsync(bea, key, options));
        await AssertRefusedAsync(await AddAsync(app.Client, key, options));

        Assert.Equal(HttpStatusCode.Created, (await AddAsync(app.Client, key, await PostJsonAsync(app.Client, "/api/me/passkeys/options"))).StatusCode);
        await AssertRefusedAsync(await AddAsync(app.Client, key, await PostJsonAsync(app.Client, "/api/me/passkeys/options")));
        Assert.Single((await GetJsonAsync(app.Client, "/api/me/passkeys")).EnumerateArray());
    }

    [Fact]
    public async Task A_Person_renames_and_removes_their_own_passkeys_and_has_at_most_ten()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        for (int i = 0; i < 10; i++)
        {
            Assert.Equal(HttpStatusCode.Created, (await AddAsync(app.Client, new SoftwarePasskey(), await PostJsonAsync(app.Client, "/api/me/passkeys/options"))).StatusCode);
        }

        var full = await app.Client.PostAsync("/api/me/passkeys/options", null);
        Assert.Equal((HttpStatusCode.Conflict, "tooManyPasskeys"), (full.StatusCode, await CodeAsync(full)));

        string id = (await GetJsonAsync(app.Client, "/api/me/passkeys"))[0].GetProperty("id").GetString()!;
        Assert.Equal(HttpStatusCode.NotFound, (await bea.PutAsJsonAsync($"/api/me/passkeys/{id}", new { name = "Mine now" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bea.DeleteAsync($"/api/me/passkeys/{id}")).StatusCode);
        var blank = await app.Client.PutAsJsonAsync($"/api/me/passkeys/{id}", new { name = " " });
        Assert.Equal((HttpStatusCode.BadRequest, "nameInvalid"), (blank.StatusCode, await CodeAsync(blank)));

        var renamed = await app.Client.PutAsJsonAsync($"/api/me/passkeys/{id}", new { name = "  Work laptop " });
        Assert.Equal("Work laptop", (await renamed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("name").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.DeleteAsync($"/api/me/passkeys/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.DeleteAsync($"/api/me/passkeys/{id}")).StatusCode);
        Assert.Equal(9, (await GetJsonAsync(app.Client, "/api/me/passkeys")).GetArrayLength());
        Assert.Equal(HttpStatusCode.OK, (await app.Client.PostAsync("/api/me/passkeys/options", null)).StatusCode);
    }

    [Fact]
    public async Task An_admin_sees_how_many_passkeys_each_Person_has_and_can_remove_them_all()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var beaId = (await GetJsonAsync(bea, "/api/me")).GetProperty("id").GetGuid();
        var lost = new SoftwarePasskey();
        Assert.Equal(HttpStatusCode.Created, (await AddAsync(bea, lost, await PostJsonAsync(bea, "/api/me/passkeys/options"))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await AddAsync(bea, new SoftwarePasskey(), await PostJsonAsync(bea, "/api/me/passkeys/options"))).StatusCode);

        Assert.Equal(2, Bea(await GetJsonAsync(app.Client, "/api/admin/people")).GetProperty("passkeys").GetInt32());
        Assert.Equal(HttpStatusCode.Forbidden, (await bea.DeleteAsync($"/api/admin/people/{beaId}/passkeys")).StatusCode);
        var deleted = await app.Client.DeleteAsync($"/api/admin/people/{beaId}/passkeys");

        Assert.Equal(2, (await deleted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("deleted").GetInt32());
        Assert.Equal(0, Bea(await GetJsonAsync(app.Client, "/api/admin/people")).GetProperty("passkeys").GetInt32());
        await AssertRefusedAsync(await SignInAsync(NewClient(app), lost));
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.DeleteAsync($"/api/admin/people/{Guid.NewGuid()}/passkeys")).StatusCode);

        JsonElement Bea(JsonElement people) => people.EnumerateArray().Single(p => p.GetProperty("id").GetGuid() == beaId);
    }

    [Fact]
    public async Task Each_client_may_ask_to_sign_in_with_a_passkey_a_few_times_a_minute()
    {
        var app = await StartWithAdminAsync();
        var stranger = NewClient(app);
        for (int i = 0; i < 20; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await stranger.PostAsync("/api/sign-in/passkey/options", null)).StatusCode);
        }

        var refused = await stranger.PostAsync("/api/sign-in/passkey/options", null);

        Assert.Equal((HttpStatusCode.TooManyRequests, "passkeyLimit"), (refused.StatusCode, await CodeAsync(refused)));
        Assert.NotNull(refused.Headers.RetryAfter);
        Assert.Equal(HttpStatusCode.OK, (await app.Client.PostAsync("/api/me/passkeys/options", null)).StatusCode);
    }

    [Theory]
    [InlineData("http://127.0.0.1")]
    [InlineData("http://lapillos.home")]
    [InlineData("https://192.168.1.20")]
    public async Task Passkeys_need_an_https_address_with_a_name_or_localhost(string publicUrl)
    {
        var app = await StartWithAdminAsync(publicUrl);
        var status = await GetJsonAsync(app.Client, "/api/sign-in");
        List<HttpResponseMessage> answers = [await NewClient(app).PostAsync("/api/sign-in/passkey/options", null)];

        // Over https, the test's plain http keeps no cookie, so nobody is signed in to ask.
        if (status.GetProperty("person").ValueKind != JsonValueKind.Null)
        {
            answers.Add(await app.Client.PostAsync("/api/me/passkeys/options", null));
        }

        Assert.False(status.GetProperty("passkeys").GetBoolean());
        foreach (var refused in answers)
        {
            Assert.Equal((HttpStatusCode.Conflict, "passkeysUnavailable"), (refused.StatusCode, await CodeAsync(refused)));
        }
    }

    [Fact]
    public async Task With_no_sign_in_there_are_no_passkeys()
    {
        var app = await RunningApp.StartAsync();
        apps.Add(app);

        Assert.False((await GetJsonAsync(app.Client, "/api/sign-in")).GetProperty("passkeys").GetBoolean());
        foreach (string address in new[] { "/api/me/passkeys/options", "/api/sign-in/passkey/options" })
        {
            var refused = await app.Client.PostAsync(address, null);
            Assert.Equal((HttpStatusCode.Conflict, "notInThisMode"), (refused.StatusCode, await CodeAsync(refused)));
        }
    }

    private async Task<RunningApp> StartWithAdminAsync(string publicUrl = Site)
    {
        var app = await RunningApp.StartAsync(
            s => s.AddSingleton<ILoggerProvider>(logs).AddSingleton<TimeProvider>(clock),
            "--SignIn:Mode", "Links", "--SignIn:PublicUrl", publicUrl, "--SignIn:AllowHttp", "true");
        apps.Add(app);
        string token = logs.Newest("SetupLink")!.Split('#')[1];
        (await PostAsync(app.Client, "/api/invites/accept", new { token, name = "Ada", email = "ada@example.com" })).EnsureSuccessStatusCode();
        return app;
    }

    private async Task<HttpClient> AddPersonAsync(RunningApp app, string name, string email)
    {
        var made = await PostJsonAsync(app.Client, "/api/admin/invites", new { role = "reader" });
        var client = NewClient(app);
        (await PostAsync(client, "/api/invites/accept", new { token = made.GetProperty("link").GetString()!.Split('#')[1], name, email }))
            .EnsureSuccessStatusCode();
        return client;
    }

    /// <summary>Another browser, with nobody signed in.</summary>
    private HttpClient NewClient(RunningApp app)
    {
        var client = new HttpClient { BaseAddress = app.Client.BaseAddress };
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        clients.Add(client);
        return client;
    }

    private static Task<HttpResponseMessage> AddAsync(HttpClient client, SoftwarePasskey key, JsonElement options) =>
        PostAsync(client, "/api/me/passkeys", Request(options, key.Create(options.GetProperty("options"), Site)));

    private static async Task<HttpResponseMessage> SignInAsync(HttpClient client, SoftwarePasskey key)
    {
        var options = await PostJsonAsync(client, "/api/sign-in/passkey/options");
        return await PostAsync(client, "/api/sign-in/passkey", Request(options, key.Sign(options.GetProperty("options"), Site)));
    }

    private static object Request(JsonElement options, object credential) =>
        new { ceremony = options.GetProperty("ceremony").GetString(), credential };

    private static async Task AssertRefusedAsync(HttpResponseMessage response)
    {
        Assert.Equal((HttpStatusCode.BadRequest, "passkeyRefused"), (response.StatusCode, await CodeAsync(response)));
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string address, object body) =>
        client.PostAsJsonAsync(address, body);

    private static async Task<JsonElement> PostJsonAsync(HttpClient client, string address, object? body = null)
    {
        var response = body is null ? await client.PostAsync(address, null) : await client.PostAsJsonAsync(address, body);
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string address)
    {
        var response = await client.GetAsync(address);
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>
    /// A passkey made in software, answering as a browser and its authenticator would: an ES256 key, attestation
    /// <c>none</c>, the user present and verified, and a counter of 0, as synced passkeys give, unless set.
    /// </summary>
    private sealed class SoftwarePasskey
    {
        private readonly ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        private byte[] id = RandomNumberGenerator.GetBytes(32);
        private byte[] userHandle = [];

        /// <summary>A passkey with this one's id and Person, but a key of its own, as a forger would have.</summary>
        public SoftwarePasskey Forged() => new() { id = id, userHandle = userHandle, Counter = Counter };

        public uint Counter { get; set; }

        /// <summary>What <c>navigator.credentials.create</c> gives, as <c>toJSON()</c> writes it.</summary>
        public object Create(JsonElement options, string origin)
        {
            userHandle = Base64Url.DecodeFromChars(options.GetProperty("user").GetProperty("id").GetString());
            byte[] clientData = ClientData("webauthn.create", options, origin);
            var parameters = key.ExportParameters(includePrivateParameters: false);

            var cose = new CborWriter(CborConformanceMode.Ctap2Canonical);
            cose.WriteStartMap(5);
            cose.WriteInt32(1);
            cose.WriteInt32(2);
            cose.WriteInt32(3);
            cose.WriteInt32(-7);
            cose.WriteInt32(-1);
            cose.WriteInt32(1);
            cose.WriteInt32(-2);
            cose.WriteByteString(parameters.Q.X!);
            cose.WriteInt32(-3);
            cose.WriteByteString(parameters.Q.Y!);
            cose.WriteEndMap();

            byte[] length = new byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(length, (ushort)id.Length);
            byte[] authenticatorData = [.. AuthenticatorData(options.GetProperty("rp").GetProperty("id").GetString()!, 0x45),
                .. new byte[16], .. length, .. id, .. cose.Encode()];

            var attestation = new CborWriter(CborConformanceMode.Ctap2Canonical);
            attestation.WriteStartMap(3);
            attestation.WriteTextString("fmt");
            attestation.WriteTextString("none");
            attestation.WriteTextString("attStmt");
            attestation.WriteStartMap(0);
            attestation.WriteEndMap();
            attestation.WriteTextString("authData");
            attestation.WriteByteString(authenticatorData);
            attestation.WriteEndMap();

            return new
            {
                id = Base64Url.EncodeToString(id),
                rawId = Base64Url.EncodeToString(id),
                type = "public-key",
                authenticatorAttachment = "platform",
                clientExtensionResults = new { },
                response = new
                {
                    clientDataJSON = Base64Url.EncodeToString(clientData),
                    attestationObject = Base64Url.EncodeToString(attestation.Encode()),
                    transports = new[] { "internal" },
                },
            };
        }

        /// <summary>What <c>navigator.credentials.get</c> gives, as <c>toJSON()</c> writes it.</summary>
        public object Sign(JsonElement options, string origin)
        {
            byte[] clientData = ClientData("webauthn.get", options, origin);
            byte[] authenticatorData = AuthenticatorData(options.GetProperty("rpId").GetString()!, 0x05);
            byte[] signature = key.SignData([.. authenticatorData, .. SHA256.HashData(clientData)],
                HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

            return new
            {
                id = Base64Url.EncodeToString(id),
                rawId = Base64Url.EncodeToString(id),
                type = "public-key",
                authenticatorAttachment = "platform",
                clientExtensionResults = new { },
                response = new
                {
                    clientDataJSON = Base64Url.EncodeToString(clientData),
                    authenticatorData = Base64Url.EncodeToString(authenticatorData),
                    signature = Base64Url.EncodeToString(signature),
                    userHandle = Base64Url.EncodeToString(userHandle),
                },
            };
        }

        private byte[] AuthenticatorData(string rpId, byte flags)
        {
            byte[] counter = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(counter, Counter);
            return [.. SHA256.HashData(Encoding.UTF8.GetBytes(rpId)), flags, .. counter];
        }

        private static byte[] ClientData(string type, JsonElement options, string origin) =>
            JsonSerializer.SerializeToUtf8Bytes(new
            {
                type,
                challenge = options.GetProperty("challenge").GetString(),
                origin,
                crossOrigin = false,
            });
    }
}
