using System.Net;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Lapillos.Tests;

/// <summary>Asks for a Bridge (ADR 0048): the agent gives every Hop at once, and the server checks and saves it whole.</summary>
public sealed partial class AgentAsksTests
{
    /// <summary>A journey with two explored Concepts, a Loose topic "Jazz" and an agent.</summary>
    private async Task<Crossing> CrossingAsync(bool useWikipedia = false)
    {
        var app = await StartAsync([.. On, "--Wikipedia:Scripted", "true"]);
        var started = await (await app.Client.PostAsJsonAsync("/api/journeys", new { concept = "Obsidian", useWikipedia })).Content.ReadFromJsonAsync<JsonElement>();
        var (id, root) = (started.GetProperty("id").GetString()!, started.GetProperty("rootId").GetString()!);
        await ExploreAsync(app.Client, id, root);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client));
        string zeolite = await AddConceptAsync(mcp, id, root, "Zeolite");
        Json(await AddSectionAsync(mcp, id, zeolite, null));
        return new(app, mcp, id, root, zeolite, await LooseAsync(app, id, "Jazz"));
    }

    private sealed record Crossing(RunningApp App, McpClient Mcp, string Id, string Root, string Other, string Loose)
    {
        public Task<HttpResponseMessage> PressBridgeAsync(object body) => App.Client.PostAsJsonAsync($"/api/journeys/{Id}/askBridge", body);

        public async Task<JsonElement> BridgeAskedAsync(object body)
        {
            var response = await PressBridgeAsync(body);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }

        public Task<CallToolResult> BuildAsync(string? askId, string? from, params string?[] names) =>
            Mcp.CallToolAsync("add_bridge", new Dictionary<string, object?>
            {
                ["journeyId"] = Id,
                ["askId"] = askId,
                ["from"] = from,
                ["hops"] = names.Select(name => new { name, label = "leads to", why = "Worth a look" }).ToArray(),
            }).AsTask();

        public Task<JsonElement> MapAsync() => App.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{Id}");

        public async Task<string[]> NamesAsync() =>
            [.. (await MapAsync()).GetProperty("concepts").EnumerateArray().Select(c => c.GetProperty("name").GetString()!)];

        public async Task<JsonElement> TakeAsync() => Json(await Mcp.CallToolAsync("take_ask"));
    }

    private static async Task<string> LooseAsync(RunningApp app, string id, string name)
    {
        var made = await app.Client.PostAsJsonAsync($"/api/journeys/{id}/loose-topics", new { name, why = "I play it" });
        made.EnsureSuccessStatusCode();
        return (await made.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
    }

    private static async Task<JsonElement> OnlyAskAsync(RunningApp app) =>
        Assert.Single((await AsksAsync(app.Client)).GetProperty("asks").EnumerateArray());

    [Fact]
    public async Task A_Loose_topic_is_bridged_by_the_agent_from_the_Concept_it_picks()
    {
        var c = await CrossingAsync();
        var asked = await c.BridgeAskedAsync(new { looseTopic = c.Loose, reach = "middling" });
        string askId = asked.GetProperty("id").GetString()!;
        Assert.Equal(("bridge", 0), (asked.GetProperty("kind").GetString(), asked.GetProperty("conceptIds").GetArrayLength()));
        Assert.Equal((c.Loose, "middling"),
            (asked.GetProperty("bridge").GetProperty("looseTopicId").GetString(), asked.GetProperty("bridge").GetProperty("reach").GetString()));

        var taken = await c.TakeAsync();
        var wanted = taken.GetProperty("material").GetProperty("bridge");
        Assert.Equal(("Jazz", "I play it", 2, 4), (wanted.GetProperty("to").GetString(), wanted.GetProperty("why").GetString(),
            wanted.GetProperty("leastHops").GetInt32(), wanted.GetProperty("mostHops").GetInt32()));
        Assert.False(wanted.TryGetProperty("from", out _));
        Assert.Contains("give its conceptId as from", taken.GetProperty("whatToDo").GetString(), StringComparison.Ordinal);

        Refused(AskCodes.NothingWritten, await FinishAsync(c.Mcp, askId, "done"));
        Refused(AskCodes.BridgeUnfit, await c.BuildAsync(askId, null, "Percussion", "Jazz"));
        var built = Json(await c.BuildAsync(askId, c.Root, "Percussion", "Jazz"));
        string bridgeId = built.GetProperty("bridgeId").GetString()!;

        var map = await c.MapAsync();
        var bridge = Assert.Single(map.GetProperty("bridges").EnumerateArray());
        Assert.Equal((bridgeId, c.Root, "middling"),
            (bridge.GetProperty("id").GetString(), bridge.GetProperty("fromId").GetString(), bridge.GetProperty("reach").GetString()));
        Assert.Empty(map.GetProperty("looseTopics").EnumerateArray());
        var stones = map.GetProperty("concepts").EnumerateArray().Where(s => s.GetProperty("bridgeId").GetString() == bridgeId).ToList();
        Assert.Equal(["Percussion", "Jazz"], stones.Select(s => s.GetProperty("name").GetString()));
        Assert.All(stones, s => Assert.Equal("Unexplored", s.GetProperty("status").GetString()));
        Assert.Equal(bridgeId, (await OnlyAskAsync(c.App)).GetProperty("bridge").GetProperty("bridgeId").GetString());

        // A retry after a lost answer builds no second one.
        Assert.True((await c.BuildAsync(askId, c.Root, "Percussion", "Jazz")).IsError);
        Assert.Single((await c.MapAsync()).GetProperty("bridges").EnumerateArray());
    }

    [Fact]
    public async Task A_Bridge_that_does_not_fit_says_why_and_the_agent_tries_again()
    {
        var c = await CrossingAsync();
        string askId = (await c.BridgeAskedAsync(new { looseTopic = c.Loose, from = c.Root, reach = "close" })).GetProperty("id").GetString()!;
        await c.TakeAsync();
        string[] before = await c.NamesAsync();

        async Task Unfit(string says, params string?[] names)
        {
            var result = await c.BuildAsync(askId, null, names);
            Refused(AskCodes.BridgeUnfit, result);
            Assert.Contains(says, Text(result), StringComparison.Ordinal);
            Assert.DoesNotContain("The AI", Text(result), StringComparison.Ordinal);
        }

        await Unfit("Give the Hops in order");
        await Unfit("more than the 2 this reach allows", "Percussion", "Rhythm", "Jazz");
        await Unfit("already explored on the map", "Zeolite", "Jazz");
        await Unfit("one name twice", "Obsidian", "Jazz");
        await Unfit("the map can't take".Replace("'", "\\u0027", StringComparison.Ordinal), "Percussion", "Blues");
        Refused("journeyInvalid", await c.BuildAsync(askId, null, "See https://example.com", "Jazz"));
        Refused("journeyInvalid", await c.BuildAsync(askId, null, null, "Jazz"));
        Refused(AskCodes.WrongAsk, await c.BuildAsync(askId, c.Other, "Percussion", "Jazz"));
        Assert.Equal(before, await c.NamesAsync());

        Json(await c.BuildAsync(askId, null, "Percussion", "Jazz"));
        Json(await FinishAsync(c.Mcp, askId, "done"));
        Assert.Equal("done", (await OnlyAskAsync(c.App)).GetProperty("state").GetString());
    }

    [Fact]
    public async Task Two_Concepts_are_joined_another_way_and_trying_another_keeps_the_first_until_the_second_is_saved()
    {
        var c = await CrossingAsync();
        string askId = (await c.BridgeAskedAsync(new { from = c.Root, to = c.Other, why = "by way of water" })).GetProperty("id").GetString()!;
        var taken = await c.TakeAsync();
        var wanted = taken.GetProperty("material").GetProperty("bridge");
        Assert.Equal(("Zeolite", c.Other, "by way of water"), (wanted.GetProperty("to").GetString(),
            wanted.GetProperty("toConceptId").GetString(), wanted.GetProperty("why").GetString()));
        Assert.Equal("Obsidian, leads to, Zeolite.", Assert.Single(wanted.GetProperty("way").EnumerateArray()).GetString());
        Refused(AskCodes.BridgeUnfit, await c.BuildAsync(askId, null, "Zeolite"));
        string first = Json(await c.BuildAsync(askId, null, "Hydration", "Zeolite")).GetProperty("bridgeId").GetString()!;
        Json(await FinishAsync(c.Mcp, askId, "done"));
        var map = await c.MapAsync();
        Assert.Contains(map.GetProperty("crossLinks").EnumerateArray(), l => l.GetProperty("to").GetString() == c.Other);

        // Another instead of it, further: the steer stays, and so does the Bridge while the agent finds none.
        var again = new { from = c.Root, to = c.Other, reach = "far", replacing = first };
        await c.BridgeAskedAsync(again);
        taken = await c.TakeAsync();
        wanted = taken.GetProperty("material").GetProperty("bridge");
        Assert.Equal("by way of water", wanted.GetProperty("why").GetString());
        Assert.Equal("Hydration", Assert.Single(wanted.GetProperty("replaces").EnumerateArray()).GetString());
        Json(await c.Mcp.CallToolAsync("finish_ask", new Dictionary<string, object?>
        {
            ["askId"] = taken.GetProperty("askId").GetString(),
            ["outcome"] = "declined",
            ["note"] = "Nothing true leads further round.",
        }));
        Assert.Contains("Hydration", await c.NamesAsync());

        string second = (await c.BridgeAskedAsync(again)).GetProperty("id").GetString()!;
        await c.TakeAsync();
        Json(await c.BuildAsync(second, null, "Ion exchange", "Water softening", "Zeolite"));
        string[] names = await c.NamesAsync();
        Assert.DoesNotContain("Hydration", names);
        Assert.Contains("Water softening", names);
        var bridge = Assert.Single((await c.MapAsync()).GetProperty("bridges").EnumerateArray());
        Assert.Equal(("by way of water", "far"), (bridge.GetProperty("why").GetString(), bridge.GetProperty("reach").GetString()));
    }

    [Fact]
    public async Task What_the_in_app_model_would_be_refused_is_not_asked_for()
    {
        var c = await CrossingAsync();
        async Task Not(HttpStatusCode status, string? code, object body)
        {
            var response = await c.PressBridgeAsync(body);
            string text = await response.Content.ReadAsStringAsync();
            Assert.Equal(status, response.StatusCode);
            Assert.Contains(code ?? "", text, StringComparison.Ordinal);
        }

        await Not(HttpStatusCode.BadRequest, null, new { });
        await Not(HttpStatusCode.BadRequest, null, new { looseTopic = c.Loose, to = c.Other });
        await Not(HttpStatusCode.BadRequest, null, new { looseTopic = c.Loose, why = "by sea" });
        await Not(HttpStatusCode.NotFound, null, new { looseTopic = Guid.NewGuid() });
        await Not(HttpStatusCode.BadRequest, BridgeCodes.FromInvalid, new { looseTopic = c.Loose, from = "nonsense" });
        await Not(HttpStatusCode.BadRequest, BridgeCodes.FromInvalid, new { to = c.Other });
        await Not(HttpStatusCode.BadRequest, BridgeCodes.ToInvalid, new { from = c.Root, to = c.Root });
        await Not(HttpStatusCode.BadRequest, BridgeCodes.WhyInvalid, new { from = c.Root, to = c.Other, why = "see https://example.com" });
        await Not(HttpStatusCode.NotFound, null, new { from = c.Root, to = c.Other, replacing = Guid.NewGuid() });
        Assert.Empty((await AsksAsync(c.App.Client)).GetProperty("asks").EnumerateArray());

        // One at a time at each place: the same again is the same ask, and another reach there has to wait.
        string asked = (await c.BridgeAskedAsync(new { looseTopic = c.Loose, reach = "close" })).GetProperty("id").GetString()!;
        Assert.Equal(asked, (await c.BridgeAskedAsync(new { looseTopic = c.Loose, reach = "close" })).GetProperty("id").GetString());
        await Not(HttpStatusCode.Conflict, BridgeCodes.Bridging, new { looseTopic = c.Loose, reach = "far" });
        await c.BridgeAskedAsync(new { from = c.Root, to = c.Other });
        await Not(HttpStatusCode.Conflict, BridgeCodes.Bridging, new { from = c.Other, to = c.Root });
    }

    [Fact]
    public async Task An_ask_whose_end_has_gone_fails_when_it_is_taken_or_built()
    {
        var c = await CrossingAsync();
        await c.BridgeAskedAsync(new { looseTopic = c.Loose, from = c.Root });
        (await c.App.Client.DeleteAsync($"/api/journeys/{c.Id}/loose-topics/{c.Loose}")).EnsureSuccessStatusCode();
        Assert.True((await c.TakeAsync()).GetProperty("nothing").GetBoolean());
        Assert.Equal("failed", (await OnlyAskAsync(c.App)).GetProperty("state").GetString());

        string blues = await LooseAsync(c.App, c.Id, "Blues");
        string askId = (await c.BridgeAskedAsync(new { looseTopic = blues, from = c.Root })).GetProperty("id").GetString()!;
        await c.TakeAsync();
        (await c.App.Client.DeleteAsync($"/api/journeys/{c.Id}/loose-topics/{blues}")).EnsureSuccessStatusCode();
        Refused(AskCodes.BridgeImpossible, await c.BuildAsync(askId, null, "Percussion", "Blues"));
        Refused(AskCodes.AskNotYours, await c.BuildAsync(askId, null, "Percussion", "Blues"));
        Assert.DoesNotContain("Percussion", await c.NamesAsync());
    }

    [Fact]
    public async Task Only_a_taken_ask_for_a_Bridge_builds_one_and_it_writes_nothing_else()
    {
        var c = await CrossingAsync();
        string askId = (await c.BridgeAskedAsync(new { looseTopic = c.Loose, from = c.Root })).GetProperty("id").GetString()!;
        Refused(AskCodes.AskNotYours, await c.BuildAsync(askId, null, "Percussion", "Jazz"));
        await c.TakeAsync();
        Refused(AskCodes.WrongAsk, await NameAsync(c.Mcp, c.Id, c.Root, askId, "Percussion"));
        Refused(AskCodes.WrongAsk, await AddSectionAsync(c.Mcp, c.Id, c.Root, askId));

        (await c.App.Client.DeleteAsync($"/api/me/asks/{askId}")).EnsureSuccessStatusCode();
        Refused(AskCodes.AskNotYours, await c.BuildAsync(askId, null, "Percussion", "Jazz"));

        string more = (await PressedAsync(c.App, c.Id, c.Root, new { kind = "tellMeMore" })).GetProperty("id").GetString()!;
        await c.TakeAsync();
        Refused(AskCodes.WrongAsk, await c.BuildAsync(more, null, "Percussion", "Jazz"));
        Assert.DoesNotContain("Percussion", await c.NamesAsync());
    }

    [Fact]
    public async Task An_agents_Bridge_has_its_Wikipedia_links_looked_up_and_asks_the_in_app_model_nothing()
    {
        var c = await CrossingAsync(useWikipedia: true);
        async Task<int> CallsAsync()
        {
            using var scope = c.App.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<LapillosDb>().ModelCalls.CountAsync();
        }

        int before = await CallsAsync();
        string askId = (await c.BridgeAskedAsync(new { from = c.Root, to = c.Other })).GetProperty("id").GetString()!;
        await c.TakeAsync();
        Json(await c.BuildAsync(askId, null, "Hydration", "Zeolite"));

        Assert.Equal(before, await CallsAsync());
        var stone = (await c.MapAsync()).GetProperty("concepts").EnumerateArray().Single(s => s.GetProperty("name").GetString() == "Hydration");
        Assert.Equal(JsonValueKind.Null, stone.GetProperty("hopEvidence").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, stone.GetProperty("wikipediaLinked").ValueKind);
    }
}
