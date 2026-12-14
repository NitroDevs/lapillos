using System.Net;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Lapillos.Tests;

/// <summary>Deleting one Concept, which takes its whole branch with it.</summary>
public sealed class DeletingConceptsTests : IAsyncDisposable
{
    private static readonly DateTime Now = new(2026, 12, 14, 9, 0, 0, DateTimeKind.Utc);
    private RunningApp? app;

    public async ValueTask DisposeAsync()
    {
        if (app is not null)
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_Concept_goes_with_everything_that_grows_from_it_and_the_reader_moves_up()
    {
        app = await RunningApp.StartAsync();
        var client = app.Client;
        var (id, root) = await StartAsync(client, "Lava");
        await ExploreAsync(client, id, root);
        string obsidian = IdOf(await MapAsync(client, id), "Obsidian");
        string pumice = IdOf(await MapAsync(client, id), "Pumice");
        await ExploreAsync(client, id, obsidian);
        var map = await MapAsync(client, id);
        string deeper = map.GetProperty("concepts").EnumerateArray()
            .First(c => c.GetProperty("parentId").GetString() == obsidian).GetProperty("id").GetString()!;
        await ExploreAsync(client, id, deeper);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync($"/api/journeys/{id}/last-read", new { conceptId = deeper })).StatusCode);
        var branch = Branch(await MapAsync(client, id), obsidian);
        Assert.Contains(deeper, branch);

        var response = await client.DeleteAsync($"/api/journeys/{id}/concepts/{obsidian}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var deleted = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(obsidian, deleted.GetProperty("deleted")[0].GetString());
        Assert.Equal(branch.Order(), deleted.GetProperty("deleted").EnumerateArray().Select(d => d.GetString()!).Order());
        Assert.Equal(root, deleted.GetProperty("openId").GetString());
        map = await MapAsync(client, id);
        var left = map.GetProperty("concepts").EnumerateArray().Select(c => c.GetProperty("id").GetString()).ToList();
        Assert.DoesNotContain(left, l => branch.Contains(l!));
        Assert.Contains(pumice, left);
        Assert.Equal(root, map.GetProperty("lastReadId").GetString());
        var found = await client.GetFromJsonAsync<JsonElement>("/api/search?q=obsidian");
        Assert.DoesNotContain(found.EnumerateArray(), r => r.GetProperty("conceptId").GetString() == obsidian);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/journeys/{id}/concepts/{obsidian}")).StatusCode);
    }

    [Fact]
    public async Task The_starting_Concept_stays_and_an_unknown_one_is_not_found()
    {
        app = await RunningApp.StartAsync();
        var (id, root) = await StartAsync(app.Client, "Lava");

        var refused = await app.Client.DeleteAsync($"/api/journeys/{id}/concepts/{root}");

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("conceptIsRoot", (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.DeleteAsync($"/api/journeys/{id}/concepts/c0")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.DeleteAsync($"/api/journeys/{Guid.NewGuid()}/concepts/{root}")).StatusCode);
    }

    [Fact]
    public async Task Cross_links_highlights_and_topics_into_the_branch_go_and_the_rest_stays()
    {
        app = await RunningApp.StartAsync();
        var journey = KnowledgeJourney.Start("Lava", People.Owner, Now);
        journey.AddSection(journey.Root, "About lava.", "fake", Now);
        journey.Connect(journey.Root, "Lava.", [], [new("Obsidian", "w"), new("Pumice", "w")], Now);
        var obsidian = journey.Concepts.Single(c => c.Name == "Obsidian");
        var pumice = journey.Concepts.Single(c => c.Name == "Pumice");
        journey.AddSection(obsidian, "About obsidian.", "fake", Now);
        journey.Connect(obsidian, "Obsidian.", [], [new("Glass", "w")], Now);
        var glassTopic = journey.Concepts.Single(c => c.Name == "Glass");
        journey.AddSection(glassTopic, "About glass.", "fake", Now);
        journey.AddSection(pumice, "About pumice and glass.", "fake", Now);
        journey.Connect(pumice, "Pumice.", [new("Pumice", "is like", "Obsidian")], [], Now);
        var section = pumice.Sections[0];
        var glass = journey.MakeTopic(pumice, section, "glass", 16, new("Glass", "w"), Now);
        var rootSection = journey.Root.Sections[0];
        journey.MakeTopic(journey.Root, rootSection, new("Obsidian", "w"), Now);
        Assert.Equal((glassTopic, obsidian), (glass, glass.Parent));
        Assert.Equal(2, journey.CrossLinks.Count);
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            db.Add(journey);
            await db.SaveChangesAsync();
        }

