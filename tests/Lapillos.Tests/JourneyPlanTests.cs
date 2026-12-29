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
    public void Names_what_is_wrong_with_a_tree_so_that_the_reader_can_mend_it()
    {
        static string Problem(ProposedMap map) => string.Join('\n', JourneyPlans.Check(Request, map)!.Conflicts);
        Assert.Contains("“lithium” is in the coverage twice", Problem(Map with { Inventory = ["Lithium", "lithium"] }));
        Assert.Contains("“A” hangs from “B”", Problem(Map with { Concepts = [new("A", "B", "Why?"), new("B", "A", "Why?")] }));
        Assert.Contains("“elements” is on the map twice", Problem(Map with { Concepts = [new("elements", "Elements", "Why?")] }));
        Assert.Contains("question of “A”", Problem(Map with { Concepts = [new("A", "Elements", new string('a', 81))] }));
        Assert.Null(JourneyPlans.Check(Request with { Approach = "Sequence" }, Map));
    }

    [Fact]
    public void A_sequence_needs_a_Cross_link_for_each_step_that_no_Connection_shows()
    {
        var map = new ProposedMap("Sequence", "By era", "Why", "Detail", 0, ["First", "Second", "Third"],
            [new("First", "Elements", "?"), new("Second", "First", "?"), new("Third", "Elements", "?")], []);
        var needs = JourneyPlans.Check(Request with { MaxCrossLinks = 0 }, map)!;
        Assert.Equal(1, needs.CrossLinks);
        Assert.Contains("the sequence needs 1", Assert.Single(needs.Conflicts));
        Assert.Empty(JourneyPlans.Check(Request with { MaxCrossLinks = 1 }, map)!.Conflicts);
    }

    [Fact]
    public void Open_limits_are_recommended_and_the_readers_own_are_kept()
    {
        var map = Map with { Limits = new(20, 1, 5, 7, "Room to grow") };
        var settled = JourneyPlans.Settle(Request with { MaxWidth = 2 }, map);
        // The plan is two deep, whatever depth was recommended.
        Assert.Equal((20, 2, 2, 7), (settled.MaxConcepts, settled.MaxDepth, settled.MaxWidth, settled.MaxCrossLinks));
    }

    [Fact]
    public void The_same_inventory_can_be_grouped_two_ways_and_neither_may_drop_an_item()
    {
        string[] agreed = ["Lithium", "Sodium", "Iron"];
        var request = Request with { Inventory = agreed };
        var byFamily = Map with { Inventory = agreed, Concepts = [new("Alkali metals", "Elements", "?"), new("Lithium", "Alkali metals", "?"), new("Sodium", "Alkali metals", "?"), new("Iron", "Elements", "?")] };
        var byUse = Map with { Inventory = agreed, Grouping = "By use", Concepts = [new("Batteries", "Elements", "?"), new("Lithium", "Batteries", "?"), new("Building", "Elements", "?"), new("Iron", "Building", "?"), new("Sodium", "Elements", "?")] };
        Assert.Empty(JourneyPlans.Check(request, byFamily)!.Missing);
        Assert.Empty(JourneyPlans.Check(request, byUse)!.Missing);
        var dropped = byUse with { Inventory = ["Lithium", "Iron"], Concepts = [.. byUse.Concepts.Where(c => c.Name != "Sodium")] };
        Assert.Equal("Sodium", Assert.Single(JourneyPlans.Check(request, dropped)!.Missing));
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
    public async Task Approval_rechecks_coverage_and_limits_before_saving()
    {
        await using var app = await RunningApp.StartAsync();
        var complete = Map with { Inventory = ["Lithium"] };
        foreach (var plan in new[] {
            new ApprovedJourney(Request, Map, []),
            new ApprovedJourney(Request with { MaxDepth = 1 }, complete, []),
            new ApprovedJourney(Request, complete, ["unknown-source"]) })
        {
            var result = await app.Client.PostAsJsonAsync("/api/journeys/planned", plan);
            Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        }
        using var scope = app.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<LapillosDb>().Journeys.AnyAsync());
    }

    private static readonly ProposedMap Whole = Map with
    {
        Concepts = [new("Alkali metals", "elements", "Which metals?"), Map.Concepts[1]],
        Inventory = ["Lithium"],
    };

    private static async Task<string> CreateAsync(RunningApp app, ApprovedJourney plan)
    {
        var response = await app.Client.PostAsJsonAsync("/api/journeys/planned", plan);
        response.EnsureSuccessStatusCode();
        return $"/api/journeys/{(await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()}";
    }

    private static async Task<JsonElement> NextAsync(RunningApp app, string url, bool retry = false)
    {
        var response = await app.Client.PostAsJsonAsync($"{url}/plan/next", new PlanStep(retry));
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<JsonElement> FinishAsync(RunningApp app, string url)
    {
        for (int i = 0; i < 20; i++)
        {
            var progress = await NextAsync(app, url);
            if (progress.GetProperty("linked").GetBoolean())
            {
                return progress;
            }
        }

        throw new InvalidOperationException("The plan never finished.");
    }

    private static string[] States(JsonElement progress) =>
        [.. progress.GetProperty("concepts").EnumerateArray().Select(c => c.GetProperty("state").GetString()!)];

    [Fact]
    public async Task Writing_keeps_the_approved_tree_stops_when_spent_and_goes_on_from_what_the_server_keeps()
    {
        await using var app = await RunningApp.StartAsync("--Scripted:Prices:Input", "100", "--Scripted:Prices:Output", "100");
        string url = await CreateAsync(app, new(Request with { Concept = "elements" }, Whole, [WikipediaSource.Id], Detailed: true, StopAt: 0.01m));

        Assert.Equal(["Written", "Pending", "Pending"], States(await NextAsync(app, url)));
        var paused = await NextAsync(app, url);
        Assert.Contains("threshold", paused.GetProperty("stopped").GetString());
        Assert.Equal(["Written", "Pending", "Pending"], States(paused));
        Assert.Equal("Lithium", Assert.Single(paused.GetProperty("missing").EnumerateArray()).GetString());

        // Another browser knows nothing of the first, and finds the plan with what is left.
        var waiting = Assert.Single((await app.Client.GetFromJsonAsync<JsonElement>("/api/journeys/plans")).EnumerateArray());
        Assert.Equal((1, 3), (waiting.GetProperty("written").GetInt32(), waiting.GetProperty("total").GetInt32()));
        (await app.Client.PutAsJsonAsync($"{url}/plan", new PlanSettings(false, null))).EnsureSuccessStatusCode();
        var done = await FinishAsync(app, url);
        Assert.True(done.GetProperty("finished").GetBoolean());
        Assert.Empty(done.GetProperty("missing").EnumerateArray());
        Assert.Empty((await app.Client.GetFromJsonAsync<JsonElement>("/api/journeys/plans")).EnumerateArray());

        var result = await app.Client.GetFromJsonAsync<JsonElement>(url);
        Assert.Equal(3, result.GetProperty("concepts").GetArrayLength());
        Assert.All(result.GetProperty("concepts").EnumerateArray(), concept =>
        {
            Assert.Equal("Reading", concept.GetProperty("status").GetString());
            Assert.False(string.IsNullOrWhiteSpace(concept.GetProperty("summary").GetString()));
        });
    }

    [Fact]
    public async Task A_failed_Concept_is_shown_and_does_not_count_as_covered_until_it_is_written()
    {
        await using var app = await RunningApp.StartAsync("--Scripted:Spare", "true");
        string url = await CreateAsync(app, new(Request with { Concept = "elements" }, Map with
        {
            Concepts = [new("Out of quota", "elements", "?"), new("Lithium", "elements", "?")],
            Inventory = ["Out of quota", "Lithium"],
        }, []));
        await NextAsync(app, url);
        var failed = await NextAsync(app, url);
        Assert.Equal(["Written", "Failed", "Pending"], States(failed));
        Assert.Contains("quota", failed.GetProperty("stopped").GetString());
        Assert.Contains("quota", failed.GetProperty("concepts")[1].GetProperty("problem").GetString());

        // The rest is written past it, and the plan isn't finished.
        var rest = await FinishAsync(app, url);
        Assert.Equal(["Written", "Failed", "Written"], States(rest));
        Assert.False(rest.GetProperty("finished").GetBoolean());
        Assert.Equal("Out of quota", Assert.Single(rest.GetProperty("missing").EnumerateArray()).GetString());
        // Trying again tries that one alone.
        Assert.Equal(["Written", "Failed", "Written"], States(await NextAsync(app, url, retry: true)));
    }

    [Fact]
    public async Task A_sequence_is_joined_step_by_step_and_a_proposal_waits_for_the_reader()
    {
        await using var app = await RunningApp.StartAsync();
        string url = await CreateAsync(app, new(Request with { Approach = "Sequence", MaxCrossLinks = 4 },
            new("Sequence", "By era", "Why", "Detail", 1, ["First", "Second", "Third"],
                [new("First", "Elements", "?"), new("Second", "Elements", "?"), new("Third", "Second", "?")], [])
            { Limits = new(10, 3, 4, 4, "Room") }, []));
        var before = await app.Client.GetFromJsonAsync<JsonElement>($"{url}/plan");
        Assert.Equal(2, before.GetProperty("gaps").GetArrayLength());

        var done = await FinishAsync(app, url);
        Assert.Empty(done.GetProperty("gaps").EnumerateArray());
        Assert.True(done.GetProperty("finished").GetBoolean());
        string name = Assert.Single(done.GetProperty("proposals").EnumerateArray()).GetProperty("name").GetString()!;

        var accepted = await app.Client.PostAsJsonAsync($"{url}/plan/proposals", new ProposalAnswer(name, true));
        var progress = await accepted.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(progress.GetProperty("finished").GetBoolean());
        Assert.Equal("Pending", States(progress)[^1]);
        Assert.True((await NextAsync(app, url)).GetProperty("finished").GetBoolean());
        var links = (await app.Client.GetFromJsonAsync<JsonElement>(url)).GetProperty("crossLinks").EnumerateArray().Select(l => l.GetProperty("label").GetString());
        Assert.Contains("ties together", links);
        Assert.Contains("is followed by", links);
    }

    [Fact]
    public void Relationships_are_ranked_within_the_limit_and_guesses_are_dropped()
    {
        var journey = KnowledgeJourney.Start("Elements", People.Owner, DateTime.UtcNow);
        journey.AddPlannedConcepts([new("A", "Elements", "?"), new("B", "Elements", "?"), new("C", "A", "?"), new("D", "B", "?")], DateTime.UtcNow);
        foreach (var concept in journey.Concepts)
        {
            journey.AddSection(concept, "Text", "test", DateTime.UtcNow);
        }

        var plan = new JourneyPlan(journey.Id, new("Overview", "", "", ["A"], [], 10, 3, 4, 2, false, null, [], [], []));
        JourneyRelationships.Apply(journey, plan, new([],
        [
            new("A", "weakly recalls", "B", "Some reason", 1), new("C", "guesses at", "D", "", 5),
            new("A", "contains", "C", "Parent and child", 5), new("A", "contrasts with", "D", "They differ", 3),
            new("C", "caused", "B", "It did", 5), new("B", "echoes", "C", "The same pair", 4), new("C", "depends on", "D", "It does", 4),
        ], []), [], DateTime.UtcNow);
        Assert.Equal(["caused", "depends on"], journey.CrossLinks.Select(l => l.Label));
    }

    [Fact]
    public async Task A_planned_journey_comes_back_whole_from_its_export()
    {
        await using var app = await RunningApp.StartAsync();
        string url = await CreateAsync(app, new(Request with { Concept = "elements" }, Whole, [WikipediaSource.Id]));
        await FinishAsync(app, url);
        string file = await app.Client.GetStringAsync($"{url}/export");
        var imported = await app.Client.PostAsync("/api/journeys/import", new StringContent(file, System.Text.Encoding.UTF8, "application/json"));
        imported.EnsureSuccessStatusCode();
        string copy = (await imported.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        static string[] Told(JsonElement journey) =>
        [
            .. journey.GetProperty("concepts").EnumerateArray().Select(c => $"{c.GetProperty("name")}: {c.GetProperty("summary")} {c.GetProperty("status")}"),
            .. journey.GetProperty("crossLinks").EnumerateArray().Select(l => l.GetProperty("label").GetString()!),
        ];
        Assert.Equal(Told(await app.Client.GetFromJsonAsync<JsonElement>(url)), Told(await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{copy}")));
        // The plan isn't in the file: the copy is a journey to explore.
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync($"/api/journeys/{copy}/plan")).StatusCode);
    }

    [Fact]
    public async Task Stopping_keeps_the_map_and_forgets_the_plan()
    {
        await using var app = await RunningApp.StartAsync();
        string url = await CreateAsync(app, new(Request with { Concept = "elements" }, Whole, []));
        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.DeleteAsync($"{url}/plan")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync($"{url}/plan")).StatusCode);
        Assert.Equal(3, (await app.Client.GetFromJsonAsync<JsonElement>(url)).GetProperty("concepts").GetArrayLength());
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
