using System.Net;
using System.Text.Json;

namespace Lapillos.Tests;

/// <summary>Archiving a journey through the api: it leaves the library's main list, and comes back as it was.</summary>
public sealed class ArchivingTests : IAsyncDisposable
{
    private RunningApp? app;

    public async ValueTask DisposeAsync()
    {
        if (app is not null)
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task An_archived_journey_is_listed_apart_and_still_opens()
    {
        app = await RunningApp.StartAsync();
        var client = app.Client;
        string lava = await StartAsync(client, "Lava");
        string ice = await StartAsync(client, "Ice");

        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync($"/api/journeys/{lava}/archived", new { archived = true })).StatusCode);

        var main = await client.GetFromJsonAsync<JsonElement>("/api/journeys");
        var archived = await client.GetFromJsonAsync<JsonElement>("/api/journeys?archived=true");
        Assert.Equal([ice], main.GetProperty("journeys").EnumerateArray().Select(j => j.GetProperty("id").GetString()));
        Assert.Equal(1, main.GetProperty("archived").GetInt32());
        var shown = Assert.Single(archived.GetProperty("journeys").EnumerateArray());
        Assert.Equal(lava, shown.GetProperty("id").GetString());
        Assert.NotEqual(JsonValueKind.Null, shown.GetProperty("archivedAt").ValueKind);

        var opened = await client.GetFromJsonAsync<JsonElement>($"/api/journeys/{lava}");
        Assert.NotEqual(JsonValueKind.Null, opened.GetProperty("archivedAt").ValueKind);

        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync($"/api/journeys/{lava}/archived", new { archived = false })).StatusCode);
        main = await client.GetFromJsonAsync<JsonElement>("/api/journeys");
        Assert.Equal(2, main.GetProperty("journeys").GetArrayLength());
        Assert.Equal(0, main.GetProperty("archived").GetInt32());
        opened = await client.GetFromJsonAsync<JsonElement>($"/api/journeys/{lava}");
        Assert.Equal(JsonValueKind.Null, opened.GetProperty("archivedAt").ValueKind);
    }

    [Fact]
    public async Task Archiving_needs_a_yes_or_a_no()
    {
        app = await RunningApp.StartAsync();
        string lava = await StartAsync(app.Client, "Lava");

        var response = await app.Client.PutAsJsonAsync($"/api/journeys/{lava}/archived", new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("archivedInvalid", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.NotFound,
            (await app.Client.PutAsJsonAsync($"/api/journeys/{Guid.NewGuid()}/archived", new { archived = true })).StatusCode);
    }

    private static async Task<string> StartAsync(HttpClient client, string concept)
    {
        var response = await client.PostAsJsonAsync("/api/journeys", new { concept });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
    }
}