        var writer = app.Services.GetRequiredService<JourneyWriter>();
        var deletion = await writer.DeleteConceptAsync(journey.Id, People.Owner, obsidian.Id);

        Assert.Equal(JourneyWriter.ConceptDeleted.Done, deletion.Result);
        Assert.Equal([obsidian.Id, glass.Id], deletion.Deleted);
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var kept = await db.Journeys.Include(j => j.Concepts).ThenInclude(c => c.Sections).ThenInclude(s => s.Highlights)
                .Include(j => j.CrossLinks).SingleAsync(j => j.Id == journey.Id);
            Assert.Equal(["Lava", "Pumice"], kept.Concepts.Select(c => c.Name).Order());
            Assert.Empty(kept.CrossLinks);
            var pumiceText = Assert.Single(kept.Concepts.Single(c => c.Name == "Pumice").Sections);
            Assert.Equal("About pumice and glass.", pumiceText.Text);
            Assert.Empty(pumiceText.Highlights);
            Assert.Null(Assert.Single(kept.Root.Sections).Topic);
        }
    }

    [Fact]
    public async Task Only_the_owner_deletes_a_Concept()
    {
        app = await RunningApp.StartAsync();
        var journey = KnowledgeJourney.Start("Lava", People.Owner, Now);
        journey.Connect(journey.Root, "Lava.", [], [new("Obsidian", "w")], Now);
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            db.Add(journey);
            await db.SaveChangesAsync();
        }

        var writer = app.Services.GetRequiredService<JourneyWriter>();
        var deletion = await writer.DeleteConceptAsync(journey.Id, Guid.NewGuid(), journey.Concepts.Single(c => c.Name == "Obsidian").Id);

        Assert.Equal(JourneyWriter.ConceptDeleted.NotFound, deletion.Result);
    }

    private static List<string> Branch(JsonElement map, string top)
    {
        var concepts = map.GetProperty("concepts").EnumerateArray()
            .Select(c => (Id: c.GetProperty("id").GetString()!, Parent: c.GetProperty("parentId").GetString())).ToList();
        List<string> branch = [top];
        for (int i = 0; i < branch.Count; i++)
        {
            branch.AddRange(concepts.Where(c => c.Parent == branch[i]).Select(c => c.Id));
        }

        return branch;
    }

    private static string IdOf(JsonElement map, string name) => map.GetProperty("concepts").EnumerateArray()
        .Single(c => c.GetProperty("name").GetString() == name).GetProperty("id").GetString()!;

    private static Task<JsonElement> MapAsync(HttpClient client, string id) => client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}");

    private static async Task<(string Id, string Root)> StartAsync(HttpClient client, string concept)
    {
        var response = await client.PostAsJsonAsync("/api/journeys", new { concept });
        var journey = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (journey.GetProperty("id").GetString()!, journey.GetProperty("rootId").GetString()!);
    }

    private static async Task ExploreAsync(HttpClient client, string id, string concept)
    {
        var response = await client.PostAsync($"/api/journeys/{id}/concepts/{concept}/explore", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("\"type\":\"done\"", await response.Content.ReadAsStringAsync());
    }
}
