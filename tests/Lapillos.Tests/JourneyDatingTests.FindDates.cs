using System.Net;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Lapillos.Tests;

/// <summary>Find dates with the app's own model, in a journey explored topic by topic or planned (ADR 0049).</summary>
public sealed partial class JourneyDatingTests
{
    [Fact]
    public async Task A_journey_with_no_plan_is_dated_when_its_owner_presses_Find_dates()
    {
        await using var app = await RunningApp.StartAsync("--Scripted:Prices:Input", "1", "--Scripted:Prices:Output", "2");
        string url = await ExploredAsync(app, "Alpha", "Beta", "Gamma", "Delta");
        string links = (await GetAsync(app, url)).GetProperty("crossLinks").GetRawText();
        var before = await GetAsync(app, $"{url}/dates");
        Assert.Equal((5, 1, true), ToRead(before));
        Assert.InRange(before.GetProperty("toRead").GetProperty("characters").GetInt32(), 100, 100_000);
        Assert.True(before.GetProperty("concepts").GetInt32() >= 5);
        Assert.Equal((1, 2), (before.GetProperty("price").GetProperty("input").GetInt32(), before.GetProperty("price").GetProperty("output").GetInt32()));
        Assert.False(before.GetProperty("underway").GetBoolean());
        // Looking spends nothing and keeps nothing.
        Assert.Empty(await CostKindsAsync(app, url));
        Assert.Equal(0, await PlansAsync(app));

        var pressed = await PressAsync(app, url);
        Assert.Equal((true, true, 0, 5), Run(pressed));
        Assert.Empty(await CostKindsAsync(app, url));
        // Any browser can go on from the start page, though there is no plan to write.
        var left = Assert.Single((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
        Assert.Equal((true, true, 0), (left.GetProperty("onlyDates").GetBoolean(), left.GetProperty("findDates").GetBoolean(), left.GetProperty("total").GetInt32()));
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync($"{url}/plan")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.PostAsJsonAsync($"{url}/plan/next", new PlanStep())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.PutAsJsonAsync($"{url}/plan", new { detailed = true, stopAt = 1, dates = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.DeleteAsync($"{url}/plan")).StatusCode);

        var read = await StepAsync(app, url);
        Assert.Equal((true, true, 5, 5), Run(read));
        Assert.Equal((0, 0, true), ToRead(read));
        var done = await StepAsync(app, url);
        Assert.Equal(JsonValueKind.Null, done.GetProperty("progress").ValueKind);
        Assert.Equal((false, 5, 2), (done.GetProperty("underway").GetBoolean(), done.GetProperty("events").GetInt32(), done.GetProperty("eras").GetInt32()));
        Assert.Equal((0, 0, false), ToRead(done));
        Assert.Empty((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
        Assert.Equal(5, (await GetAsync(app, $"{url}/timeline")).GetProperty("events").GetArrayLength());
        Assert.Equal(["dates"], await CostKindsAsync(app, url));
        Assert.Equal(links, (await GetAsync(app, url)).GetProperty("crossLinks").GetRawText());
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync($"{url}/plan")).StatusCode);

        // With nothing new, a press does nothing and nothing is left behind.
        Assert.False((await PressAsync(app, url)).GetProperty("underway").GetBoolean());
        Assert.Empty((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
    }

    [Fact]
    public async Task A_later_press_reads_only_topics_explored_since()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await ExploredAsync(app, "Alpha", "Undated");
        await FoundAsync(app, url);
        await AddExploredAsync(app, url, "Beta", "Gamma");
        Assert.Equal(2, ToRead(await GetAsync(app, $"{url}/dates")).Concepts);
        await FoundAsync(app, url);
        Assert.Equal([["Start", "Alpha", "Undated"], ["Beta", "Gamma"]], model.Groups);
        int calls = model.Asked.Count;
        await FoundAsync(app, url);
        Assert.Equal(calls, model.Asked.Count);
    }

    [Fact]
    public async Task It_pauses_when_two_calls_fail_and_another_press_goes_on()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await ExploredAsync(app, [.. Enumerable.Range(1, 17).Select(i => $"Topic {i}")]);
        Assert.Equal((18, 3, true), ToRead(await PressAsync(app, url)));
        model.Fails = _ => new("No answer.");
        Assert.Equal(JsonValueKind.Null, (await StepAsync(app, url)).GetProperty("stopped").ValueKind);
        var stopped = await StepAsync(app, url);
        Assert.Equal("No answer.", stopped.GetProperty("stopped").GetString());
        Assert.Equal((true, true, 16, 18), Run(stopped));
        Assert.Equal(16, stopped.GetProperty("failed").GetArrayLength());
        // Each that failed is read by itself, and the two others together.
        Assert.Equal((18, 17, true), ToRead(stopped));
        Assert.Single((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());

        model.Fails = group => group.Contains("Topic 3") ? new("It can't be read.") : null;
        int groups = model.Groups.Count;
        Assert.Equal((true, true, 0, 18), Run(await PressAsync(app, url)));
        var done = await FoundAsync(app, url, press: false);
        Assert.Equal([.. Enumerable.Repeat(1, 16), 2], model.Groups.Skip(groups).Select(g => g.Length));
        // What can't be read ends it all the same, and is left to another press.
        Assert.Equal("Topic 3", Assert.Single(done.GetProperty("failed").EnumerateArray()).GetProperty("name").GetString());
        Assert.Equal((1, 1, false), ToRead(done));
        Assert.Empty((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
        model.Fails = null;
        Assert.Empty((await FoundAsync(app, url)).GetProperty("failed").EnumerateArray());
        Assert.Equal(["Topic 3"], model.Groups[^1]);
    }

    [Fact]
    public async Task Eras_that_could_not_be_looked_for_are_left_to_another_press()
    {
        var model = new Dater { ErasFail = true };
        await using var app = await StartAsync(model);
        string url = await ExploredAsync(app, "Alpha", "Beta", "Gamma", "Delta");
        var failed = await FoundAsync(app, url);
        Assert.Equal("No Eras today.", failed.GetProperty("erasProblem").GetString());
        Assert.Equal((0, 0, true), ToRead(failed));
        model.ErasFail = false;
        Assert.Equal(2, (await FoundAsync(app, url)).GetProperty("eras").GetInt32());
        Assert.Single(model.Groups);
    }

    [Fact]
    public async Task Giving_it_up_keeps_what_was_found_and_reads_no_more()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await ExploredAsync(app, [.. Enumerable.Range(1, 9).Select(i => $"Topic {i}")]);
        await PressAsync(app, url);
        await StepAsync(app, url);
        (await app.Client.DeleteAsync($"{url}/dates")).EnsureSuccessStatusCode();
        Assert.Empty((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
        var after = await StepAsync(app, url);
        Assert.Equal((false, 8, 2), (after.GetProperty("underway").GetBoolean(), after.GetProperty("events").GetInt32(), ToRead(after).Concepts));
        Assert.Single(model.Groups);
        await FoundAsync(app, url);
        Assert.Equal([8, 2], model.Groups.Select(g => g.Length));
    }

    [Fact]
    public async Task It_goes_on_when_its_reader_leaves_and_an_agent_dates_a_topic_meanwhile()
    {
        var model = new Dater { Hold = new() };
        await using var app = await StartAsync(model);
        string url = await ExploredAsync(app, "Alpha", "Beta");
        await PressAsync(app, url);
        using var leaving = new CancellationTokenSource();
        var step = app.Client.PostAsync($"{url}/dates/next", null, leaving.Token);
        await model.Looking.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.True((await StepAsync(app, url)).GetProperty("busy").GetBoolean());
        await WithJourneyAsync(app, j => j.Concepts.Single(c => c.Name == "Beta").Events.Add(new("By an agent", "1700", DateTime.UtcNow)
        {
            Agent = new("Claude Code", j.OwnerId, "Ada"),
        }));
        await leaving.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => step);
        model.Hold.SetResult();
        for (int i = 0; i < 100 && (await GetAsync(app, $"{url}/dates")).GetProperty("underway").GetBoolean(); i++)
        {
            await Task.Delay(50);
        }

        var names = (await GetAsync(app, $"{url}/timeline")).GetProperty("events").EnumerateArray().Select(e => e.GetProperty("name").GetString());
        Assert.Equal(["Alpha begins", "By an agent", "Start begins"], names.Order());
        Assert.Empty((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
        Assert.Single(model.Groups);
    }

    [Fact]
    public async Task What_an_agent_dated_while_it_was_paused_ends_it()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await ExploredAsync(app, "Alpha");
        await PressAsync(app, url);
        await WithJourneyAsync(app, j => j.Concepts.Where(c => c.Sections.Count > 0).ToList()
            .ForEach(c => c.Events.Add(new($"{c.Name} by an agent", "1700", DateTime.UtcNow) { Agent = new("Claude Code", j.OwnerId, "Ada") })));
        Assert.False((await GetAsync(app, $"{url}/dates")).GetProperty("underway").GetBoolean());
        Assert.Empty((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
        Assert.Empty(model.Asked);

        // A press after that counts from the start again.
        await AddExploredAsync(app, url, "Beta");
        Assert.Equal((true, true, 0, 1), Run(await PressAsync(app, url)));
    }

    [Fact]
    public async Task It_waits_for_an_agent_asked_for_the_same()
    {
        var model = new Dater();
        await using var app = await RunningApp.StartAsync(s => s.AddSingleton<ILanguageModel>(model), "--Mcp:Enabled", "true", "--Mcp:Write", "true", "--Mcp:Asks", "true");
        string url = await ExploredAsync(app, "Alpha", "Beta");
        await PressAsync(app, url);
        string askId = (await (await app.Client.PostAsync($"{url}/askDates", null)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        Assert.True((await GetAsync(app, $"{url}/dates")).GetProperty("agentAsked").GetBoolean());
        var refused = await app.Client.PostAsync($"{url}/dates", null);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("\"datesAsked\"", await refused.Content.ReadAsStringAsync());
        var waits = await StepAsync(app, url);
        Assert.Contains("An agent", waits.GetProperty("stopped").GetString());
        Assert.Equal((true, true, 0, 3), Run(waits));
        Assert.Empty(model.Asked);
        (await app.Client.DeleteAsync($"/api/me/asks/{askId}")).EnsureSuccessStatusCode();
        Assert.Equal(3, (await FoundAsync(app, url)).GetProperty("events").GetInt32());
    }

    [Fact]
    public async Task Only_the_owner_presses_it_and_the_writing_limit_and_the_Lock_hold()
    {
        await using var app = await RunningApp.StartAsync("--WritingLimit:PerHour", "1");
        string url = await ExploredAsync(app, [.. Enumerable.Range(1, 2).Select(i => $"Topic {i}")]);
        await PressAsync(app, url);
        await StepAsync(app, url);
        var refused = await app.Client.PostAsync($"{url}/dates/next", null);
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);

        await WithDatabaseAsync(app, async db =>
        {
            var bea = new Person { Id = Guid.NewGuid(), Name = "Bea" };
            db.Add(bea);
            await db.SaveChangesAsync();
            await db.Journeys.ExecuteUpdateAsync(u => u
                .SetProperty(j => j.LockedById, bea.Id).SetProperty(j => j.LockedAt, DateTime.UtcNow).SetProperty(j => j.LockedUntil, DateTime.UtcNow.AddHours(1)));
        });
        Assert.Equal(HttpStatusCode.Locked, (await app.Client.PostAsync($"{url}/dates", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Locked, (await app.Client.PostAsync($"{url}/dates/next", null)).StatusCode);

        await WithDatabaseAsync(app, db => db.Database.ExecuteSqlRawAsync(
            "UPDATE Journeys SET LockedById = NULL, LockedAt = NULL, LockedUntil = NULL, Sharing = 'Edit', OwnerId = (SELECT Id FROM People WHERE Name = 'Bea')"));
        Assert.Equal(3, (await GetAsync(app, $"{url}/dates")).GetProperty("events").GetInt32());
        Assert.Equal(HttpStatusCode.Forbidden, (await app.Client.PostAsync($"{url}/dates", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await app.Client.PostAsync($"{url}/dates/next", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await app.Client.DeleteAsync($"{url}/dates")).StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_plan_that_is_done_lends_its_record_for_every_topic_and_is_done_again_after(bool dated)
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await CreateAsync(app, dated, "Alpha", "Undated");
        await UntilAsync(app, url, p => p.GetProperty("finished").GetBoolean() && (!dated || Dates(p).GetProperty("finished").GetBoolean()));
        await AddExploredAsync(app, url, "Beta");
        string[] left = dated ? ["Beta"] : ["Start", "Alpha", "Undated", "Beta"];
        Assert.Equal(left.Length, ToRead(await PressAsync(app, url)).Concepts);
        var listed = Assert.Single((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
        Assert.Equal((true, true), (listed.GetProperty("onlyDates").GetBoolean(), listed.GetProperty("findDates").GetBoolean()));
        await FoundAsync(app, url);
        Assert.Equal(left, model.Groups[^1]);
        Assert.Empty((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());

        // The threshold of its plan holds. Given up, the plan stays done, whatever is left to read.
        await AddExploredAsync(app, url, "Gamma");
        await PutAsync(app, url, new { detailed = false, stopAt = 0.01m });
        await WithDatabaseAsync(app, async db =>
        {
            var journey = await db.Journeys.SingleAsync();
            db.Add(new ModelCall(DateTime.UtcNow, "Scripted", "scripted", 1, 0, 1, 0, 1m) { JourneyId = journey.Id, PersonId = journey.OwnerId });
            await db.SaveChangesAsync();
        });
        await PressAsync(app, url);
        Assert.Contains("threshold", (await StepAsync(app, url)).GetProperty("stopped").GetString());
        (await app.Client.DeleteAsync($"{url}/dates")).EnsureSuccessStatusCode();
        Assert.Empty((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
        Assert.Equal(dated, Dates(await GetAsync(app, $"{url}/plan")).GetProperty("on").GetBoolean());
    }

    [Fact]
    public async Task While_a_plan_is_written_only_what_has_text_is_dated_and_the_plan_goes_on()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await CreateAsync(app, false, "Alpha", "Beta");
        await NextAsync(app, url);
        await NextAsync(app, url);
        var before = await GetAsync(app, $"{url}/dates");
        Assert.Equal((true, 2), (before.GetProperty("writing").GetBoolean(), ToRead(before).Concepts));
        var after = await FoundAsync(app, url);
        Assert.Equal([["Start", "Alpha"]], model.Groups);
        Assert.True(after.GetProperty("writing").GetBoolean());
        var listed = Assert.Single((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
        Assert.Equal((false, false), (listed.GetProperty("onlyDates").GetBoolean(), listed.GetProperty("findDates").GetBoolean()));

        // Going on with the plan instead, dates come after the writing, and only for what has none.
        await PutAsync(app, url, new { detailed = false, stopAt = (decimal?)null, dates = true });
        await UntilAsync(app, url, p => p.GetProperty("finished").GetBoolean() && Dates(p).GetProperty("finished").GetBoolean());
        Assert.Equal([["Start", "Alpha"], ["Beta"]], model.Groups);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_plan_that_was_done_stays_so_though_its_topics_are_gone(bool dated)
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await CreateAsync(app, dated, "Alpha", "Beta");
        await UntilAsync(app, url, p => p.GetProperty("finished").GetBoolean() && (!dated || Dates(p).GetProperty("finished").GetBoolean()));
        var beta = (await GetAsync(app, url)).GetProperty("concepts").EnumerateArray().Single(c => c.GetProperty("name").GetString() == "Beta");
        (await app.Client.DeleteAsync($"{url}/concepts/{beta.GetProperty("id").GetString()}")).EnsureSuccessStatusCode();
        if (!dated)
        {
            await FoundAsync(app, url);
        }

        // With nothing to read, pressing leaves it alone.
        Assert.False((await PressAsync(app, url)).GetProperty("writing").GetBoolean());
        Assert.Empty((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
        await AddExploredAsync(app, url, "Gamma");
        Assert.False((await PressAsync(app, url)).GetProperty("writing").GetBoolean());
        var listed = Assert.Single((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
        Assert.Equal((true, true), (listed.GetProperty("onlyDates").GetBoolean(), listed.GetProperty("findDates").GetBoolean()));
        await FoundAsync(app, url);
        Assert.Equal(["Gamma"], model.Groups[^1]);
        Assert.Empty((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
        // Given up during a step, and again with nothing to give up.
        await AddExploredAsync(app, url, "Delta");
        await PressAsync(app, url);
        model.Hold = new();
        int groups = model.Groups.Count;
        var step = StepAsync(app, url);
        for (int i = 0; i < 100 && model.Groups.Count == groups; i++)
        {
            await Task.Delay(50);
        }

        (await app.Client.DeleteAsync($"{url}/dates")).EnsureSuccessStatusCode();
        model.Hold.SetResult();
        Assert.False((await step).GetProperty("underway").GetBoolean());
        (await app.Client.DeleteAsync($"{url}/dates")).EnsureSuccessStatusCode();
        Assert.Empty((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
    }

    [Fact]
    public async Task A_plan_that_ends_during_a_press_has_ended_after_it_and_can_still_come_to_want_dates()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await CreateAsync(app, false, "Alpha", "Beta");
        await NextAsync(app, url);
        await PressAsync(app, url);
        await UntilAsync(app, url, p => p.GetProperty("finished").GetBoolean());

        // Dates wanted for it during the press are still wanted when that is given up.
        await PutAsync(app, url, new { detailed = false, stopAt = (decimal?)null, dates = true });
        Assert.Equal((0, 3, false), Progress(await GetAsync(app, $"{url}/plan")));
        (await app.Client.DeleteAsync($"{url}/dates")).EnsureSuccessStatusCode();
        Assert.Single((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
        await PutAsync(app, url, new { detailed = false, stopAt = (decimal?)null, dates = false });
        Assert.Empty((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());

        await PressAsync(app, url);
        var beta = (await GetAsync(app, url)).GetProperty("concepts").EnumerateArray().Single(c => c.GetProperty("name").GetString() == "Beta");
        (await app.Client.DeleteAsync($"{url}/concepts/{beta.GetProperty("id").GetString()}")).EnsureSuccessStatusCode();
        await FoundAsync(app, url);
        Assert.Equal([["Start", "Alpha"]], model.Groups);
        Assert.Empty((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
    }

    [Fact]
    public async Task A_topic_added_to_the_plan_during_a_press_is_still_to_write_after_it()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await CreateAsync(app, false, "Alpha", "Beta", "Gamma");
        var done = await UntilAsync(app, url, p => p.GetProperty("finished").GetBoolean());
        await PressAsync(app, url);
        string name = done.GetProperty("proposals")[0].GetProperty("name").GetString()!;
        (await app.Client.PostAsJsonAsync($"{url}/plan/proposals", new ProposalAnswer(name, true))).EnsureSuccessStatusCode();
        await FoundAsync(app, url);
        var listed = Assert.Single((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
        Assert.Equal((4, 5), (listed.GetProperty("written").GetInt32(), listed.GetProperty("total").GetInt32()));
    }

    [Fact]
    public async Task A_plan_whose_last_topic_is_written_by_hand_during_a_press_has_ended_after_it()
    {
        await using var app = await StartAsync(new Dater());
        string url = await CreateAsync(app, false, "Alpha", "Beta");
        await UntilAsync(app, url, p => p.GetProperty("finished").GetBoolean());
        // As one that couldn't be written whole, until the reader does it.
        await WithDatabaseAsync(app, db => db.Plans.ExecuteUpdateAsync(u => u.SetProperty(p => p.FinishedAt, (DateTime?)null)));
        await WithJourneyAsync(app, j => j.Concepts.Single(c => c.Name == "Alpha").Summary = "");
        await PressAsync(app, url);
        await WithJourneyAsync(app, j => j.Concepts.Single(c => c.Name == "Alpha").Summary = "By hand.");
        Assert.True(Assert.Single((await GetAsync(app, "/api/journeys/plans")).EnumerateArray()).GetProperty("onlyDates").GetBoolean());
        var beta = (await GetAsync(app, url)).GetProperty("concepts").EnumerateArray().Single(c => c.GetProperty("name").GetString() == "Beta");
        (await app.Client.DeleteAsync($"{url}/concepts/{beta.GetProperty("id").GetString()}")).EnsureSuccessStatusCode();
        await FoundAsync(app, url);
        Assert.Empty((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
    }

    [Fact]
    public async Task The_plan_s_own_steps_leave_a_press_alone()
    {
        var model = new Dater();
        await using var app = await RunningApp.StartAsync(s => s.AddSingleton<ILanguageModel>(model), "--Mcp:Enabled", "true", "--Mcp:Write", "true", "--Mcp:Asks", "true");
        string url = await CreateAsync(app, false, "Alpha", "Beta");
        await NextAsync(app, url);
        await PressAsync(app, url);
        var listed = Assert.Single((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
        Assert.Equal((false, true), (listed.GetProperty("onlyDates").GetBoolean(), listed.GetProperty("findDates").GetBoolean()));
        (await app.Client.PostAsync($"{url}/askDates", null)).EnsureSuccessStatusCode();
        var written = await UntilAsync(app, url, p => p.GetProperty("finished").GetBoolean());
        Assert.False(Dates(written).GetProperty("more").GetBoolean());
        await NextAsync(app, url);
        Assert.Empty(model.Asked);
        Assert.True((await GetAsync(app, $"{url}/dates")).GetProperty("underway").GetBoolean());
    }

    [Fact]
    public async Task Eras_are_left_to_a_plan_that_is_still_written_and_wants_dates()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await CreateAsync(app, [.. Enumerable.Range(1, 9).Select(i => $"Topic {i}")]);
        for (int i = 0; i < 5; i++)
        {
            await NextAsync(app, url);
        }

        Assert.Equal((5, 1, false), ToRead(await GetAsync(app, $"{url}/dates")));
        Assert.Equal((5, 0), ((await FoundAsync(app, url)).GetProperty("events").GetInt32(), (await GetAsync(app, $"{url}/dates")).GetProperty("eras").GetInt32()));
        await UntilAsync(app, url, p => p.GetProperty("finished").GetBoolean() && Dates(p).GetProperty("finished").GetBoolean());
        var timeline = await GetAsync(app, $"{url}/timeline");
        Assert.Equal(10, timeline.GetProperty("events").GetArrayLength());
        Assert.EndsWith(timeline.GetProperty("events")[9].GetProperty("date").GetString()!, timeline.GetProperty("eras")[1].GetProperty("date").GetString());
    }

    // Setting up.

    /// <summary>A journey explored topic by topic, with no plan: its start and these, each with text.</summary>
    private static async Task<string> ExploredAsync(RunningApp app, params string[] names)
    {
        var started = await (await app.Client.PostAsJsonAsync("/api/journeys", new { concept = "Start", sources = new[] { WikipediaSource.Id } }))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
        string url = $"/api/journeys/{started.GetProperty("id").GetString()}";
        await GiveTextAsync(app, started.GetProperty("rootId").GetString()!);
        await AddExploredAsync(app, url, names);
        return url;
    }

    /// <summary>Puts topics on the map, each with text, as exploring them does.</summary>
    private static async Task AddExploredAsync(RunningApp app, string url, params string[] names)
    {
        await WithJourneyAsync(app, j => Array.ForEach(names, n => j.AddPlanned(j.Root, n, "?", DateTime.UtcNow)));
        foreach (var concept in (await GetAsync(app, url)).GetProperty("concepts").EnumerateArray().Where(c => names.Contains(c.GetProperty("name").GetString())))
        {
            await GiveTextAsync(app, concept.GetProperty("id").GetString()!);
        }
    }

    private static Task GiveTextAsync(RunningApp app, string conceptId) => WithJourneyAsync(app, j =>
    {
        var concept = j.Concepts.Single(c => $"c{c.Id}" == conceptId);
        j.AddSection(concept, $"Written about {concept.Name}.[1]", "scripted", DateTime.UtcNow, [],
            [new(1, concept.Name, null, $"The words of a page about {concept.Name}.", null, DateTime.UtcNow) { SourceId = WikipediaSource.Id }]);
    });

    private static (int Concepts, int Calls, bool Eras) ToRead(JsonElement dates)
    {
        var toRead = dates.GetProperty("toRead");
        return (toRead.GetProperty("concepts").GetInt32(), toRead.GetProperty("calls").GetInt32(), toRead.GetProperty("eras").GetBoolean());
    }

    private static (bool Underway, bool More, int Done, int Of) Run(JsonElement dates) => (dates.GetProperty("underway").GetBoolean(),
        dates.GetProperty("more").GetBoolean(), dates.GetProperty("progress").GetProperty("done").GetInt32(), dates.GetProperty("progress").GetProperty("of").GetInt32());

    private static async Task<JsonElement> PressAsync(RunningApp app, string url) =>
        await (await app.Client.PostAsync($"{url}/dates", null)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();

    private static async Task<JsonElement> StepAsync(RunningApp app, string url) =>
        await (await app.Client.PostAsync($"{url}/dates/next", null)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();

    /// <summary>Presses Find dates, and does every step of it.</summary>
    private static async Task<JsonElement> FoundAsync(RunningApp app, string url, bool press = true)
    {
        var now = press ? await PressAsync(app, url) : await GetAsync(app, $"{url}/dates");
        for (int i = 0; i < 40 && now.GetProperty("more").GetBoolean(); i++)
        {
            now = await StepAsync(app, url);
        }

        Assert.False(now.GetProperty("underway").GetBoolean());
        return now;
    }

    private static async Task<List<string?>> CostKindsAsync(RunningApp app, string url) =>
        [.. (await GetAsync(app, $"{url}/costs")).GetProperty("kinds").EnumerateArray().Select(k => k.GetProperty("kind").GetString())];

    private static async Task<int> PlansAsync(RunningApp app)
    {
        int plans = 0;
        await WithDatabaseAsync(app, async db => plans = await db.Plans.CountAsync());
        return plans;
    }

    private static async Task WithDatabaseAsync(RunningApp app, Func<LapillosDb, Task> act)
    {
        using var scope = app.Services.CreateScope();
        await act(scope.ServiceProvider.GetRequiredService<LapillosDb>());
    }
}
