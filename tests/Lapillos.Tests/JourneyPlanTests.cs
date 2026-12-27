using System.Net;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Lapillos.Tests;

public class JourneyPlanTests
{
    private static readonly PlanRequest Request = new("Elements", "Compare elements by family");
    private static readonly ProposedMap Map = new("Collection", "By family", "Compare properties.", "Use examples.", 1,
        ["Lithium", "Sodium"], [new("Alkali metals", "Elements", "What do they share?"), new("Lithium", "Alkali metals", "Why so light?")], []);

    [Fact]
    public void Checks_the_inventory_and_counts_groups_and_root_against_limits()
    {
        var checkedMap = JourneyPlans.Check(Request with { MaxConcepts = 2, MaxDepth = 1, MaxCrossLinks = 0 }, Map);
        Assert.NotNull(checkedMap);
        Assert.Equal(2, checkedMap.Depth);
        Assert.Equal(1, checkedMap.Width);
        Assert.Equal("Sodium", Assert.Single(checkedMap.Missing));
        Assert.Equal(3, checkedMap.Conflicts.Length);
    }

    [Fact]
    public void Rejects_broken_trees_duplicates_and_bad_map_text()
    {
        Assert.Null(JourneyPlans.Check(Request, Map with { Inventory = ["Lithium", "lithium"] }));
        Assert.Null(JourneyPlans.Check(Request, Map with { Concepts = [new("A", "B", "Why?"), new("B", "A", "Why?")] }));
        Assert.Null(JourneyPlans.Check(Request, Map with { Concepts = [new("elements", "Elements", "Why?")] }));
        Assert.Null(JourneyPlans.Check(Request, Map with { Concepts = [new("A", "Elements", new string('a', 81))] }));
        Assert.Null(JourneyPlans.Check(Request with { Approach = "Sequence" }, Map));
    }

    [Fact]
    public async Task Planning_records_usage_without_creating_a_journey_and_observes_the_writing_limit()
    {
        await using var app = await RunningApp.StartAsync("--WritingLimit:PerHour", "1");
        const string path = "/api/journeys/plan";
        var response = await app.Client.PostAsJsonAsync(path, new { concept = "Glass", goal = "Compare uses", maxWidth = 1 });
        response.EnsureSuccessStatusCode();
        var preview = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("preview");
        Assert.Equal(2, preview.GetProperty("width").GetInt32());
        Assert.Equal(1, preview.GetProperty("conflicts").GetArrayLength());
        Assert.Equal(HttpStatusCode.TooManyRequests, (await app.Client.PostAsJsonAsync(path, Request)).StatusCode);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        Assert.False(await db.Journeys.AnyAsync());
        var call = await db.ModelCalls.SingleAsync();
        Assert.NotNull(call.PersonId);
        Assert.Null(call.JourneyId);
    }

    [Fact]
    public async Task Invalid_scope_does_not_reach_the_model()
    {
        await using var app = await RunningApp.StartAsync();
        foreach (var invalid in new[] { Request with { Goal = "" }, Request with { MaxWidth = 0 }, Request with { MaxDepth = -1 } })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await app.Client.PostAsJsonAsync("/api/journeys/plan", invalid)).StatusCode);
        }
        using var scope = app.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<LapillosDb>().ModelCalls.AnyAsync());
    }
}
