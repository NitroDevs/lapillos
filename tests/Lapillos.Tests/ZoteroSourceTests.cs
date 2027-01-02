using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Lapillos.Tests;

/// <summary>The Zotero source through the running server, with the scripted library.</summary>
public class ZoteroSourceTests
{
    [Fact]
    public async Task Without_settings_only_wikipedia_is_offered_and_a_journey_cant_choose_zotero()
    {
        await using var app = await RunningApp.StartAsync();

        var sources = await app.Client.GetFromJsonAsync<JsonElement>("/api/sources");
        var journey = await StartAsync(app, useZotero: true);

        Assert.Equal((true, false), (sources.GetProperty("wikipedia").GetBoolean(), sources.GetProperty("zotero").GetBoolean()));
        Assert.False(journey.GetProperty("useZotero").GetBoolean());
    }

    [Fact]
    public async Task With_a_library_and_key_zotero_is_offered_and_the_key_is_never_shown()
    {
        await using var app = await RunningApp.StartAsync("--Zotero:Library", "users/1234567", "--Zotero:ApiKey", "secret-key-123");

        string sources = await app.Client.GetStringAsync("/api/sources");

        Assert.Contains("\"zotero\":true", sources);
        Assert.DoesNotContain("secret-key-123", sources);
        Assert.DoesNotContain("1234567", sources);
    }

    [Theory]
    [InlineData("--Zotero:ApiKey", "k")]
    [InlineData("--Zotero:Library", "users/1")]
    [InlineData("--Zotero:Library", "my-name")]
    public async Task Half_set_settings_stop_the_server_from_starting(string name, string value)
    {
        string[] settings = name == "--Zotero:Library" && value == "my-name"
            ? new[] { name, value, "--Zotero:ApiKey", "k" }
            : [name, value];

        await Assert.ThrowsAsync<SettingsException>(() => RunningApp.StartAsync(settings));
    }

    [Fact]
    public async Task Cited_passages_from_the_library_are_kept_with_their_reference_and_no_links()
    {
        await using var app = await RunningApp.StartAsync("--Zotero:Scripted", "true");
        var journey = await StartAsync(app, useZotero: true);
        var (id, root) = (journey.GetProperty("id").GetString(), journey.GetProperty("rootId").GetString());
        Assert.True(journey.GetProperty("useZotero").GetBoolean());

        string stream = await (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null)).Content.ReadAsStringAsync();
        var sections = await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/concepts/{root}/sections");

        Assert.Contains("\"zotero\":\"Cited\"", stream);
        var section = sections[0];
        Assert.Equal(("Off", "Cited"), (section.GetProperty("wikipedia").GetString(), section.GetProperty("zotero").GetString()));
        var passage = Assert.Single(section.GetProperty("passages").EnumerateArray());
        Assert.Equal(
            ("Zotero", "Scripted, 2026", "scripted2026", "Abstract"),
            (passage.GetProperty("source").GetString(), passage.GetProperty("reference").GetString(),
                passage.GetProperty("citationKey").GetString(), passage.GetProperty("heading").GetString()));
        Assert.Equal(JsonValueKind.Null, passage.GetProperty("articleUrl").ValueKind);
        Assert.Equal(JsonValueKind.Null, passage.GetProperty("licence").ValueKind);

        var export = await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/export");
        var exported = export.GetProperty("concepts")[0].GetProperty("sections")[0].GetProperty("passages")[0];
        Assert.Equal(("zotero", "SCRIPTED"), (exported.GetProperty("source").GetString(), exported.GetProperty("itemKey").GetString()));
        Assert.True(export.GetProperty("journey").GetProperty("useZotero").GetBoolean());

        using var markdown = await app.Client.GetAsync($"/api/journeys/{id}/export?for=markdown");
        Assert.Equal("text/markdown", markdown.Content.Headers.ContentType?.MediaType);
        Assert.EndsWith(".md", markdown.Content.Headers.ContentDisposition?.FileNameStar);
        Assert.Contains("[@scripted2026]", await markdown.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Both_sources_number_wikipedias_passages_first()
    {
        await using var app = await RunningApp.StartAsync("--Zotero:Scripted", "true");
        var journey = await StartAsync(app, useZotero: true, useWikipedia: true);
        var (id, root) = (journey.GetProperty("id").GetString(), journey.GetProperty("rootId").GetString());

        string stream = await (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null)).Content.ReadAsStringAsync();

        // The scripted model cites [1] only, which is Wikipedia's.
        Assert.Contains("\"wikipedia\":\"Cited\"", stream);
        Assert.Contains("\"zotero\":\"NothingSuitable\"", stream);
    }

    [Fact]
    public async Task A_file_an_earlier_release_wrote_without_the_librarys_text_still_imports()
    {
        await using var app = await RunningApp.StartAsync("--Zotero:Scripted", "true");
        string library = await WrittenAsync(app, "zotero");
        var file = JsonNode.Parse(await app.Client.GetStringAsync($"/api/journeys/{library}/export"))!;
        var passage = Assert.Single(Passages(file.Deserialize<JsonElement>()));
        Assert.Equal(("zotero", false), (passage.GetProperty("source").GetString(), passage.GetProperty("textKeptBack").GetBoolean()));
        Assert.NotEqual("", passage.GetProperty("text").GetString());
        var left = file["concepts"]!.AsArray().SelectMany(c => c!["sections"]!.AsArray()).SelectMany(s => s!["passages"]!.AsArray()).Single()!;
        left["text"] = "";
        left["textKeptBack"] = true;

        var imported = await app.Client.PostAsync("/api/journeys/import", new StringContent(file.ToJsonString()));

        Assert.True(imported.IsSuccessStatusCode, await imported.Content.ReadAsStringAsync());
        string copy = (await imported.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        // What it is and who wrote it are there, and the next file says again that its words aren't.
        var kept = Assert.Single(Passages(await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{copy}/export")));
        Assert.Equal(
            ("", true, "Scripted, 2026", "scripted2026", passage.GetProperty("title").GetString()),
            (kept.GetProperty("text").GetString(), kept.GetProperty("textKeptBack").GetBoolean(),
                kept.GetProperty("byline").GetString(), kept.GetProperty("handle").GetString(), kept.GetProperty("title").GetString()));

        static List<JsonElement> Passages(JsonElement export) =>
        [
            .. export.GetProperty("concepts").EnumerateArray()
                .SelectMany(c => c.GetProperty("sections").EnumerateArray())
                .SelectMany(s => s.GetProperty("passages").EnumerateArray()),
        ];
    }

    /// <summary>A journey on Lava that writes from one Source, explored once. The scripted model cites [1].</summary>
    private static async Task<string> WrittenAsync(RunningApp app, string source)
    {
        var response = await app.Client.PostAsJsonAsync("/api/journeys", new { concept = "Lava", sources = new[] { source } });
        var journey = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal([source], journey.GetProperty("sources").EnumerateArray().Select(s => s.GetString()));
        var (id, root) = (journey.GetProperty("id").GetString()!, journey.GetProperty("rootId").GetString());
        await (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null)).Content.ReadAsStringAsync();
        return id;
    }

    private static async Task<JsonElement> StartAsync(RunningApp app, bool useZotero, bool useWikipedia = false)
    {
        var response = await app.Client.PostAsJsonAsync("/api/journeys", new { concept = "Lava", useWikipedia, useZotero });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
