using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Lapillos;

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

        var sources = await app.Client.GetStringAsync("/api/sources");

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
        var settings = name == "--Zotero:Library" && value == "my-name"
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

        var stream = await (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null)).Content.ReadAsStringAsync();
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
        Assert.Equal(("Zotero", "SCRIPTED"), (exported.GetProperty("source").GetString(), exported.GetProperty("itemKey").GetString()));
        Assert.True(export.GetProperty("journey").GetProperty("useZotero").GetBoolean());
    }

    [Fact]
    public async Task Both_sources_number_wikipedias_passages_first()
    {
        await using var app = await RunningApp.StartAsync("--Zotero:Scripted", "true");
        var journey = await StartAsync(app, useZotero: true, useWikipedia: true);
        var (id, root) = (journey.GetProperty("id").GetString(), journey.GetProperty("rootId").GetString());

        var stream = await (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null)).Content.ReadAsStringAsync();

        // The scripted model cites [1] only, which is Wikipedia's.
        Assert.Contains("\"wikipedia\":\"Cited\"", stream);
        Assert.Contains("\"zotero\":\"NothingSuitable\"", stream);
    }

    private static async Task<JsonElement> StartAsync(RunningApp app, bool useZotero, bool useWikipedia = false)
    {
        var response = await app.Client.PostAsJsonAsync("/api/journeys", new { concept = "Lava", useWikipedia, useZotero });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
