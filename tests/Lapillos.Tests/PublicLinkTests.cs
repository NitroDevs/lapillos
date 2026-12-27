using System.Net;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lapillos.Tests;

/// <summary>
/// Public links: the owner turns one on or off, and anyone with it reads the journey's public text, read-only, without a
/// sign-in, without the AI, and within a limit per client.
/// </summary>
public sealed partial class PublicLinkTests : IAsyncDisposable
{
    private readonly LogRecorder logs = new();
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
    public async Task The_link_shows_the_owners_goal_and_only_the_owner_changes_it()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.PutAsJsonAsync($"/api/journeys/{id}/goal", new { goal = "How lava shapes islands" })).StatusCode);
        await ShareAsync(app.Client, id, "edit");
        string link = (await PutJsonAsync(app.Client, $"/api/journeys/{id}/public")).GetProperty("link").GetString()!;

        Assert.Equal("How lava shapes islands", (await GetJsonAsync(Anyone(app), $"/api/public/{Token(link)}")).GetProperty("goal").GetString());
        Assert.Equal("How lava shapes islands", (await GetJsonAsync(bea, $"/api/journeys/{id}")).GetProperty("goal").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await bea.PutAsJsonAsync($"/api/journeys/{id}/goal", new { goal = "Something else" })).StatusCode);
    }

    [Fact]
    public async Task The_owner_turns_a_link_on_and_gets_the_same_one_until_they_turn_it_off()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);

        var on = await PutJsonAsync(app.Client, $"/api/journeys/{id}/public");
        string link = on.GetProperty("link").GetString()!;
        Assert.StartsWith("http://127.0.0.1/p/", link);
        Assert.Equal(43, Token(link).Length);
        Assert.False(on.GetProperty("personalText").GetBoolean());
        Assert.Equal(link, (await PutJsonAsync(app.Client, $"/api/journeys/{id}/public")).GetProperty("link").GetString());
        Assert.Equal(link, (await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("publicLink").GetProperty("link").GetString());

        var anyone = Anyone(app);
        Assert.Equal(HttpStatusCode.OK, (await anyone.GetAsync($"/api/public/{Token(link)}")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.DeleteAsync($"/api/journeys/{id}/public")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.DeleteAsync($"/api/journeys/{id}/public")).StatusCode);
        var off = await anyone.GetAsync($"/api/public/{Token(link)}");
        Assert.Equal((HttpStatusCode.NotFound, "linkUnknown"), (off.StatusCode, await CodeAsync(off)));
        Assert.Equal(JsonValueKind.Null, (await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("publicLink").ValueKind);

        string again = (await PutJsonAsync(app.Client, $"/api/journeys/{id}/public")).GetProperty("link").GetString()!;
        Assert.NotEqual(link, again);
        Assert.Equal(HttpStatusCode.NotFound, (await anyone.GetAsync($"/api/public/{Token(link)}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anyone.GetAsync($"/api/public/{Token(again)}")).StatusCode);
    }

    [Fact]
    public async Task Only_the_owner_can_turn_a_link_on_or_off_or_see_it()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com", "admin");
        var (id, _) = await StartJourneyAsync(app.Client, "Lava");

        Assert.Equal(HttpStatusCode.NotFound, (await bea.PutAsync($"/api/journeys/{id}/public", null)).StatusCode);
        await ShareAsync(app.Client, id, "edit");
        foreach (var refused in new[] { await bea.PutAsync($"/api/journeys/{id}/public", null), await bea.DeleteAsync($"/api/journeys/{id}/public") })
        {
            Assert.Equal((HttpStatusCode.Forbidden, "ownerOnly"), (refused.StatusCode, await CodeAsync(refused)));
        }

        await PutJsonAsync(app.Client, $"/api/journeys/{id}/public");
        Assert.Equal(JsonValueKind.Null, (await GetJsonAsync(bea, $"/api/journeys/{id}")).GetProperty("publicLink").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.PutAsync($"/api/journeys/{Guid.NewGuid()}/public", null)).StatusCode);
    }

    [Fact]
    public async Task Anyone_reads_the_explored_map_and_its_text_without_names_and_without_the_AI()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        var owned = await GetJsonAsync(app.Client, $"/api/journeys/{id}");
        string topic = owned.GetProperty("concepts").EnumerateArray()
            .First(c => c.GetProperty("status").GetString() == "Unexplored").GetProperty("id").GetString()!;
        await ExploreAsync(app.Client, id, topic);
        string token = Token((await PutJsonAsync(app.Client, $"/api/journeys/{id}/public")).GetProperty("link").GetString()!);
        int calls = await ModelCallsAsync(app);

        var anyone = Anyone(app);
        var answer = await anyone.GetAsync($"/api/public/{token}");
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.True(answer.Headers.CacheControl is { Private: true, NoCache: true, NoStore: false });
        Assert.NotNull(answer.Headers.ETag);
        Assert.Equal("no-referrer", answer.Headers.GetValues("Referrer-Policy").Single());
        Assert.Equal("noindex", answer.Headers.GetValues("X-Robots-Tag").Single());

        var map = await answer.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Lava", map.GetProperty("name").GetString());
        Assert.Equal(root, map.GetProperty("rootId").GetString());
        var concepts = map.GetProperty("concepts").EnumerateArray().ToList();
        Assert.Equal([root, topic], concepts.Select(c => c.GetProperty("id").GetString()));
        Assert.All(concepts, c =>
        {
            Assert.Equal("Reading", c.GetProperty("status").GetString());
            Assert.Equal(JsonValueKind.Null, c.GetProperty("reader").ValueKind);
            Assert.Equal(JsonValueKind.Null, c.GetProperty("readerId").ValueKind);
        });
        string text = map.GetRawText();
        Assert.DoesNotContain("Ada", text);
        foreach (string hidden in new[] { "owner", "access", "sharing", "lastReadId", "publicLink", "id" })
        {
            Assert.False(map.TryGetProperty(hidden, out _), $"The public map has {hidden}.");
        }

        var sections = await GetJsonAsync(anyone, $"/api/public/{token}/concepts/{root}/sections");
        Assert.NotEmpty(sections.EnumerateArray());
        Assert.All(sections.EnumerateArray(), s => Assert.NotEmpty(s.GetProperty("text").GetString()!));
        Assert.Empty((await GetJsonAsync(anyone, $"/api/public/{token}/concepts/c99999/sections")).EnumerateArray());

        // Only reads: nothing reaches the model, and nothing else answers under /api/public.
        Assert.Equal(calls, await ModelCallsAsync(app));
        Assert.False((await anyone.PostAsync($"/api/public/{token}/concepts/{root}/explore", null)).IsSuccessStatusCode);
        Assert.Equal(calls, await ModelCallsAsync(app));
    }

    [Fact]
    public async Task A_browser_that_has_the_answer_already_gets_304_until_the_journey_or_the_link_changes()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        string token = Token((await PutJsonAsync(app.Client, $"/api/journeys/{id}/public")).GetProperty("link").GetString()!);
        var anyone = Anyone(app);
        string map = $"/api/public/{token}";
        string sections = $"/api/public/{token}/concepts/{root}/sections";

        var first = await anyone.GetAsync(map);
        var tag = first.Headers.ETag!;
        Assert.False(tag.IsWeak);
        Assert.Equal(tag, (await anyone.GetAsync(map)).Headers.ETag);

        var same = await GetWithTagAsync(anyone, map, tag.Tag);
        Assert.Equal(HttpStatusCode.NotModified, same.StatusCode);
        Assert.Equal(tag, same.Headers.ETag);
        Assert.True(same.Headers.CacheControl is { Private: true, NoCache: true });
        Assert.Empty(await same.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.NotModified, (await GetWithTagAsync(anyone, map, $"\"other\", W/{tag.Tag}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotModified, (await GetWithTagAsync(anyone, map, "*")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetWithTagAsync(anyone, map, "\"other\"")).StatusCode);

        var sectionsFirst = await anyone.GetAsync(sections);
        Assert.NotEqual(tag, sectionsFirst.Headers.ETag);
        Assert.Equal(HttpStatusCode.NotModified, (await GetWithTagAsync(anyone, sections, sectionsFirst.Headers.ETag!.Tag)).StatusCode);

        // Exploring another topic changes the map, so the browser gets the new one.
        string topic = (await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("concepts").EnumerateArray()
            .First(c => c.GetProperty("status").GetString() == "Unexplored").GetProperty("id").GetString()!;
        await ExploreAsync(app.Client, id, topic);
        var changed = await GetWithTagAsync(anyone, map, tag.Tag);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.NotEqual(tag, changed.Headers.ETag);

        // A link turned off is gone at once, even for a browser that has the answer.
        await app.Client.DeleteAsync($"/api/journeys/{id}/public");
        var off = await GetWithTagAsync(anyone, map, changed.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.NotFound, off.StatusCode);
        Assert.Null(off.Headers.ETag);
        Assert.True(off.Headers.CacheControl?.NoStore);
        Assert.Equal(HttpStatusCode.NotFound, (await GetWithTagAsync(anyone, sections, sectionsFirst.Headers.ETag.Tag)).StatusCode);
    }

    [Fact]
    public async Task Passages_from_the_owners_own_Sources_show_their_titles_but_not_their_text()
    {
        var app = await StartWithAdminAsync("--Zotero:Scripted", "true");
        var started = await GetJsonAsync(app.Client, "/api/journeys", new { concept = "Lava", useWikipedia = false, useZotero = true });
        string id = started.GetProperty("id").GetString()!, root = started.GetProperty("rootId").GetString()!;
        await ExploreAsync(app.Client, id, root);

        var on = await PutJsonAsync(app.Client, $"/api/journeys/{id}/public");
        Assert.True(on.GetProperty("personalText").GetBoolean());
        var shown = Assert.Single((await GetJsonAsync(Anyone(app), $"/api/public/{Token(on.GetProperty("link").GetString()!)}/concepts/{root}/sections"))
            .EnumerateArray().SelectMany(s => s.GetProperty("passages").EnumerateArray()));
        Assert.Equal(("Zotero", "Scripted, 2026", ""), (shown.GetProperty("source").GetString(), shown.GetProperty("reference").GetString(),
            shown.GetProperty("text").GetString()));
        Assert.True(shown.GetProperty("textKeptBack").GetBoolean());

        // The owner still reads their own text.
        var own = Assert.Single((await GetJsonAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/sections")).EnumerateArray()
            .SelectMany(s => s.GetProperty("passages").EnumerateArray()));
        Assert.NotEmpty(own.GetProperty("text").GetString()!);
        Assert.False(own.GetProperty("textKeptBack").GetBoolean());
    }

    [Fact]
    public async Task Public_passages_keep_their_text()
    {
        var app = await StartWithAdminAsync();
        var started = await GetJsonAsync(app.Client, "/api/journeys", new { concept = "Lava", useWikipedia = true });
        string id = started.GetProperty("id").GetString()!, root = started.GetProperty("rootId").GetString()!;
        await ExploreAsync(app.Client, id, root);

        var on = await PutJsonAsync(app.Client, $"/api/journeys/{id}/public");
        Assert.False(on.GetProperty("personalText").GetBoolean());
        var passages = (await GetJsonAsync(Anyone(app), $"/api/public/{Token(on.GetProperty("link").GetString()!)}/concepts/{root}/sections"))
            .EnumerateArray().SelectMany(s => s.GetProperty("passages").EnumerateArray()).ToList();

        Assert.NotEmpty(passages);
        Assert.All(passages, p => Assert.False(p.GetProperty("textKeptBack").GetBoolean()));
        Assert.All(passages, p => Assert.NotEmpty(p.GetProperty("text").GetString()!));
    }

    [Fact]
    public async Task A_link_stops_when_its_owner_is_removed_or_the_journey_deleted()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var beaId = (await GetJsonAsync(bea, "/api/me")).GetProperty("id").GetGuid();
        var (beas, _) = await StartJourneyAsync(bea, "Ash");
        string beasToken = Token((await PutJsonAsync(bea, $"/api/journeys/{beas}/public")).GetProperty("link").GetString()!);
        var (adas, _) = await StartJourneyAsync(app.Client, "Lava");
        string adasToken = Token((await PutJsonAsync(app.Client, $"/api/journeys/{adas}/public")).GetProperty("link").GetString()!);
        var anyone = Anyone(app);
        Assert.Equal(HttpStatusCode.OK, (await anyone.GetAsync($"/api/public/{beasToken}")).StatusCode);

        (await app.Client.DeleteAsync($"/api/admin/people/{beaId}")).EnsureSuccessStatusCode();
        (await app.Client.DeleteAsync($"/api/journeys/{adas}")).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.NotFound, (await anyone.GetAsync($"/api/public/{beasToken}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anyone.GetAsync($"/api/public/{beasToken}/concepts/c1/sections")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anyone.GetAsync($"/api/public/{adasToken}")).StatusCode);
    }

    [Theory]
    [InlineData("not-a-token")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public async Task A_token_no_link_has_is_404(string token)
    {
        var app = await StartWithAdminAsync();

        foreach (string address in new[] { $"/api/public/{token}", $"/api/public/{token}/concepts/c1/sections" })
        {
            var response = await Anyone(app).GetAsync(address);
            Assert.Equal((HttpStatusCode.NotFound, "linkUnknown"), (response.StatusCode, await CodeAsync(response)));
        }
    }

    [Fact]
    public async Task Each_client_may_ask_a_few_times_a_minute()
    {
        var app = await StartWithAdminAsync("--PublicLinks:PerMinute", "3");
        var (id, _) = await StartJourneyAsync(app.Client, "Lava");
        string token = Token((await PutJsonAsync(app.Client, $"/api/journeys/{id}/public")).GetProperty("link").GetString()!);
        var anyone = Anyone(app);

        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await anyone.GetAsync($"/api/public/{token}")).StatusCode);
        }
        var refused = await anyone.GetAsync($"/api/public/{token}");

        Assert.Equal((HttpStatusCode.TooManyRequests, "publicLimit"), (refused.StatusCode, await CodeAsync(refused)));
        Assert.NotNull(refused.Headers.RetryAfter);
        // Images and other files don't use it up, and have a limit of their own, ten times as high.
        for (int i = 0; i < 3 * PublicLinkSettings.FilesPerRequest; i++)
        {
            Assert.Equal(HttpStatusCode.NotFound, (await anyone.GetAsync($"/api/public/{token}/assets/{Guid.NewGuid()}/file{(i % 2 == 0 ? "/" : "")}")).StatusCode);
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, (await anyone.GetAsync($"/api/public/{token}/assets/{Guid.NewGuid()}/file")).StatusCode);
        // The limit is the public api's alone.
        Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync($"/api/journeys/{id}")).StatusCode);
    }

    [Fact]
    public async Task With_no_sign_in_the_link_is_the_web_apps_own_path_and_the_rest_of_the_app_is_same_origin()
    {
        var app = await RunningApp.StartAsync();
        apps.Add(app);
        var (id, _) = await StartJourneyAsync(app.Client, "Lava");

        string link = (await PutJsonAsync(app.Client, $"/api/journeys/{id}/public")).GetProperty("link").GetString()!;

        Assert.Matches("^/p/[A-Za-z0-9_-]{43}$", link);
        var other = await app.Client.GetAsync($"/api/journeys/{id}");
        Assert.Equal("same-origin", other.Headers.GetValues("Referrer-Policy").Single());
        Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync($"/api/public/{Token(link)}")).StatusCode);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("lots")]
    public async Task The_limit_must_be_a_number_of_requests(string perMinute)
    {
        var refused = await Assert.ThrowsAsync<SettingsException>(() => RunningApp.StartAsync("--PublicLinks:PerMinute", perMinute));

        Assert.Contains("PublicLinks:PerMinute", refused.Message);
    }

    private async Task<RunningApp> StartWithAdminAsync(params string[] more)
    {
        var app = await RunningApp.StartAsync(
            s => s.AddSingleton<ILoggerProvider>(logs), ["--SignIn:Mode", "Links", "--SignIn:PublicUrl", "http://127.0.0.1", .. more]);
        apps.Add(app);
        string token = logs.Newest("SetupLink")!.Split('#')[1];
        await GetJsonAsync(app.Client, "/api/invites/accept", new { token, name = "Ada", email = "ada@example.com" });
        return app;
    }

    private async Task<HttpClient> AddPersonAsync(RunningApp app, string name, string email, string role = "reader")
    {
        var made = await GetJsonAsync(app.Client, "/api/admin/invites", new { role });
        var client = Anyone(app);
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        await GetJsonAsync(client, "/api/invites/accept", new { token = made.GetProperty("link").GetString()!.Split('#')[1], name, email });
        return client;
    }

    /// <summary>A browser with no sign-in.</summary>
    private HttpClient Anyone(RunningApp app)
    {
        var client = new HttpClient { BaseAddress = app.Client.BaseAddress };
        clients.Add(client);
        return client;
    }

    private static string Token(string link) => link[(link.LastIndexOf('/') + 1)..];

    private static async Task<int> ModelCallsAsync(RunningApp app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<LapillosDb>().ModelCalls.CountAsync();
    }

    private static async Task<(string Id, string Root)> StartJourneyAsync(HttpClient client, string concept)
    {
        var journey = await GetJsonAsync(client, "/api/journeys", new { concept });
        return (journey.GetProperty("id").GetString()!, journey.GetProperty("rootId").GetString()!);
    }

    private static async Task ShareAsync(HttpClient client, string id, string sharing) =>
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync($"/api/journeys/{id}/sharing", new { sharing })).StatusCode);

    /// <summary>Asks, and reads the whole answer, so that the Concept is free again.</summary>
    private static async Task ExploreAsync(HttpClient client, string id, string concept)
    {
        var response = await client.PostAsync($"/api/journeys/{id}/concepts/{concept}/explore", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("\"type\":\"done\"", await response.Content.ReadAsStringAsync());
    }

    private static async Task<JsonElement> PutJsonAsync(HttpClient client, string address)
    {
        var response = await client.PutAsync(address, null);
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string address, object? body = null)
    {
        var response = body is null ? await client.GetAsync(address) : await client.PostAsJsonAsync(address, body);
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<HttpResponseMessage> GetWithTagAsync(HttpClient client, string address, string ifNoneMatch)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Headers.TryAddWithoutValidation("If-None-Match", ifNoneMatch);
        return await client.SendAsync(request);
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();
}
