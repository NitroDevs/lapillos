using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lapillos.Tests;

/// <summary>
/// Loose topics, named apart from the map and waiting in its tray, and the Bridges the model makes to join them to it.
/// The scripted model bridges through its list of topics, in the fewest Hops asked for, and finds no Bridge to a topic
/// whose name says "nowhere". To one whose name says "elusive" it gives only Bridges too long for the map until one
/// more try, and to one whose name says "unreachable", only those.
/// </summary>
public sealed class BridgeTests : IAsyncDisposable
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
    public async Task A_Loose_topic_waits_in_the_tray_until_it_is_removed()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);

        var made = await SendAsync(app.Client, HttpMethod.Post, $"/api/journeys/{id}/loose-topics", new { name = "Magma chamber", why = "Where it waits" });

        Assert.Equal(HttpStatusCode.Created, made.StatusCode);
        var loose = await made.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(("Magma chamber", "Where it waits", "Ada"),
            (loose.GetProperty("name").GetString(), loose.GetProperty("why").GetString(), loose.GetProperty("reader").GetString()));
        string looseId = loose.GetProperty("id").GetString()!;

        // The same name again is the one already there, and nothing new.
        var again = await SendAsync(app.Client, HttpMethod.Post, $"/api/journeys/{id}/loose-topics", new { name = "magma  Chamber" });
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(looseId, (await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString());

        // A topic explored on the map already needs no Bridge: the reader is sent there.
        var explored = await SendAsync(app.Client, HttpMethod.Post, $"/api/journeys/{id}/loose-topics", new { name = "lava" });
        Assert.Equal(HttpStatusCode.Conflict, explored.StatusCode);
        var problem = await explored.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(("alreadyOnMap", root), (problem.GetProperty("code").GetString(), problem.GetProperty("conceptId").GetString()));

        var invalid = await SendAsync(app.Client, HttpMethod.Post, $"/api/journeys/{id}/loose-topics", new { name = "See https://example.com" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal("looseTopicInvalid", await CodeAsync(invalid));

        var tray = (await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("looseTopics");
        Assert.Equal([looseId], tray.EnumerateArray().Select(l => l.GetProperty("id").GetString()));

        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.DeleteAsync($"/api/journeys/{id}/loose-topics/{looseId}")).StatusCode);
        Assert.Empty((await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("looseTopics").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.DeleteAsync($"/api/journeys/{id}/loose-topics/{looseId}")).StatusCode);
        // Asking for nothing from the model, it cost nothing.
        Assert.DoesNotContain(await KindsAsync(app), k => k == RequestKind.Bridge);
    }

    [Fact]
    public async Task Only_admins_change_checks_and_the_requesting_Person_controls_eligibility()
    {
        var app = await StartWithAdminAsync();
        var reader = await AddPersonAsync(app, "Bea", "bea@example.com");
        const string path = "/api/admin/settings";
        Assert.Equal("disabled", (await GetJsonAsync(app.Client, path)).GetProperty("bridgeChecks").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(reader, HttpMethod.Get, path, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(reader, HttpMethod.Put, path, new { bridgeChecks = "everyone" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(app.Client, HttpMethod.Put, path, new { })).StatusCode);

        async Task CheckAsync(HttpClient client, bool enabled)
        {
            var started = await GetJsonAsync(client, "/api/journeys", new { concept = "Lava", useWikipedia = true });
            string id = started.GetProperty("id").GetString()!;
            string root = started.GetProperty("rootId").GetString()!;
            await ExploreAsync(client, id, root);
            string loose = await AddLooseAsync(client, id, "Magma chamber");
            int before = (await KindsAsync(app)).Count(k => k == RequestKind.Bridge);
            var lines = await BridgeAsync(client, id, loose, new { reach = "middling", from = root });
            var stones = lines.Single(l => l.GetProperty("type").GetString() == "bridged").GetProperty("concepts");
            Assert.True(stones[0].GetProperty("wikipediaLinked").GetBoolean());
            Assert.Equal(enabled ? 4 : 1, (await KindsAsync(app)).Count(k => k == RequestKind.Bridge) - before);
            if (enabled)
            {
                Assert.Equal("wikipedia", stones[0].GetProperty("hopEvidence").GetProperty("sourceId").GetString());
                Assert.Equal("leads to", stones[1].GetProperty("hopLabel").GetString());
                Assert.Equal(JsonValueKind.Null, stones[1].GetProperty("hopEvidence").GetProperty("quote").ValueKind);
                string file = await client.GetStringAsync($"/api/journeys/{id}/export");
                Assert.Contains("A scripted passage", file);
                Assert.Contains("hopEvidence", file);
            }
            else
            {
                Assert.Equal(JsonValueKind.Null, stones[0].GetProperty("hopEvidence").ValueKind);
            }
        }

        await CheckAsync(app.Client, false);
        var saved = await GetJsonAsync(app.Client, path, new { bridgeChecks = "adminsOnly" }, HttpMethod.Put);
        Assert.Equal("Ada", saved.GetProperty("changedBy").GetString());
        Assert.Equal("adminsOnly", (await GetJsonAsync(app.Client, path)).GetProperty("bridgeChecks").GetString());
        await CheckAsync(reader, false);
        await CheckAsync(app.Client, true);
        await GetJsonAsync(app.Client, path, new { bridgeChecks = "everyone" }, HttpMethod.Put);
        await CheckAsync(reader, true);
        await GetJsonAsync(app.Client, path, new { bridgeChecks = "disabled" }, HttpMethod.Put);
        await CheckAsync(app.Client, false);
    }

    [Fact]
    public async Task A_replacement_needs_a_quote_and_keeps_the_supported_Hop()
    {
        var app = await StartWithAdminAsync();
        await GetJsonAsync(app.Client, "/api/admin/settings", new { bridgeChecks = "adminsOnly" }, HttpMethod.Put);
        var started = await GetJsonAsync(app.Client, "/api/journeys", new { concept = "Lava", useWikipedia = true });
        string id = started.GetProperty("id").GetString()!;
        await ExploreAsync(app.Client, id, started.GetProperty("rootId").GetString()!);
        string loose = await AddLooseAsync(app.Client, id, "Basalt");
        var lines = await BridgeAsync(app.Client, id, loose, new { reach = "middling" });
        var stones = lines.Single(l => l.GetProperty("type").GetString() == "bridged").GetProperty("concepts");
        Assert.Equal("leads to", stones[0].GetProperty("hopLabel").GetString());
        Assert.Equal("is connected through evidence to", stones[1].GetProperty("hopLabel").GetString());
        Assert.All(stones.EnumerateArray(), c => Assert.NotNull(c.GetProperty("hopEvidence").GetProperty("quote").GetString()));
        Assert.Equal(4, (await KindsAsync(app)).Count(k => k == RequestKind.Bridge));
    }

    [Fact]
    public async Task What_a_Hop_rests_on_in_the_readers_own_Source_is_in_every_file()
    {
        var app = await StartWithAdminAsync("--Zotero:Scripted", "true");
        await GetJsonAsync(app.Client, "/api/admin/settings", new { bridgeChecks = "adminsOnly" }, HttpMethod.Put);
        var started = await GetJsonAsync(app.Client, "/api/journeys", new { concept = "Lava", useZotero = true });
        string id = started.GetProperty("id").GetString()!;
        await ExploreAsync(app.Client, id, started.GetProperty("rootId").GetString()!);
        string loose = await AddLooseAsync(app.Client, id, "Magma chamber");
        var lines = await BridgeAsync(app.Client, id, loose, new { });
        var stones = lines.Single(l => l.GetProperty("type").GetString() == "bridged").GetProperty("concepts");
        Assert.Equal("zotero", stones[0].GetProperty("hopEvidence").GetProperty("sourceId").GetString());
        // Found, checked, and the stretch without a quote repaired and checked again, whatever its Passages come from.
        Assert.Equal(4, (await KindsAsync(app)).Count(k => k == RequestKind.Bridge));
        Assert.Contains("hopEvidence", await app.Client.GetStringAsync($"/api/journeys/{id}/export"));
        Assert.Contains("hopEvidence", await app.Client.GetStringAsync($"/api/journeys/{id}/export?for=repository"));
    }

    [Fact]
    public async Task Planning_can_spend_the_cap_without_losing_the_Bridge_or_paying_for_checks()
    {
        var app = await StartWithAdminAsync("--Scripted:Prices:Input", "100", "--Scripted:Prices:Output", "100", "--Bridge:Cap", "0.01");
        await GetJsonAsync(app.Client, "/api/admin/settings", new { bridgeChecks = "adminsOnly" }, HttpMethod.Put);
        var started = await GetJsonAsync(app.Client, "/api/journeys", new { concept = "Lava", useWikipedia = true });
        string id = started.GetProperty("id").GetString()!;
        await ExploreAsync(app.Client, id, started.GetProperty("rootId").GetString()!);
        string loose = await AddLooseAsync(app.Client, id, "Magma chamber");
        var lines = await BridgeAsync(app.Client, id, loose, new { });
        Assert.Contains(lines, l => l.GetProperty("type").GetString() == "bridged");
        Assert.Single(await KindsAsync(app), k => k == RequestKind.Bridge);
    }

    [Fact]
    public async Task A_Bridge_joins_a_Loose_topic_to_the_map_through_new_stones_and_is_counted_at_its_start()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        string looseId = await AddLooseAsync(app.Client, id, "Magma chamber");

        var lines = await BridgeAsync(app.Client, id, looseId, new { reach = "middling", from = root });

        Assert.Equal(["step", "step", "bridged", "done"], lines.Select(l => l.GetProperty("type").GetString()));
        var bridged = lines.Single(l => l.GetProperty("type").GetString() == "bridged");
        string bridgeId = bridged.GetProperty("bridgeId").GetString()!;
        var stones = bridged.GetProperty("concepts").EnumerateArray().ToList();
        Assert.Equal(2, stones.Count);
        Assert.All(stones, s => Assert.Equal(JsonValueKind.Null, s.GetProperty("wikipediaLinked").ValueKind));
        Assert.Equal(("Bridge", root), (stones[0].GetProperty("origin").GetString(), stones[0].GetProperty("parentId").GetString()));
        Assert.Equal(("Loose", "Magma chamber", looseId),
            (stones[1].GetProperty("origin").GetString(), stones[1].GetProperty("name").GetString(), stones[1].GetProperty("looseTopicId").GetString()));
        Assert.All(stones, s => Assert.Equal((bridgeId, "leads to"), (s.GetProperty("bridgeId").GetString(), s.GetProperty("hopLabel").GetString())));

        var journey = await GetJsonAsync(app.Client, $"/api/journeys/{id}");
        Assert.Empty(journey.GetProperty("looseTopics").EnumerateArray());
        var bridge = Assert.Single(journey.GetProperty("bridges").EnumerateArray());
        Assert.Equal((bridgeId, root, "middling", "Ada"),
            (bridge.GetProperty("id").GetString(), bridge.GetProperty("fromId").GetString(), bridge.GetProperty("reach").GetString(),
            bridge.GetProperty("reader").GetString()));
        Assert.Contains(journey.GetProperty("concepts").EnumerateArray(), c => c.GetProperty("name").GetString() == "Magma chamber");

        // Bridged already, it can't be bridged again, only replaced.
        var twice = await SendAsync(app.Client, HttpMethod.Post, $"/api/journeys/{id}/loose-topics/{looseId}/bridge", new { });
        Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);
        Assert.Equal("looseTopicJoined", await CodeAsync(twice));
        Assert.Contains(RequestKind.Bridge, await KindsAsync(app));

        // Replay shows the stones as they came.
        var history = await GetJsonAsync(app.Client, $"/api/journeys/{id}/history");
        Assert.Equal(stones.Select(s => s.GetProperty("id").GetString()),
            history.GetProperty("bridged").EnumerateArray().Select(b => b.GetProperty("conceptId").GetString()));
    }

    [Fact]
    public async Task Trying_another_replaces_the_Bridge_once_the_new_one_is_saved()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        string looseId = await AddLooseAsync(app.Client, id, "Magma chamber");
        var first = (await BridgeAsync(app.Client, id, looseId, new { reach = "far" })).Single(l => l.GetProperty("type").GetString() == "bridged");
        string firstId = first.GetProperty("bridgeId").GetString()!;
        Assert.Equal(4, first.GetProperty("concepts").GetArrayLength());

        var second = (await BridgeAsync(app.Client, id, looseId, new { reach = "close", replacing = firstId }))
            .Single(l => l.GetProperty("type").GetString() == "bridged");

        Assert.Equal(firstId, second.GetProperty("replaced").GetString());
        var stone = Assert.Single(second.GetProperty("concepts").EnumerateArray());
        Assert.Equal(root, stone.GetProperty("parentId").GetString());
        var journey = await GetJsonAsync(app.Client, $"/api/journeys/{id}");
        Assert.Equal(second.GetProperty("bridgeId").GetString(), Assert.Single(journey.GetProperty("bridges").EnumerateArray()).GetProperty("id").GetString());
        Assert.Single(journey.GetProperty("concepts").EnumerateArray(), c => c.GetProperty("name").GetString() == "Magma chamber");
        Assert.DoesNotContain(journey.GetProperty("concepts").EnumerateArray(), c => c.GetProperty("bridgeId").GetString() == firstId);
    }

    [Fact]
    public async Task With_no_good_Bridge_the_Loose_topic_stays_in_the_tray()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        string looseId = await AddLooseAsync(app.Client, id, "Road to nowhere");

        var lines = await BridgeAsync(app.Client, id, looseId, new { reach = "close" });

        var none = Assert.Single(lines, l => l.GetProperty("type").GetString() == "noBridge");
        Assert.Contains("Road to nowhere", none.GetProperty("reason").GetString(), StringComparison.Ordinal);
        Assert.Equal("done", lines[^1].GetProperty("type").GetString());
        var journey = await GetJsonAsync(app.Client, $"/api/journeys/{id}");
        Assert.Single(journey.GetProperty("looseTopics").EnumerateArray());
        Assert.Empty(journey.GetProperty("bridges").EnumerateArray());
    }

    [Fact]
    public async Task A_Bridge_from_a_stone_not_explored_is_refused()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        string looseId = await AddLooseAsync(app.Client, id, "Magma chamber");
        string unexplored = (await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("concepts").EnumerateArray()
            .First(c => c.GetProperty("parentId").GetString() == root).GetProperty("id").GetString()!;

        foreach (string from in new[] { unexplored, "c0", "nonsense" })
        {
            var refused = await SendAsync(app.Client, HttpMethod.Post, $"/api/journeys/{id}/loose-topics/{looseId}/bridge", new { from });
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("fromInvalid", await CodeAsync(refused));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void A_Bridge_of_no_Hops_or_more_than_its_reach_allows_is_refused(int count)
    {
        var journey = KnowledgeJourney.Start("Lava", People.Owner, DateTime.UtcNow);
        var loose = journey.AddLooseTopic("Magma chamber", null, DateTime.UtcNow, null, People.Owner);
        var hops = Enumerable.Range(1, count).Select(i => new { name = i == count ? "Magma chamber" : $"Stone {i}", label = "leads to", why = "w" });
        string json = JsonSerializer.Serialize(new { from = 1, hops, noBridge = "" });

        Assert.Throws<LanguageModelException>(() => BridgePlans.Read(json, [journey.Root], loose, null, (1, 2)));
    }

    [Fact]
    public void A_nearer_Loose_topic_gets_a_shorter_Bridge_than_its_reach_aims_for()
    {
        var journey = KnowledgeJourney.Start("Lava", People.Owner, DateTime.UtcNow);
        var loose = journey.AddLooseTopic("Magma chamber", null, DateTime.UtcNow, null, People.Owner);
        string json = JsonSerializer.Serialize(new { from = 1, hops = new[] { new { name = "Magma chamber", label = "is fed by", why = "w" } }, noBridge = "" });

        var planned = BridgePlans.Read(json, [journey.Root], loose, null, (4, 6));

        Assert.Equal(["Magma chamber"], planned.Hops.Select(h => h.Name));
    }

    [Fact]
    public void A_stone_that_is_the_Loose_topic_under_another_name_ends_the_Bridge_there()
    {
        var journey = KnowledgeJourney.Start("Dogs", People.Owner, DateTime.UtcNow);
        var loose = journey.AddLooseTopic("pitbull", null, DateTime.UtcNow, null, People.Owner);
        string json = JsonSerializer.Serialize(new
        {
            from = 1,
            hops = new[]
            {
                new { name = "Old English bulldog", label = "was bred into", why = "w1" },
                new { name = "Bull and terrier", label = "was developed into", why = "w2" },
                new { name = "American pit bull terrier", label = "became", why = "w3" },
                new { name = "pitbull", label = "is called", why = "w4" },
            },
            looseOtherNames = new[] { "American pit bull terrier", "APBT" },
            noBridge = "",
        });

        var planned = BridgePlans.Read(json, [journey.Root], loose, null, (2, 4));

        Assert.Equal(
            [("Old English bulldog", "was bred into"), ("Bull and terrier", "was developed into"), ("pitbull", "became")],
            planned.Hops.Select(h => (h.Name, h.Label)));
    }

    [Theory]
    [InlineData("Pit bulls")]
    [InlineData("Pit-bull")]
    [InlineData("PITBULL")]
    public void A_stone_named_as_the_Loose_topic_but_for_spacing_punctuation_or_a_plural_ends_the_Bridge_there(string name)
    {
        var journey = KnowledgeJourney.Start("Dogs", People.Owner, DateTime.UtcNow);
        var loose = journey.AddLooseTopic("Pitbull", null, DateTime.UtcNow, null, People.Owner);
        string json = JsonSerializer.Serialize(new
        {
            from = 1,
            hops = new[] { new { name = "Bull and terrier", label = "led to", why = "w" }, new { name, label = "is", why = "w" }, new { name = "Pitbull", label = "is", why = "w" } },
            noBridge = "",
        });

        var planned = BridgePlans.Read(json, [journey.Root], loose, null, (1, 3));

        Assert.Equal(["Bull and terrier", "Pitbull"], planned.Hops.Select(h => h.Name));
    }

    [Fact]
    public void A_Bridge_that_never_reaches_the_Loose_topic_is_still_refused()
    {
        var journey = KnowledgeJourney.Start("Dogs", People.Owner, DateTime.UtcNow);
        var loose = journey.AddLooseTopic("Pitbull", null, DateTime.UtcNow, null, People.Owner);
        string json = JsonSerializer.Serialize(new
        {
            from = 1,
            hops = new[] { new { name = "Bull and terrier", label = "led to", why = "w" }, new { name = "Boxer", label = "is", why = "w" } },
            looseOtherNames = new[] { "Pit bull terrier" },
            noBridge = "",
        });

        Assert.Throws<LanguageModelException>(() => BridgePlans.Read(json, [journey.Root], loose, null, (1, 3)));
    }

    [Fact]
    public async Task A_Bridge_whose_stone_is_already_the_Loose_topic_joins_it_there_and_not_twice()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        // The scripted model's far Bridge goes Obsidian, Pumice, Tephra, then the Loose topic: Pumice is "Pumices" already.
        string looseId = await AddLooseAsync(app.Client, id, "Pumices");

        var bridged = (await BridgeAsync(app.Client, id, looseId, new { reach = "far", from = root }))
            .Single(l => l.GetProperty("type").GetString() == "bridged");

        var stones = bridged.GetProperty("concepts").EnumerateArray().ToList();
        Assert.Equal(
            [("Obsidian", "Bridge"), ("Pumices", "Loose")],
            stones.Select(s => (s.GetProperty("name").GetString(), s.GetProperty("origin").GetString())));
        Assert.Equal(stones[0].GetProperty("id").GetString(), stones[1].GetProperty("parentId").GetString());
        var names = (await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("concepts").EnumerateArray()
            .Where(c => c.TryGetProperty("bridgeId", out var b) && b.ValueKind == JsonValueKind.String).Select(c => c.GetProperty("name").GetString());
        Assert.DoesNotContain("Pumice", names);
        Assert.DoesNotContain("Tephra", names);
    }

    [Fact]
    public async Task Removing_a_Bridge_takes_its_stones_and_puts_the_Loose_topic_back_in_the_tray()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        string looseId = await AddLooseAsync(app.Client, id, "Magma chamber");
        var bridged = (await BridgeAsync(app.Client, id, looseId, new { reach = "middling" })).Single(l => l.GetProperty("type").GetString() == "bridged");
        string bridgeId = bridged.GetProperty("bridgeId").GetString()!;

        var removed = await GetJsonAsync(app.Client, $"/api/journeys/{id}/bridges/{bridgeId}", method: HttpMethod.Delete);

        Assert.Equal(bridged.GetProperty("concepts").EnumerateArray().Select(c => c.GetProperty("id").GetString()).Order(),
            removed.GetProperty("deleted").EnumerateArray().Select(d => d.GetString()).Order());
        Assert.Equal(root, removed.GetProperty("openId").GetString());
        Assert.Equal([looseId], removed.GetProperty("returned").EnumerateArray().Select(r => r.GetString()));
        var journey = await GetJsonAsync(app.Client, $"/api/journeys/{id}");
        Assert.Empty(journey.GetProperty("bridges").EnumerateArray());
        Assert.Equal([looseId], journey.GetProperty("looseTopics").EnumerateArray().Select(l => l.GetProperty("id").GetString()));
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.DeleteAsync($"/api/journeys/{id}/bridges/{bridgeId}")).StatusCode);
    }

    [Fact]
    public async Task Exploring_a_stone_cements_the_Bridge_so_even_the_owner_can_neither_replace_nor_remove_it()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        string looseId = await AddLooseAsync(app.Client, id, "Magma chamber");
        var bridged = (await BridgeAsync(app.Client, id, looseId, new { reach = "middling" })).Single(l => l.GetProperty("type").GetString() == "bridged");
        string bridgeId = bridged.GetProperty("bridgeId").GetString()!;
        var stones = bridged.GetProperty("concepts").EnumerateArray().Select(c => c.GetProperty("id").GetString()!).ToList();
        Assert.False(Assert.Single((await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("bridges").EnumerateArray()).GetProperty("cemented").GetBoolean());

        // Exploring the Loose topic at its end counts, as any of its stones does.
        await ExploreAsync(app.Client, id, stones[^1]);

        var journey = await GetJsonAsync(app.Client, $"/api/journeys/{id}");
        Assert.True(Assert.Single(journey.GetProperty("bridges").EnumerateArray()).GetProperty("cemented").GetBoolean());
        var replaced = await SendAsync(app.Client, HttpMethod.Post, $"/api/journeys/{id}/loose-topics/{looseId}/bridge", new { reach = "close", replacing = bridgeId });
        Assert.Equal((HttpStatusCode.Conflict, "bridgeCemented"), (replaced.StatusCode, await CodeAsync(replaced)));
        var removed = await SendAsync(app.Client, HttpMethod.Delete, $"/api/journeys/{id}/bridges/{bridgeId}", null);
        Assert.Equal((HttpStatusCode.Conflict, "bridgeCemented"), (removed.StatusCode, await CodeAsync(removed)));

        // Nothing changed: the stones keep their Bridge, and the Bridge stays.
        journey = await GetJsonAsync(app.Client, $"/api/journeys/{id}");
        Assert.Equal(bridgeId, Assert.Single(journey.GetProperty("bridges").EnumerateArray()).GetProperty("id").GetString());
        Assert.Equal(stones.Order(), journey.GetProperty("concepts").EnumerateArray()
            .Where(c => c.GetProperty("bridgeId").GetString() == bridgeId).Select(c => c.GetProperty("id").GetString()!).Order());
        Assert.Empty(journey.GetProperty("looseTopics").EnumerateArray());

        // It still goes as any branch does, by deleting a Concept on it, and its Loose topic goes back to the tray.
        var deleted = await GetJsonAsync(app.Client, $"/api/journeys/{id}/concepts/{stones[0]}", method: HttpMethod.Delete);
        Assert.Equal([looseId], deleted.GetProperty("returned").EnumerateArray().Select(r => r.GetString()));
        journey = await GetJsonAsync(app.Client, $"/api/journeys/{id}");
        Assert.Empty(journey.GetProperty("bridges").EnumerateArray());
        Assert.Equal([looseId], journey.GetProperty("looseTopics").EnumerateArray().Select(l => l.GetProperty("id").GetString()));
    }

    [Fact]
    public async Task A_Bridge_cemented_in_the_middle_is_refused_to_its_asker_as_cemented_too()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        await ShareAsync(app.Client, id, "edit");
        string looseId = await AddLooseAsync(bea, id, "Magma chamber");
        var bridged = (await BridgeAsync(bea, id, looseId, new { reach = "far" })).Single(l => l.GetProperty("type").GetString() == "bridged");
        string bridgeId = bridged.GetProperty("bridgeId").GetString()!;
        Assert.True(bridged.GetProperty("concepts").GetArrayLength() > 2);

        await ExploreAsync(bea, id, bridged.GetProperty("concepts")[1].GetProperty("id").GetString()!);

        var replaced = await SendAsync(bea, HttpMethod.Post, $"/api/journeys/{id}/loose-topics/{looseId}/bridge", new { reach = "close", replacing = bridgeId });
        Assert.Equal((HttpStatusCode.Conflict, "bridgeCemented"), (replaced.StatusCode, await CodeAsync(replaced)));
        var removed = await SendAsync(app.Client, HttpMethod.Delete, $"/api/journeys/{id}/bridges/{bridgeId}", null);
        Assert.Equal((HttpStatusCode.Conflict, "bridgeCemented"), (removed.StatusCode, await CodeAsync(removed)));
    }

    [Fact]
    public async Task Deleting_a_stone_above_someone_elses_Loose_topic_puts_it_back_in_their_tray()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        await ShareAsync(app.Client, id, "edit");
        string looseId = await AddLooseAsync(bea, id, "Magma chamber");
        var bridged = (await BridgeAsync(bea, id, looseId, new { reach = "middling", from = root })).Single(l => l.GetProperty("type").GetString() == "bridged");
        string stone = bridged.GetProperty("concepts")[0].GetProperty("id").GetString()!;

        var deleted = await GetJsonAsync(app.Client, $"/api/journeys/{id}/concepts/{stone}", method: HttpMethod.Delete);

        Assert.Equal([looseId], deleted.GetProperty("returned").EnumerateArray().Select(r => r.GetString()));
        var journey = await GetJsonAsync(bea, $"/api/journeys/{id}");
        var loose = Assert.Single(journey.GetProperty("looseTopics").EnumerateArray());
        Assert.Equal((looseId, "Bea"), (loose.GetProperty("id").GetString(), loose.GetProperty("reader").GetString()));
        Assert.Empty(journey.GetProperty("bridges").EnumerateArray());
        Assert.DoesNotContain(journey.GetProperty("concepts").EnumerateArray(), c => c.GetProperty("name").GetString() == "Magma chamber");
    }

    [Fact]
    public async Task Only_the_owner_or_its_maker_removes_a_Loose_topic_or_a_Bridge_and_a_lock_stops_them()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var cy = await AddPersonAsync(app, "Cy", "cy@example.com");
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        await ShareAsync(app.Client, id, "edit");
        string waiting = await AddLooseAsync(bea, id, "Caldera");
        string looseId = await AddLooseAsync(bea, id, "Magma chamber");
        var bridged = (await BridgeAsync(bea, id, looseId, new { reach = "middling" })).Single(l => l.GetProperty("type").GetString() == "bridged");
        string bridgeId = bridged.GetProperty("bridgeId").GetString()!;
        string stone = bridged.GetProperty("concepts")[0].GetProperty("id").GetString()!;

        // Cy made neither.
        var notCys = await SendAsync(cy, HttpMethod.Delete, $"/api/journeys/{id}/loose-topics/{waiting}", null);
        Assert.Equal((HttpStatusCode.Forbidden, "ownerOnly"), (notCys.StatusCode, await CodeAsync(notCys)));
        var notCysBridge = await SendAsync(cy, HttpMethod.Delete, $"/api/journeys/{id}/bridges/{bridgeId}", null);
        Assert.Equal((HttpStatusCode.Forbidden, "ownerOnly"), (notCysBridge.StatusCode, await CodeAsync(notCysBridge)));

        // Once a stone is explored the Bridge is cemented, so nobody removes it as a Bridge, and a Loose topic on the map stays.
        await ExploreAsync(app.Client, id, stone);
        var grown = await SendAsync(bea, HttpMethod.Delete, $"/api/journeys/{id}/bridges/{bridgeId}", null);
        Assert.Equal((HttpStatusCode.Conflict, "bridgeCemented"), (grown.StatusCode, await CodeAsync(grown)));
        var joined = await SendAsync(bea, HttpMethod.Delete, $"/api/journeys/{id}/loose-topics/{looseId}", null);
        Assert.Equal((HttpStatusCode.Conflict, "looseTopicJoined"), (joined.StatusCode, await CodeAsync(joined)));

        // Locked by Bea, the journey changes for nobody else, its owner included.
        await GetJsonAsync(bea, $"/api/journeys/{id}/lock", method: HttpMethod.Put);
        foreach (var (method, path, body) in new (HttpMethod, string, object?)[]
        {
            (HttpMethod.Post, $"/api/journeys/{id}/loose-topics", new { name = "Tephra" }),
            (HttpMethod.Delete, $"/api/journeys/{id}/loose-topics/{waiting}", null),
            (HttpMethod.Post, $"/api/journeys/{id}/loose-topics/{waiting}/bridge", new { }),
            (HttpMethod.Post, $"/api/journeys/{id}/loose-topics/{waiting}/bridge/more", new { }),
            (HttpMethod.Delete, $"/api/journeys/{id}/bridges/{bridgeId}", null),
        })
        {
            var locked = await SendAsync(app.Client, method, path, body);
            Assert.Equal((HttpStatusCode.Locked, "locked"), (locked.StatusCode, await CodeAsync(locked)));
        }

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(bea, HttpMethod.Delete, $"/api/journeys/{id}/loose-topics/{waiting}", null)).StatusCode);
    }

    [Fact]
    public async Task A_reader_who_may_only_read_sees_the_Bridges_but_not_the_tray()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        await AddLooseAsync(app.Client, id, "Caldera");
        string looseId = await AddLooseAsync(app.Client, id, "Magma chamber");
        await BridgeAsync(app.Client, id, looseId, new { reach = "close" });
        await ShareAsync(app.Client, id, "read");

        var journey = await GetJsonAsync(bea, $"/api/journeys/{id}");

        Assert.Empty(journey.GetProperty("looseTopics").EnumerateArray());
        Assert.Single(journey.GetProperty("bridges").EnumerateArray());
        var refused = await SendAsync(bea, HttpMethod.Post, $"/api/journeys/{id}/loose-topics", new { name = "Tephra" });
        Assert.False(refused.IsSuccessStatusCode);
    }

    [Fact]
    public async Task A_journeys_file_keeps_its_Loose_topics_and_Bridges()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        await AddLooseAsync(app.Client, id, "Caldera", "To see the whole crater");
        string looseId = await AddLooseAsync(app.Client, id, "Magma chamber");
        var bridged = (await BridgeAsync(app.Client, id, looseId, new { reach = "middling" })).Single(l => l.GetProperty("type").GetString() == "bridged");
        await ExploreAsync(app.Client, id, bridged.GetProperty("concepts")[1].GetProperty("id").GetString()!);
        byte[] file = await app.Client.GetByteArrayAsync($"/api/journeys/{id}/export");

        var response = await app.Client.PostAsync("/api/journeys/import", new ByteArrayContent(file)
        {
            Headers = { ContentType = new("application/json") },
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string copyId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        var copy = await GetJsonAsync(app.Client, $"/api/journeys/{copyId}");
        var loose = Assert.Single(copy.GetProperty("looseTopics").EnumerateArray());
        Assert.Equal(("Caldera", "To see the whole crater"), (loose.GetProperty("name").GetString(), loose.GetProperty("why").GetString()));
        var bridge = Assert.Single(copy.GetProperty("bridges").EnumerateArray());
        Assert.Equal("middling", bridge.GetProperty("reach").GetString());
        var stones = copy.GetProperty("concepts").EnumerateArray()
            .Where(c => c.GetProperty("bridgeId").GetString() == bridge.GetProperty("id").GetString()).ToList();
        Assert.Equal(["Bridge", "Loose"], stones.Select(s => s.GetProperty("origin").GetString()));
        Assert.Equal(bridge.GetProperty("fromId").GetString(), stones[0].GetProperty("parentId").GetString());
        Assert.Equal("Reading", stones[1].GetProperty("status").GetString());
        Assert.NotNull(stones[1].GetProperty("looseTopicId").GetString());

        // A file that says a stone is on a Bridge it doesn't list is refused.
        string broken = System.Text.Encoding.UTF8.GetString(file).Replace("\"bridges\": [", "\"bridges\": [] , \"ignored\": [", StringComparison.Ordinal);
        var refused = await app.Client.PostAsync("/api/journeys/import", new StringContent(broken, System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    [Fact]
    public async Task A_public_link_shows_a_Bridges_stones_only_on_the_way_to_something_explored_and_never_the_tray()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        await AddLooseAsync(app.Client, id, "Caldera");
        string looseId = await AddLooseAsync(app.Client, id, "Magma chamber");
        var bridged = (await BridgeAsync(app.Client, id, looseId, new { reach = "middling" })).Single(l => l.GetProperty("type").GetString() == "bridged");
        string link = (await GetJsonAsync(app.Client, $"/api/journeys/{id}/public", method: HttpMethod.Put)).GetProperty("link").GetString()!;
        var anyone = Anyone(app);
        string token = link[(link.LastIndexOf('/') + 1)..];

        string before = await anyone.GetStringAsync($"/api/public/{token}");
        Assert.DoesNotContain("Magma chamber", before, StringComparison.Ordinal);
        Assert.DoesNotContain("Caldera", before, StringComparison.Ordinal);

        string last = bridged.GetProperty("concepts")[1].GetProperty("id").GetString()!;
        await ExploreAsync(app.Client, id, last);
        var after = await GetJsonAsync(anyone, $"/api/public/{token}");

        var shown = after.GetProperty("concepts").EnumerateArray().ToList();
        var stones = shown.Where(c => c.TryGetProperty("bridgeId", out var b) && b.ValueKind == JsonValueKind.String).ToList();
        Assert.Equal(["Bridge", "Loose"], stones.Select(s => s.GetProperty("origin").GetString()));
        Assert.All(stones, s => Assert.Equal("leads to", s.GetProperty("hopLabel").GetString()));
        Assert.All(stones, s => Assert.Equal(JsonValueKind.Null, s.GetProperty("looseTopicId").ValueKind));
        Assert.DoesNotContain("Caldera", after.GetRawText(), StringComparison.Ordinal);
        Assert.False(after.TryGetProperty("looseTopics", out _));
    }

    [Fact]
    public async Task Writing_a_Bridge_explores_its_stones_in_turn_and_counts_each_at_its_stone()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        string looseId = await AddLooseAsync(app.Client, id, "Magma chamber");
        var bridged = (await BridgeAsync(app.Client, id, looseId, new { reach = "middling", from = root }))
            .Single(l => l.GetProperty("type").GetString() == "bridged");
        string bridgeId = bridged.GetProperty("bridgeId").GetString()!;
        List<string> stones = [.. bridged.GetProperty("concepts").EnumerateArray().Select(c => c.GetProperty("id").GetString()!)];

        var lines = await WriteBridgeAsync(app.Client, id, bridgeId);

        Assert.Equal(
            [$"writing {stones[0]}", $"written {stones[0]}", $"writing {stones[1]}", $"written {stones[1]}", "done"],
            lines.Select(l => l.GetProperty("type").GetString() switch
            {
                var type when type is "writing" or "written" => $"{type} {l.GetProperty("conceptId").GetString()}",
                "done" => "done",
                _ => null,
            }).OfType<string>());
        // Between, each stone streams what exploring it streams.
        Assert.Equal(2, lines.Count(l => l.GetProperty("type").GetString() == "textComplete"));
        var journey = await GetJsonAsync(app.Client, $"/api/journeys/{id}");
        var bridge = Assert.Single(journey.GetProperty("bridges").EnumerateArray());
        Assert.Equal((true, false), (bridge.GetProperty("cemented").GetBoolean(), bridge.GetProperty("writing").GetBoolean()));
        Assert.All(journey.GetProperty("concepts").EnumerateArray().Where(c => stones.Contains(c.GetProperty("id").GetString()!)),
            c => Assert.Equal("Reading", c.GetProperty("status").GetString()));
        using (var scope = app.Services.CreateScope())
        {
            var written = await scope.ServiceProvider.GetRequiredService<LapillosDb>().ModelCalls
                .Where(c => c.Kind == RequestKind.Explore).Select(c => c.ConceptId).ToListAsync();
            Assert.Subset(written.Select(c => $"c{c}").ToHashSet(), stones.ToHashSet());
        }

        // Nothing is left to write, so nothing is written, and an unknown Bridge isn't found.
        Assert.Equal(["done"], (await WriteBridgeAsync(app.Client, id, bridgeId)).Select(l => l.GetProperty("type").GetString()));
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(app.Client, HttpMethod.Post, $"/api/journeys/{id}/bridges/{Guid.NewGuid()}/write", null)).StatusCode);
    }

    [Fact]
    public async Task Only_those_who_may_add_to_a_journey_can_write_its_Bridge()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        string looseId = await AddLooseAsync(app.Client, id, "Magma chamber");
        string bridgeId = (await BridgeAsync(app.Client, id, looseId, new { reach = "middling" }))
            .Single(l => l.GetProperty("type").GetString() == "bridged").GetProperty("bridgeId").GetString()!;
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        await ShareAsync(app.Client, id, "read");

        var refused = await SendAsync(bea, HttpMethod.Post, $"/api/journeys/{id}/bridges/{bridgeId}/write", null);

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        await ShareAsync(app.Client, id, "edit");
        Assert.Equal("done", (await WriteBridgeAsync(bea, id, bridgeId))[^1].GetProperty("type").GetString());
    }

    [Fact]
    public async Task A_first_try_that_reaches_its_cap_keeps_what_it_found_for_one_more_try_which_finds_the_Bridge()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        string looseId = await AddLooseAsync(app.Client, id, "Elusive caldera");

        var first = await BridgeAsync(app.Client, id, looseId, new { reach = "close", from = root });

        Assert.Equal(["step", "step", "step", "capReached", "done"], first.Select(l => l.GetProperty("type").GetString()));
        Assert.All(first.Where(l => l.GetProperty("type").GetString() == "step"), l => Assert.Equal(0m, l.GetProperty("spent").GetDecimal()));
        Assert.Contains("more than the 2 this reach allows", first[1].GetProperty("text").GetString(), StringComparison.Ordinal);
        var cap = first.Single(l => l.GetProperty("type").GetString() == "capReached");
        Assert.Equal((0m, 0.3m), (cap.GetProperty("spent").GetDecimal(), cap.GetProperty("more").GetDecimal()));
        Assert.Equal(JourneyWriter.Asks, (await KindsAsync(app)).Count(k => k == RequestKind.Bridge));
        var journey = await GetJsonAsync(app.Client, $"/api/journeys/{id}");
        Assert.Single(journey.GetProperty("looseTopics").EnumerateArray());
        Assert.Empty(journey.GetProperty("bridges").EnumerateArray());

        var more = await BridgeAsync(app.Client, id, looseId, new { reach = "close", from = root }, more: true);

        Assert.Equal(["step", "step", "bridged", "done"], more.Select(l => l.GetProperty("type").GetString()));
        Assert.EndsWith("with more room to think", more[0].GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.Equal(JourneyWriter.Asks + 1, (await KindsAsync(app)).Count(k => k == RequestKind.Bridge));
        Assert.Equal("Elusive caldera", more[2].GetProperty("concepts").EnumerateArray().Last().GetProperty("name").GetString());

        // On the map now, it is bridged only by Try another.
        var again = await SendAsync(app.Client, HttpMethod.Post, $"/api/journeys/{id}/loose-topics/{looseId}/bridge/more", new { });
        Assert.Equal((HttpStatusCode.Conflict, "looseTopicJoined"), (again.StatusCode, await CodeAsync(again)));
    }

    [Fact]
    public async Task One_more_try_that_finds_no_Bridge_either_says_so_and_offers_nothing_more()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        string looseId = await AddLooseAsync(app.Client, id, "Unreachable caldera");
        Assert.Contains(await BridgeAsync(app.Client, id, looseId, new { reach = "middling" }), l => l.GetProperty("type").GetString() == "capReached");

        var more = await BridgeAsync(app.Client, id, looseId, new { reach = "middling" }, more: true);

        Assert.Equal(["step", "step", "noBridge", "done"], more.Select(l => l.GetProperty("type").GetString()));
        Assert.StartsWith("Even with more room to think, the AI found no bridge the map could take. The AI made a bridge of 9 hops",
            more[2].GetProperty("reason").GetString(), StringComparison.Ordinal);
        Assert.Equal(JourneyWriter.Asks + JourneyWriter.MoreAsks, (await KindsAsync(app)).Count(k => k == RequestKind.Bridge));
        var again = await SendAsync(app.Client, HttpMethod.Post, $"/api/journeys/{id}/loose-topics/{looseId}/bridge/more", new { });
        Assert.Equal((HttpStatusCode.Conflict, "noMoreTry"), (again.StatusCode, await CodeAsync(again)));
        Assert.Single((await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("looseTopics").EnumerateArray());
    }

    [Fact]
    public async Task Once_past_its_cap_a_try_asks_no_more_and_says_what_it_spent()
    {
        var app = await StartWithAdminAsync(
            "--Scripted:Prices:Input", "100", "--Scripted:Prices:Output", "100", "--Bridge:Cap", "0.01", "--Bridge:MoreCap", "0.02");
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        string looseId = await AddLooseAsync(app.Client, id, "Elusive caldera");

        var first = await BridgeAsync(app.Client, id, looseId, new { reach = "middling" });

        Assert.Equal(["step", "capReached", "done"], first.Select(l => l.GetProperty("type").GetString()));
        var cap = first[1];
        Assert.True(cap.GetProperty("spent").GetDecimal() > 0.01m);
        Assert.Equal(0.02m, cap.GetProperty("more").GetDecimal());
        Assert.Equal(1, (await KindsAsync(app)).Count(k => k == RequestKind.Bridge));

        var more = await BridgeAsync(app.Client, id, looseId, new { reach = "middling" }, more: true);
        var joining = more.Single(l => l.GetProperty("type").GetString() == "step" && l.GetProperty("text").GetString()!.StartsWith("Joining", StringComparison.Ordinal));
        Assert.True(joining.GetProperty("spent").GetDecimal() > 0);
        Assert.Contains(more, l => l.GetProperty("type").GetString() == "bridged");
    }

    [Fact]
    public async Task One_more_try_is_only_for_whoever_reached_the_cap_and_only_for_a_while()
    {
        var time = new MovableTime();
        var app = await StartWithAdminAsync(s => s.AddSingleton<TimeProvider>(time));
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        await ShareAsync(app.Client, id, "edit");
        string looseId = await AddLooseAsync(app.Client, id, "Elusive caldera");
        string other = await AddLooseAsync(app.Client, id, "Magma chamber");

        // Never asked, or asked and bridged at the first try: nothing to carry on from.
        async Task NoMoreTryAsync(HttpClient client, string loose)
        {
            var refused = await SendAsync(client, HttpMethod.Post, $"/api/journeys/{id}/loose-topics/{loose}/bridge/more", new { });
            Assert.Equal((HttpStatusCode.Conflict, "noMoreTry"), (refused.StatusCode, await CodeAsync(refused)));
        }

        await NoMoreTryAsync(app.Client, looseId);
        Assert.Contains(await BridgeAsync(app.Client, id, other, new { }), l => l.GetProperty("type").GetString() == "bridged");
        Assert.Contains(await BridgeAsync(app.Client, id, looseId, new { }), l => l.GetProperty("type").GetString() == "capReached");

        // Bea didn't reach the cap, so it isn't hers to spend more on; and what was kept runs out.
        await NoMoreTryAsync(bea, looseId);
        time.Now += JourneyWriter.KeptFor;
        await NoMoreTryAsync(app.Client, looseId);

        // Asking again from the start keeps what it finds anew.
        Assert.Contains(await BridgeAsync(app.Client, id, looseId, new { }), l => l.GetProperty("type").GetString() == "capReached");
        Assert.Contains(await BridgeAsync(app.Client, id, looseId, new { }, more: true), l => l.GetProperty("type").GetString() == "bridged");
    }

    [Fact]
    public async Task What_a_Bridge_may_cost_is_given_to_those_who_may_add_to_the_map()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, _) = await StartJourneyAsync(app.Client, "Lava");
        await ShareAsync(app.Client, id, "read");

        var costs = await GetJsonAsync(app.Client, $"/api/journeys/{id}/bridge-costs");

        Assert.Equal((JsonValueKind.Null, 0.1m, 0.3m),
            (costs.GetProperty("low").ValueKind, costs.GetProperty("cap").GetDecimal(), costs.GetProperty("moreCap").GetDecimal()));
        Assert.NotEqual(HttpStatusCode.OK, (await bea.GetAsync($"/api/journeys/{id}/bridge-costs")).StatusCode);

        var priced = await StartWithAdminAsync("--Scripted:Prices:Input", "1", "--Scripted:Prices:Output", "4");
        var (pricedId, _) = await StartJourneyAsync(priced.Client, "Lava");
        // 3,000 tokens in at $1 a million, and 2,000 out at $4.
        Assert.Equal(0.011m, (await GetJsonAsync(priced.Client, $"/api/journeys/{pricedId}/bridge-costs")).GetProperty("low").GetDecimal());
    }

    [Fact]
    public async Task One_more_try_gives_the_model_more_room_to_think()
    {
        var thinking = new ConcurrentQueue<Thinking>();
        var app = await StartWithAdminAsync(s => s.AddSingleton<ILanguageModel>(new Recorded(new ScriptedLanguageModel(), thinking)));
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        string looseId = await AddLooseAsync(app.Client, id, "Elusive caldera");
        await BridgeAsync(app.Client, id, looseId, new { });
        Assert.Equal(Enumerable.Repeat(new Thinking(ThinkingEffort.Medium, 16_000), JourneyWriter.Asks), thinking);

        thinking.Clear();
        await BridgeAsync(app.Client, id, looseId, new { }, more: true);

        Assert.Equal(new Thinking(ThinkingEffort.High, 32_000), Assert.Single(thinking));
    }

    /// <summary>A clock that moves only when a test moves it.</summary>
    private sealed class MovableTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private Task<RunningApp> StartWithAdminAsync(params string[] settings) => StartWithAdminAsync(null, settings);

    private async Task<RunningApp> StartWithAdminAsync(Action<IServiceCollection>? services, params string[] settings)
    {
        var app = await RunningApp.StartAsync(
            s =>
            {
                s.AddSingleton<ILoggerProvider>(logs);
                services?.Invoke(s);
            },
            ["--SignIn:Mode", "Links", "--SignIn:PublicUrl", "http://127.0.0.1", .. settings]);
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

    private HttpClient Anyone(RunningApp app)
    {
        var client = new HttpClient { BaseAddress = app.Client.BaseAddress };
        clients.Add(client);
        return client;
    }

    private static async Task<List<RequestKind?>> KindsAsync(RunningApp app)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        return await db.ModelCalls.Select(c => c.Kind).ToListAsync();
    }

    private static async Task<(string Id, string Root)> StartJourneyAsync(HttpClient client, string concept)
    {
        var journey = await GetJsonAsync(client, "/api/journeys", new { concept });
        return (journey.GetProperty("id").GetString()!, journey.GetProperty("rootId").GetString()!);
    }

    private static async Task<string> AddLooseAsync(HttpClient client, string id, string name, string? why = null) =>
        (await GetJsonAsync(client, $"/api/journeys/{id}/loose-topics", new { name, why })).GetProperty("id").GetString()!;

    /// <summary>Asks for a Bridge, or one more try at it, and reads every line of the answer.</summary>
    private static async Task<List<JsonElement>> BridgeAsync(HttpClient client, string id, string looseId, object body, bool more = false)
    {
        var response = await SendAsync(
            client, HttpMethod.Post, $"/api/journeys/{id}/loose-topics/{looseId}/bridge{(more ? "/more" : "")}", body);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonDocument.Parse(l).RootElement).ToList();
        Assert.DoesNotContain(lines, l => l.GetProperty("type").GetString() == "error");
        return lines;
    }

    /// <summary>Asks to write a Bridge, and reads every line of the answer.</summary>
    private static async Task<List<JsonElement>> WriteBridgeAsync(HttpClient client, string id, string bridgeId)
    {
        var response = await SendAsync(client, HttpMethod.Post, $"/api/journeys/{id}/bridges/{bridgeId}/write", null);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonDocument.Parse(l).RootElement).ToList();
        Assert.DoesNotContain(lines, l => l.GetProperty("type").GetString() == "error");
        return lines;
    }

    private static async Task ShareAsync(HttpClient client, string id, string sharing) =>
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync($"/api/journeys/{id}/sharing", new { sharing })).StatusCode);

    private static async Task ExploreAsync(HttpClient client, string id, string concept)
    {
        var response = await client.PostAsync($"/api/journeys/{id}/concepts/{concept}/explore", null);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        Assert.Contains("\"type\":\"done\"", text);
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

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string address, object? body = null, HttpMethod? method = null)
    {
        var response = await SendAsync(client, method ?? (body is null ? HttpMethod.Get : HttpMethod.Post), address, body);
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return response.StatusCode == HttpStatusCode.NoContent ? default : await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();
}

/// <summary>A model that notes what it was given to think with for each answer in JSON.</summary>
internal sealed class Recorded(ILanguageModel inner, ConcurrentQueue<Thinking> thinking) : ILanguageModel
{
    public string Name => inner.Name;

    public ILanguageModel ForRequest(Action<ModelUsage>? used = null) => new Recorded(inner.ForRequest(used), thinking);

    public IAsyncEnumerable<string> StreamTextAsync(string instructions, string input, CancellationToken ct) =>
        inner.StreamTextAsync(instructions, input, ct);

    public Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, CancellationToken ct) =>
        inner.GetJsonAsync(instructions, input, jsonSchema, ct);

    public Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, Thinking thinks, CancellationToken ct)
    {
        thinking.Enqueue(thinks);
        return inner.GetJsonAsync(instructions, input, jsonSchema, thinks, ct);
    }
}
