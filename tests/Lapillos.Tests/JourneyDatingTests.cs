using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Lapillos.Tests;

/// <summary>Finding the dates of a planned journey with the app's own model (ADR 0047).</summary>
public sealed partial class JourneyDatingTests
{
    [Fact]
    public async Task A_planned_journey_is_dated_with_no_agent_and_its_cost_is_counted()
    {
        await using var app = await RunningApp.StartAsync("--Scripted:Prices:Input", "1", "--Scripted:Prices:Output", "1");
        string url = await CreateAsync(app, "Alpha", "Beta", "Gamma", "Undated");
        var written = await UntilAsync(app, url, p => p.GetProperty("linked").GetBoolean());
        // The journey counts as written before it is dated, and the start page says what is left.
        Assert.True(written.GetProperty("finished").GetBoolean());
        Assert.Equal((0, 5, false), Progress(written));
        var left = Assert.Single((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
        Assert.Equal((5, 5, true), (left.GetProperty("written").GetInt32(), left.GetProperty("total").GetInt32(), left.GetProperty("onlyDates").GetBoolean()));

        var dated = await NextAsync(app, url);
        Assert.Equal((5, 5, true), Progress(dated));
        Assert.Equal((4, 1), (dated.GetProperty("dates").GetProperty("events").GetInt32(), dated.GetProperty("dates").GetProperty("withoutDates").GetInt32()));
        Assert.Empty((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());

        var timeline = await GetAsync(app, $"{url}/timeline");
        Assert.All(timeline.GetProperty("events").EnumerateArray(), e =>
        {
            Assert.Equal(("scripted", JsonValueKind.Null, JsonValueKind.Null),
                (e.GetProperty("model").GetString(), e.GetProperty("agent").ValueKind, e.GetProperty("correctedBy").ValueKind));
            Assert.Equal(JsonValueKind.Object, e.GetProperty("citation").ValueKind);
        });
        var kind = (await GetAsync(app, $"{url}/costs")).GetProperty("kinds").EnumerateArray().Single(k => k.GetProperty("kind").GetString() == "dates");
        Assert.Equal(1, kind.GetProperty("cost").GetProperty("calls").GetInt32());
        // A file carries them, with the model and no agent.
        var file = await GetAsync(app, $"{url}/export");
        Assert.Contains("\"model\":\"scripted\"", file.GetProperty("concepts")[1].GetProperty("events")[0].GetRawText().Replace(" ", ""));
    }

    [Fact]
    public async Task Eras_follow_the_Events_and_a_plan_without_dates_gets_neither()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await CreateAsync(app, "Alpha", "Beta", "Gamma", "Delta");
        await UntilAsync(app, url, p => Progress(p).Tried == 5);
        Assert.Single((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
        var done = await NextAsync(app, url);
        Assert.Equal((5, 2), (Dates(done).GetProperty("events").GetInt32(), Dates(done).GetProperty("eras").GetInt32()));
        Assert.True(Dates(done).GetProperty("finished").GetBoolean());
        Assert.Equal(["The beginning", "What came after"], (await GetAsync(app, $"{url}/timeline")).GetProperty("eras").EnumerateArray().Select(e => e.GetProperty("name").GetString()));
        Assert.Contains(" | Alpha begins | Alpha", model.Asked[^1]);
        // Nothing more is asked of a plan that is done, even once there is new text.
        int calls = model.Asked.Count;
        string root = (await GetAsync(app, url)).GetProperty("rootId").GetString()!;
        await WithJourneyAsync(app, j => j.Concepts.Find(c => $"c{c.Id}" == root)!.Events.Clear());
        await (await app.Client.PostAsync($"{url}/concepts/{root}/tellMeMore", null)).EnsureSuccessStatusCode().Content.ReadAsStringAsync();
        // Nor does a change to the plan that has nothing to do with dates open it again.
        string proposal = done.GetProperty("proposals")[0].GetProperty("name").GetString()!;
        (await app.Client.PostAsJsonAsync($"{url}/plan/proposals", new ProposalAnswer(proposal, false))).EnsureSuccessStatusCode();
        await PutAsync(app, url, new { detailed = false, stopAt = (decimal?)null });
        Assert.Empty((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
        var still = Dates(await GetAsync(app, $"{url}/plan"));
        Assert.Equal((false, true), (still.GetProperty("more").GetBoolean(), still.GetProperty("finished").GetBoolean()));
        await NextAsync(app, url);
        Assert.Equal(calls, model.Asked.Count);

        string without = await CreateAsync(app, false, "Alpha");
        var written = await UntilAsync(app, without, p => p.GetProperty("linked").GetBoolean());
        Assert.Equal(JsonValueKind.Null, written.GetProperty("dates").ValueKind);
        Assert.Empty((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
        await NextAsync(app, without);
        Assert.Equal(calls, model.Asked.Count);

        // A page from before there was a choice leaves it as it is, and the reader can still change their mind.
        await PutAsync(app, without, new { detailed = false, stopAt = (decimal?)null });
        Assert.Empty((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
        await PutAsync(app, without, new { detailed = false, stopAt = (decimal?)null, dates = true });
        Assert.Single((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
        await PutAsync(app, without, new { detailed = false, stopAt = (decimal?)null });
        Assert.Equal((2, 2, true), Progress(await NextAsync(app, without)));
    }

    [Fact]
    public async Task Concepts_are_read_a_few_at_a_time_and_any_browser_can_go_on()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await CreateAsync(app, [.. Enumerable.Range(1, 9).Select(i => $"Topic {i}")]);
        var first = await UntilAsync(app, url, p => Progress(p).Tried > 0);
        Assert.Equal((8, 10, false), Progress(first));
        // What the server keeps is enough: nothing came from the page that asked first.
        Assert.Equal(first.GetProperty("dates").GetRawText(), (await GetAsync(app, $"{url}/plan")).GetProperty("dates").GetRawText());
        Assert.Equal(10, Progress(await NextAsync(app, url)).Tried);

        Assert.Equal([8, 2], model.Groups.Select(g => g.Length));
        Assert.Equal(10, model.Groups.SelectMany(g => g).Distinct().Count());
        string input = model.Asked[1];
        Assert.Contains("Goal: See how it began", input);
        Assert.Contains("- Topic 9: A scripted summary", input);
        Assert.Contains(" | Topic 1 begins | Topic 1", input);
        Assert.Contains("<written>\nWritten about Topic 9.\n</written>", input.ReplaceLineEndings("\n"));
        Assert.Contains("[1] ", input);
    }

    [Fact]
    public void One_call_takes_eight_Concepts_or_so_much_text_and_a_longer_one_alone()
    {
        static JourneyDating.Reading Of(int length) => new(1, "A", [new(0, new string('a', length), "m", DateTime.UtcNow)]);
        Assert.Equal(8, JourneyDating.Group([.. Enumerable.Repeat(Of(10), 9)]).Count);
        Assert.Equal(2, JourneyDating.Group([Of(30_000), Of(30_000), Of(30_000)]).Count);
        Assert.Single(JourneyDating.Group([Of(70_000), Of(10)]));
        Assert.Single(JourneyDating.Group([Of(10), Of(64_000), Of(10)]));
    }

    [Fact]
    public async Task What_could_not_be_read_is_passed_over_until_it_is_tried_again_alone()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await CreateAsync(app, [.. Enumerable.Range(1, 9).Select(i => $"Topic {i}")]);
        await UntilAsync(app, url, p => p.GetProperty("linked").GetBoolean());
        model.Fails = group => group.Contains("Topic 1") ? new("It can't be read.") : null;

        var failed = await NextAsync(app, url);
        Assert.Equal(JsonValueKind.Null, failed.GetProperty("stopped").ValueKind);
        Assert.Equal(8, Dates(failed).GetProperty("failed").GetArrayLength());
        // The rest is read past them. They don't undo the journey, and keep the plan open.
        var rest = await NextAsync(app, url);
        Assert.Equal((10, 10, false), Progress(rest));
        Assert.True(rest.GetProperty("finished").GetBoolean());
        Assert.Single((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
        // The app asks for no more steps by itself.
        Assert.False(Dates(rest).GetProperty("more").GetBoolean());
        int groups = model.Groups.Count;
        await NextAsync(app, url);
        Assert.Equal(groups, model.Groups.Count);

        var again = await NextAsync(app, url, retryDates: true);
        // One was tried, in a call of its own. The others wait for theirs, which one failing doesn't stop.
        Assert.Equal((3, 10, false), Progress(again));
        Assert.True(Dates(again).GetProperty("more").GetBoolean());
        again = await UntilAsync(app, url, p => Progress(p).Tried == 10);
        Assert.Equal(8, model.Groups.Count - groups);
        Assert.All(model.Groups.Skip(groups), g => Assert.Single(g));
        var still = Assert.Single(Dates(again).GetProperty("failed").EnumerateArray());
        Assert.Equal(("Topic 1", "It can't be read."), (still.GetProperty("name").GetString(), still.GetProperty("problem").GetString()));
        Assert.Equal(JsonValueKind.Null, again.GetProperty("stopped").ValueKind);
        await NextAsync(app, url);

        // Leaving it undated ends the plan, and wanting dates again finds the record as it was.
        var left = await PutAsync(app, url, new { detailed = false, stopAt = (decimal?)null, dates = false });
        Assert.True(Dates(left).GetProperty("finished").GetBoolean());
        Assert.Empty((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
        var wanted = await PutAsync(app, url, new { detailed = false, stopAt = (decimal?)null, dates = true });
        Assert.Single(Dates(wanted).GetProperty("failed").EnumerateArray());
    }

    [Fact]
    public async Task Two_failed_calls_in_a_row_stop_it_and_the_next_goes_on_from_there()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await CreateAsync(app, [.. Enumerable.Range(1, 17).Select(i => $"Topic {i}")]);
        await UntilAsync(app, url, p => p.GetProperty("linked").GetBoolean());
        model.Fails = _ => new("No answer.");
        Assert.Equal(JsonValueKind.Null, (await NextAsync(app, url)).GetProperty("stopped").ValueKind);
        var stopped = await NextAsync(app, url);
        Assert.Equal("No answer.", stopped.GetProperty("stopped").GetString());
        model.Fails = null;
        Assert.Equal((18, 18, false), Progress(await NextAsync(app, url)));
        Assert.Equal([8, 8, 2], model.Groups.Select(g => g.Length));
    }

    [Fact]
    public async Task Trying_again_stops_while_the_provider_does_not_answer_and_goes_on_from_there()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await CreateAsync(app, "Alpha", "Beta", "Gamma");
        await UntilAsync(app, url, p => p.GetProperty("linked").GetBoolean());
        model.Answer = "{}";
        Assert.Equal(4, Dates(await NextAsync(app, url)).GetProperty("failed").GetArrayLength());
        model.Answer = null;

        model.Fails = _ => new("Down.", problem: ModelProblem.Unavailable);
        Assert.Equal(JsonValueKind.Null, (await NextAsync(app, url, retryDates: true)).GetProperty("stopped").ValueKind);
        var stopped = await NextAsync(app, url);
        Assert.Equal("Down.", stopped.GetProperty("stopped").GetString());
        Assert.Equal((2, true), (Dates(stopped).GetProperty("failed").GetArrayLength(), Dates(stopped).GetProperty("more").GetBoolean()));
        model.Fails = null;
        await UntilAsync(app, url, p => !Dates(p).GetProperty("more").GetBoolean());
        Assert.Equal([["Start"], ["Alpha"], ["Beta"], ["Gamma"]], model.Groups.Skip(1));
    }

    [Fact]
    public async Task While_a_plan_is_open_only_text_that_is_new_is_read_again()
    {
        var model = new Dater { Fails = group => group.Contains("Unreadable") ? new("It can't be read.") : null };
        await using var app = await StartAsync(model);
        string url = await CreateAsync(app, "Undated one", "Undated two", "Unreadable");
        await UntilAsync(app, url, p => p.GetProperty("linked").GetBoolean());
        await NextAsync(app, url);
        await NextAsync(app, url, retryDates: true);
        Assert.Equal((4, 4, false), Progress(await UntilAsync(app, url, p => !Dates(p).GetProperty("more").GetBoolean())));
        int calls = model.Groups.Count;

        // Carried unchanged into a new Version, it is the Section that was read.
        await WithJourneyAsync(app, j =>
        {
            var concept = j.Concepts.Single(c => c.Name == "Undated one");
            j.Refresh(concept, [RewrittenSection.Kept(concept.Sections[0])], DateTime.UtcNow);
        });
        await NextAsync(app, url);
        Assert.Equal(calls, model.Groups.Count);

        var two = (await GetAsync(app, url)).GetProperty("concepts").EnumerateArray().Single(c => c.GetProperty("name").GetString() == "Undated two");
        await (await app.Client.PostAsync($"{url}/concepts/{two.GetProperty("id").GetString()}/tellMeMore", null)).EnsureSuccessStatusCode().Content.ReadAsStringAsync();
        await NextAsync(app, url);
        Assert.Equal([["Undated two"]], model.Groups.Skip(calls));
    }

    [Theory]
    [InlineData("off")]
    [InlineData("dropped")]
    [InlineData("deleted")]
    public async Task A_call_ends_well_when_its_plan_or_a_Concept_goes_meanwhile(string what)
    {
        var model = new Dater { Hold = new() };
        await using var app = await StartAsync(model);
        string url = await CreateAsync(app, "Alpha", "Beta");
        await UntilAsync(app, url, p => p.GetProperty("linked").GetBoolean());
        var next = app.Client.PostAsJsonAsync($"{url}/plan/next", new PlanStep());
        await model.Looking.Task.WaitAsync(TimeSpan.FromSeconds(20));
        if (what == "off")
        {
            await PutAsync(app, url, new { detailed = false, stopAt = (decimal?)null, dates = false });
        }
        else if (what == "dropped")
        {
            (await app.Client.DeleteAsync($"{url}/plan")).EnsureSuccessStatusCode();
        }
        else
        {
            var beta = (await GetAsync(app, url)).GetProperty("concepts").EnumerateArray().Single(c => c.GetProperty("name").GetString() == "Beta");
            (await app.Client.DeleteAsync($"{url}/concepts/{beta.GetProperty("id").GetString()}")).EnsureSuccessStatusCode();
        }

        model.Hold.SetResult();
        Assert.Equal(what == "dropped" ? HttpStatusCode.NotFound : HttpStatusCode.OK, (await next).StatusCode);
        int events = (await GetAsync(app, $"{url}/timeline")).GetProperty("events").GetArrayLength();
        // Only forgetting the plan loses an answer that was paid for.
        Assert.Equal(what switch { "off" => 3, "dropped" => 0, _ => 2 }, events);
        Assert.False(app.Services.GetRequiredService<JourneyWriter>().IsLooking(Guid.Parse(url.Split('/')[^1])));
    }

    [Fact]
    public async Task Running_out_of_credit_stops_it_and_is_held_against_no_Concept()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await CreateAsync(app, "Alpha", "Beta");
        await UntilAsync(app, url, p => p.GetProperty("linked").GetBoolean());
        foreach (var problem in new[] { ModelProblem.OutOfQuota, ModelProblem.NotAccepted })
        {
            model.Fails = _ => new("Refused.", problem: problem);
            var stopped = await NextAsync(app, url);
            Assert.Equal("Refused.", stopped.GetProperty("stopped").GetString());
            Assert.Equal((0, 3, false), Progress(stopped));
            Assert.Empty(Dates(stopped).GetProperty("failed").EnumerateArray());
        }

        model.Fails = null;
        Assert.Equal((3, 3, true), Progress(await NextAsync(app, url)));
    }

    [Fact]
    public async Task Eras_that_could_not_be_looked_for_leave_the_Events_and_can_be_tried_again()
    {
        var model = new Dater { ErasFail = true };
        await using var app = await StartAsync(model);
        string url = await CreateAsync(app, "Alpha", "Beta", "Gamma", "Delta");
        await UntilAsync(app, url, p => Progress(p).Tried == 5);
        var failed = await NextAsync(app, url);
        Assert.Equal(("No Eras today.", false), (Dates(failed).GetProperty("erasProblem").GetString(), Dates(failed).GetProperty("finished").GetBoolean()));
        Assert.Equal(5, Dates(failed).GetProperty("events").GetInt32());
        int calls = model.Asked.Count;
        await NextAsync(app, url);
        Assert.Equal(calls, model.Asked.Count);
        model.ErasFail = false;
        var again = await NextAsync(app, url, retryDates: true);
        Assert.Equal((2, true), (Dates(again).GetProperty("eras").GetInt32(), Dates(again).GetProperty("finished").GetBoolean()));
    }

    [Fact]
    public async Task Two_requests_pay_for_one_group_and_it_goes_on_when_its_reader_leaves()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await CreateAsync(app, "Alpha", "Beta");
        await UntilAsync(app, url, p => p.GetProperty("linked").GetBoolean());
        model.Hold = new();
        using var leaving = new CancellationTokenSource();
        var first = app.Client.PostAsJsonAsync($"{url}/plan/next", new PlanStep(), leaving.Token);
        await model.Looking.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.True((await NextAsync(app, url)).GetProperty("busy").GetBoolean());
        await leaving.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.True((await GetAsync(app, $"{url}/plan")).GetProperty("busy").GetBoolean());

        model.Hold.SetResult();
        for (int i = 0; i < 100 && !Dates(await GetAsync(app, $"{url}/plan")).GetProperty("finished").GetBoolean(); i++)
        {
            await Task.Delay(50);
        }

        Assert.Equal((3, 3, true), Progress(await GetAsync(app, $"{url}/plan")));
        Assert.Single(model.Groups);
    }

    [Fact]
    public async Task What_changed_during_the_call_is_left_as_it_is_now()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await CreateAsync(app, "Rewritten", "Given", "Told more", "Undated");
        await UntilAsync(app, url, p => p.GetProperty("linked").GetBoolean());
        model.Hold = new();
        var next = NextAsync(app, url);
        await model.Looking.Task.WaitAsync(TimeSpan.FromSeconds(20));
        var ids = (await GetAsync(app, url)).GetProperty("concepts").EnumerateArray().ToDictionary(c => c.GetProperty("name").GetString()!, c => c.GetProperty("id").GetString()!);
        await (await app.Client.PostAsync($"{url}/concepts/{ids["Rewritten"]}/refresh", null)).EnsureSuccessStatusCode().Content.ReadAsStringAsync();
        await (await app.Client.PostAsync($"{url}/concepts/{ids["Told more"]}/tellMeMore", null)).EnsureSuccessStatusCode().Content.ReadAsStringAsync();
        await WithJourneyAsync(app, j => j.Concepts.Single(c => c.Name == "Given").Events.Add(new("By an agent", "1700", DateTime.UtcNow)
        {
            Agent = new("Claude Code", Guid.NewGuid(), "Ada"),
        }));
        model.Hold.SetResult();

        var after = await next;
        // Only the one written again is still to read, from its new text.
        Assert.Equal((4, 5, false), Progress(after));
        model.Hold = null;
        Assert.True(Dates(await NextAsync(app, url)).GetProperty("finished").GetBoolean());
        Assert.Equal(["Rewritten"], model.Groups[^1]);
        Assert.Contains("afresh", model.Asked[^1]);
        var names = (await GetAsync(app, $"{url}/timeline")).GetProperty("events").EnumerateArray().Select(e => e.GetProperty("name").GetString()).ToList();
        Assert.Equal(["By an agent", "Rewritten begins", "Start begins", "Told more begins"], names.Order());

        // One dated before it is written again keeps its Events, and isn't read again.
        int calls = model.Groups.Count;
        await (await app.Client.PostAsync($"{url}/concepts/{ids["Told more"]}/refresh", null)).EnsureSuccessStatusCode().Content.ReadAsStringAsync();
        Assert.True(Dates(await NextAsync(app, url)).GetProperty("finished").GetBoolean());
        Assert.Equal(calls, model.Groups.Count);
    }

    [Fact]
    public async Task What_holds_is_kept_and_what_does_not_is_left_out()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await CreateAsync(app, "Alpha", "Beta", "Gamma");
        await UntilAsync(app, url, p => p.GetProperty("linked").GetBoolean());
        var ids = (await GetAsync(app, url)).GetProperty("concepts").EnumerateArray().ToDictionary(c => c.GetProperty("name").GetString()!, c => c.GetProperty("id").GetString()!);
        string passage = "";
        await WithJourneyAsync(app, j => passage = j.Concepts.Single(c => c.Name == "Alpha").Sections[0].Passages[0].Text);
        string words = string.Join(' ', passage.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(6));
        model.Answer = JsonSerializer.Serialize(new
        {
            concepts = new object?[]
            {
                new
                {
                    conceptId = ids["Alpha"],
                    events = new object?[]
                    {
                        new { name = " Quoted ", date = "1841-03-04", quote = words.Replace(" ", " \n") },
                        new { name = "Misquoted", date = "1841", quote = "these words are nowhere" },
                        new { name = "Long quote", date = "1842", quote = new string('a', 301) },
                        new { name = "No such day", date = "1841-02-30", quote = "" },
                        new { name = new string('n', 61), date = "1841", quote = "" },
                        new { name = (string?)null, date = (string?)null, quote = (string?)null },
                        null,
                    },
                },
                new { conceptId = ids["Beta"], events = new[] { new { name = "misquoted", date = "1841", quote = "" }, new { name = "Misquoted", date = "1850", quote = "" } } },
                new { conceptId = "c999999", events = new[] { new { name = "Elsewhere", date = "1841", quote = "" } } },
                new { conceptId = ids["Gamma"], events = Enumerable.Range(0, 21).Select(i => new { name = $"Event {i}", date = "1900", quote = "" }) },
                null,
            },
        });

        await NextAsync(app, url);
        var events = (await GetAsync(app, $"{url}/timeline")).GetProperty("events").EnumerateArray()
            .Select(e => (Name: e.GetProperty("name").GetString()!, Concept: e.GetProperty("conceptId").GetString(), Quote: e.GetProperty("quote").GetString())).ToList();
        Assert.Equal(
            [("Long quote", ids["Alpha"], null), ("Misquoted", ids["Alpha"], null), ("Misquoted", ids["Beta"], null), ("Quoted", ids["Alpha"], words)],
            events.Where(e => e.Concept != ids["Gamma"]).OrderBy(e => e.Name).ThenBy(e => e.Concept));
        Assert.Equal(DatedEvent.MostGiven, events.Count(e => e.Concept == ids["Gamma"]));

        model.Eras = JsonSerializer.Serialize(new
        {
            eras = new object?[]
            {
                new { name = "Later", date = "1860/1900", concept = "beta" }, new { name = "Overlaps", date = "1850/1880", concept = "" },
                new { name = "Earlier", date = "1800/1860", concept = "Nowhere" }, new { name = "No date", date = "soon", concept = "" }, null,
            },
        });
        await NextAsync(app, url);
        Assert.Equal([("Earlier", null), ("Later", ids["Beta"])], (await GetAsync(app, $"{url}/timeline")).GetProperty("eras").EnumerateArray()
            .Select(e => (e.GetProperty("name").GetString()!, e.GetProperty("conceptId").GetString())));
    }

    [Fact]
    public async Task A_journey_with_all_the_Events_it_can_have_gets_no_more()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await CreateAsync(app, [.. Enumerable.Range(1, 9).Select(i => $"Topic {i}")]);
        await UntilAsync(app, url, p => p.GetProperty("linked").GetBoolean());
        await WithJourneyAsync(app, j => j.Concepts.Single(c => c.Name == "Topic 9").Events.AddRange(
            Enumerable.Range(1, DatedEvent.MostInJourney - 3).Select(i => new DatedEvent($"Event {i}", "1700", DateTime.UtcNow))));
        var full = await NextAsync(app, url);
        Assert.Equal(DatedEvent.MostInJourney, Dates(full).GetProperty("events").GetInt32());
        Assert.True(Dates(await NextAsync(app, url)).GetProperty("finished").GetBoolean());
        Assert.Single(model.Groups);
    }

    [Fact]
    public async Task The_threshold_and_the_Lock_hold_between_two_groups()
    {
        await using var app = await RunningApp.StartAsync("--Scripted:Prices:Input", "100", "--Scripted:Prices:Output", "100");
        string url = await CreateAsync(app, [.. Enumerable.Range(1, 9).Select(i => $"Topic {i}")]);
        await UntilAsync(app, url, p => Progress(p).Tried == 8);
        await PutAsync(app, url, new { detailed = false, stopAt = 0.01m });
        var paused = await NextAsync(app, url);
        Assert.Contains("threshold", paused.GetProperty("stopped").GetString());
        Assert.Equal(8, Progress(paused).Tried);
        await PutAsync(app, url, new { detailed = false, stopAt = (decimal?)null });

        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var bea = new Person { Id = Guid.NewGuid(), Name = "Bea" };
            db.Add(bea);
            await db.SaveChangesAsync();
            await db.Journeys.ExecuteUpdateAsync(u => u
                .SetProperty(j => j.LockedById, bea.Id).SetProperty(j => j.LockedAt, DateTime.UtcNow)
                .SetProperty(j => j.LockedUntil, DateTime.UtcNow.AddHours(1)));
        }

        Assert.Equal(HttpStatusCode.Locked, (await app.Client.PostAsJsonAsync($"{url}/plan/next", new PlanStep())).StatusCode);
        Assert.Equal(8, Progress(await GetAsync(app, $"{url}/plan")).Tried);
    }

    [Fact]
    public async Task A_plan_kept_before_there_were_dates_reads_as_wanting_none()
    {
        await using var app = await RunningApp.StartAsync();
        string url = await CreateAsync(app, true, "Alpha");
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            Assert.Equal(1, await db.Database.ExecuteSqlRawAsync("UPDATE JourneyPlans SET State = json_remove(State, '$.dating')"));
        }

        var written = await UntilAsync(app, url, p => p.GetProperty("linked").GetBoolean());
        Assert.Equal(JsonValueKind.Null, written.GetProperty("dates").ValueKind);
        Assert.Empty((await GetAsync(app, "/api/journeys/plans")).EnumerateArray());
    }

    [Fact]
    public async Task A_Concept_added_after_the_others_were_dated_is_dated_next()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await CreateAsync(app, "Alpha", "Beta", "Gamma");
        var done = await UntilAsync(app, url, p => Dates(p).GetProperty("finished").GetBoolean());
        string name = Assert.Single(done.GetProperty("proposals").EnumerateArray()).GetProperty("name").GetString()!;
        (await app.Client.PostAsJsonAsync($"{url}/plan/proposals", new ProposalAnswer(name, true))).EnsureSuccessStatusCode();
        await UntilAsync(app, url, p => Dates(p).GetProperty("finished").GetBoolean() && p.GetProperty("finished").GetBoolean());
        Assert.Equal([["Start", "Alpha", "Beta", "Gamma"], [name]], model.Groups);
    }

    [Fact]
    public async Task The_plan_says_whether_the_subject_has_a_history()
    {
        await using var app = await RunningApp.StartAsync();
        async Task<bool> HasHistoryAsync(string goal) => (await (await app.Client.PostAsJsonAsync("/api/journeys/plan", new { concept = "Glass", goal }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("map").GetProperty("hasHistory").GetBoolean();
        Assert.True(await HasHistoryAsync("Its history"));
        Assert.False(await HasHistoryAsync("Compare uses"));
    }

    // Setting up.

    private static (int Tried, int Total, bool Finished) Progress(JsonElement progress)
    {
        var dates = Dates(progress);
        return (dates.GetProperty("tried").GetInt32(), dates.GetProperty("total").GetInt32(), dates.GetProperty("finished").GetBoolean());
    }

    private static JsonElement Dates(JsonElement progress) => progress.GetProperty("dates");

    private static Task<RunningApp> StartAsync(Dater model) => RunningApp.StartAsync(s => s.AddSingleton<ILanguageModel>(model));

    private static Task<string> CreateAsync(RunningApp app, params string[] names) => CreateAsync(app, true, names);

    private static async Task<string> CreateAsync(RunningApp app, bool dates, params string[] names)
    {
        var map = new ProposedMap("Overview", "By question", "Why", "Detail", 0, names, [.. names.Select(n => new PlannedConcept(n, "Start", "?"))], [])
        {
            Limits = new(50, 3, 30, 4, "Room"),
        };
        var response = await app.Client.PostAsJsonAsync(
            "/api/journeys/planned", new ApprovedJourney(new("Start", "See how it began"), map, [WikipediaSource.Id], Dates: dates));
        response.EnsureSuccessStatusCode();
        return $"/api/journeys/{(await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()}";
    }

    private static Task<JsonElement> GetAsync(RunningApp app, string url) => app.Client.GetFromJsonAsync<JsonElement>(url);

    private static async Task<JsonElement> PutAsync(RunningApp app, string url, object settings) =>
        await (await app.Client.PutAsJsonAsync($"{url}/plan", settings)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();

    private static async Task<JsonElement> NextAsync(RunningApp app, string url, bool retryDates = false) =>
        await (await app.Client.PostAsJsonAsync($"{url}/plan/next", new PlanStep(RetryDates: retryDates)))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();

    private static async Task<JsonElement> UntilAsync(RunningApp app, string url, Func<JsonElement, bool> reached)
    {
        for (int i = 0; i < 40; i++)
        {
            if (await NextAsync(app, url) is var progress && reached(progress))
            {
                return progress;
            }
        }

        throw new InvalidOperationException("The plan never got there.");
    }

    private static async Task WithJourneyAsync(RunningApp app, Action<KnowledgeJourney> change)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        change(await db.Journeys.Include(j => j.Concepts).ThenInclude(c => c.Sections).ThenInclude(s => s.Passages)
            .Include(j => j.Concepts).ThenInclude(c => c.Events).AsSplitQuery().SingleAsync());
        await db.SaveChangesAsync();
    }

    /// <summary>The scripted model, writing at once, with what it is asked for dates recorded, and failures and answers as told.</summary>
    private sealed partial class Dater : ILanguageModel
    {
        private readonly ScriptedLanguageModel inner = new();

        /// <summary>Everything asked about dates, Eras included.</summary>
        public List<string> Asked { get; } = [];
        /// <summary>The names of the Concepts in each call for Events.</summary>
        public List<string[]> Groups { get; } = [];
        public Func<string[], LanguageModelException?>? Fails { get; set; }
        public bool ErasFail { get; set; }
        public string? Answer { get; set; }
        public string? Eras { get; set; }
        public TaskCompletionSource? Hold { get; set; }
        public TaskCompletionSource Looking { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string Name => inner.Name;

        public async IAsyncEnumerable<string> StreamTextAsync(string instructions, string input, [EnumeratorCancellation] CancellationToken ct)
        {
            await Task.Yield();
            string name = ConceptLine().Match(input).Groups[1].Value.Trim();
            yield return $"Written{(input.Contains("is being written afresh") ? " afresh" : "")} about {name}.{(input.Contains("<passages>") ? "[1]" : "")}";
        }

        public async Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, CancellationToken ct)
        {
            bool eras = instructions.StartsWith("You divide the time", StringComparison.Ordinal);
            if (!eras && !instructions.StartsWith("You date a Knowledge Journey", StringComparison.Ordinal))
            {
                return await inner.GetJsonAsync(instructions, input, jsonSchema, ct);
            }

            Asked.Add(input);
            if (eras)
            {
                return ErasFail ? throw new LanguageModelException("No Eras today.") : Eras ?? await inner.GetJsonAsync(instructions, input, jsonSchema, ct);
            }

            string[] group = [.. GroupLine().Matches(input).Select(m => m.Groups[1].Value.Trim())];
            Groups.Add(group);
            Looking.TrySetResult();
            await (Hold?.Task ?? Task.CompletedTask);
            return Fails?.Invoke(group) is { } problem ? throw problem : Answer ?? await inner.GetJsonAsync(instructions, input, jsonSchema, ct);
        }

        [GeneratedRegex(@"^\s*Concept: (.*)$", RegexOptions.Multiline)]
        private static partial Regex ConceptLine();

        [GeneratedRegex(@"^Concept c\d+: (.*)$", RegexOptions.Multiline)]
        private static partial Regex GroupLine();
    }
}
