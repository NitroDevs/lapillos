using System.Net;
using System.Text.Json;

namespace Lapillos.Tests;

/// <summary>
/// Sections and Passages marked personal stay off a public link and out of an export without personal text (ADR 0017),
/// the journey's map answers 304 while nothing changed, and an export for a repository leaves out the reader.
/// </summary>
public sealed class VisibilityTests : IAsyncDisposable
{
    private readonly List<RunningApp> apps = [];

    public async ValueTask DisposeAsync()
    {
        foreach (var app in apps)
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_personal_section_is_left_off_the_public_link_and_a_personal_passage_keeps_back_its_text()
    {
        var app = await StartAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava");
        var sections = await SectionsAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/sections");
        Assert.True(sections.Count >= 2, "The scripted model writes more than one Section.");
        var cited = sections.First(s => s.GetProperty("passages").GetArrayLength() > 0);
        int second = cited.GetProperty("id").GetInt32();
        int first = sections.First(s => s.GetProperty("id").GetInt32() != second).GetProperty("id").GetInt32();
        Assert.All(sections, s => Assert.Equal("public", s.GetProperty("visibility").GetString()));
        int number = cited.GetProperty("passages")[0].GetProperty("number").GetInt32();

        var on = await PutAsync(app.Client, $"/api/journeys/{id}/public");
        Assert.False(on.GetProperty("personalText").GetBoolean());
        Assert.False(on.GetProperty("agentText").GetBoolean());

        Assert.Equal(HttpStatusCode.NoContent, await VisibilityAsync(app.Client, $"/api/journeys/{id}/sections/{first}/visibility", "personal"));
        Assert.Equal(HttpStatusCode.NoContent,
            await VisibilityAsync(app.Client, $"/api/journeys/{id}/sections/{second}/passages/{number}/visibility", "personal"));

        string token = on.GetProperty("link").GetString()!.Split('/')[^1];
        var shown = await SectionsAsync(new HttpClient { BaseAddress = app.Client.BaseAddress }, $"/api/public/{token}/concepts/{root}/sections");
        Assert.DoesNotContain(shown, s => s.GetProperty("id").GetInt32() == first);
        var kept = shown.Single(s => s.GetProperty("id").GetInt32() == second).GetProperty("passages").EnumerateArray()
            .Single(p => p.GetProperty("number").GetInt32() == number);
        Assert.Equal(("", true, "personal"),
            (kept.GetProperty("text").GetString(), kept.GetProperty("textKeptBack").GetBoolean(), kept.GetProperty("visibility").GetString()));
        Assert.True((await PutAsync(app.Client, $"/api/journeys/{id}/public")).GetProperty("personalText").GetBoolean());

        // The owner still reads all of it, and can make it public again.
        var own = await SectionsAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/sections");
        var mine = own.Single(s => s.GetProperty("id").GetInt32() == first);
        Assert.Equal("personal", mine.GetProperty("visibility").GetString());
        Assert.NotEmpty(mine.GetProperty("text").GetString()!);
        Assert.Equal(HttpStatusCode.NoContent, await VisibilityAsync(app.Client, $"/api/journeys/{id}/sections/{first}/visibility", "public"));
        shown = await SectionsAsync(new HttpClient { BaseAddress = app.Client.BaseAddress }, $"/api/public/{token}/concepts/{root}/sections");
        Assert.Contains(shown, s => s.GetProperty("id").GetInt32() == first);
    }

    [Fact]
    public async Task A_passage_of_a_personal_source_cant_be_made_public()
    {
        var app = await StartAsync("--Zotero:Scripted", "true");
        var started = await PostAsync(app.Client, "/api/journeys", new { concept = "Lava", useWikipedia = false, useZotero = true });
        string id = started.GetProperty("id").GetString()!, root = started.GetProperty("rootId").GetString()!;
        await ExploreAsync(app.Client, id, root);
        var section = (await SectionsAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/sections"))
            .First(s => s.GetProperty("passages").GetArrayLength() > 0);
        string address = $"/api/journeys/{id}/sections/{section.GetProperty("id").GetInt32()}/passages/" +
            $"{section.GetProperty("passages")[0].GetProperty("number").GetInt32()}/visibility";

        var refused = await app.Client.PutAsJsonAsync(address, new { visibility = "public" });

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("personalSource", (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.NoContent, await VisibilityAsync(app.Client, address, "personal"));
    }

    [Fact]
    public async Task Visibility_needs_a_section_of_the_journey_and_a_known_value()
    {
        var app = await StartAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava");
        var (other, _) = await StartAndExploreAsync(app.Client, "Basalt");
        int section = (await SectionsAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/sections"))[0].GetProperty("id").GetInt32();

        Assert.Equal(HttpStatusCode.NotFound, await VisibilityAsync(app.Client, $"/api/journeys/{other}/sections/{section}/visibility", "personal"));
        Assert.Equal(HttpStatusCode.NotFound, await VisibilityAsync(app.Client, $"/api/journeys/{id}/sections/{section}/passages/999/visibility", "personal"));
        Assert.Equal(HttpStatusCode.BadRequest,
            (await app.Client.PutAsJsonAsync($"/api/journeys/{id}/sections/{section}/visibility", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await app.Client.PutAsJsonAsync($"/api/journeys/{id}/sections/{section}/visibility", new { visibility = "secret" })).StatusCode);
    }

    [Fact]
    public async Task The_journey_answers_304_until_something_it_shows_changes()
    {
        var app = await StartAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava");
        var first = await app.Client.GetAsync($"/api/journeys/{id}");
        string tag = first.Headers.ETag!.Tag;

        Assert.Equal(HttpStatusCode.NotModified, (await GetWithTagAsync(app.Client, $"/api/journeys/{id}", tag)).StatusCode);
        Assert.Contains("no-cache", first.Headers.CacheControl!.ToString());

        int section = (await SectionsAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/sections"))[0].GetProperty("id").GetInt32();
        await VisibilityAsync(app.Client, $"/api/journeys/{id}/sections/{section}/visibility", "personal");
        var changed = await GetWithTagAsync(app.Client, $"/api/journeys/{id}", tag);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.NotEqual(tag, changed.Headers.ETag!.Tag);
    }

    [Fact]
    public async Task An_export_for_a_repository_leaves_out_the_reader_and_personal_parts_and_comes_out_the_same_again()
    {
        var app = await StartAsync("--Reader:Name", "Ada");
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava");
        var sections = await SectionsAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/sections");
        await VisibilityAsync(app.Client, $"/api/journeys/{id}/sections/{sections[0].GetProperty("id").GetInt32()}/visibility", "personal");

        var everything = (await ExportAsync(app.Client, $"/api/journeys/{id}/export")).Json;
        Assert.NotEmpty(everything.GetProperty("visits").EnumerateArray());
        Assert.Equal(sections.Count, everything.GetProperty("concepts")[0].GetProperty("sections").GetArrayLength());
        Assert.Equal("personal", everything.GetProperty("concepts")[0].GetProperty("sections")[0].GetProperty("visibility").GetString());

        var (name, bytes, file) = await ExportAsync(app.Client, $"/api/journeys/{id}/export?for=repository");
        byte[] again = (await ExportAsync(app.Client, $"/api/journeys/{id}/export?for=repository")).Bytes;

        Assert.Equal("lava.lapillos.json", name);
        Assert.Equal(bytes, again);
        Assert.Empty(file.GetProperty("visits").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, file.GetProperty("journey").GetProperty("lastReadConceptId").ValueKind);
        var concept = file.GetProperty("concepts")[0];
        Assert.Equal(JsonValueKind.Null, concept.GetProperty("reader").ValueKind);
        Assert.Equal(sections.Count - 1, concept.GetProperty("sections").GetArrayLength());
        Assert.All(concept.GetProperty("sections").EnumerateArray().Select((s, i) => (s, i)),
            e => Assert.Equal(e.i, e.s.GetProperty("position").GetInt32()));
        Assert.Equal(HttpStatusCode.BadRequest, (await app.Client.GetAsync($"/api/journeys/{id}/export?for=friends")).StatusCode);

        // It imports as any export does.
        Assert.Equal(HttpStatusCode.OK, (await app.Client.PostAsync("/api/journeys/import", new ByteArrayContent(bytes))).StatusCode);
    }

    [Fact]
    public async Task An_import_reports_every_problem_with_where_it_is()
    {
        var app = await StartAsync();
        var (id, _) = await StartAndExploreAsync(app.Client, "Lava");
        var file = System.Text.Json.Nodes.JsonNode.Parse((await ExportAsync(app.Client, $"/api/journeys/{id}/export")).Bytes)!;
        var texts = file["concepts"]![0]!["sections"]!.AsArray();
        int cited = texts.Select((t, i) => (t, i)).First(e => e.t!["passages"]!.AsArray().Count > 0).i;
        texts[cited]!["passages"]![0]!["number"] = 0;
        texts[1 - cited]!["text"] = "";
        file["visits"]![0]!["conceptId"] = "c999";

        var refused = await app.Client.PostAsync("/api/journeys/import", new StringContent(file.ToJsonString()));

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var answer = await refused.Content.ReadFromJsonAsync<JsonElement>();
        var problems = answer.GetProperty("problems").EnumerateArray()
            .Select(p => p.GetProperty("path").GetString()).ToList();
        Assert.Equal(
            [.. new[] { $"$.concepts[0].sections[{cited}].passages[0]", $"$.concepts[0].sections[{1 - cited}]" }.Order(StringComparer.Ordinal), "$.visits[0]"],
            problems);
        Assert.Equal(answer.GetProperty("problems")[0].GetProperty("message").GetString(), answer.GetProperty("message").GetString());
    }

    [Theory]
    [InlineData("?personalText=false")]
    [InlineData("?for=repository")]
    public async Task An_export_that_leaves_out_all_of_a_Concepts_text_has_it_unexplored_and_imports(string query)
    {
        var app = await StartAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava");
        foreach (var section in await SectionsAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/sections"))
        {
            await VisibilityAsync(app.Client, $"/api/journeys/{id}/sections/{section.GetProperty("id").GetInt32()}/visibility", "personal");
        }

        var (_, bytes, file) = await ExportAsync(app.Client, $"/api/journeys/{id}/export{query}");

        var concept = file.GetProperty("concepts")[0];
        Assert.Equal(("Unexplored", JsonValueKind.Null, 0),
            (concept.GetProperty("status").GetString(), concept.GetProperty("exploredAt").ValueKind, concept.GetProperty("sections").GetArrayLength()));
        Assert.Equal(HttpStatusCode.OK, (await app.Client.PostAsync("/api/journeys/import", new ByteArrayContent(bytes))).StatusCode);
    }

    [Fact]
    public void An_import_keeps_an_agents_name_as_its_token_was_named()
    {
        var journey = KnowledgeJourney.Start("Lava", People.Owner, DateTime.UtcNow);
        journey.AddSection(journey.Root, "Lava is molten rock.", "claude-opus", DateTime.UtcNow, agent: new AgentWriter("claude.ai/code", null, null));

        var (imported, _) = JourneyImport.Build(
            JourneyImport.Read(JourneyExport.Of(journey, DateTime.UtcNow).ToJson()), People.Owner, DateTime.UtcNow, [WikipediaSource.Id]);

        Assert.Equal("claude.ai/code", Assert.Single(imported.Root.Sections).Agent!.Name);
    }

    [Fact]
    public void Passages_are_the_same_when_their_text_is_and_they_are_of_one_item()
    {
        static Passage Of(string source, string title, string? key = null, string text = "It cools.") =>
            new(1, title, null, text, null, DateTime.UnixEpoch) { SourceId = source, ItemKey = key };

        Assert.True(Of("wikipedia", "Lava").IsSame(Of("wikipedia", "Lava")));
        // Wikipedia's Passages have no key, so their article's title says which item it is.
        Assert.False(Of("wikipedia", "Lava").IsSame(Of("wikipedia", "Basalt")));
        Assert.False(Of("wikipedia", "Lava").IsSame(Of("wikipedia", "Lava", text: "It flows.")));
        // An item with a key is that item whatever it is called now.
        Assert.True(Of("zotero", "Lava", "K1").IsSame(Of("zotero", "Lava, second edition", "K1")));
        Assert.False(Of("zotero", "Lava", "K1").IsSame(Of("zotero", "Lava", "K2")));
    }

    [Fact]
    public void An_import_keeps_visibility_and_the_agent_but_not_who_the_agent_wrote_for()
    {
        var journey = KnowledgeJourney.Start("Lava", People.Owner, DateTime.UtcNow);
        journey.AddSection(journey.Root, "Lava is molten rock.", "claude-opus", DateTime.UtcNow,
            cited: [new Passage(1, "Lava", null, "Molten rock.", null, DateTime.UtcNow) { SourceId = WikipediaSource.Id, Visibility = Visibility.Personal }],
            agent: new AgentWriter("Claude Code", Guid.NewGuid(), "Ada"), visibility: Visibility.Personal);
        var file = JourneyExport.Of(journey, DateTime.UtcNow);

        var (imported, _) = JourneyImport.Build(JourneyImport.Read(file.ToJson()), People.Owner, DateTime.UtcNow, [WikipediaSource.Id]);

        var section = Assert.Single(imported.Root.Sections);
        Assert.Equal(Visibility.Personal, section.Visibility);
        Assert.Equal(Visibility.Personal, Assert.Single(section.Passages).Visibility);
        Assert.Equal(new AgentWriter("Claude Code", null, "Ada"), section.Agent);
    }

    private async Task<RunningApp> StartAsync(params string[] settings)
    {
        var app = await RunningApp.StartAsync(settings);
        apps.Add(app);
        return app;
    }

    private static async Task<(string Id, string Root)> StartAndExploreAsync(HttpClient client, string concept)
    {
        var started = await PostAsync(client, "/api/journeys", new { concept, useWikipedia = true });
        string id = started.GetProperty("id").GetString()!, root = started.GetProperty("rootId").GetString()!;
        await ExploreAsync(client, id, root);
        await ExploreAsync(client, id, root, "tellMeMore");
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync($"/api/journeys/{id}/last-read", new { conceptId = root })).StatusCode);
        return (id, root);
    }

    private static async Task ExploreAsync(HttpClient client, string id, string concept, string ask = "explore")
    {
        var response = await client.PostAsync($"/api/journeys/{id}/concepts/{concept}/{ask}", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("\"type\":\"done\"", await response.Content.ReadAsStringAsync());
    }

    private static async Task<List<JsonElement>> SectionsAsync(HttpClient client, string address) =>
        [.. (await client.GetFromJsonAsync<JsonElement>(address)).EnumerateArray()];

    private static async Task<HttpStatusCode> VisibilityAsync(HttpClient client, string address, string visibility) =>
        (await client.PutAsJsonAsync(address, new { visibility })).StatusCode;

    private static async Task<JsonElement> PutAsync(HttpClient client, string address)
    {
        var response = await client.PutAsync(address, null);
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<JsonElement> PostAsync(HttpClient client, string address, object? body)
    {
        var response = await client.PostAsJsonAsync(address, body);
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<(string? Name, byte[] Bytes, JsonElement Json)> ExportAsync(HttpClient client, string address)
    {
        var response = await client.GetAsync(address);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        byte[] bytes = await response.Content.ReadAsByteArrayAsync();
        return (response.Content.Headers.ContentDisposition?.FileNameStar, bytes, JsonSerializer.Deserialize<JsonElement>(bytes));
    }

    private static async Task<HttpResponseMessage> GetWithTagAsync(HttpClient client, string address, string ifNoneMatch)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Headers.TryAddWithoutValidation("If-None-Match", ifNoneMatch);
        return await client.SendAsync(request);
    }
}
