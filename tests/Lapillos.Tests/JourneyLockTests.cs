using System.Net;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lapillos.Tests;

/// <summary>
/// Locking a journey shared to edit: only the Person who locked it may change it, its owner included, until they or the
/// owner unlock it, or it runs out.
/// </summary>
public sealed class JourneyLockTests : IAsyncDisposable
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

    /// <summary>A request that changes what the journey holds, which a lock stops.</summary>
    private sealed record Change(HttpMethod Method, string Path, object? Body, bool OwnerOnly = false)
    {
        public override string ToString() => $"{Method} {Path}";
    }

    /// <summary>Every request that a lock stops. The last two are the owner's alone.</summary>
    private static List<Change> Changes(string id, string root) =>
    [
        new(HttpMethod.Post, $"/api/journeys/{id}/concepts/{root}/versions/1/restore", null),
        new(HttpMethod.Post, $"/api/journeys/{id}/concepts/{root}/explore", null),
        new(HttpMethod.Post, $"/api/journeys/{id}/concepts/{root}/tellMeMore", null),
        new(HttpMethod.Post, $"/api/journeys/{id}/concepts/{root}/moreTopics", null),
        new(HttpMethod.Post, $"/api/journeys/{id}/concepts/{root}/question", new { question = "Why is it hot?" }),
        new(HttpMethod.Post, $"/api/journeys/{id}/concepts/{root}/ownTopic", new { section = 0 }),
        new(HttpMethod.Post, $"/api/journeys/{id}/concepts/{root}/highlight", new { section = 0, highlight = "About", start = 0 }),
        new(HttpMethod.Post, $"/api/journeys/{id}/concepts/{root}/refresh", null),
        new(HttpMethod.Post, $"/api/journeys/{id}/assets/diagrams", new { sectionId = 1, at = 0, text = "flowchart LR\nA --> B" }),
        new(HttpMethod.Put, $"/api/journeys/{id}/assets/{Guid.NewGuid()}/title", new { title = "Lava at night" }),
        new(HttpMethod.Put, $"/api/journeys/{id}/name", new { name = "How it formed" }, OwnerOnly: true),
        new(HttpMethod.Put, $"/api/journeys/{id}/goal", new { goal = "How it formed" }, OwnerOnly: true),
        new(HttpMethod.Post, $"/api/journeys/{id}/plan/next", new { retry = false }, OwnerOnly: true),
        new(HttpMethod.Post, $"/api/journeys/{id}/plan/proposals", new { name = "Ash", accept = true }, OwnerOnly: true),
        new(HttpMethod.Post, $"/api/journeys/{id}/concepts/{root}/tieTogether", null),
        new(HttpMethod.Post, $"/api/journeys/{id}/concepts/{root}/merge", new { conceptId = "c2" }, OwnerOnly: true),
        new(HttpMethod.Delete, $"/api/journeys/{id}/concepts/{root}", null, OwnerOnly: true),
    ];

    [Fact]
    public async Task Only_the_Person_who_locked_it_can_change_it_its_owner_included()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var cy = await AddPersonAsync(app, "Cy", "cy@example.com");
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        await ShareAsync(app.Client, id, "edit");

        var locked = await GetJsonAsync(bea, $"/api/journeys/{id}/lock", method: HttpMethod.Put);
        Assert.Equal("Bea", locked.GetProperty("by").GetProperty("name").GetString());

        foreach (var (who, client) in new[] { ("Ada, the owner", app.Client), ("Cy", cy) })
        {
            foreach (var change in Changes(id, root).Where(c => client == app.Client || !c.OwnerOnly))
            {
                var response = await SendAsync(client, change.Method, change.Path, change.Body);
                string body = await response.Content.ReadAsStringAsync();
                Assert.True(response.StatusCode == HttpStatusCode.Locked, $"{who}: {change} answered {(int)response.StatusCode}: {body}");
                Assert.Equal("locked", Code(body));
                Assert.Contains("Bea", Message(body), StringComparison.Ordinal);
            }
        }

        // Bea, who holds the lock, writes as before.
        string child = (await GetJsonAsync(bea, $"/api/journeys/{id}")).GetProperty("concepts").EnumerateArray()
            .First(c => c.GetProperty("parentId").GetString() == root).GetProperty("id").GetString()!;
        await ExploreAsync(bea, id, child);

        // Everyone can still read it, and see who holds the lock.
        foreach (var client in new[] { app.Client, cy, bea })
        {
            var journey = await GetJsonAsync(client, $"/api/journeys/{id}");
            Assert.Equal("Bea", journey.GetProperty("lock").GetProperty("by").GetProperty("name").GetString());
            Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(client, $"/api/journeys/{id}/last-read", new { conceptId = child })).StatusCode);
        }

        // The owner's own say over the journey is untouched.
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(app.Client, $"/api/journeys/{id}/archived", new { archived = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.Client.PutAsync($"/api/journeys/{id}/public", null)).StatusCode);
    }

    [Fact]
    public async Task Another_editor_can_neither_take_nor_undo_a_lock_but_the_owner_can_undo_it()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var cy = await AddPersonAsync(app, "Cy", "cy@example.com");
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ShareAsync(app.Client, id, "edit");
        await GetJsonAsync(bea, $"/api/journeys/{id}/lock", method: HttpMethod.Put);

        foreach (var client in new[] { cy, app.Client })
        {
            var taken = await client.PutAsync($"/api/journeys/{id}/lock", null);
            Assert.Equal((HttpStatusCode.Locked, "locked"), (taken.StatusCode, await CodeAsync(taken)));
        }

        var undone = await cy.DeleteAsync($"/api/journeys/{id}/lock");
        Assert.Equal((HttpStatusCode.Locked, "locked"), (undone.StatusCode, await CodeAsync(undone)));

        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.DeleteAsync($"/api/journeys/{id}/lock")).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await GetJsonAsync(bea, $"/api/journeys/{id}")).GetProperty("lock").ValueKind);
        await ExploreAsync(cy, id, root);

        // Now Cy can lock it, and the owner is kept out as Bea is.
        await GetJsonAsync(cy, $"/api/journeys/{id}/lock", method: HttpMethod.Put);
        var refused = await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/tellMeMore", null);
        Assert.Equal((HttpStatusCode.Locked, "locked"), (refused.StatusCode, await CodeAsync(refused)));
    }

    [Fact]
    public async Task Unlocking_lets_everyone_who_may_edit_change_it_again()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ShareAsync(app.Client, id, "edit");

        // The owner locks it, and keeps writing.
        await GetJsonAsync(app.Client, $"/api/journeys/{id}/lock", method: HttpMethod.Put);
        await ExploreAsync(app.Client, id, root);
        var refused = await bea.PostAsync($"/api/journeys/{id}/concepts/{root}/tellMeMore", null);
        Assert.Equal(HttpStatusCode.Locked, refused.StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.DeleteAsync($"/api/journeys/{id}/lock")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.DeleteAsync($"/api/journeys/{id}/lock")).StatusCode);
        var asked = await bea.PostAsync($"/api/journeys/{id}/concepts/{root}/tellMeMore", null);
        Assert.Equal(HttpStatusCode.OK, asked.StatusCode);
        await asked.Content.ReadAsStringAsync();
    }

    [Fact]
    public async Task A_lock_runs_out_after_twelve_hours_unless_its_holder_keeps_changing_the_journey()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ShareAsync(app.Client, id, "edit");

        var first = await GetJsonAsync(bea, $"/api/journeys/{id}/lock", method: HttpMethod.Put);
        var since = first.GetProperty("since").GetDateTime();
        Assert.Equal(TimeSpan.FromHours(12), first.GetProperty("until").GetDateTime() - since);

        // Locking again renews it, from when it was first locked.
        clock.Now += TimeSpan.FromHours(1);
        var again = await GetJsonAsync(bea, $"/api/journeys/{id}/lock", method: HttpMethod.Put);
        Assert.Equal(since, again.GetProperty("since").GetDateTime());
        Assert.Equal(TimeSpan.FromHours(13), again.GetProperty("until").GetDateTime() - since);

        // A change past halfway renews it too.
        clock.Now += TimeSpan.FromHours(7);
        await ExploreAsync(bea, id, root);
        var renewed = (await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("lock");
        Assert.Equal(TimeSpan.FromHours(20), renewed.GetProperty("until").GetDateTime() - since);

        clock.Now += TimeSpan.FromHours(11);
        Assert.Equal(HttpStatusCode.Locked, (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/moreTopics", null)).StatusCode);

        clock.Now += TimeSpan.FromHours(1);
        Assert.Equal(JsonValueKind.Null, (await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("lock").ValueKind);
        var asked = await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/moreTopics", null);
        Assert.Equal(HttpStatusCode.OK, asked.StatusCode);
        await asked.Content.ReadAsStringAsync();

        // Anyone may lock it now: a lock run out is none.
        var taken = await GetJsonAsync(app.Client, $"/api/journeys/{id}/lock", method: HttpMethod.Put);
        Assert.Equal("Ada", taken.GetProperty("by").GetProperty("name").GetString());
    }

    [Fact]
    public async Task Removing_a_Person_lets_go_of_their_locks()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ShareAsync(app.Client, id, "edit");
        await GetJsonAsync(bea, $"/api/journeys/{id}/lock", method: HttpMethod.Put);
        string? beaId = (await GetJsonAsync(bea, "/api/me")).GetProperty("id").GetString();

        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.DeleteAsync($"/api/admin/people/{beaId}")).StatusCode);

        Assert.Equal(JsonValueKind.Null, (await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("lock").ValueKind);
        await ExploreAsync(app.Client, id, root);
    }

    [Fact]
    public async Task Only_those_who_may_edit_can_lock_or_unlock()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, _) = await StartJourneyAsync(app.Client, "Lava");

        Assert.Equal(HttpStatusCode.NotFound, (await bea.PutAsync($"/api/journeys/{id}/lock", null)).StatusCode);
        await ShareAsync(app.Client, id, "read");
        var refused = await bea.PutAsync($"/api/journeys/{id}/lock", null);
        Assert.Equal((HttpStatusCode.Forbidden, "readOnly"), (refused.StatusCode, await CodeAsync(refused)));
        refused = await bea.DeleteAsync($"/api/journeys/{id}/lock");
        Assert.Equal((HttpStatusCode.Forbidden, "readOnly"), (refused.StatusCode, await CodeAsync(refused)));
    }

    private async Task<RunningApp> StartWithAdminAsync()
    {
        var app = await RunningApp.StartAsync(
            s =>
            {
                s.AddSingleton<ILoggerProvider>(logs);
                s.AddSingleton<TimeProvider>(clock);
            },
            "--SignIn:Mode", "Links", "--SignIn:PublicUrl", "http://127.0.0.1");
        apps.Add(app);
        string token = logs.Newest("SetupLink")!.Split('#')[1];
        await GetJsonAsync(app.Client, "/api/invites/accept", new { token, name = "Ada", email = "ada@example.com" });
        return app;
    }

    private async Task<HttpClient> AddPersonAsync(RunningApp app, string name, string email)
    {
        var made = await GetJsonAsync(app.Client, "/api/admin/invites", new { role = "reader" });
        var client = new HttpClient { BaseAddress = app.Client.BaseAddress };
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        clients.Add(client);
        await GetJsonAsync(client, "/api/invites/accept", new { token = made.GetProperty("link").GetString()!.Split('#')[1], name, email });
        return client;
    }

    private static async Task<(string Id, string Root)> StartJourneyAsync(HttpClient client, string concept)
    {
        var journey = await GetJsonAsync(client, "/api/journeys", new { concept });
        return (journey.GetProperty("id").GetString()!, journey.GetProperty("rootId").GetString()!);
    }

    private static async Task ShareAsync(HttpClient client, string id, string sharing) =>
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(client, $"/api/journeys/{id}/sharing", new { sharing })).StatusCode);

    /// <summary>Asks, and reads the whole answer, so that the Concept is free again.</summary>
    private static async Task ExploreAsync(HttpClient client, string id, string concept)
    {
        var response = await client.PostAsync($"/api/journeys/{id}/concepts/{concept}/explore", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("\"type\":\"done\"", await response.Content.ReadAsStringAsync());
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, object? body)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        var response = await client.SendAsync(request);
        await response.Content.LoadIntoBufferAsync();
        return response;
    }

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, string address, object body) =>
        client.PutAsJsonAsync(address, body);

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string address, object? body = null, HttpMethod? method = null)
    {
        var response = await SendAsync(client, method ?? (body is null ? HttpMethod.Get : HttpMethod.Post), address, body);
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static string? Code(string body) => JsonDocument.Parse(body).RootElement.GetProperty("code").GetString();

    private static string Message(string body) => JsonDocument.Parse(body).RootElement.GetProperty("message").GetString() ?? "";

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
