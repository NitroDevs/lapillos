using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lapillos.Tests;

/// <summary>
/// A journey is read whole by everyone who may open it (ADR 0045), also one from a file that still marks parts personal.
/// Its map answers 304 while nothing changed, and an export for a repository leaves out the reader.
/// </summary>
public sealed class WholeJourneyTests : IAsyncDisposable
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
    public async Task Parts_an_older_file_marks_personal_are_shown_like_any_other_and_counted_for_whoever_imports_it()
    {
        var app = await StartAsync();
        var (id, _) = await StartAndExploreAsync(app.Client, "Lava");
        var file = JsonNode.Parse((await ExportAsync(app.Client, $"/api/journeys/{id}/export")).Bytes)!;
        Assert.DoesNotContain("visibility", file.ToJsonString(), StringComparison.OrdinalIgnoreCase);
        var sections = file["concepts"]![0]!["sections"]!.AsArray();
        foreach (var section in sections)
        {
            section!["visibility"] = "personal";
            foreach (var passage in section["passages"]!.AsArray())
            {
                passage!["visibility"] = "public";
            }
        }

        // A file that says it is of this version, which marks nothing, was written by somebody who believes that it hides.
        var refused = await app.Client.PostAsync("/api/journeys/import", new StringContent(file.ToJsonString()));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        string why = (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString()!;
        Assert.Contains("it can't be personal", why);
        Assert.EndsWith("The problem is at $.concepts[0].sections[0].visibility.", why);

        // Every mark is listed, in a part that is marked itself too, but never more than a reader could go through.
        var all = JsonNode.Parse(file.ToJsonString())!;
        all["concepts"]![0]!["sections"]![0]!["passages"]![0]!["visibility"] = "personal";
        all["concepts"]![0]!["events"] = new JsonArray([.. Enumerable.Range(1, 200).Select(day => new JsonObject
        {
            ["name"] = $"Day {day}", ["date"] = "1998", ["writtenAt"] = DateTime.UtcNow, ["quote"] = null, ["visibility"] = "personal",
        })]);
        var problems = Assert.Throws<ImportException>(() => JourneyImport.Read(Encoding.UTF8.GetBytes(all.ToJsonString()))).Problems;
        Assert.Equal(["$.concepts[0].sections[0].visibility", "$.concepts[0].sections[0].passages[0].visibility"], problems.Take(2).Select(p => p.Path));
        Assert.Equal(100, problems.Count);

        file["version"] = 47;
        var made = await app.Client.PostAsync("/api/journeys/import", new StringContent(file.ToJsonString()));

        Assert.True(made.IsSuccessStatusCode, await made.Content.ReadAsStringAsync());
        var journey = await made.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(sections.Count, journey.GetProperty("partsOncePersonal").GetInt32());
        string copy = journey.GetProperty("id").GetString()!, start = journey.GetProperty("rootId").GetString()!;
        var on = await PutAsync(app.Client, $"/api/journeys/{copy}/public");
        Assert.False(on.GetProperty("agentText").GetBoolean());
        string token = on.GetProperty("link").GetString()!.Split('/')[^1];
        var own = await SectionsAsync(app.Client, $"/api/journeys/{copy}/concepts/{start}/sections");
        using var visitor = new HttpClient { BaseAddress = app.Client.BaseAddress };
        var shown = await SectionsAsync(visitor, $"/api/public/{token}/concepts/{start}/sections");
        Assert.Equal(sections.Count, shown.Count);
        Assert.Equal(own.Select(s => s.GetProperty("text").GetString()), shown.Select(s => s.GetProperty("text").GetString()));
        Assert.Equal(own.Select(Quotes), shown.Select(Quotes));
        // Nothing is said of it afterwards, in the journey or in its next file.
        Assert.DoesNotContain("ersonal", (await app.Client.GetStringAsync($"/api/journeys/{copy}")).Replace("partsOncePersonal", "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotContain("visibility", Encoding.UTF8.GetString((await ExportAsync(app.Client, $"/api/journeys/{copy}/export")).Bytes), StringComparison.OrdinalIgnoreCase);

        static string Quotes(JsonElement section) => string.Concat(section.GetProperty("passages").EnumerateArray().Select(p => p.GetProperty("text").GetString()));
    }

    [Fact]
    public async Task Everyone_who_may_open_a_journey_is_told_whether_it_is_public_and_only_its_owner_exports_it()
    {
        var logs = new LogRecorder();
        var app = await RunningApp.StartAsync(s => s.AddSingleton<ILoggerProvider>(logs), "--SignIn:Mode", "Links", "--SignIn:PublicUrl", "http://127.0.0.1");
        apps.Add(app);
        await PostAsync(app.Client, "/api/invites/accept", new { token = logs.Newest("SetupLink")!.Split('#')[1], name = "Ada", email = "ada@example.com" });
        var made = await PostAsync(app.Client, "/api/admin/invites", new { role = "reader" });
        using var grace = new HttpClient { BaseAddress = app.Client.BaseAddress };
        grace.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        await PostAsync(grace, "/api/invites/accept", new { token = made.GetProperty("link").GetString()!.Split('#')[1], name = "Grace", email = "grace@example.com" });
        var (id, _) = await StartAndExploreAsync(app.Client, "Lava");
        foreach (string sharing in new[] { "read", "edit" })
        {
            await app.Client.PutAsJsonAsync($"/api/journeys/{id}/sharing", new { sharing });
            Assert.False((await grace.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}")).GetProperty("public").GetBoolean());
            foreach (string query in new[] { "", "?for=commit" })
            {
                var refused = await grace.GetAsync($"/api/journeys/{id}/export{query}");
                Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
                Assert.Equal("ownerOnly", (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
            }
        }

        await PutAsync(app.Client, $"/api/journeys/{id}/public");

        Assert.True((await grace.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}")).GetProperty("public").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync($"/api/journeys/{id}/export")).StatusCode);
        // A page of an earlier release, still open, asks for a file with nothing personal in it, which there is none of.
        foreach (string former in new[] { "for=repository", "personalText=false" })
        {
            var refused = await app.Client.GetAsync($"/api/journeys/{id}/export?{former}");
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("Reload the page", await refused.Content.ReadAsStringAsync());
        }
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

        await ExploreAsync(app.Client, id, root, "tellMeMore");
        var changed = await GetWithTagAsync(app.Client, $"/api/journeys/{id}", tag);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.NotEqual(tag, changed.Headers.ETag!.Tag);
    }

    [Fact]
    public async Task An_export_for_a_repository_leaves_out_the_reader_and_comes_out_the_same_again()
    {
        var app = await StartAsync("--Reader:Name", "Ada");
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava");
        var sections = await SectionsAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/sections");

        var everything = (await ExportAsync(app.Client, $"/api/journeys/{id}/export")).Json;
        Assert.NotEmpty(everything.GetProperty("visits").EnumerateArray());
        Assert.Equal(sections.Count, everything.GetProperty("concepts")[0].GetProperty("sections").GetArrayLength());

        var (name, bytes, file) = await ExportAsync(app.Client, $"/api/journeys/{id}/export?for=commit");
        byte[] again = (await ExportAsync(app.Client, $"/api/journeys/{id}/export?for=commit")).Bytes;

        Assert.Equal("lava.lapillos.json", name);
        Assert.Equal(bytes, again);
        Assert.Empty(file.GetProperty("visits").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, file.GetProperty("journey").GetProperty("lastReadConceptId").ValueKind);
        var concept = file.GetProperty("concepts")[0];
        Assert.Equal(JsonValueKind.Null, concept.GetProperty("reader").ValueKind);
        Assert.Equal(sections.Count, concept.GetProperty("sections").GetArrayLength());
        Assert.Equal(HttpStatusCode.BadRequest, (await app.Client.GetAsync($"/api/journeys/{id}/export?for=friends")).StatusCode);

        // It imports as any export does.
        Assert.Equal(HttpStatusCode.OK, (await app.Client.PostAsync("/api/journeys/import", new ByteArrayContent(bytes))).StatusCode);
    }

    [Fact]
    public async Task An_import_reports_every_problem_with_where_it_is()
    {
        var app = await StartAsync();
        var (id, _) = await StartAndExploreAsync(app.Client, "Lava");
        var file = JsonNode.Parse((await ExportAsync(app.Client, $"/api/journeys/{id}/export")).Bytes)!;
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
    public void An_import_keeps_the_agent_but_not_who_the_agent_wrote_for()
    {
        var journey = KnowledgeJourney.Start("Lava", People.Owner, DateTime.UtcNow);
        journey.AddSection(journey.Root, "Lava is molten rock.", "claude-opus", DateTime.UtcNow,
            cited: [new Passage(1, "Lava", null, "Molten rock.", null, DateTime.UtcNow) { SourceId = WikipediaSource.Id }],
            agent: new AgentWriter("Claude Code", Guid.NewGuid(), "Ada"));
        var file = JourneyExport.Of(journey, DateTime.UtcNow);

        var (imported, _) = JourneyImport.Build(JourneyImport.Read(file.ToJson()), People.Owner, DateTime.UtcNow, [WikipediaSource.Id]);

        var section = Assert.Single(imported.Root.Sections);
        Assert.Single(section.Passages);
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
