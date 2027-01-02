using System.Net;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lapillos.Tests;

/// <summary>
/// Sharing a journey with everyone, to read or to edit: who may use each journey route, whose journeys the library and
/// search show, each Person's own visits and reading place, and what happens to a removed Person's journeys.
/// </summary>
public sealed class JourneySharingTests : IAsyncDisposable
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

    /// <summary>A route on one journey, and what it needs of the Person using it.</summary>
    private sealed record Route(HttpMethod Method, string Path, object? Body, JourneyAccess Need, bool Changes = false)
    {
        public override string ToString() => $"{Method} {Path}";
    }

    /// <summary>Every route on a journey. Those that change it for good, delete and sharing, are marked.</summary>
    private static List<Route> Routes(string id, string root) =>
    [
        new(HttpMethod.Get, $"/api/journeys/{id}", null, JourneyAccess.Read),
        new(HttpMethod.Get, $"/api/journeys/{id}/export", null, JourneyAccess.Owner),
        new(HttpMethod.Get, $"/api/journeys/{id}/export?for=markdown", null, JourneyAccess.Owner),
        new(HttpMethod.Get, $"/api/journeys/{id}/history", null, JourneyAccess.Read),
        new(HttpMethod.Get, $"/api/journeys/{id}/concepts/{root}/sections", null, JourneyAccess.Read),
        new(HttpMethod.Put, $"/api/journeys/{id}/last-read", new { conceptId = root }, JourneyAccess.Read),
        new(HttpMethod.Get, $"/api/journeys/{id}/concepts/{root}/versions", null, JourneyAccess.Read),
        new(HttpMethod.Get, $"/api/journeys/{id}/concepts/{root}/versions/1/sections", null, JourneyAccess.Read),
        new(HttpMethod.Post, $"/api/journeys/{id}/concepts/{root}/versions/1/restore", null, JourneyAccess.Edit),
        new(HttpMethod.Post, $"/api/journeys/{id}/concepts/{root}/explore", null, JourneyAccess.Edit),
        new(HttpMethod.Post, $"/api/journeys/{id}/concepts/{root}/tellMeMore", null, JourneyAccess.Edit),
        new(HttpMethod.Post, $"/api/journeys/{id}/concepts/{root}/moreTopics", null, JourneyAccess.Edit),
        new(HttpMethod.Post, $"/api/journeys/{id}/concepts/{root}/question", new { question = "Why is it hot?" }, JourneyAccess.Edit),
        new(HttpMethod.Post, $"/api/journeys/{id}/concepts/{root}/ownTopic", new { section = 0 }, JourneyAccess.Edit),
        new(HttpMethod.Post, $"/api/journeys/{id}/concepts/{root}/highlight", new { section = 0, highlight = "About", start = 0 }, JourneyAccess.Edit),
        new(HttpMethod.Post, $"/api/journeys/{id}/concepts/{root}/refresh", null, JourneyAccess.Edit),
        new(HttpMethod.Post, $"/api/journeys/{id}/concepts/{root}/tieTogether", null, JourneyAccess.Edit),
        new(HttpMethod.Put, $"/api/journeys/{id}/lock", null, JourneyAccess.Edit),
        new(HttpMethod.Delete, $"/api/journeys/{id}/lock", null, JourneyAccess.Edit),
        // Each Person's own Chat: reading a journey is enough, as a Chat changes nothing in it.
        new(HttpMethod.Get, $"/api/journeys/{id}/concepts/{root}/chat", null, JourneyAccess.Read),
        new(HttpMethod.Post, $"/api/journeys/{id}/concepts/{root}/chat", new { message = "Why is it hot?" }, JourneyAccess.Read),
        new(HttpMethod.Put, $"/api/journeys/{id}/concepts/{root}/chat/sources", new { on = true }, JourneyAccess.Read),
        // Words from a reply become a topic on the map, which is adding to the journey. The reply is m2, the second
        // message kept in a new app: the one to what the route above said.
        new(HttpMethod.Post, $"/api/journeys/{id}/concepts/{root}/chat/topic", new { words = "Basalt", entry = "m2" }, JourneyAccess.Edit),
        // A journey started from a reply is the Person's own, and changes nothing here.
        new(HttpMethod.Post, $"/api/journeys/{id}/concepts/{root}/chat/journey", new { words = "Basalt", entry = "m2" }, JourneyAccess.Read),
        // So is one started from a topic on the map, and the form it starts with.
        new(HttpMethod.Get, $"/api/journeys/{id}/concepts/{root}/journey", null, JourneyAccess.Read),
        new(HttpMethod.Post, $"/api/journeys/{id}/concepts/{root}/journey", new { name = "Basalt" }, JourneyAccess.Read),
        new(HttpMethod.Delete, $"/api/journeys/{id}/concepts/{root}/chat", null, JourneyAccess.Read),
        // The same about the whole journey, whose reply is m4.
        new(HttpMethod.Get, $"/api/journeys/{id}/chat", null, JourneyAccess.Read),
        new(HttpMethod.Post, $"/api/journeys/{id}/chat", new { message = "What would you suggest?" }, JourneyAccess.Read),
        new(HttpMethod.Put, $"/api/journeys/{id}/chat/sources", new { on = true }, JourneyAccess.Read),
        new(HttpMethod.Post, $"/api/journeys/{id}/chat/topic", new { words = "Basalt", entry = "m4" }, JourneyAccess.Edit),
        new(HttpMethod.Post, $"/api/journeys/{id}/chat/suggestion", new { name = "Magma chamber", entry = "m4" }, JourneyAccess.Edit),
        new(HttpMethod.Post, $"/api/journeys/{id}/chat/journey", new { words = "Basalt", entry = "m4" }, JourneyAccess.Read),
        new(HttpMethod.Delete, $"/api/journeys/{id}/chat", null, JourneyAccess.Read),
        new(HttpMethod.Get, $"/api/journeys/{id}/chats", null, JourneyAccess.Owner),
        new(HttpMethod.Get, $"/api/journeys/{id}/costs", null, JourneyAccess.Owner),
        new(HttpMethod.Put, $"/api/journeys/{id}/sharing", new { sharing = "edit" }, JourneyAccess.Owner, Changes: true),
        new(HttpMethod.Get, $"/api/journeys/{id}/public/preview", null, JourneyAccess.Owner),
        new(HttpMethod.Put, $"/api/journeys/{id}/public", null, JourneyAccess.Owner),
        new(HttpMethod.Delete, $"/api/journeys/{id}/public", null, JourneyAccess.Owner),
        new(HttpMethod.Put, $"/api/journeys/{id}/archived", new { archived = true }, JourneyAccess.Owner),
        new(HttpMethod.Put, $"/api/journeys/{id}/name", new { name = "How it formed" }, JourneyAccess.Owner),
        new(HttpMethod.Put, $"/api/journeys/{id}/goal", new { goal = "How it formed" }, JourneyAccess.Owner),
        // The first of its Related Topics, in a new app.
        new(HttpMethod.Post, $"/api/journeys/{id}/concepts/{root}/merge", new { conceptId = "c2" }, JourneyAccess.Owner),
        new(HttpMethod.Delete, $"/api/journeys/{id}/concepts/{root}", null, JourneyAccess.Owner),
        new(HttpMethod.Delete, $"/api/journeys/{id}", null, JourneyAccess.Owner, Changes: true),
    ];

    [Theory]
    [InlineData("private", JourneyAccess.None)]
    [InlineData("read", JourneyAccess.Read)]
    [InlineData("edit", JourneyAccess.Edit)]
    public async Task Each_route_lets_in_only_those_its_journey_is_shared_with_enough(string sharing, JourneyAccess bea)
    {
        var app = await StartWithAdminAsync();
        var other = await AddPersonAsync(app, "Bea", "bea@example.com", "admin");
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        if (sharing != "private")
        {
            await ShareAsync(app.Client, id, sharing);
        }

        foreach (var route in Routes(id, root))
        {
            var response = await SendAsync(other, route);
            string body = await response.Content.ReadAsStringAsync();
            if (bea >= route.Need)
            {
                Assert.True(response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.Conflict,
                    $"{route} answered {(int)response.StatusCode}: {body}");
            }
            else if (bea == JourneyAccess.None)
            {
                Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{route} answered {(int)response.StatusCode}: {body}");
            }
            else
            {
                Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{route} answered {(int)response.StatusCode}: {body}");
                Assert.Equal(route.Need == JourneyAccess.Owner ? "ownerOnly" : "readOnly", Code(body));
            }
        }

        // The journey is still there, and still the owner's, whatever the other Person tried.
        var journey = await GetJsonAsync(app.Client, $"/api/journeys/{id}");
        Assert.Equal(("owner", "Ada"), (journey.GetProperty("access").GetString(), journey.GetProperty("owner").GetProperty("name").GetString()));
    }

    [Fact]
    public async Task The_owner_can_use_every_route_on_their_own_journey()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);

        foreach (var route in Routes(id, root))
        {
            var response = await SendAsync(app.Client, route);
            Assert.True(response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.Conflict,
                $"{route} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        }

        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync($"/api/journeys/{id}")).StatusCode);
    }

    [Fact]
    public async Task An_admin_has_no_more_say_over_another_Persons_journey_than_anyone()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, _) = await StartJourneyAsync(bea, "Lava");

        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync($"/api/journeys/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.DeleteAsync($"/api/journeys/{id}")).StatusCode);
        await ShareAsync(bea, id, "edit");
        var refused = await app.Client.DeleteAsync($"/api/journeys/{id}");
        Assert.Equal((HttpStatusCode.Forbidden, "ownerOnly"), (refused.StatusCode, await CodeAsync(refused)));
    }

    [Fact]
    public async Task Sharing_only_widens_and_says_who_may_do_what()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, _) = await StartJourneyAsync(app.Client, "Lava");
        var started = await GetJsonAsync(app.Client, $"/api/journeys/{id}");
        Assert.Equal(("private", "owner"), (started.GetProperty("sharing").GetString(), started.GetProperty("access").GetString()));

        await ShareAsync(app.Client, id, "read");
        var read = await GetJsonAsync(bea, $"/api/journeys/{id}");
        await ShareAsync(app.Client, id, "edit");
        var edit = await GetJsonAsync(bea, $"/api/journeys/{id}");
        var narrower = await PutAsync(app.Client, $"/api/journeys/{id}/sharing", new { sharing = "read" });
        var unshared = await PutAsync(app.Client, $"/api/journeys/{id}/sharing", new { sharing = "private" });
        var nothing = await PutAsync(app.Client, $"/api/journeys/{id}/sharing", new { });
        var unknown = await PutAsync(app.Client, $"/api/journeys/{id}/sharing", new { sharing = "friends" });

        Assert.Equal(("read", "read", "Ada"),
            (read.GetProperty("sharing").GetString(), read.GetProperty("access").GetString(), read.GetProperty("owner").GetProperty("name").GetString()));
        Assert.Equal(("edit", "edit"), (edit.GetProperty("sharing").GetString(), edit.GetProperty("access").GetString()));
        Assert.Equal((HttpStatusCode.Conflict, "cantNarrow"), (narrower.StatusCode, await CodeAsync(narrower)));
        Assert.Equal((HttpStatusCode.BadRequest, "sharingInvalid"), (unshared.StatusCode, await CodeAsync(unshared)));
        Assert.Equal((HttpStatusCode.BadRequest, "sharingInvalid"), (nothing.StatusCode, await CodeAsync(nothing)));
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(app.Client, $"/api/journeys/{id}/sharing", new { sharing = "edit" })).StatusCode);
        Assert.Equal("edit", (await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("sharing").GetString());
    }

    [Fact]
    public async Task A_shared_journey_is_shared_with_People_invited_later_too()
    {
        var app = await StartWithAdminAsync();
        var (id, _) = await StartJourneyAsync(app.Client, "Lava");
        await ShareAsync(app.Client, id, "read");

        var cy = await AddPersonAsync(app, "Cy", "cy@example.com");

        Assert.Equal("read", (await GetJsonAsync(cy, $"/api/journeys/{id}")).GetProperty("access").GetString());
    }

    [Fact]
    public async Task The_library_shows_a_Persons_own_journeys_or_those_shared_by_others()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (shared, _) = await StartJourneyAsync(app.Client, "Lava");
        await StartJourneyAsync(app.Client, "Ash");
        var (editable, _) = await StartJourneyAsync(app.Client, "Pumice");
        var (beas, _) = await StartJourneyAsync(bea, "Basalt");
        await ShareAsync(app.Client, shared, "read");
        await ShareAsync(app.Client, editable, "edit");
        await ShareAsync(bea, beas, "read");

        var mine = await GetJsonAsync(bea, "/api/journeys");
        var alsoMine = await GetJsonAsync(bea, "/api/journeys?whose=Mine");
        var others = await GetJsonAsync(bea, "/api/journeys?whose=shared");
        var refused = await bea.GetAsync("/api/journeys?whose=everyone");

        Assert.Equal(["Basalt"], Names(mine));
        Assert.Equal(mine.GetRawText(), alsoMine.GetRawText());
        var basalt = Assert.Single(mine.GetProperty("journeys").EnumerateArray());
        Assert.Equal(("owner", "read", "Bea"),
            (basalt.GetProperty("access").GetString(), basalt.GetProperty("sharing").GetString(), basalt.GetProperty("owner").GetProperty("name").GetString()));
        Assert.Equal(["Pumice", "Lava"], Names(others));
        Assert.Equal(2, others.GetProperty("total").GetInt32());
        Assert.Equal([("edit", "Ada"), ("read", "Ada")], others.GetProperty("journeys").EnumerateArray()
            .Select(j => (j.GetProperty("access").GetString(), j.GetProperty("owner").GetProperty("name").GetString())));
        Assert.Equal((HttpStatusCode.BadRequest, "whoseInvalid"), (refused.StatusCode, await CodeAsync(refused)));
        Assert.Equal(["Pumice", "Ash", "Lava"], Names(await GetJsonAsync(app.Client, "/api/journeys")));

        static List<string?> Names(JsonElement page) =>
            [.. page.GetProperty("journeys").EnumerateArray().Select(j => j.GetProperty("name").GetString())];
    }

    [Fact]
    public async Task Search_finds_shared_journeys_and_says_whose_they_are()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (shared, sharedRoot) = await StartJourneyAsync(app.Client, "Lava");
        var (hidden, hiddenRoot) = await StartJourneyAsync(app.Client, "Lava flows");
        var (own, ownRoot) = await StartJourneyAsync(bea, "Lava lamps");
        await ExploreAsync(app.Client, shared, sharedRoot);
        await ExploreAsync(app.Client, hidden, hiddenRoot);
        await ExploreAsync(bea, own, ownRoot);
        await ShareAsync(app.Client, shared, "read");

        var found = (await GetJsonAsync(bea, "/api/search?q=lava")).EnumerateArray()
            .Select(r => (r.GetProperty("journeyId").GetString(), r.GetProperty("whose").GetString(), r.GetProperty("owner").GetProperty("name").GetString()))
            .Distinct().OrderBy(r => r.Item2).ToList();

        Assert.Equal([(own, "mine", "Bea"), (shared, "shared", "Ada")], found);
    }

    [Fact]
    public async Task Archiving_sorts_only_the_owners_own_library()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (shared, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, shared, root);
        await ShareAsync(app.Client, shared, "edit");

        var refused = await PutAsync(bea, $"/api/journeys/{shared}/archived", new { archived = true });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(app.Client, $"/api/journeys/{shared}/archived", new { archived = true })).StatusCode);

        var others = await GetJsonAsync(bea, "/api/journeys?whose=shared");
        var listed = Assert.Single(others.GetProperty("journeys").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, listed.GetProperty("archivedAt").ValueKind);
        Assert.Equal(0, others.GetProperty("archived").GetInt32());
        Assert.Equal(0, (await GetJsonAsync(bea, "/api/journeys?whose=shared&archived=true")).GetProperty("journeys").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, (await GetJsonAsync(bea, $"/api/journeys/{shared}")).GetProperty("archivedAt").ValueKind);
        Assert.All((await GetJsonAsync(bea, "/api/search?q=lava")).EnumerateArray(), r => Assert.False(r.GetProperty("archived").GetBoolean()));
        Assert.All((await GetJsonAsync(app.Client, "/api/search?q=lava")).EnumerateArray(), r => Assert.True(r.GetProperty("archived").GetBoolean()));
    }

    [Fact]
    public async Task Each_Person_keeps_their_own_visits_and_place_in_a_shared_journey()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        await ShareAsync(app.Client, id, "read");
        string topic = (await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("concepts").EnumerateArray()
            .Select(c => c.GetProperty("id").GetString()!).First(c => c != root);
        await PutAsync(app.Client, $"/api/journeys/{id}/last-read", new { conceptId = root });

        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(bea, $"/api/journeys/{id}/last-read", new { conceptId = topic })).StatusCode);

        var adas = await GetJsonAsync(app.Client, $"/api/journeys/{id}");
        var beas = await GetJsonAsync(bea, $"/api/journeys/{id}");
        Assert.Equal(root, adas.GetProperty("lastReadId").GetString());
        Assert.Equal(topic, beas.GetProperty("lastReadId").GetString());
        Assert.Equal(adas.GetProperty("readerId").GetGuid(), adas.GetProperty("owner").GetProperty("id").GetGuid());
        Assert.NotEqual(beas.GetProperty("readerId").GetGuid(), beas.GetProperty("owner").GetProperty("id").GetGuid());
        Assert.Equal([topic], Visited(await GetJsonAsync(bea, $"/api/journeys/{id}/history")));
        Assert.Equal([root], Visited(await GetJsonAsync(app.Client, $"/api/journeys/{id}/history")));
        var exported = await GetJsonAsync(app.Client, $"/api/journeys/{id}/export");
        Assert.Equal(root, exported.GetProperty("journey").GetProperty("lastReadConceptId").GetString());
        Assert.Single(exported.GetProperty("visits").EnumerateArray());

        static List<string?> Visited(JsonElement history) =>
            [.. history.GetProperty("visits").EnumerateArray().Select(v => v.GetProperty("conceptId").GetString())];
    }

    [Fact]
    public async Task A_topic_a_Person_thinks_of_in_an_editable_journey_is_marked_as_theirs()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        await ShareAsync(app.Client, id, "edit");
        var (adaId, beaId) = ((await GetJsonAsync(app.Client, "/api/me")).GetProperty("id").GetGuid(),
            (await GetJsonAsync(bea, "/api/me")).GetProperty("id").GetGuid());

        var response = await bea.PostAsJsonAsync($"/api/journeys/{id}/concepts/{root}/ownTopic", new { section = 0 });
        Assert.Contains("\"type\":\"done\"", await response.Content.ReadAsStringAsync());

        var concepts = (await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("concepts").EnumerateArray().ToList();
        var thoughtOf = concepts.Where(c => c.GetProperty("readerId").ValueKind == JsonValueKind.String)
            .ToDictionary(c => c.GetProperty("id").GetString()!, c => c.GetProperty("readerId").GetGuid());

        // The root is the owner's, who typed it. The topic is Bea's, and named for them, though the journey is Ada's.
        Assert.Equal(2, thoughtOf.Count);
        Assert.Equal(adaId, thoughtOf[root]);
        var beas = concepts.Single(c => c.GetProperty("id").GetString() != root && thoughtOf.ContainsKey(c.GetProperty("id").GetString()!));
        Assert.Equal((beaId, "Bea"), (beas.GetProperty("readerId").GetGuid(), beas.GetProperty("reader").GetString()));
        Assert.Equal("Ada", (await GetJsonAsync(bea, $"/api/journeys/{id}")).GetProperty("owner").GetProperty("name").GetString());
    }

    [Fact]
    public async Task A_refused_request_to_write_costs_nothing_of_the_writing_limit()
    {
        var app = await StartWithAdminAsync("--WritingLimit:PerPerson:PerHour", "1");
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ShareAsync(app.Client, id, "read");
        var (own, ownRoot) = await StartJourneyAsync(bea, "Ash");

        var refused = await bea.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null);
        var hidden = await bea.PostAsync($"/api/journeys/{Guid.NewGuid()}/concepts/{root}/explore", null);

        Assert.Equal((HttpStatusCode.Forbidden, "readOnly"), (refused.StatusCode, await CodeAsync(refused)));
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        await ExploreAsync(bea, own, ownRoot);
    }

    [Fact]
    public async Task A_removed_Persons_private_journeys_are_hidden_their_shared_ones_stay_and_an_admin_can_delete_the_private_ones()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var beaId = (await GetJsonAsync(bea, "/api/me")).GetProperty("id").GetGuid();
        var (kept, _) = await StartJourneyAsync(bea, "Lava");
        var (shared, _) = await StartJourneyAsync(bea, "Ash");
        await ShareAsync(bea, shared, "read");
        var early = await app.Client.DeleteAsync($"/api/admin/people/{beaId}/journeys");
        Assert.Equal((HttpStatusCode.Conflict, "notRemoved"), (early.StatusCode, await CodeAsync(early)));

        (await app.Client.DeleteAsync($"/api/admin/people/{beaId}")).EnsureSuccessStatusCode();
        var listed = (await GetJsonAsync(app.Client, "/api/admin/people")).EnumerateArray().Single(p => p.GetProperty("id").GetGuid() == beaId);

        Assert.Equal(1, listed.GetProperty("privateJourneys").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync($"/api/journeys/{kept}")).StatusCode);
        Assert.Equal("Bea", (await GetJsonAsync(app.Client, $"/api/journeys/{shared}")).GetProperty("owner").GetProperty("name").GetString());

        var deleted = await (await app.Client.DeleteAsync($"/api/admin/people/{beaId}/journeys")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, deleted.GetProperty("deleted").GetInt32());
        Assert.Equal(0, (await GetJsonAsync(app.Client, "/api/admin/people")).EnumerateArray()
            .Single(p => p.GetProperty("id").GetGuid() == beaId).GetProperty("privateJourneys").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync($"/api/journeys/{shared}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.DeleteAsync($"/api/admin/people/{Guid.NewGuid()}/journeys")).StatusCode);
        var refused = await AddPersonAsync(app, "Cy", "cy@example.com");
        Assert.Equal(HttpStatusCode.Forbidden, (await refused.DeleteAsync($"/api/admin/people/{beaId}/journeys")).StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Each_Persons_Chat_is_their_own_and_goes_when_they_are_removed(bool wholeJourney)
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        await ShareAsync(app.Client, id, "read");
        string chat = wholeJourney ? $"/api/journeys/{id}/chat" : $"/api/journeys/{id}/concepts/{root}/chat";
        string others = $"/api/journeys/{id}/chats";
        Assert.Equal(0, (await GetJsonAsync(app.Client, others)).GetProperty("others").GetInt32());

        Assert.Contains("\"type\":\"replied\"", await (await bea.PostAsJsonAsync(chat, new { message = "Is it always red?" })).Content.ReadAsStringAsync());
        // The owner's own Chat isn't counted, as they know of it.
        Assert.Contains("\"type\":\"replied\"", await (await app.Client.PostAsJsonAsync(chat, new { message = "Hot?" })).Content.ReadAsStringAsync());
        Assert.Equal(1, (await GetJsonAsync(app.Client, others)).GetProperty("others").GetInt32());

        Assert.Equal(2, (await GetJsonAsync(bea, chat)).GetProperty("messages").GetArrayLength());
        // Not the owner's to read, nor anyone else's.
        Assert.Equal(2, (await GetJsonAsync(app.Client, chat)).GetProperty("messages").GetArrayLength());
        Assert.DoesNotContain("Is it always red?", await app.Client.GetStringAsync(chat));
        Assert.DoesNotContain("Is it always red?", await app.Client.GetStringAsync($"/api/journeys/{id}/export"));

        var beaId = (await GetJsonAsync(bea, "/api/me")).GetProperty("id").GetGuid();
        (await app.Client.DeleteAsync($"/api/admin/people/{beaId}")).EnsureSuccessStatusCode();
        await using var scope = app.Services.CreateAsyncScope();
        Assert.Equal(0, scope.ServiceProvider.GetRequiredService<LapillosDb>().Chats.Count(c => c.PersonId == beaId));
        Assert.Equal(0, (await GetJsonAsync(app.Client, others)).GetProperty("others").GetInt32());
    }

    [Fact]
    public async Task A_journey_started_from_a_Chat_is_its_Persons_own_and_its_link_shows_only_to_those_who_may_read_it()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        await PutAsync(app.Client, $"/api/journeys/{id}/goal", new { goal = "How eruptions start" });
        await ShareAsync(app.Client, id, "read");
        string chat = $"/api/journeys/{id}/concepts/{root}/chat";
        string said = await (await bea.PostAsJsonAsync(chat, new { message = "What cools fastest?" })).Content.ReadAsStringAsync();
        string entry = said.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonDocument.Parse(l).RootElement)
            .Single(e => e.GetProperty("type").GetString() == "replied").GetProperty("reply").GetProperty("id").GetString()!;

        var started = await GetJsonAsync(bea, $"{chat}/journey", new { words = "Pillow lava", entry });
        string newId = started.GetProperty("link").GetProperty("journey").GetString()!;
        var made = await GetJsonAsync(bea, $"/api/journeys/{newId}");

        // Bea's own, private, and without Ada's goal, which is Ada's own words.
        Assert.Equal(("owner", "private", "Bea"),
            (made.GetProperty("access").GetString(), made.GetProperty("sharing").GetString(), made.GetProperty("owner").GetProperty("name").GetString()));
        Assert.Equal(JsonValueKind.Null, made.GetProperty("goal").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync($"/api/journeys/{newId}")).StatusCode);
        // Ada can't read Bea's journey, so her map shows no link to it. Bea's does, both ways.
        Assert.Equal(0, (await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("journeys").GetArrayLength());
        var link = Assert.Single((await GetJsonAsync(bea, $"/api/journeys/{id}")).GetProperty("journeys").EnumerateArray());
        Assert.Equal(("started", root, "Pillow lava"),
            (link.GetProperty("way").GetString(), link.GetProperty("concept").GetString(), link.GetProperty("name").GetString()));
        var back = Assert.Single(made.GetProperty("journeys").EnumerateArray());
        Assert.Equal(("startedFrom", id, root, "Lava"),
            (back.GetProperty("way").GetString(), back.GetProperty("journey").GetString(), back.GetProperty("journeyConcept").GetString(),
            back.GetProperty("name").GetString()));

        // Once Bea shares it, Ada sees the link too.
        await ShareAsync(bea, newId, "read");
        Assert.Equal(1, (await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("journeys").GetArrayLength());
        // A Person can only start a journey from their own Chat's replies.
        Assert.Equal(HttpStatusCode.NotFound,
            (await app.Client.PostAsJsonAsync($"{chat}/journey", new { words = "Pillow lava", entry })).StatusCode);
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

    /// <summary>Sends a route's request, and reads the whole answer, so that a Concept is free again after it.</summary>
    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, Route route)
    {
        using var request = new HttpRequestMessage(route.Method, route.Path);
        if (route.Body is not null)
        {
            request.Content = JsonContent.Create(route.Body);
        }

        var response = await client.SendAsync(request);
        await response.Content.LoadIntoBufferAsync();
        return response;
    }

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, string address, object body) =>
        client.PutAsJsonAsync(address, body);

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string address, object? body = null)
    {
        var response = body is null ? await client.GetAsync(address) : await client.PostAsJsonAsync(address, body);
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static string? Code(string body) => JsonDocument.Parse(body).RootElement.GetProperty("code").GetString();

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();
}
