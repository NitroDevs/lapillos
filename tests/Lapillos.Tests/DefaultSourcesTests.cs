using System.Net;
using System.Text.Json;

namespace Lapillos.Tests;

/// <summary>The reader's default Sources: what the start page ticks, and what a journey that names none starts with.</summary>
public class DefaultSourcesTests
{
    [Fact]
    public async Task There_are_none_until_the_reader_chooses()
    {
        await using var app = await RunningApp.StartAsync();

        var sources = await app.Client.GetFromJsonAsync<JsonElement>("/api/sources");

        Assert.Equal(JsonValueKind.Null, sources.GetProperty("defaults").ValueKind);
        var journey = await StartAsync(app, new { concept = "Lava" });
        Assert.Empty(SourcesOf(journey));
    }

    [Fact]
    public async Task A_journey_that_names_no_sources_copies_the_defaults_when_it_starts()
    {
        await using var app = await RunningApp.StartAsync("--Sources:KenticoDocs:Scripted", "true");

        var saved = await app.Client.PutAsJsonAsync("/api/me/default-sources", new { sources = new[] { "kentico-docs", "wikipedia", "kentico-docs" } });

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(["kentico-docs", "wikipedia"], Defaults(await saved.Content.ReadFromJsonAsync<JsonElement>()));
        Assert.Equal(["kentico-docs", "wikipedia"], Defaults(await app.Client.GetFromJsonAsync<JsonElement>("/api/sources")));

        var withDefaults = await StartAsync(app, new { concept = "Lava" });
        var named = await StartAsync(app, new { concept = "Basalt", sources = new[] { "wikipedia" } });
        var none = await StartAsync(app, new { concept = "Pumice", sources = Array.Empty<string>() });
        var wikipedia = await StartAsync(app, new { concept = "Obsidian", useWikipedia = true });
        Assert.Equal(["kentico-docs", "wikipedia"], SourcesOf(withDefaults));
        Assert.Equal(["wikipedia"], SourcesOf(named));
        Assert.Empty(SourcesOf(none));
        Assert.Equal(["wikipedia"], SourcesOf(wikipedia));

        // Changing them later leaves a journey as it started.
        await app.Client.PutAsJsonAsync("/api/me/default-sources", new { sources = Array.Empty<string>() });
        var again = await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{withDefaults.GetProperty("id").GetString()}");
        Assert.Equal(["kentico-docs", "wikipedia"], SourcesOf(again));
        Assert.Empty(Defaults(await app.Client.GetFromJsonAsync<JsonElement>("/api/sources")));
    }

    [Fact]
    public async Task A_source_the_server_doesnt_have_is_left_out_and_one_it_doesnt_know_is_refused()
    {
        await using var app = await RunningApp.StartAsync();

        var off = await app.Client.PutAsJsonAsync("/api/me/default-sources", new { sources = new[] { "kentico-docs", "wikipedia" } });
        var unknown = await app.Client.PutAsJsonAsync("/api/me/default-sources", new { sources = new[] { "someday" } });
        var missing = await app.Client.PutAsJsonAsync("/api/me/default-sources", new { });
        var tooMany = await app.Client.PutAsJsonAsync("/api/me/default-sources", new { sources = Enumerable.Repeat("wikipedia", 21) });

        Assert.Equal(["wikipedia"], Defaults(await off.Content.ReadFromJsonAsync<JsonElement>()));
        Assert.Equal(
            [HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest],
            [unknown.StatusCode, missing.StatusCode, tooMany.StatusCode]);
    }

    [Fact]
    public async Task A_default_source_switched_off_since_is_skipped()
    {
        string database = Path.Combine(Path.GetTempPath(), $"lapillos-{Guid.NewGuid()}.db");
        await using (var on = await RunningApp.StartAsync("--Database:Path", database, "--Sources:KenticoDocs:Scripted", "true"))
        {
            await on.Client.PutAsJsonAsync("/api/me/default-sources", new { sources = new[] { "kentico-docs", "wikipedia" } });
        }

        try
        {
            await using var off = await RunningApp.StartAsync("--Database:Path", database);

            Assert.Equal(["wikipedia"], Defaults(await off.Client.GetFromJsonAsync<JsonElement>("/api/sources")));
            Assert.Equal(["wikipedia"], SourcesOf(await StartAsync(off, new { concept = "Lava" })));
        }
        finally
        {
            foreach (string file in new[] { database, database + "-wal", database + "-shm" })
            {
                File.Delete(file);
            }
        }
    }

    private static async Task<JsonElement> StartAsync(RunningApp app, object request)
    {
        var response = await app.Client.PostAsJsonAsync("/api/journeys", request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static string[] SourcesOf(JsonElement journey) => [.. journey.GetProperty("sources").EnumerateArray().Select(s => s.GetString()!)];

    private static string[] Defaults(JsonElement json) => [.. json.GetProperty("defaults").EnumerateArray().Select(s => s.GetString()!)];
}
