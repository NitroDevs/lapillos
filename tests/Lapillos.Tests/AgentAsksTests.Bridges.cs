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
    /// <param name="timed">Whether the app goes by the test's clock.</param>
    private async Task<Crossing> CrossingAsync(bool useWikipedia = false, bool timed = false)
    {
        string[] settings = [.. On, "--Wikipedia:Scripted", "true"];
        var app = timed ? await RunningApp.StartAsync(s => s.AddSingleton<TimeProvider>(clock), settings) : await StartAsync(settings);
        if (timed)
        {
            disposables.Add(app);
        }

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

        /// <summary>A Bridge from the start through Percussion and Rhythm to the Loose topic, with no text yet.</summary>
        public async Task<(string Id, string[] Stones)> BridgedAsync()
        {
            string askId = (await BridgeAskedAsync(new { looseTopic = Loose, from = Root })).GetProperty("id").GetString()!;
            await TakeAsync();
            var built = Json(await BuildAsync(askId, null, "Percussion", "Rhythm", "Jazz"));
            Json(await FinishAsync(Mcp, askId, "done"));
            return (built.GetProperty("bridgeId").GetString()!, [.. built.GetProperty("conceptIds").EnumerateArray().Select(c => c.GetString()!)]);
        }

        public Task<HttpResponseMessage> PressWriteAsync(string bridgeId, HttpClient? by = null) =>
            (by ?? App.Client).PostAsync($"/api/journeys/{Id}/bridges/{bridgeId}/askWrite", null);

        public async Task<string> WriteAskedAsync(string bridgeId)
        {
            var response = await PressWriteAsync(bridgeId);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        }

        public async Task<JsonElement> AskOfAsync(string askId) =>
            (await AsksAsync(App.Client)).GetProperty("asks").EnumerateArray().Single(a => a.GetProperty("id").GetString() == askId);

        public async Task<string> StateOfAsync(string askId) => (await AskOfAsync(askId)).GetProperty("state").GetString()!;

        /// <summary>The names of the Bridge's topics that have text.</summary>
        public async Task<string[]> WrittenAsync(string bridgeId) =>
            [.. (await MapAsync()).GetProperty("concepts").EnumerateArray()
                .Where(c => c.GetProperty("bridgeId").GetString() == bridgeId && c.GetProperty("status").GetString() == "Reading")
                .Select(c => c.GetProperty("name").GetString()!)];
    }

    private static string[] StonesOf(JsonElement taken) =>
        [.. taken.GetProperty("material").GetProperty("crossing").GetProperty("stones").EnumerateArray().Select(s => s.GetProperty("name").GetString()!)];

    private static async Task<int> ModelCallsAsync(RunningApp app)
    {
        using var scope = app.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<LapillosDb>().ModelCalls.CountAsync();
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
        int before = await ModelCallsAsync(c.App);
        string askId = (await c.BridgeAskedAsync(new { from = c.Root, to = c.Other })).GetProperty("id").GetString()!;
        await c.TakeAsync();
        Json(await c.BuildAsync(askId, null, "Hydration", "Zeolite"));

        Assert.Equal(before, await ModelCallsAsync(c.App));
        var stone = (await c.MapAsync()).GetProperty("concepts").EnumerateArray().Single(s => s.GetProperty("name").GetString() == "Hydration");
        Assert.Equal(JsonValueKind.Null, stone.GetProperty("hopEvidence").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, stone.GetProperty("wikipediaLinked").ValueKind);
    }

    // Write the bridge.

    [Fact]
    public async Task A_whole_Bridge_is_written_in_order_by_the_agent_and_the_in_app_model_is_asked_nothing()
    {
        var c = await CrossingAsync();
        var (bridgeId, stones) = await c.BridgedAsync();
        int before = await ModelCallsAsync(c.App);
        string askId = await c.WriteAskedAsync(bridgeId);
        var asked = await c.AskOfAsync(askId);
        Assert.Equal(("writeBridge", bridgeId), (asked.GetProperty("kind").GetString(), asked.GetProperty("bridge").GetProperty("bridgeId").GetString()));
        Assert.Equal(stones, asked.GetProperty("conceptIds").EnumerateArray().Select(s => s.GetString()));

        // Nothing else is asked to write the same: not this again, not Explore on one of its topics, nor the in-app model.
        Assert.Equal(askId, await c.WriteAskedAsync(bridgeId));
        Assert.Equal(askId, (await PressedAsync(c.App, c.Id, stones[2], new { kind = "explore" })).GetProperty("id").GetString());
        await RefusedAsync(BridgeCodes.BridgeWriting, c.App.Client.PostAsync($"/api/journeys/{c.Id}/bridges/{bridgeId}/write", null));

        var taken = await c.TakeAsync();
        var crossing = taken.GetProperty("material").GetProperty("crossing");
        Assert.Equal((c.Root, "Jazz", "I play it"), (crossing.GetProperty("from").GetProperty("conceptId").GetString(),
            crossing.GetProperty("to").GetString(), crossing.GetProperty("why").GetString()));
        Assert.Equal(["Percussion", "Rhythm", "Jazz"], StonesOf(taken));
        var second = crossing.GetProperty("stones")[1];
        Assert.Equal((stones[0], "Percussion, leads to, Rhythm.", "Rhythm, leads to, Jazz."), (second.GetProperty("beforeId").GetString(),
            second.GetProperty("into").GetString(), second.GetProperty("outOf").GetString()));
        Assert.False(crossing.GetProperty("stones")[2].TryGetProperty("outOf", out _));

        Refused(AskCodes.NotYet, await AddSectionAsync(c.Mcp, c.Id, stones[1], askId));
        Refused(AskCodes.WrongAsk, await AddSectionAsync(c.Mcp, c.Id, c.Other, askId));
        Refused(AskCodes.WrongAsk, await NameAsync(c.Mcp, c.Id, c.Root, askId, "Snare drum"));
        for (int i = 0; i < stones.Length; i++)
        {
            Refused(AskCodes.NothingWritten, await FinishAsync(c.Mcp, askId, "done"));
            await WriteAsync(c.Mcp, c.Id, stones[i], askId);
            Json(await NameAsync(c.Mcp, c.Id, stones[i], askId, $"Beat {i}"));
            var progress = (await c.AskOfAsync(askId)).GetProperty("progress");
            Assert.Equal((i + 1, 3), (progress.GetProperty("done").GetInt32(), progress.GetProperty("of").GetInt32()));
        }

        Json(await FinishAsync(c.Mcp, askId, "done"));
        Assert.Equal("done", await c.StateOfAsync(askId));
        Assert.Equal(["Percussion", "Rhythm", "Jazz"], await c.WrittenAsync(bridgeId));
        Assert.Equal(before, await ModelCallsAsync(c.App));

        // There is nothing left to ask for.
        await RefusedAsync(AskCodes.NothingToWrite, c.PressWriteAsync(bridgeId));
        Assert.Equal(HttpStatusCode.NotFound, (await c.PressWriteAsync(Guid.NewGuid().ToString())).StatusCode);
    }

    [Fact]
    public async Task A_Bridge_between_two_Concepts_is_written_with_where_it_ends_and_the_way_it_was_to_go()
    {
        var c = await CrossingAsync();
        string built = (await c.BridgeAskedAsync(new { from = c.Root, to = c.Other, why = "by way of water" })).GetProperty("id").GetString()!;
        await c.TakeAsync();
        string bridgeId = Json(await c.BuildAsync(built, null, "Hydration", "Zeolite")).GetProperty("bridgeId").GetString()!;
        Json(await FinishAsync(c.Mcp, built, "done"));

        await c.WriteAskedAsync(bridgeId);
        var crossing = (await c.TakeAsync()).GetProperty("material").GetProperty("crossing");
        Assert.Equal((c.Other, "by way of water"), (crossing.GetProperty("toConceptId").GetString(), crossing.GetProperty("why").GetString()));
        Assert.Equal("Hydration, leads to, Zeolite.", Assert.Single(crossing.GetProperty("stones").EnumerateArray()).GetProperty("outOf").GetString());
    }

    [Fact]
    public async Task A_topic_explored_meanwhile_is_skipped_and_the_rest_of_the_Bridge_is_written()
    {
        var c = await CrossingAsync();
        var (bridgeId, stones) = await c.BridgedAsync();
        string askId = await c.WriteAskedAsync(bridgeId);
        await c.TakeAsync();
        await WriteAsync(c.Mcp, c.Id, stones[0], askId);

        await ExploreAsync(c.App.Client, c.Id, stones[1]);
        Refused(AskCodes.AlreadyExplored, await AddSectionAsync(c.Mcp, c.Id, stones[1], askId));
        Assert.Equal("taken", await c.StateOfAsync(askId));
        await WriteAsync(c.Mcp, c.Id, stones[2], askId);
        Json(await FinishAsync(c.Mcp, askId, "done"));
        Assert.Equal(["Percussion", "Rhythm", "Jazz"], await c.WrittenAsync(bridgeId));
        string rhythm = await c.App.Client.GetStringAsync($"/api/journeys/{c.Id}/concepts/{stones[1]}/sections");
        Assert.DoesNotContain("volcanic glass", rhythm, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_Bridge_with_a_topic_the_agent_is_asked_to_explore_waits_for_that_ask()
    {
        var c = await CrossingAsync();
        var (bridgeId, stones) = await c.BridgedAsync();
        var pressed = await c.App.Client.PostAsync($"/api/journeys/{c.Id}/concepts/{stones[1]}/askAgent", null);
        pressed.EnsureSuccessStatusCode();
        string explore = (await pressed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;

        var refused = await c.PressWriteAsync(bridgeId);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JourneyAccessCodes.ConceptBusy, problem.GetProperty("code").GetString());
        Assert.Contains("Rhythm", problem.ToString(), StringComparison.Ordinal);

        (await c.App.Client.DeleteAsync($"/api/me/asks/{explore}")).EnsureSuccessStatusCode();
        await c.WriteAskedAsync(bridgeId);
        Assert.Equal(["Percussion", "Rhythm", "Jazz"], StonesOf(await c.TakeAsync()));
    }

    [Fact]
    public async Task A_topic_whose_name_another_explored_one_takes_meanwhile_is_left()
    {
        var c = await CrossingAsync();
        var (bridgeId, stones) = await c.BridgedAsync();
        string askId = await c.WriteAskedAsync(bridgeId);
        await c.TakeAsync();
        // Two topics of one name, which only the database can be made to hold here.
        string namesake = await AddConceptAsync(c.Mcp, c.Id, c.Other, "Percussio");
        using (var scope = c.App.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<LapillosDb>().Set<Concept>().Where(x => x.Name == "Percussio")
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.Name, "Percussion").SetProperty(x => x.NameKey, "percussion"));
        }

        Json(await AddSectionAsync(c.Mcp, c.Id, namesake, null));

        Refused(BridgeCodes.AlreadyOnMap, await AddSectionAsync(c.Mcp, c.Id, stones[0], askId));
        await WriteAsync(c.Mcp, c.Id, stones[1], askId);
        await WriteAsync(c.Mcp, c.Id, stones[2], askId);
        Json(await FinishAsync(c.Mcp, askId, "done"));
        Assert.Equal(["Rhythm", "Jazz"], await c.WrittenAsync(bridgeId));
    }

    [Fact]
    public async Task What_was_written_before_cancelling_stays_and_the_rest_can_be_asked_for_again()
    {
        var c = await CrossingAsync();
        var (bridgeId, stones) = await c.BridgedAsync();
        string first = await c.WriteAskedAsync(bridgeId);
        await c.TakeAsync();
        await WriteAsync(c.Mcp, c.Id, stones[0], first);
        (await c.App.Client.DeleteAsync($"/api/me/asks/{first}")).EnsureSuccessStatusCode();
        Refused(AskCodes.AskNotYours, await AddSectionAsync(c.Mcp, c.Id, stones[1], first));
        Assert.Equal(["Percussion"], await c.WrittenAsync(bridgeId));

        string second = await c.WriteAskedAsync(bridgeId);
        Assert.NotEqual(first, second);
        Assert.Equal(["Rhythm", "Jazz"], StonesOf(await c.TakeAsync()));
        await WriteAsync(c.Mcp, c.Id, stones[1], second);
        await WriteAsync(c.Mcp, c.Id, stones[2], second);
        Json(await FinishAsync(c.Mcp, second, "done"));
        Assert.Equal(["Percussion", "Rhythm", "Jazz"], await c.WrittenAsync(bridgeId));

        // Cancelled, it is the in-app model's to write again.
        Assert.Contains("\"type\":\"done\"", await (await c.App.Client.PostAsync($"/api/journeys/{c.Id}/bridges/{bridgeId}/write", null)).Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Once_its_agent_goes_quiet_another_writes_the_rest_of_the_Bridge()
    {
        var c = await CrossingAsync(timed: true);
        var (bridgeId, stones) = await c.BridgedAsync();
        string askId = await c.WriteAskedAsync(bridgeId);
        await c.TakeAsync();
        await WriteAsync(c.Mcp, c.Id, stones[0], askId);

        clock.Pass(AgentAsks.Quiet);
        Assert.Equal("waiting", await c.StateOfAsync(askId));
        var taken = await c.TakeAsync();
        Assert.Equal(askId, taken.GetProperty("askId").GetString());
        Assert.Equal(["Rhythm", "Jazz"], StonesOf(taken));
        await WriteAsync(c.Mcp, c.Id, stones[1], askId);
        await WriteAsync(c.Mcp, c.Id, stones[2], askId);

        // All of it written, and quiet before it said so: there is nothing to take, and it is done.
        clock.Pass(AgentAsks.Quiet);
        Assert.True((await c.TakeAsync()).GetProperty("nothing").GetBoolean());
        Assert.Equal("done", await c.StateOfAsync(askId));
    }

    [Fact]
    public async Task An_ask_to_write_a_Bridge_that_was_removed_fails_when_it_is_taken_written_or_finished()
    {
        var c = await CrossingAsync();
        async Task<(string AskId, string[] Stones)> AskedAsync(bool takes)
        {
            var (bridgeId, stones) = await c.BridgedAsync();
            string askId = await c.WriteAskedAsync(bridgeId);
            if (takes)
            {
                await c.TakeAsync();
            }

            (await c.App.Client.DeleteAsync($"/api/journeys/{c.Id}/bridges/{bridgeId}")).EnsureSuccessStatusCode();
            return (askId, stones);
        }

        string waiting = (await AskedAsync(takes: false)).AskId;
        Assert.True((await c.TakeAsync()).GetProperty("nothing").GetBoolean());
        var (written, gone) = await AskedAsync(takes: true);
        Refused(AskCodes.BridgeImpossible, await AddSectionAsync(c.Mcp, c.Id, gone[0], written));
        string finished = (await AskedAsync(takes: true)).AskId;
        Refused(AskCodes.BridgeImpossible, await FinishAsync(c.Mcp, finished, "done"));
        foreach (string askId in new[] { waiting, written, finished })
        {
            Assert.Equal("failed", await c.StateOfAsync(askId));
        }

        // Only the end of one went: the rest was written, and that is all there is to do.
        var (bridge, stones) = await c.BridgedAsync();
        string rest = await c.WriteAskedAsync(bridge);
        await c.TakeAsync();
        await WriteAsync(c.Mcp, c.Id, stones[0], rest);
        (await c.App.Client.DeleteAsync($"/api/journeys/{c.Id}/concepts/{stones[1]}")).EnsureSuccessStatusCode();
        Refused("notFound", await AddSectionAsync(c.Mcp, c.Id, stones[1], rest));
        Json(await FinishAsync(c.Mcp, rest, "done"));
        Assert.Equal("done", await c.StateOfAsync(rest));
    }

    [Fact]
    public async Task On_a_journey_shared_to_edit_a_Bridge_goes_to_the_agent_of_whoever_pressed()
    {
        var app = await StartSignedInAsync();
        var bert = await AddPersonAsync(app, "Bert", "bert@example.com");
        var (id, root) = await JourneyAsync(app.Client);
        await ExploreAsync(app.Client, id, root);
        var c = new Crossing(app, await ConnectAsync(app, await TokenAsync(app.Client)), id, root, "", await LooseAsync(app, id, "Jazz"));
        var (bridgeId, stones) = await c.BridgedAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await c.PressWriteAsync(bridgeId, bert)).StatusCode);
        await ShareAsync(app.Client, id, "read");
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PressWriteAsync(bridgeId, bert)).StatusCode);
        await ShareAsync(app.Client, id, "edit");
        (await c.PressWriteAsync(bridgeId, bert)).EnsureSuccessStatusCode();

        Assert.True((await c.TakeAsync()).GetProperty("nothing").GetBoolean());
        var berts = await ConnectAsync(app, await TokenAsync(bert));
        var taken = Json(await berts.CallToolAsync("take_ask"));
        string askId = taken.GetProperty("askId").GetString()!;
        await WriteAsync(berts, id, stones[0], askId);

        // Ada's own agent writes one of them too, which his leaves as it is.
        await c.WriteAskedAsync(bridgeId);
        string hers = (await c.TakeAsync()).GetProperty("askId").GetString()!;
        await WriteAsync(c.Mcp, id, stones[1], hers);
        Refused(AskCodes.AlreadyExplored, await AddSectionAsync(berts, id, stones[1], askId));
        await WriteAsync(berts, id, stones[2], askId);
        Json(await FinishAsync(berts, askId, "done"));
        Json(await FinishAsync(c.Mcp, hers, "done"));

        var off = await StartAsync("--Mcp:Enabled", "true", "--Mcp:Write", "true");
        Assert.Equal(HttpStatusCode.NotFound, (await off.Client.PostAsync($"/api/journeys/{id}/bridges/{bridgeId}/askWrite", null)).StatusCode);
    }
}
