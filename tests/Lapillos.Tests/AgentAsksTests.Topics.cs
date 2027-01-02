using System.Net;
using System.Text.Json;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Lapillos.Tests;

/// <summary>
/// Asks beyond follow-ups (ADR 0046): a topic made of a Section or Highlight, a whole text written afresh, and a Section
/// that ties a Concept together with those a merge joined it to.
/// </summary>
public sealed partial class AgentAsksTests
{
    private const string Words = "volcanic glass";

    /// <summary>A journey whose start the in-app model wrote, in two Sections, and an agent.</summary>
    private async Task<(RunningApp App, McpClient Mcp, string Id, string Root)> WrittenAsync()
    {
        var app = await StartAsync(On);
        var (id, root) = await JourneyAsync(app.Client);
        await ExploreAsync(app.Client, id, root);
        Assert.Contains("\"type\":\"done\"",
            await (await app.Client.PostAsJsonAsync($"/api/journeys/{id}/concepts/{root}/question", new { question = "How does it form?" })).Content.ReadAsStringAsync(), StringComparison.Ordinal);
        return (app, await ConnectAsync(app, await TokenAsync(app.Client)), id, root);
    }

    private static Task<HttpResponseMessage> PressAsync(RunningApp app, string id, string concept, object body) =>
        app.Client.PostAsJsonAsync($"/api/journeys/{id}/concepts/{concept}/askAgent", body);

