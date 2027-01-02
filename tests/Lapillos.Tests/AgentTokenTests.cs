using System.Net;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lapillos.Tests;

/// <summary>
/// Agent tokens (ADR 0017): a Person makes, lists and revokes their own, an admin revokes a Person's, and none of it is
/// there while <c>Mcp:Enabled</c> is off.
/// </summary>
public sealed class AgentTokenTests : IAsyncDisposable
{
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
    public async Task While_the_MCP_server_is_off_there_are_no_token_routes()
    {
        var app = await RunningApp.StartAsync();
        apps.Add(app);

        var mcp = (await GetJsonAsync(app.Client, "/api/me")).GetProperty("mcp");
        Assert.False(mcp.GetProperty("enabled").GetBoolean());
        Assert.False(mcp.GetProperty("write").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync("/api/me/agent-tokens")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.PostAsJsonAsync("/api/me/agent-tokens", new { name = "Claude Code", access = "read" })).StatusCode);
    }

    [Fact]
    public async Task Writing_is_on_only_with_the_server_on()
    {
        var off = await RunningApp.StartAsync("--Mcp:Write", "true");
        apps.Add(off);
        Assert.False((await GetJsonAsync(off.Client, "/api/me")).GetProperty("mcp").GetProperty("write").GetBoolean());

        var on = await RunningApp.StartAsync("--Mcp:Enabled", "true", "--Mcp:Write", "true");
        apps.Add(on);
        var mcp = (await GetJsonAsync(on.Client, "/api/me")).GetProperty("mcp");
        Assert.True(mcp.GetProperty("enabled").GetBoolean());
        Assert.True(mcp.GetProperty("write").GetBoolean());
    }

    [Fact]
    public async Task A_Person_makes_a_token_sees_it_once_lists_and_revokes_it()
    {
        var app = await StartWithAdminAsync();

        var response = await app.Client.PostAsJsonAsync("/api/me/agent-tokens",
            new { name = "  Claude Code ", access = "write", days = 30, ownSources = true });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var made = await response.Content.ReadFromJsonAsync<JsonElement>();
        string token = made.GetProperty("token").GetString()!;
        Assert.StartsWith("lapillos_", token);
        Assert.Equal("Claude Code", made.GetProperty("name").GetString());
        Assert.Equal("write", made.GetProperty("access").GetString());
        Assert.True(made.GetProperty("ownSources").GetBoolean());
        Assert.Equal(TimeSpan.FromDays(30),
            made.GetProperty("expiresAt").GetDateTime() - made.GetProperty("createdAt").GetDateTime());

        var listed = Assert.Single((await GetJsonAsync(app.Client, "/api/me/agent-tokens")).EnumerateArray());
        Assert.Equal(made.GetProperty("id").GetString(), listed.GetProperty("id").GetString());
        Assert.False(listed.TryGetProperty("token", out _));
        Assert.DoesNotContain(token, await (await app.Client.GetAsync("/api/me/agent-tokens")).Content.ReadAsStringAsync());

        var read = await PostJsonAsync(app.Client, "/api/me/agent-tokens", new { name = "Cursor", access = "READ" });
        Assert.Equal("read", read.GetProperty("access").GetString());
        Assert.False(read.GetProperty("ownSources").GetBoolean());
        Assert.Equal(TimeSpan.FromDays(90),
            read.GetProperty("expiresAt").GetDateTime() - read.GetProperty("createdAt").GetDateTime());

        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.DeleteAsync($"/api/me/agent-tokens/{made.GetProperty("id").GetString()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.DeleteAsync($"/api/me/agent-tokens/{made.GetProperty("id").GetString()}")).StatusCode);
        Assert.Single((await GetJsonAsync(app.Client, "/api/me/agent-tokens")).EnumerateArray());
    }

    [Theory]
    [InlineData(null, "read", 90, "nameInvalid")]
    [InlineData("  ", "read", 90, "nameInvalid")]
    [InlineData("Claude Code", null, 90, "accessInvalid")]
    [InlineData("Claude Code", "admin", 90, "accessInvalid")]
    [InlineData("Claude Code", "read", 0, "daysInvalid")]
    [InlineData("Claude Code", "read", 366, "daysInvalid")]
    public async Task What_a_token_cant_be_is_refused(string? name, string? access, int days, string code)
    {
        var app = await StartWithAdminAsync();

        var refused = await app.Client.PostAsJsonAsync("/api/me/agent-tokens", new { name, access, days });

        Assert.Equal((HttpStatusCode.BadRequest, code), (refused.StatusCode, await CodeAsync(refused)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_page_of_an_earlier_release_makes_no_token_that_reads_more_than_it_says(bool includesPersonal)
    {
        var app = await StartWithAdminAsync();

        var refused = await app.Client.PostAsJsonAsync("/api/me/agent-tokens", new { name = "Claude Code", access = "read", includesPersonal });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("Reload the page", await refused.Content.ReadAsStringAsync());
        Assert.Empty((await GetJsonAsync(app.Client, "/api/me/agent-tokens")).EnumerateArray());
    }

    [Fact]
    public async Task A_name_longer_than_100_characters_is_refused()
    {
        var app = await StartWithAdminAsync();

        var refused = await app.Client.PostAsJsonAsync("/api/me/agent-tokens", new { name = new string('a', 101), access = "read" });

        Assert.Equal((HttpStatusCode.BadRequest, "nameInvalid"), (refused.StatusCode, await CodeAsync(refused)));
    }

    [Fact]
    public async Task A_Person_has_ten_tokens_at_most_and_makes_one_only_soon_after_signing_in()
    {
        var app = await StartWithAdminAsync();
        for (int i = 0; i < 10; i++)
        {
            await PostJsonAsync(app.Client, "/api/me/agent-tokens", new { name = $"Agent {i}", access = "read" });
        }

        var eleventh = await app.Client.PostAsJsonAsync("/api/me/agent-tokens", new { name = "One more", access = "read" });
        Assert.Equal((HttpStatusCode.Conflict, "tokenLimit"), (eleventh.StatusCode, await CodeAsync(eleventh)));

        var other = await StartWithAdminAsync();
        clock.Now += TimeSpan.FromMinutes(11);
        var late = await other.Client.PostAsJsonAsync("/api/me/agent-tokens", new { name = "Late", access = "read" });
        Assert.Equal((HttpStatusCode.Forbidden, "signInAgain"), (late.StatusCode, await CodeAsync(late)));
    }

    [Fact]
    public async Task An_admin_sees_each_Persons_count_and_revokes_them_and_removing_a_Person_does_too()
    {
        var app = await StartWithAdminAsync();
        var (bea, beaId) = await AddPersonAsync(app, "Bea", "bea@example.com");
        await PostJsonAsync(bea, "/api/me/agent-tokens", new { name = "Claude Code", access = "read" });
        await PostJsonAsync(bea, "/api/me/agent-tokens", new { name = "Cursor", access = "write" });

        Assert.Equal(2, await CountAsync(app, beaId));
        var revoked = await app.Client.DeleteAsync($"/api/admin/people/{beaId}/agent-tokens");
        Assert.Equal(2, (await revoked.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("deleted").GetInt32());
        Assert.Equal(0, await CountAsync(app, beaId));
        Assert.Equal(HttpStatusCode.Forbidden, (await bea.DeleteAsync($"/api/admin/people/{beaId}/agent-tokens")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.DeleteAsync($"/api/admin/people/{Guid.NewGuid()}/agent-tokens")).StatusCode);

        await PostJsonAsync(bea, "/api/me/agent-tokens", new { name = "Claude Code", access = "read" });
        (await app.Client.DeleteAsync($"/api/admin/people/{beaId}")).EnsureSuccessStatusCode();
        Assert.Equal(0, await CountAsync(app, beaId));
    }

    [Fact]
    public async Task With_no_sign_in_the_owner_makes_tokens_with_no_fresh_sign_in()
    {
        var app = await RunningApp.StartAsync(s => s.AddSingleton<TimeProvider>(clock), "--Mcp:Enabled", "true");
        apps.Add(app);
        clock.Now += TimeSpan.FromDays(2);

        var made = await PostJsonAsync(app.Client, "/api/me/agent-tokens", new { name = "Claude Code", access = "read" });

        Assert.StartsWith("lapillos_", made.GetProperty("token").GetString());
    }

    private static async Task<int> CountAsync(RunningApp app, Guid personId) =>
        (await GetJsonAsync(app.Client, "/api/admin/people")).EnumerateArray()
            .Single(p => p.GetProperty("id").GetGuid() == personId).GetProperty("agentTokens").GetInt32();

    private async Task<RunningApp> StartWithAdminAsync()
    {
        var app = await RunningApp.StartAsync(
            s => s.AddSingleton<ILoggerProvider>(logs).AddSingleton<TimeProvider>(clock),
            "--SignIn:Mode", "Links", "--SignIn:PublicUrl", "http://localhost", "--SignIn:AllowHttp", "true", "--Mcp:Enabled", "true");
        apps.Add(app);
        string token = logs.Newest("SetupLink")!.Split('#')[1];
        (await app.Client.PostAsJsonAsync("/api/invites/accept", new { token, name = "Ada", email = "ada@example.com" })).EnsureSuccessStatusCode();
        return app;
    }

    private async Task<(HttpClient Client, Guid Id)> AddPersonAsync(RunningApp app, string name, string email)
    {
        var made = await PostJsonAsync(app.Client, "/api/admin/invites", new { role = "reader" });
        var client = new HttpClient { BaseAddress = app.Client.BaseAddress };
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        clients.Add(client);
        (await client.PostAsJsonAsync("/api/invites/accept", new { token = made.GetProperty("link").GetString()!.Split('#')[1], name, email }))
            .EnsureSuccessStatusCode();
        return (client, (await GetJsonAsync(client, "/api/me")).GetProperty("id").GetGuid());
    }

    private static async Task<JsonElement> PostJsonAsync(HttpClient client, string address, object body)
    {
        var response = await client.PostAsJsonAsync(address, body);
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
}
