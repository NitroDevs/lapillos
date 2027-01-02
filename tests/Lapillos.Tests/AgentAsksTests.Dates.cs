using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

namespace Lapillos.Tests;

/// <summary>Find dates answered by a reader's own agent, in a journey that grew (ADR 0049).</summary>
public sealed partial class AgentAsksTests
{
    [Fact]
    public async Task An_agent_is_given_only_the_text_nobody_has_read_for_dates()
    {
        var (app, mcp, id, root) = await DatedAsync();
        string perlite = await AddConceptAsync(mcp, id, root, "Perlite");
        await ExploreAsync(app.Client, id, perlite);
        int[] old = await SectionIdsAsync(mcp, id, root);
        Json(await AddSectionAsync(mcp, id, root, null));
        int more = Assert.Single((await SectionIdsAsync(mcp, id, root)).Except(old));

        string askId = await DatesAskedAsync(app.Client, id);
        var given = Given(Json(await mcp.CallToolAsync("take_ask")));
        Assert.Equal([root, perlite], given.Keys.Order());
        Assert.Equal([more], given[root]);
        var read = Json(await mcp.CallToolAsync(
            "read_concept", new Dictionary<string, object?> { ["journeyId"] = id, ["conceptId"] = root, ["sectionIds"] = given[root] }));
        Assert.Equal("Obsidian is volcanic glass.", Assert.Single(read.GetProperty("sections").EnumerateArray()).GetProperty("text").GetString());

        // Written after the agent read the topic, so it stays to read, whatever the agent says of the rest.
        Json(await AddSectionAsync(mcp, id, root, null));
        Json(await SetDatesAsync(mcp, id, askId, new { conceptId = root, events = Array.Empty<object>(), readSectionIds = given[root] }));
        Json(await SetDatesAsync(mcp, id, askId, new { conceptId = perlite, events = Array.Empty<object>(), readSectionIds = given[perlite] }));
        Json(await FinishAsync(mcp, askId, "done"));
        int last = (await SectionIdsAsync(mcp, id, root)).Max();
        await DatesAskedAsync(app.Client, id);
        var (concept, sections) = Assert.Single(Given(Json(await mcp.CallToolAsync("take_ask"))));
        Assert.Equal(root, concept);
        Assert.Equal([last], sections);
        // The in-app model goes by the same record.
        var toRead = (await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/dates")).GetProperty("toRead");
        Assert.Equal((1, 1), (toRead.GetProperty("concepts").GetInt32(), toRead.GetProperty("withNewText").GetInt32()));
    }

    [Fact]
    public async Task For_an_ask_an_agent_only_adds_Events()
    {
        var (app, mcp, id, root) = await DatedAsync();
        Json(await AddSectionAsync(mcp, id, root, null));
        string askId = await DatesAskedAsync(app.Client, id);
        int[] read = Given(Json(await mcp.CallToolAsync("take_ask")))[root];

        // One given again by its name is left out, whatever else is said of it.
        object[] events = [new { name = "A Collection opens", date = "no date" }, new { name = "A museum opens", date = "1910" }];
        for (int i = 0; i < 2; i++)
        {
            Json(await SetDatesAsync(mcp, id, askId, new { conceptId = root, events, readSectionIds = read }));
            Assert.Equal([("A collection opens", "1905"), ("A museum opens", "1910")], await DatesAsync(app.Client, id));
        }

        // A word misspelt mustn't have the text count as read with no dates.
        Assert.Contains("an empty list when it has no dates", Text(await SetDatesAsync(mcp, id, askId, new { conceptId = root, @event = events, readSectionIds = read })), StringComparison.Ordinal);
        // What can't be taken is refused, and nothing of the call is saved.
        string many = Text(await SetDatesAsync(mcp, id, askId, new
        {
            conceptId = root,
            events = Enumerable.Range(1, 19).Select(i => new { name = $"Find {i}", date = $"19{i:00}" }),
            readSectionIds = read,
        }));
        Assert.Contains("room for 18 more", many, StringComparison.Ordinal);
        Assert.Contains("readSectionIds", Text(await SetDatesAsync(mcp, id, askId, new { conceptId = root, events })), StringComparison.Ordinal);
        Assert.Contains("no Section 999999", Text(await SetDatesAsync(mcp, id, askId, new { conceptId = root, events, readSectionIds = new[] { 999999 } })), StringComparison.Ordinal);
        Assert.Equal(2, await EventsAsync(app.Client, id));

        // Told in its own chat, it can still correct and remove them.
        Json(await DateAsync(mcp, id, root, null, "1906"));
        Assert.Equal([("A collection opens", "1906")], await DatesAsync(app.Client, id));
    }

    [Fact]
    public async Task An_Event_doesnt_make_text_nobody_read_count_as_read()
    {
        var (app, mcp, id, root) = await DatedAsync();
        string perlite = await AddConceptAsync(mcp, id, root, "Perlite");
        await ExploreAsync(app.Client, id, perlite);
        string askId = await DatesAskedAsync(app.Client, id);
        await mcp.CallToolAsync("take_ask");
        var unread = new { conceptId = perlite, events = new[] { new { name = "Mined", date = "1950" } }, readSectionIds = Array.Empty<int>() };

        Assert.Contains("Read that first", Text(await SetDatesAsync(mcp, id, askId, unread)), StringComparison.Ordinal);
        // One that was read can still gain an Event that another topic tells of.
        Json(await SetDatesAsync(mcp, id, askId, new { conceptId = root, unread.events, unread.readSectionIds }));
        Assert.Equal(2, await EventsAsync(app.Client, id));
    }

    [Fact]
    public async Task Text_someone_else_dated_meanwhile_isnt_dated_twice()
    {
        var app = await StartSignedInAsync();
        var bert = await AddPersonAsync(app, "Bert", "bert@example.com");
        var (id, root) = await JourneyAsync(app.Client);
        await ExploreAsync(app.Client, id, root);
        await ShareAsync(app.Client, id, "edit");
        var adas = await ConnectAsync(app, await TokenAsync(app.Client));
        var berts = await ConnectAsync(app, await TokenAsync(bert));
        string hers = await DatesAskedAsync(app.Client, id), his = await DatesAskedAsync(bert, id);
        int[] read = Given(Json(await adas.CallToolAsync("take_ask")))[root];
        await berts.CallToolAsync("take_ask");
        Json(await DateAsync(adas, id, root, hers));

        object[] events = [new { name = "The collection opened", date = "1905" }];
        // Also together with text that only Bert's read.
        Json(await AddSectionAsync(adas, id, root, null));
        foreach (int[] sections in new[] { read, await SectionIdsAsync(berts, id, root) })
        {
            Assert.Contains("Someone else dated", Text(await SetDatesAsync(berts, id, his, new { conceptId = root, events, readSectionIds = sections })), StringComparison.Ordinal);
        }

        int more = (await SectionIdsAsync(berts, id, root)).Max();
        // What the other missed can still be added, and the one who read it first goes on.
        Json(await SetDatesAsync(berts, id, his, new { conceptId = root, events = new[] { new { name = "A museum opens", date = "1910" } }, readSectionIds = new[] { more } }));
        Json(await SetDatesAsync(adas, id, hers, new { conceptId = root, events = Array.Empty<object>(), readSectionIds = read }));
        Json(await FinishAsync(berts, his, "done"));
        Assert.Equal(2, await EventsAsync(app.Client, id));
    }

    [Fact]
    public async Task Eras_are_given_kept_up_and_left_by_the_agent()
    {
        var (app, mcp, id, root) = await DatedAsync(events: 5);
        // All is read, but the journey has Events enough and nobody looked for Eras.
        string first = await DatesAskedAsync(app.Client, id);
        var taken = Json(await mcp.CallToolAsync("take_ask"));
        Assert.Empty(Given(taken));
        Assert.Contains("give the journey Eras", What(taken), StringComparison.Ordinal);
        object[] eras = [new { name = "Early finds", date = "1900/1910", conceptId = root }];
        Json(await ErasAsync(mcp, id, first, eras));
        // Text that comes now is for the next press.
        Json(await AddSectionAsync(mcp, id, root, null));
        Json(await FinishAsync(mcp, first, "done"));

        // With new text, they are looked at again only if that adds an Event.
        string second = await DatesAskedAsync(app.Client, id);
        taken = Json(await mcp.CallToolAsync("take_ask"));
        Assert.Contains("look again at the Eras the journey has, if you added an Event.", What(taken), StringComparison.Ordinal);
        Json(await SetDatesAsync(mcp, id, second, new { conceptId = root, events = new[] { new { name = "A late find", date = "1999" } }, readSectionIds = Given(taken)[root] }));
        (await app.Client.DeleteAsync($"/api/me/asks/{second}")).EnsureSuccessStatusCode();

        // That agent never came to the Eras, so the next press is for them alone. Leaving them as they are is an answer.
        string third = await DatesAskedAsync(app.Client, id);
        taken = Json(await mcp.CallToolAsync("take_ask"));
        Assert.Empty(Given(taken));
        Assert.Contains("look again at the Eras the journey has.", What(taken), StringComparison.Ordinal);
        Json(await ErasAsync(mcp, id, third, eras));
        Json(await FinishAsync(mcp, third, "done"));
        Assert.Contains(AskCodes.DatesUpToDate, await (await AskDatesAsync(app.Client, id)).Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(1, (await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/timeline")).GetProperty("eras").GetArrayLength());
    }

    [Fact]
    public async Task An_editors_agent_keeps_the_same_record_and_leaves_the_owners_Eras()
    {
        var app = await StartSignedInAsync();
        var bert = await AddPersonAsync(app, "Bert", "bert@example.com");
        var (id, root) = await JourneyAsync(app.Client);
        await ExploreAsync(app.Client, id, root);
        await ShareAsync(app.Client, id, "edit");
        var adas = await ConnectAsync(app, await TokenAsync(app.Client));
        Json(await ErasAsync(adas, id, null, [new { name = "Early finds", date = "1900/1910" }]));

        var berts = await ConnectAsync(app, await TokenAsync(bert));
        string askId = await DatesAskedAsync(bert, id);
        var taken = Json(await berts.CallToolAsync("take_ask"));
        Assert.Contains("Leave the journey's Eras as they are", What(taken), StringComparison.Ordinal);
        Json(await DateAsync(berts, id, root, askId));
        Json(await FinishAsync(berts, askId, "done"));

        Assert.Contains(AskCodes.DatesUpToDate, await (await AskDatesAsync(app.Client, id)).Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(0, (await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/dates")).GetProperty("toRead").GetProperty("concepts").GetInt32());
        // The record alone is no plan to go on with.
        Assert.Equal("[]", await app.Client.GetStringAsync("/api/journeys/plans"));
    }

    [Fact]
    public async Task An_ask_taken_again_goes_on_with_what_is_left_and_ends_where_nothing_is()
    {
        var app = await RunningApp.StartAsync(s => s.AddSingleton<TimeProvider>(clock), On);
        disposables.Add(app);
        var (id, root) = await JourneyAsync(app.Client);
        await ExploreAsync(app.Client, id, root);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client));
        string perlite = await AddConceptAsync(mcp, id, root, "Perlite");
        await ExploreAsync(app.Client, id, perlite);
        string askId = await DatesAskedAsync(app.Client, id);
        await mcp.CallToolAsync("take_ask");
        Json(await DateAsync(mcp, id, root, askId));
        clock.Pass(TimeSpan.FromMinutes(11));

        Assert.Equal([perlite], Given(Json(await mcp.CallToolAsync("take_ask"))).Keys);
        Json(await DateAsync(mcp, id, perlite, askId));
        clock.Pass(TimeSpan.FromMinutes(11));
        Assert.True(Json(await mcp.CallToolAsync("take_ask")).GetProperty("nothing").GetBoolean());
        Assert.Equal("done", (await StateAsync(app.Client)).State);
    }

    /// <summary>An explored journey whose start an agent dated for an ask, from 1905 on.</summary>
    private async Task<(RunningApp App, McpClient Mcp, string Id, string Root)> DatedAsync(int events = 1)
    {
        var app = await StartAsync(On);
        var (id, root) = await JourneyAsync(app.Client);
        await ExploreAsync(app.Client, id, root);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client));
        string askId = await DatesAskedAsync(app.Client, id);
        await mcp.CallToolAsync("take_ask");
        Json(await SetDatesAsync(mcp, id, askId, new
        {
            conceptId = root,
            events = Enumerable.Range(0, events).Select(i => new { name = i == 0 ? "A collection opens" : $"Find {i}", date = $"{1905 + i}" }),
            readSectionIds = await SectionIdsAsync(mcp, id, root),
        }));
        Json(await FinishAsync(mcp, askId, "done"));
        return (app, mcp, id, root);
    }

    /// <summary>The Sections an ask for dates gives to read, by their Concept.</summary>
    private static Dictionary<string, int[]> Given(JsonElement taken) =>
        taken.GetProperty("material").GetProperty("concepts").EnumerateArray().ToDictionary(
            c => c.GetProperty("conceptId").GetString()!, c => c.GetProperty("sectionIds").EnumerateArray().Select(s => s.GetInt32()).ToArray());

    private static string What(JsonElement taken) => taken.GetProperty("whatToDo").GetString()!;

    private static Task<ModelContextProtocol.Protocol.CallToolResult> ErasAsync(McpClient mcp, string journeyId, string? askId, object[] eras) =>
        mcp.CallToolAsync("set_timeline", new Dictionary<string, object?>
        {
            ["askId"] = askId,
            ["journeyId"] = journeyId,
            ["model"] = "claude",
            ["eras"] = eras,
        }).AsTask();

    private static async Task<(string?, string?)[]> DatesAsync(HttpClient client, string id) =>
        [.. (await client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/timeline")).GetProperty("events").EnumerateArray()
            .Select(e => (e.GetProperty("name").GetString(), e.GetProperty("date").GetString()))];
}
