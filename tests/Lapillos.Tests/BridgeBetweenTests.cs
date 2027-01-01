using System.Net;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lapillos.Tests;

/// <summary>
/// Bridges between two explored Concepts (ADR 0020): another way between them than the one the map shows, its stones
/// hanging from the first and its last Hop a Cross-link to the second. The scripted model bridges through its list of
/// topics, past the map, the way that joins the two now and other Bridges between them, in the fewest Hops asked for. The
/// reader's steer picks what goes wrong: "nowhere" finds no Bridge, "straight" joins the two with no stone, "back" goes
/// through the way that joins them by another name.
/// </summary>
public sealed class BridgeBetweenTests : IAsyncDisposable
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
    public async Task A_Bridge_between_two_Concepts_hangs_its_stones_from_the_first_and_ends_by_a_Cross_link_to_the_second()
    {
        var app = await StartWithAdminAsync();
        var (id, obsidian, pumice) = await TwoExploredAsync(app.Client);

        var lines = await BridgeAsync(app.Client, id, new { from = obsidian, to = pumice, reach = "far", why = "through the rocks" });

        Assert.Equal(["step", "step", "bridged", "done"], lines.Select(l => l.GetProperty("type").GetString()));
        Assert.Equal("Looking for another way from Obsidian to Pumice", lines[0].GetProperty("text").GetString());
        var bridged = lines.Single(l => l.GetProperty("type").GetString() == "bridged");
        string bridgeId = bridged.GetProperty("bridgeId").GetString()!;
        var stones = bridged.GetProperty("concepts").EnumerateArray().ToList();
        // Far is 4 Hops: 3 stones, and the Cross-link that closes it.
        Assert.Equal(3, stones.Count);
        Assert.Equal(obsidian, stones[0].GetProperty("parentId").GetString());
        Assert.All(stones, s => Assert.Equal(("Bridge", bridgeId), (s.GetProperty("origin").GetString(), s.GetProperty("bridgeId").GetString())));
        Assert.DoesNotContain(stones, s => s.GetProperty("name").GetString() is "Lava" or "Obsidian" or "Pumice");
        var closing = bridged.GetProperty("closing");
        Assert.Equal((stones[^1].GetProperty("id").GetString(), pumice, "leads to"),
            (closing.GetProperty("from").GetString(), closing.GetProperty("to").GetString(), closing.GetProperty("label").GetString()));

        var journey = await GetJsonAsync(app.Client, $"/api/journeys/{id}");
        var bridge = Assert.Single(journey.GetProperty("bridges").EnumerateArray());
        Assert.Equal((obsidian, pumice, "leads to", "through the rocks", false),
            (bridge.GetProperty("fromId").GetString(), bridge.GetProperty("toId").GetString(), bridge.GetProperty("toLabel").GetString(),
            bridge.GetProperty("why").GetString(), bridge.GetProperty("cemented").GetBoolean()));
        Assert.Contains(journey.GetProperty("crossLinks").EnumerateArray(), l => l.GetProperty("to").GetString() == pumice);
        Assert.Contains(RequestKind.Bridge, await KindsAsync(app));

        // The overview pairs its two ends.
        var overview = await GetJsonAsync(app.Client, $"/api/journeys/{id}/overview");
        var pair = Assert.Single(overview.GetProperty("shape").GetProperty("bridges").EnumerateArray());
        Assert.Equal((obsidian, pumice), (pair.GetProperty("from").GetString(), pair.GetProperty("to").GetString()));
    }

    [Fact]
    public async Task Close_and_middling_reach_still_give_at_least_one_stone()
    {
        var app = await StartWithAdminAsync();
        var (id, obsidian, pumice) = await TwoExploredAsync(app.Client);

        var close = (await BridgeAsync(app.Client, id, new { from = obsidian, to = pumice, reach = "close" }))
            .Single(l => l.GetProperty("type").GetString() == "bridged");

        Assert.Single(close.GetProperty("concepts").EnumerateArray());
    }

    [Fact]
    public async Task Two_Bridges_between_the_same_Concepts_never_share_a_stone_and_trying_another_replaces_one()
    {
        var app = await StartWithAdminAsync();
        var (id, obsidian, pumice) = await TwoExploredAsync(app.Client);
        var first = (await BridgeAsync(app.Client, id, new { from = obsidian, to = pumice, reach = "close" }))
            .Single(l => l.GetProperty("type").GetString() == "bridged");

        var second = (await BridgeAsync(app.Client, id, new { from = pumice, to = obsidian, reach = "close" }))
            .Single(l => l.GetProperty("type").GetString() == "bridged");

        static string Name(JsonElement bridged) => bridged.GetProperty("concepts")[0].GetProperty("name").GetString()!;
        Assert.NotEqual(Name(first), Name(second));
        Assert.Equal(pumice, second.GetProperty("concepts")[0].GetProperty("parentId").GetString());

        string firstId = first.GetProperty("bridgeId").GetString()!;
        var steered = (await BridgeAsync(app.Client, id, new { from = obsidian, to = pumice, reach = "close", why = "by the rocks", replacing = firstId }))
            .Single(l => l.GetProperty("type").GetString() == "bridged");
        string steeredId = steered.GetProperty("bridgeId").GetString()!;
        var another = (await BridgeAsync(app.Client, id, new { from = obsidian, to = pumice, reach = "middling", replacing = steeredId }))
            .Single(l => l.GetProperty("type").GetString() == "bridged");
        Assert.Equal(steeredId, another.GetProperty("replaced").GetString());
        var journey = await GetJsonAsync(app.Client, $"/api/journeys/{id}");
        // Try another with no steer keeps the one it replaces.
        Assert.Equal("by the rocks", journey.GetProperty("bridges").EnumerateArray()
            .Single(b => b.GetProperty("id").GetString() == another.GetProperty("bridgeId").GetString()).GetProperty("why").GetString());
        Assert.Equal(2, journey.GetProperty("bridges").GetArrayLength());
        Assert.DoesNotContain(journey.GetProperty("concepts").EnumerateArray(),
            c => c.GetProperty("bridgeId").GetString() is { } b && (b == firstId || b == steeredId));
        // Its stones' Cross-link went with them.
        Assert.Equal(2, journey.GetProperty("crossLinks").GetArrayLength());

        // Replacing one whose ends differ isn't found.
        var wrong = await SendAsync(app.Client, HttpMethod.Post, $"/api/journeys/{id}/bridges",
            new { from = obsidian, to = pumice, replacing = second.GetProperty("bridgeId").GetString() });
        Assert.Equal(HttpStatusCode.NotFound, wrong.StatusCode);
    }

    [Fact]
    public async Task Ends_that_are_not_two_explored_Concepts_and_a_steer_that_does_not_fit_are_refused()
    {
        var app = await StartWithAdminAsync();
        var (id, obsidian, pumice) = await TwoExploredAsync(app.Client);
        var journey = await GetJsonAsync(app.Client, $"/api/journeys/{id}");
        string unexplored = journey.GetProperty("concepts").EnumerateArray()
            .First(c => c.GetProperty("status").GetString() == "Unexplored").GetProperty("id").GetString()!;

        async Task<(HttpStatusCode, string?)> Ask(object body)
        {
            var response = await SendAsync(app.Client, HttpMethod.Post, $"/api/journeys/{id}/bridges", body);
            return (response.StatusCode, await CodeAsync(response));
        }

        Assert.Equal((HttpStatusCode.BadRequest, "toInvalid"), await Ask(new { from = obsidian, to = obsidian }));
        Assert.Equal((HttpStatusCode.BadRequest, "toInvalid"), await Ask(new { from = obsidian, to = unexplored }));
        Assert.Equal((HttpStatusCode.BadRequest, "toInvalid"), await Ask(new { from = obsidian }));
        Assert.Equal((HttpStatusCode.BadRequest, "fromInvalid"), await Ask(new { from = unexplored, to = pumice }));
        Assert.Equal((HttpStatusCode.BadRequest, "whyInvalid"), await Ask(new { from = obsidian, to = pumice, why = "see https://example.com" }));
        Assert.DoesNotContain(RequestKind.Bridge, await KindsAsync(app));
    }

    [Fact]
    public async Task With_no_good_Bridge_nothing_joins_the_map()
    {
        var app = await StartWithAdminAsync();
        var (id, obsidian, pumice) = await TwoExploredAsync(app.Client);

        var lines = await BridgeAsync(app.Client, id, new { from = obsidian, to = pumice, why = "nowhere at all" });

        Assert.Equal(["step", "noBridge", "done"], lines.Select(l => l.GetProperty("type").GetString()));
        Assert.Empty((await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("bridges").EnumerateArray());
    }

    [Theory]
    [InlineData("straight there", "with no topic between them")]
    [InlineData("back the way", "along the way the map already joins them")]
    public async Task A_Bridge_with_no_stone_or_back_along_the_way_is_asked_again_and_kept_for_one_more_try(string why, string problem)
    {
        var app = await StartWithAdminAsync();
        var (id, obsidian, pumice) = await TwoExploredAsync(app.Client);

        var lines = await BridgeAsync(app.Client, id, new { from = obsidian, to = pumice, why });

        Assert.Equal("capReached", lines[^2].GetProperty("type").GetString());
        Assert.Contains(lines, l => l.GetProperty("type").GetString() == "step" && l.GetProperty("text").GetString()!.Contains(problem, StringComparison.Ordinal));
        Assert.Empty((await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("bridges").EnumerateArray());

        // One more try carries on from what the first found, and is used once.
        var more = await BridgeAsync(app.Client, id, new { from = obsidian, to = pumice, why }, more: true);
        Assert.Equal("noBridge", more[^2].GetProperty("type").GetString());
        var again = await SendAsync(app.Client, HttpMethod.Post, $"/api/journeys/{id}/bridges/more", new { from = obsidian, to = pumice, why });
        Assert.Equal("noMoreTry", await CodeAsync(again));
    }

    [Fact]
    public async Task Deleting_the_Concept_a_Bridge_ends_on_takes_it_while_uncemented_and_leaves_it_once_cemented()
    {
        var app = await StartWithAdminAsync();
        var (id, obsidian, pumice) = await TwoExploredAsync(app.Client);
        var loose = (await BridgeAsync(app.Client, id, new { from = obsidian, to = pumice, reach = "close" }))
            .Single(l => l.GetProperty("type").GetString() == "bridged");
        var kept = (await BridgeAsync(app.Client, id, new { from = obsidian, to = pumice, reach = "close", why = "by the rocks" }))
            .Single(l => l.GetProperty("type").GetString() == "bridged");
        string keptStone = kept.GetProperty("concepts")[0].GetProperty("id").GetString()!;
        await ExploreAsync(app.Client, id, keptStone);

        var deleted = await GetJsonAsync(app.Client, $"/api/journeys/{id}/concepts/{pumice}", method: HttpMethod.Delete);

        var gone = deleted.GetProperty("deleted").EnumerateArray().Select(d => d.GetString()).ToList();
        Assert.Contains(pumice, gone);
        Assert.Contains(loose.GetProperty("concepts")[0].GetProperty("id").GetString(), gone);
        Assert.DoesNotContain(keptStone, gone);
        var journey = await GetJsonAsync(app.Client, $"/api/journeys/{id}");
        var bridge = Assert.Single(journey.GetProperty("bridges").EnumerateArray());
        Assert.Equal(kept.GetProperty("bridgeId").GetString(), bridge.GetProperty("id").GetString());
        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null), (bridge.GetProperty("toId").ValueKind, bridge.GetProperty("toLabel").ValueKind));
        Assert.Empty(journey.GetProperty("crossLinks").EnumerateArray());

        // Its file, a cemented Bridge with a steer and nowhere to end, is read back as it is.
        var copy = await ImportAsync(app.Client, await app.Client.GetStringAsync($"/api/journeys/{id}/export"));
        Assert.Equal(HttpStatusCode.OK, copy.StatusCode);
        string copyId = (await copy.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        var copied = Assert.Single((await GetJsonAsync(app.Client, $"/api/journeys/{copyId}")).GetProperty("bridges").EnumerateArray());
        Assert.Equal(("by the rocks", JsonValueKind.Null), (copied.GetProperty("why").GetString(), copied.GetProperty("toId").ValueKind));
    }

    [Fact]
    public async Task Deleting_a_Concept_takes_wave_on_wave_the_Bridges_that_end_on_what_goes_and_moves_the_readers_place_to_what_stays()
    {
        var app = await StartWithAdminAsync();
        var (id, obsidian, pumice) = await TwoExploredAsync(app.Client);
        var first = (await BridgeAsync(app.Client, id, new { from = obsidian, to = pumice, reach = "close" }))
            .Single(l => l.GetProperty("type").GetString() == "bridged");
        string firstStone = first.GetProperty("concepts")[0].GetProperty("id").GetString()!;
        await ExploreAsync(app.Client, id, firstStone);
        // A Bridge from elsewhere that ends on the first's stone, now that it is explored.
        var second = (await BridgeAsync(app.Client, id, new { from = pumice, to = firstStone, reach = "close" }))
            .Single(l => l.GetProperty("type").GetString() == "bridged");
        string secondStone = second.GetProperty("concepts")[0].GetProperty("id").GetString()!;
        // Nothing can end on a stone not yet explored.
        var onStone = await SendAsync(app.Client, HttpMethod.Post, $"/api/journeys/{id}/bridges", new { from = obsidian, to = secondStone });
        Assert.Equal("toInvalid", await CodeAsync(onStone));
        var bridges = (await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("bridges").EnumerateArray().ToList();
        var firstView = bridges.Single(b => b.GetProperty("id").GetString() == first.GetProperty("bridgeId").GetString());
        var secondView = bridges.Single(b => b.GetProperty("id").GetString() == second.GetProperty("bridgeId").GetString());
        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null),
            (firstView.GetProperty("removesConcepts").ValueKind, firstView.GetProperty("removesBridges").ValueKind));
        Assert.Equal((1, 0), (secondView.GetProperty("removesConcepts").GetInt32(), secondView.GetProperty("removesBridges").GetInt32()));
        // The reader stopped on the second Bridge's stone, which hangs from Pumice, far from Obsidian.
        Assert.Equal(HttpStatusCode.NoContent,
            (await SendAsync(app.Client, HttpMethod.Put, $"/api/journeys/{id}/last-read", new { conceptId = secondStone })).StatusCode);

        var deleted = await GetJsonAsync(app.Client, $"/api/journeys/{id}/concepts/{obsidian}", method: HttpMethod.Delete);

        // Obsidian's branch holds the first Bridge's stone, and the second Bridge ended on it: its stone goes in the next wave.
        var gone = deleted.GetProperty("deleted").EnumerateArray().Select(d => d.GetString()).ToList();
        Assert.Equal(obsidian, gone[0]);
        Assert.True(gone.IndexOf(firstStone) < gone.IndexOf(secondStone));
        Assert.Equal(secondStone, gone[^1]);
        Assert.DoesNotContain(pumice, gone);
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        var journeyId = Guid.Parse(id);
        Assert.Empty(await db.Set<Bridge>().Where(b => EF.Property<Guid>(b, "JourneyId") == journeyId).ToListAsync());
        Assert.Empty(await db.Set<CrossLink>().Where(l => EF.Property<Guid>(l, "JourneyId") == journeyId).ToListAsync());
        var journey = await GetJsonAsync(app.Client, $"/api/journeys/{id}");
        Assert.Equal(pumice, journey.GetProperty("lastReadId").GetString());
    }

    [Fact]
    public async Task A_Bridge_ending_on_an_agents_topic_beneath_another_Bridges_stone_is_counted_and_goes_with_it()
    {
        var app = await StartWithAdminAsync();
        var (id, obsidian, pumice) = await TwoExploredAsync(app.Client);
        var first = (await BridgeAsync(app.Client, id, new { from = obsidian, to = pumice, reach = "close" }))
            .Single(l => l.GetProperty("type").GetString() == "bridged");
        string firstId = first.GetProperty("bridgeId").GetString()!;
        // An agent writes a topic beneath the first Bridge's stone without exploring the stone, so it stays uncemented.
        string agents = await AgentTopicAsync(app, id, first.GetProperty("concepts")[0].GetProperty("id").GetString()!, "Volcanic glass");
        var second = (await BridgeAsync(app.Client, id, new { from = pumice, to = agents, reach = "close" }))
            .Single(l => l.GetProperty("type").GetString() == "bridged");

        var firstView = (await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("bridges").EnumerateArray()
            .Single(b => b.GetProperty("id").GetString() == firstId);
        Assert.Equal((3, 1), (firstView.GetProperty("removesConcepts").GetInt32(), firstView.GetProperty("removesBridges").GetInt32()));

        var another = (await BridgeAsync(app.Client, id, new { from = obsidian, to = pumice, reach = "close", replacing = firstId }))
            .Single(l => l.GetProperty("type").GetString() == "bridged");

        Assert.Equal(3, another.GetProperty("deleted").GetArrayLength());
        Assert.Contains(second.GetProperty("concepts")[0].GetProperty("id").GetString(),
            another.GetProperty("deleted").EnumerateArray().Select(d => d.GetString()));
        Assert.Single((await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("bridges").EnumerateArray());
    }

    [Fact]
    public async Task Trying_another_Bridge_says_everything_the_one_it_replaced_took_with_it()
    {
        var app = await StartWithAdminAsync();
        var (id, obsidian, pumice) = await TwoExploredAsync(app.Client);
        var first = (await BridgeAsync(app.Client, id, new { from = obsidian, to = pumice, reach = "middling" }))
            .Single(l => l.GetProperty("type").GetString() == "bridged");

        var another = (await BridgeAsync(app.Client, id, new { from = obsidian, to = pumice, reach = "close", replacing = first.GetProperty("bridgeId").GetString() }))
            .Single(l => l.GetProperty("type").GetString() == "bridged");

        Assert.Equal(first.GetProperty("concepts").EnumerateArray().Select(c => c.GetProperty("id").GetString()),
            another.GetProperty("deleted").EnumerateArray().Select(d => d.GetString()));
        Assert.Empty(another.GetProperty("returned").EnumerateArray());
        // A new Bridge replaces nothing, and says so.
        var fresh = (await BridgeAsync(app.Client, id, new { from = pumice, to = obsidian, reach = "close" }))
            .Single(l => l.GetProperty("type").GetString() == "bridged");
        Assert.Empty(fresh.GetProperty("deleted").EnumerateArray());
    }

    [Fact]
    public async Task Removing_a_Bridge_between_two_Concepts_takes_its_stones_and_its_Cross_link()
    {
        var app = await StartWithAdminAsync();
        var (id, obsidian, pumice) = await TwoExploredAsync(app.Client);
        var bridged = (await BridgeAsync(app.Client, id, new { from = obsidian, to = pumice })).Single(l => l.GetProperty("type").GetString() == "bridged");

        var removed = await GetJsonAsync(app.Client, $"/api/journeys/{id}/bridges/{bridged.GetProperty("bridgeId").GetString()}", method: HttpMethod.Delete);

        Assert.Equal(obsidian, removed.GetProperty("openId").GetString());
        Assert.Empty(removed.GetProperty("returned").EnumerateArray());
        var journey = await GetJsonAsync(app.Client, $"/api/journeys/{id}");
        Assert.Empty(journey.GetProperty("bridges").EnumerateArray());
        Assert.Empty(journey.GetProperty("crossLinks").EnumerateArray());
    }

    [Fact]
    public async Task A_journeys_file_keeps_where_a_Bridge_ends_and_its_steer()
    {
        var app = await StartWithAdminAsync();
        await GetJsonAsync(app.Client, "/api/admin/settings", new { bridgeChecks = "adminsOnly" }, HttpMethod.Put);
        var (id, obsidian, pumice) = await TwoExploredAsync(app.Client, useWikipedia: true);
        await BridgeAsync(app.Client, id, new { from = obsidian, to = pumice, why = "through the rocks" });
        string file = await app.Client.GetStringAsync($"/api/journeys/{id}/export");

        var copy = await ImportAsync(app.Client, file);

        Assert.Equal(HttpStatusCode.OK, copy.StatusCode);
        string copyId = (await copy.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        var journey = await GetJsonAsync(app.Client, $"/api/journeys/{copyId}");
        var bridge = Assert.Single(journey.GetProperty("bridges").EnumerateArray());
        Assert.False(bridge.GetProperty("closingWikipediaLinked").GetBoolean());
        Assert.Equal(JsonValueKind.Null, bridge.GetProperty("closingEvidence").GetProperty("quote").ValueKind);
        Assert.Contains(journey.GetProperty("concepts").EnumerateArray(), c =>
            c.GetProperty("hopEvidence").ValueKind == JsonValueKind.Object && c.GetProperty("hopEvidence").GetProperty("sourceId").GetString() == "wikipedia");
        Assert.Contains(journey.GetProperty("concepts").EnumerateArray(), c => c.TryGetProperty("wikipediaLinked", out var linked) && linked.ValueKind == JsonValueKind.True);
        string to = bridge.GetProperty("toId").GetString()!;
        Assert.Equal(("Pumice", "through the rocks", "leads to"),
            (journey.GetProperty("concepts").EnumerateArray().Single(c => c.GetProperty("id").GetString() == to).GetProperty("name").GetString(),
            bridge.GetProperty("why").GetString(), bridge.GetProperty("toLabel").GetString()));

        // A file whose Bridge ends on a Concept with no Cross-link from its last stone is refused.
        var node = System.Text.Json.Nodes.JsonNode.Parse(file)!;
        node["crossLinks"] = new System.Text.Json.Nodes.JsonArray();
        var refused = await ImportAsync(app.Client, node.ToJsonString());
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    [Theory]
    [InlineData("?personalText=false", false)]
    [InlineData("?personalText=false", true)]
    [InlineData("?for=repository", false)]
    [InlineData("?for=repository", true)]
    public async Task A_file_without_personal_text_has_a_Bridge_end_only_on_a_Concept_it_has_text_of(string query, bool some)
    {
        var app = await StartWithAdminAsync();
        var (id, obsidian, pumice) = await TwoExploredAsync(app.Client);
        await BridgeAsync(app.Client, id, new { from = obsidian, to = pumice, why = "through the rocks" });
        using (var scope = app.Services.CreateScope())
        {
            int number = int.Parse(pumice[1..], System.Globalization.CultureInfo.InvariantCulture);
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var concept = await db.Set<Concept>().Include(c => c.Sections).SingleAsync(c => c.Id == number);
            var first = concept.Sections[0];
            if (some)
            {
                concept.Sections.Add(new Section(concept.Sections.Count, first.Text, first.Model, first.WrittenAt) { Visibility = Visibility.Public });
            }

            first.Visibility = Visibility.Personal;
            await db.SaveChangesAsync();
        }

        string file = await app.Client.GetStringAsync($"/api/journeys/{id}/export{query}");

        var bridge = Assert.Single(JsonSerializer.Deserialize<JsonElement>(file).GetProperty("bridges").EnumerateArray());
        Assert.Equal(some ? pumice : null, bridge.TryGetProperty("toId", out var to) ? to.GetString() : null);
        var copy = await ImportAsync(app.Client, file);
        Assert.True(copy.IsSuccessStatusCode, await copy.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_public_link_shows_a_Bridge_between_two_Concepts_once_it_is_cemented_and_the_Public_list_counts_it_then()
    {
        var app = await StartWithAdminAsync();
        var (id, obsidian, pumice) = await TwoExploredAsync(app.Client);
        var bridged = (await BridgeAsync(app.Client, id, new { from = obsidian, to = pumice, reach = "far" }))
            .Single(l => l.GetProperty("type").GetString() == "bridged");
        var stones = bridged.GetProperty("concepts").EnumerateArray().Select(c => c.GetProperty("id").GetString()!).ToList();
        string link = (await GetJsonAsync(app.Client, $"/api/journeys/{id}/public", method: HttpMethod.Put)).GetProperty("link").GetString()!;
        var anyone = Anyone(app);
        string token = link[(link.LastIndexOf('/') + 1)..];

        // An agent's explored topic beneath the last stone doesn't show it early, nor shows itself.
        string agents = await AgentTopicAsync(app, id, stones[^1], "Volcanic glass");

        var before = await GetJsonAsync(anyone, $"/api/public/{token}");
        Assert.DoesNotContain(before.GetProperty("concepts").EnumerateArray(),
            c => stones.Contains(c.GetProperty("id").GetString()!) || c.GetProperty("id").GetString() == agents);
        Assert.Empty(before.GetProperty("crossLinks").EnumerateArray());
        // Nor can its text be read by its id.
        Assert.Empty((await GetJsonAsync(anyone, $"/api/public/{token}/concepts/{agents}/sections")).EnumerateArray());
        // Nor do the Public list's counts tell of it.
        await GetJsonAsync(app.Client, $"/api/journeys/{id}/public/listed", method: HttpMethod.Put);
        Assert.Equal((3, 2, 0), await CountsAsync());

        await ExploreAsync(app.Client, id, stones[0]);
        var after = await GetJsonAsync(anyone, $"/api/public/{token}");

        Assert.Subset(after.GetProperty("concepts").EnumerateArray().Select(c => c.GetProperty("id").GetString()!).ToHashSet(), stones.ToHashSet());
        var closing = Assert.Single(after.GetProperty("crossLinks").EnumerateArray());
        Assert.Equal((stones[^1], pumice), (closing.GetProperty("from").GetString(), closing.GetProperty("to").GetString()));
        // Cemented, the agent's topic shows, with its text.
        Assert.NotEmpty((await GetJsonAsync(anyone, $"/api/public/{token}/concepts/{agents}/sections")).EnumerateArray());
        // The three explored before, the three stones and the agent's topic.
        Assert.Equal(7, after.GetProperty("concepts").GetArrayLength());
        Assert.Equal((7, 6, 1), await CountsAsync());

        async Task<(int Topics, int Connections, int CrossLinks)> CountsAsync()
        {
            var entry = Assert.Single((await GetJsonAsync(anyone, "/api/public/journeys")).GetProperty("journeys").EnumerateArray());
            return (entry.GetProperty("topics").GetInt32(), entry.GetProperty("connections").GetInt32(), entry.GetProperty("crossLinks").GetInt32());
        }
    }

    [Fact]
    public async Task Writing_a_Bridge_between_two_Concepts_explores_its_stones_and_cements_it()
    {
        var app = await StartWithAdminAsync();
        var (id, obsidian, pumice) = await TwoExploredAsync(app.Client);
        var bridged = (await BridgeAsync(app.Client, id, new { from = obsidian, to = pumice, reach = "far" }))
            .Single(l => l.GetProperty("type").GetString() == "bridged");

        var response = await SendAsync(app.Client, HttpMethod.Post, $"/api/journeys/{id}/bridges/{bridged.GetProperty("bridgeId").GetString()}/write", null);

        string text = await response.Content.ReadAsStringAsync();
        Assert.Equal(3, text.Split('\n').Count(l => l.Contains("\"type\":\"written\"", StringComparison.Ordinal)));
        var bridge = Assert.Single((await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("bridges").EnumerateArray());
        Assert.True(bridge.GetProperty("cemented").GetBoolean());
        Assert.Equal(pumice, bridge.GetProperty("toId").GetString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Renaming_the_Start_clears_checks_on_the_Hop_touching_it(bool outgoing)
    {
        var app = await StartWithAdminAsync();
        var client = app.Client;
        await GetJsonAsync(client, "/api/admin/settings", new { bridgeChecks = "adminsOnly" }, HttpMethod.Put);
        var (id, _, pumice) = await TwoExploredAsync(client, useWikipedia: true);
        string path = $"/api/journeys/{id}";
        string? root = (await GetJsonAsync(client, path)).GetProperty("rootId").GetString();
        string other = await AgentTopicAsync(app, id, pumice, "Granite");
        await BridgeAsync(client, id, new { from = outgoing ? root : other, to = outgoing ? other : root, why = "through the rocks" });

        JsonElement Hop(JsonElement journey) => outgoing
            ? journey.GetProperty("concepts").EnumerateArray().Single(c =>
                c.GetProperty("parentId").GetString() == root && c.GetProperty("bridgeId").ValueKind == JsonValueKind.String)
            : Assert.Single(journey.GetProperty("bridges").EnumerateArray());

        string evidence = outgoing ? "hopEvidence" : "closingEvidence";
        string linked = outgoing ? "wikipediaLinked" : "closingWikipediaLinked";
        var before = Hop(await GetJsonAsync(client, path));
        Assert.Equal(JsonValueKind.Object, before.GetProperty(evidence).ValueKind);
        Assert.NotEqual(JsonValueKind.Null, before.GetProperty(linked).ValueKind);

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"{path}/name", new { name = "Molten rock" })).StatusCode);

        var after = Hop(await GetJsonAsync(client, path));
        Assert.Equal(JsonValueKind.Null, after.GetProperty(evidence).ValueKind);
        Assert.Equal(JsonValueKind.Null, after.GetProperty(linked).ValueKind);
    }

    [Fact]
    public async Task Renaming_the_Start_keeps_its_id_and_requires_a_valid_unused_name()
    {
        var app = await StartWithAdminAsync();
        var client = app.Client;
        var (id, _, _) = await TwoExploredAsync(client);
        string path = $"/api/journeys/{id}";
        string? root = (await GetJsonAsync(client, path)).GetProperty("rootId").GetString();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"{path}/name", new { name = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync($"{path}/name", new { name = "obsidian" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"{path}/name", new { name = "molten  rock" })).StatusCode);
        var journey = await GetJsonAsync(client, path);
        Assert.Equal(root, journey.GetProperty("rootId").GetString());
        string exported = await client.GetStringAsync($"{path}/export");
        Assert.Contains("Molten rock", exported, StringComparison.Ordinal);
        Assert.Equal("Molten rock", journey.GetProperty("concepts").EnumerateArray()
            .Single(c => c.GetProperty("id").GetString() == root).GetProperty("name").GetString());
    }

    [Fact]
    public async Task A_rename_during_a_link_check_prevents_saving_the_old_relationship()
    {
        var wikipedia = new RenamingWikipedia();
        var app = await StartWithAdminAsync(wikipedia);
        var (id, obsidian, pumice) = await TwoExploredAsync(app.Client, useWikipedia: true);
        string target = await AgentTopicAsync(app, id, pumice, "Granite");
        wikipedia.Rename = async () =>
        {
            await using var scope = app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var journey = await db.Journeys.SingleAsync(j => j.Id == Guid.Parse(id));
            var writer = app.Services.GetRequiredService<JourneyWriter>();
            int number = int.Parse(target[1..], System.Globalization.CultureInfo.InvariantCulture);
            await writer.ReviseConceptByAgentAsync(journey.Id, journey.OwnerId, number, "Marble", null, null);
        };

        var response = await SendAsync(app.Client, HttpMethod.Post, $"/api/journeys/{id}/bridges", new { from = obsidian, to = target });
        Assert.Contains("renamed", await response.Content.ReadAsStringAsync());
        Assert.Empty((await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("bridges").EnumerateArray());
    }

    private sealed class RenamingWikipedia : ScriptedWikipedia, IWikipedia
    {
        public Func<Task> Rename { get; set; } = () => Task.CompletedTask;

        async Task<bool?[]> IWikipedia.LinksAsync(IReadOnlyList<string> names, CancellationToken ct)
        {
            await Rename();
            return await LinksAsync(names, ct);
        }
    }

    private async Task<RunningApp> StartWithAdminAsync(IWikipedia? wikipedia = null)
    {
        var app = await RunningApp.StartAsync(
            s =>
            {
                s.AddSingleton<ILoggerProvider>(logs);
                if (wikipedia is not null)
                {
                    s.AddSingleton(wikipedia);
                }
            },
            "--SignIn:Mode", "Links", "--SignIn:PublicUrl", "http://127.0.0.1");
        apps.Add(app);
        string token = logs.Newest("SetupLink")!.Split('#')[1];
        await GetJsonAsync(app.Client, "/api/invites/accept", new { token, name = "Ada", email = "ada@example.com" });
        return app;
    }

    /// <summary>An explored topic an agent writes beneath a Concept, as it may through the MCP server.</summary>
    private static async Task<string> AgentTopicAsync(RunningApp app, string id, string parentId, string name)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        var journey = await db.Journeys.Include(j => j.Concepts).ThenInclude(c => c.Sections).SingleAsync(j => j.Id == Guid.Parse(id));
        var parent = journey.Concepts.Single(c => View.Id(c) == parentId);
        var topic = journey.AddByAgent(parent, name, "w", DateTime.UtcNow, "Ada", journey.OwnerId);
        journey.AddSection(topic, $"{name} is written by an agent.", "agent", DateTime.UtcNow);
        await db.SaveChangesAsync();
        return View.Id(topic);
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
        return await scope.ServiceProvider.GetRequiredService<LapillosDb>().ModelCalls.Select(c => c.Kind).ToListAsync();
    }

    /// <summary>A journey from Lava with Obsidian and Pumice, two of its Related Topics, explored.</summary>
    private static async Task<(string Id, string Obsidian, string Pumice)> TwoExploredAsync(HttpClient client, bool useWikipedia = false)
    {
        var started = await GetJsonAsync(client, "/api/journeys", new { concept = "Lava", useWikipedia });
        string id = started.GetProperty("id").GetString()!;
        await ExploreAsync(client, id, started.GetProperty("rootId").GetString()!);
        var concepts = (await GetJsonAsync(client, $"/api/journeys/{id}")).GetProperty("concepts").EnumerateArray().ToList();
        string Named(string name) => concepts.Single(c => c.GetProperty("name").GetString() == name).GetProperty("id").GetString()!;
        string obsidian = Named("Obsidian");
        string pumice = Named("Pumice");
        await ExploreAsync(client, id, obsidian);
        await ExploreAsync(client, id, pumice);
        return (id, obsidian, pumice);
    }

    /// <summary>Asks for a Bridge between two Concepts, or one more try at it, and reads every line of the answer.</summary>
    private static async Task<List<JsonElement>> BridgeAsync(HttpClient client, string id, object body, bool more = false)
    {
        var response = await SendAsync(client, HttpMethod.Post, $"/api/journeys/{id}/bridges{(more ? "/more" : "")}", body);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonDocument.Parse(l).RootElement).ToList();
        Assert.DoesNotContain(lines, l => l.GetProperty("type").GetString() == "error");
        return lines;
    }

    private static Task<HttpResponseMessage> ImportAsync(HttpClient client, string file) =>
        client.PostAsync("/api/journeys/import", new StringContent(file, System.Text.Encoding.UTF8, "application/json"));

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