    private static async Task<JsonElement> PressedAsync(RunningApp app, string id, string concept, object body)
    {
        var response = await PressAsync(app, id, concept, body);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task RefusedAsync(string code, Task<HttpResponseMessage> pressed)
    {
        var response = await pressed;
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains($"\"{code}\"", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    private static void Refused(string code, CallToolResult result)
    {
        Assert.True(result.IsError);
        Assert.Contains($"\"{code}\"", Text(result), StringComparison.Ordinal);
    }

    private static Task<CallToolResult> NameAsync(McpClient mcp, string id, string parentId, string askId, string name) =>
        mcp.CallToolAsync("add_concept", new Dictionary<string, object?>
        {
            ["journeyId"] = id,
            ["parentId"] = parentId,
            ["name"] = name,
            ["why"] = "Glass from lava",
            ["askId"] = askId,
        }).AsTask();

    private static Task<CallToolResult> RewriteAsync(
        McpClient mcp, string id, string conceptId, string askId, int version, string[] texts, string? summary = null) =>
        mcp.CallToolAsync("rewrite_concept", new Dictionary<string, object?>
        {
            ["journeyId"] = id,
            ["conceptId"] = conceptId,
            ["askId"] = askId,
            ["version"] = version,
            ["sections"] = texts.Select(text => new { text, model = "claude", passages = Array.Empty<object>() }).ToArray(),
            ["summary"] = summary,
        }).AsTask();

    private static Task<JsonElement> SectionsAsync(RunningApp app, string id, string concept) =>
        app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/concepts/{concept}/sections");

    private static async Task<JsonElement> ConceptAsync(RunningApp app, string id, string concept) =>
        (await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}")).GetProperty("concepts").EnumerateArray()
            .Single(c => c.GetProperty("id").GetString() == concept);

    private static Task<JsonElement> ReadAsync(McpClient mcp, string id, string conceptId) =>
        ReadJsonAsync(mcp, "read_concept", new() { ["journeyId"] = id, ["conceptId"] = conceptId });

    private static async Task<JsonElement> ReadJsonAsync(McpClient mcp, string tool, Dictionary<string, object?>? args = null) =>
        Json(await mcp.CallToolAsync(tool, args));

    [Fact]
    public async Task Each_kind_takes_only_what_it_is_about()
    {
        var (app, _, id, root) = await WrittenAsync();
        foreach (object body in new object[]
        {
            new { kind = "ownTopic" },
            new { kind = "ownTopic", section = 1, highlight = Words, start = 0 },
            new { kind = "highlight", section = 0, highlight = Words },
            new { kind = "highlight", section = 0, highlight = "  ", start = 0 },
            new { kind = "highlight", section = 0, highlight = new string('a', 1001), start = 0 },
            new { kind = "highlight", section = 0, highlight = Words, start = -1 },
            new { kind = "refresh", section = 0 },
            new { kind = "tellMeMore", joined = new[] { root } },
            new { kind = "tieTogether" },
            new { kind = "explore", question = "Why?" },
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await PressAsync(app, id, root, body)).StatusCode);
        }

        await RefusedAsync(AskCodes.TextChanged, PressAsync(app, id, root, new { kind = "ownTopic", section = 9 }));
        await RefusedAsync(AskCodes.NothingToTie, PressAsync(app, id, root, new { kind = "tieTogether", joined = new[] { root, "c999" } }));
        Assert.Empty((await AsksAsync(app.Client)).GetProperty("asks").EnumerateArray());
    }

    [Theory]
    [InlineData("highlight")]
    [InlineData("ownTopic")]
    public async Task A_part_of_the_text_becomes_a_topic_that_the_agent_names_and_writes(string kind)
    {
        var (app, mcp, id, root) = await WrittenAsync();
        object body = kind == "highlight" ? new { kind, section = 1, highlight = Words, start = 4 } : new { kind, section = 1 };
        var asked = await PressedAsync(app, id, root, body);
        Assert.Equal(kind == "highlight" ? Words : null, asked.GetProperty("highlight").GetString());
        Assert.Equal(JsonValueKind.Null, asked.GetProperty("question").ValueKind);
        Assert.Equal(asked.GetProperty("id").GetString(), (await PressedAsync(app, id, root, body)).GetProperty("id").GetString());

        var taken = await ReadJsonAsync(mcp, "take_ask");
        string askId = taken.GetProperty("askId").GetString()!;
        var material = taken.GetProperty("material");
        Assert.Equal((await SectionsAsync(app, id, root))[1].GetProperty("id").GetInt32(), material.GetProperty("sectionId").GetInt32());
        // The words are the journey's, so they are with its material and not in what to do.
        Assert.DoesNotContain(Words, taken.GetProperty("whatToDo").GetString(), StringComparison.Ordinal);
        Assert.Equal(kind == "highlight", material.TryGetProperty("highlight", out var said) && said.GetString() == Words);

        Refused(AskCodes.NothingWritten, await FinishAsync(mcp, askId, "done"));
        Refused(AskCodes.WrongAsk, await AddSectionAsync(mcp, id, root, askId));
        Refused("alreadyOnMap", await NameAsync(mcp, id, root, askId, "obsidian"));
        string topic = Json(await NameAsync(mcp, id, root, askId, "Volcanic glasses")).GetProperty("conceptId").GetString()!;
        Refused(AskCodes.WrongAsk, await NameAsync(mcp, id, root, askId, "Another"));
        Refused(AskCodes.NothingWritten, await FinishAsync(mcp, askId, "done"));

        var made = await ConceptAsync(app, id, topic);
        Assert.Equal((kind == "highlight" ? "Highlight" : "Section", root), (made.GetProperty("origin").GetString(), made.GetProperty("parentId").GetString()));
        var section = (await SectionsAsync(app, id, root))[1];
        var leads = kind == "highlight" ? section.GetProperty("highlights")[0].GetProperty("topic") : section.GetProperty("topic");
        Assert.Equal(topic, leads.GetProperty("id").GetString());
        // Pressing the topic is no second ask, as its text is being written.
        Assert.Equal(askId, await AskedAsync(app.Client, id, topic));

        await WriteAsync(mcp, id, topic, askId);
        Json(await NameAsync(mcp, id, topic, askId, "Zeolite"));
        Assert.Equal(topic, Json(await FinishAsync(mcp, askId, "done")).GetProperty("topicId").GetString());
        await RefusedAsync(AskCodes.AlreadyTopic, PressAsync(app, id, root, body));
    }

    [Fact]
    public async Task A_part_named_as_an_explored_topic_leads_there_with_nothing_to_write()
    {
        var (app, mcp, id, root) = await WrittenAsync();
        string known = await AddConceptAsync(mcp, id, root, "Zeolite");
        await ExploreAsync(app.Client, id, known);
        await PressedAsync(app, id, root, new { kind = "ownTopic", section = 1 });
        string askId = (await ReadJsonAsync(mcp, "take_ask")).GetProperty("askId").GetString()!;

        var named = Json(await NameAsync(mcp, id, root, askId, "zeolite"));
        Assert.Equal((known, "Reading"), (named.GetProperty("conceptId").GetString(), named.GetProperty("concept").GetProperty("status").GetString()));
        Assert.Equal("done", Json(await FinishAsync(mcp, askId, "done")).GetProperty("state").GetString());
    }

    [Fact]
    public async Task A_topic_the_same_agent_wrote_before_gets_no_second_text()
    {
        var (app, mcp, id, root) = await WrittenAsync();
        string known = await AddConceptAsync(mcp, id, root, "Zeolite");
        string explore = await AskedAsync(app.Client, id, known);
        await mcp.CallToolAsync("take_ask");
        await WriteAsync(mcp, id, known, explore);
        await FinishAsync(mcp, explore, "done");
        await PressedAsync(app, id, root, new { kind = "ownTopic", section = 1 });
        string askId = (await ReadJsonAsync(mcp, "take_ask")).GetProperty("askId").GetString()!;
        Json(await NameAsync(mcp, id, root, askId, "Zeolite"));

        Refused(AskCodes.AlreadyExplored, await AddSectionAsync(mcp, id, known, askId));
        Assert.Equal(1, (await SectionsAsync(app, id, known)).GetArrayLength());
    }

    [Fact]
    public async Task A_part_isnt_named_as_what_was_merged_into_its_own_Concept()
    {
        var (app, mcp, id, root) = await WrittenAsync();
        string merged = await AddConceptAsync(mcp, id, root, "Zeolite");
        await ExploreAsync(app.Client, id, merged);
        (await app.Client.PostAsJsonAsync($"/api/journeys/{id}/concepts/{root}/merge", new { conceptId = merged })).EnsureSuccessStatusCode();
        await PressedAsync(app, id, root, new { kind = "ownTopic", section = 1 });
        string askId = (await ReadJsonAsync(mcp, "take_ask")).GetProperty("askId").GetString()!;

        Refused("alreadyOnMap", await NameAsync(mcp, id, root, askId, "Zeolite"));
        Json(await NameAsync(mcp, id, root, askId, "Volcanic glasses"));
    }

    [Fact]
    public async Task Only_the_agent_that_took_an_ask_names_its_topic_or_rewrites_its_text()
    {
        var (app, mcp, id, root) = await WrittenAsync();
        var another = await ConnectAsync(app, await TokenAsync(app.Client));
        string topic = (await PressedAsync(app, id, root, new { kind = "ownTopic", section = 1 })).GetProperty("id").GetString()!;
        string afresh = (await PressedAsync(app, id, root, new { kind = "refresh" })).GetProperty("id").GetString()!;
        // A merge meanwhile may have joined it to more, and it is still written afresh once.
        Assert.Equal(afresh, (await PressedAsync(app, id, root, new { kind = "refresh", joined = new[] { "c999" } })).GetProperty("id").GetString());
        await mcp.CallToolAsync("take_ask");
        await mcp.CallToolAsync("take_ask");

        Refused(AskCodes.AskNotYours, await NameAsync(another, id, root, topic, "Volcanic glasses"));
        Refused(AskCodes.AskNotYours, await RewriteAsync(another, id, root, afresh, 1, ["One.", "Two."]));
    }

    [Fact]
    public async Task A_rewrite_is_refused_once_a_Section_was_added_and_names_a_PDF_as_the_journey_does()
    {
        var (app, mcp, id, root) = await WrittenAsync();
        string pdf = Json(await mcp.CallToolAsync("add_document", new Dictionary<string, object?>
        {
            ["journeyId"] = id,
            ["title"] = "Cooling",
            ["data"] = Convert.ToBase64String(Pdfs.Pages([.. Enumerable.Range(1, 10).Select(i => $"Sample {i} of volcanic glass from the lava flow.")])),
        })).GetProperty("id").GetString()!;
        await PressedAsync(app, id, root, new { kind = "refresh" });
        string askId = (await ReadJsonAsync(mcp, "take_ask")).GetProperty("askId").GetString()!;
        int version = (await ReadAsync(mcp, id, root)).GetProperty("version").GetInt32();
        await (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/tellMeMore", null)).Content.ReadAsStringAsync();
        Refused(AskCodes.TextChanged, await RewriteAsync(mcp, id, root, askId, version, ["One.", "Two."]));

        static object Part(string text, params object[] passages) => new { text, model = "claude", passages };
        Json(await mcp.CallToolAsync("rewrite_concept", new Dictionary<string, object?>
        {
            ["journeyId"] = id,
            ["conceptId"] = root,
            ["askId"] = askId,
            ["version"] = version,
            ["sections"] = new[]
            {
                Part("It cools fast [1].", new { number = 1, source = "documents", itemKey = Guid.Parse(pdf).ToString("N"), locator = "p1", title = "My own name for it", text = "Sample 1 of volcanic glass from the lava flow." }),
                Part("Two."),
                Part("Three."),
            },
        }));
        Assert.Equal("Cooling", (await SectionsAsync(app, id, root))[0].GetProperty("passages")[0].GetProperty("title").GetString());
    }

    [Fact]
    public async Task A_topic_named_by_an_agent_that_gave_up_is_only_written_by_the_next()
    {
        var (app, mcp, id, root) = await WrittenAsync();
        await PressedAsync(app, id, root, new { kind = "highlight", section = 0, highlight = Words, start = 0 });
        var first = await ReadJsonAsync(mcp, "take_ask");
        string askId = first.GetProperty("askId").GetString()!;
        string topic = Json(await NameAsync(mcp, id, root, askId, "Volcanic glasses")).GetProperty("conceptId").GetString()!;

        // Its token is revoked, which puts the ask back.
        var held = Assert.Single((await app.Client.GetFromJsonAsync<JsonElement>("/api/me/agent-tokens")).EnumerateArray());
        (await app.Client.DeleteAsync($"/api/me/agent-tokens/{held.GetProperty("id").GetString()}")).EnsureSuccessStatusCode();
        var next = await ConnectAsync(app, await TokenAsync(app.Client));
        var again = await ReadJsonAsync(next, "take_ask");
        Assert.Equal((askId, topic), (again.GetProperty("askId").GetString(), again.GetProperty("conceptIds")[0].GetString()));
        Assert.DoesNotContain("read_concept", again.GetProperty("whatToDo").GetString(), StringComparison.Ordinal);

        await WriteAsync(next, id, topic, askId);
        Assert.Equal("done", Json(await FinishAsync(next, askId, "done")).GetProperty("state").GetString());
    }

    [Fact]
    public async Task A_part_of_a_text_since_replaced_isnt_made_a_topic()
    {
        var (app, mcp, id, root) = await WrittenAsync();
        await PressedAsync(app, id, root, new { kind = "ownTopic", section = 1 });
        string held = (await ReadJsonAsync(mcp, "take_ask")).GetProperty("askId").GetString()!;
        await PressedAsync(app, id, root, new { kind = "highlight", section = 0, highlight = Words, start = 0 });
        await (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/refresh", null)).Content.ReadAsStringAsync();

        Refused(AskCodes.TextChanged, await NameAsync(mcp, id, root, held, "Volcanic glasses"));
        Assert.True((await ReadJsonAsync(mcp, "take_ask")).GetProperty("nothing").GetBoolean());
        Assert.Contains((await AsksAsync(app.Client)).GetProperty("asks").EnumerateArray(), a => a.GetProperty("state").GetString() == "failed");
    }

    [Fact]
    public async Task Writing_afresh_replaces_every_Section_whoever_wrote_it_and_keeps_the_text_it_had()
    {
        var (app, mcp, id, root) = await WrittenAsync();
        var before = await SectionsAsync(app, id, root);
        string heading = before[1].GetProperty("text").GetString()!.Split('\n')[0];
        Assert.StartsWith("### ", heading, StringComparison.Ordinal);
        string askId = (await PressedAsync(app, id, root, new { kind = "refresh" })).GetProperty("id").GetString()!;

        // Without the ask being taken, and for another Concept, nothing is replaced.
        Refused(AskCodes.AskNotYours, await RewriteAsync(mcp, id, root, askId, 1, ["One.", "Two."]));
        var taken = await ReadJsonAsync(mcp, "take_ask");
        Assert.Equal("refresh", taken.GetProperty("kind").GetString());
        int version = (await ReadAsync(mcp, id, root)).GetProperty("version").GetInt32();
        Refused(AskCodes.WrongAsk, await RewriteAsync(mcp, id, "c999", askId, version, ["One.", "Two."]));
        Refused(AskCodes.WrongAsk, await AddSectionAsync(mcp, id, root, askId));

        // Nor in part, from a text it didn't read, or with a Section that can't be taken.
        Refused(AskCodes.TextChanged, await RewriteAsync(mcp, id, root, askId, version, ["One."]));
        Refused(AskCodes.TextChanged, await RewriteAsync(mcp, id, root, askId, version + 1, ["One.", "Two."]));
        var bad = await RewriteAsync(mcp, id, root, askId, version, ["One.", "### Only a heading"]);
        Refused("journeyInvalid", bad);
        Assert.Contains("$.sections[1].text", Text(bad), StringComparison.Ordinal);
        Assert.Equal(before.GetRawText(), (await SectionsAsync(app, id, root)).GetRawText());
        Refused(AskCodes.NothingWritten, await FinishAsync(mcp, askId, "done"));

        var written = Json(await RewriteAsync(mcp, id, root, askId, version, ["### Extra\n\nNew glass.", "### Other\n\nNew edges."], "A glass, said anew."));
        Assert.Equal(root, written.GetProperty("conceptId").GetString());
        var after = await SectionsAsync(app, id, root);
        Assert.Equal(["New glass.", $"{heading}\n\nNew edges."], after.EnumerateArray().Select(s => s.GetProperty("text").GetString()));
        Assert.All(after.EnumerateArray(), s => Assert.Equal("Claude Code", s.GetProperty("agent").GetProperty("name").GetString()));
        Assert.Equal("A glass, said anew.", (await ConceptAsync(app, id, root)).GetProperty("summary").GetString());

        // Once only, and the earlier text can be brought back.
        Assert.True((await RewriteAsync(mcp, id, root, askId, version + 1, ["Again.", "Again."])).IsError);
        Assert.Equal("done", Json(await FinishAsync(mcp, askId, "done")).GetProperty("state").GetString());
        (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/versions/{version}/restore", null)).EnsureSuccessStatusCode();
        Assert.Equal(before[0].GetProperty("text").GetString(), (await SectionsAsync(app, id, root))[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task A_cancelled_rewrite_changes_nothing()
    {
        var (app, mcp, id, root) = await WrittenAsync();
        string before = (await SectionsAsync(app, id, root)).GetRawText();
        string askId = (await PressedAsync(app, id, root, new { kind = "refresh" })).GetProperty("id").GetString()!;
        await mcp.CallToolAsync("take_ask");
        (await app.Client.DeleteAsync($"/api/me/asks/{askId}")).EnsureSuccessStatusCode();

        Refused(AskCodes.AskNotYours, await RewriteAsync(mcp, id, root, askId, 1, ["One.", "Two."]));
        Assert.Equal(before, (await SectionsAsync(app, id, root)).GetRawText());
    }

    [Fact]
    public async Task Tying_together_adds_one_Section_from_the_links_of_a_merge()
    {
        var (app, mcp, id, root) = await WrittenAsync();
        string scoria = await AddConceptAsync(mcp, id, root, "Zeolite");
        await ExploreAsync(app.Client, id, scoria);
        string askId = (await PressedAsync(app, id, root, new { kind = "tieTogether", joined = new[] { scoria } })).GetProperty("id").GetString()!;
        // The one pressed is the one the Section goes to, so the other way round is another ask.
        var reverse = await PressedAsync(app, id, scoria, new { kind = "tieTogether", joined = new[] { root } });
        Assert.NotEqual(askId, reverse.GetProperty("id").GetString());

        var taken = Json(await mcp.CallToolAsync("take_ask", new Dictionary<string, object?> { ["askId"] = askId }));
        var link = Assert.Single(taken.GetProperty("material").GetProperty("links").EnumerateArray());
        Assert.Equal((scoria, "Obsidian", "Zeolite"),
            (link.GetProperty("conceptId").GetString(), link.GetProperty("from").GetString(), link.GetProperty("to").GetString()));
        Refused(AskCodes.WrongAsk, await AddSectionAsync(mcp, id, scoria, askId));
        Refused(AskCodes.NothingWritten, await FinishAsync(mcp, askId, "done"));
        await WriteAsync(mcp, id, root, askId);
        Refused(AskCodes.WrongAsk, await AddSectionAsync(mcp, id, root, askId));
        Assert.Equal("done", Json(await FinishAsync(mcp, askId, "done")).GetProperty("state").GetString());
        Assert.Equal(3, (await SectionsAsync(app, id, root)).GetArrayLength());
    }

    [Theory]
    [InlineData("### Why?\n\nOld.", "### Mine\n\nNew.", "### Why?\n\nNew.")]
    [InlineData("### Why?\n\nOld.", "New.", "### Why?\n\nNew.")]
    [InlineData("Old.", "### Mine\n\nNew.", "New.")]
    [InlineData("### Pumice\n\nOld.", "### How it floats\n\nNew.", "### How it floats\n\nNew.")]
    [InlineData("### Pumice\n\nOld.", "New.", "### Pumice\n\nNew.")]
    public void A_part_written_afresh_keeps_its_heading_unless_it_is_a_merged_topics_name(string earlier, string text, string kept) =>
        Assert.Equal(kept, ConceptGenerator.WithHeadingOf(earlier, text, ["Pumice"]));
}
