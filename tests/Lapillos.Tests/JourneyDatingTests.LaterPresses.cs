using System.Text.Json;

using Microsoft.EntityFrameworkCore;

namespace Lapillos.Tests;

/// <summary>Pressing Find dates again in a journey that grew (ADR 0049).</summary>
public sealed partial class JourneyDatingTests
{
    [Theory]
    [InlineData("the app")]
    [InlineData("an agent")]
    [InlineData("a plan since dropped")]
    public async Task A_dated_topic_that_gained_text_is_read_for_that_alone_and_keeps_its_Events(string datedBy)
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = datedBy == "a plan since dropped" ? await CreateAsync(app, "Alpha", "Undated") : await ExploredAsync(app, "Alpha", "Undated");
        if (datedBy == "the app")
        {
            await FoundAsync(app, url);
        }
        else if (datedBy == "an agent")
        {
            await ByAgentAsync(app, "Start", "Alpha", "Undated");
        }
        else
        {
            await UntilAsync(app, url, p => Dates(p).GetProperty("finished").GetBoolean());
            (await app.Client.DeleteAsync($"{url}/plan")).EnsureSuccessStatusCode();
            // Nothing tells that it was read and has no dates, so it is read once more.
            await ByAgentAsync(app, "Undated");
        }

        var before = await EventsAsync(app);
        Assert.Equal((0, 0, false), ToRead(await GetAsync(app, $"{url}/dates")));
        await TellMoreAsync(app, "Alpha", "What came of it.");
        var toRead = (await GetAsync(app, $"{url}/dates")).GetProperty("toRead");
        Assert.Equal((1, 1), (toRead.GetProperty("concepts").GetInt32(), toRead.GetProperty("withNewText").GetInt32()));

        await FoundAsync(app, url);
        string input = model.Asked[^1].ReplaceLineEndings("\n");
        Assert.Contains("Alpha\n(It has Events already. Only its new text is given.)\n<written>\nWhat came of it.\n</written>", input);
        Assert.DoesNotContain("Written about Alpha.", input);
        var after = await EventsAsync(app);
        Assert.Equal(before, after.Where(e => e.Name != "Alpha goes on"));
        Assert.Single(after, e => e.Name == "Alpha goes on");
        int calls = model.Asked.Count;
        await FoundAsync(app, url);
        Assert.Equal(calls, model.Asked.Count);
    }

    [Fact]
    public async Task Text_added_to_a_topic_with_no_dates_is_read_alone_too()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await ExploredAsync(app, "Undated");
        await FoundAsync(app, url);
        await TellMoreAsync(app, "Undated", "Still no day.");
        await FoundAsync(app, url);
        Assert.Contains("Undated\n(Only its new text is given. The rest had no dates.)\n<written>\nStill no day.\n</written>", model.Asked[^1].ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task What_was_carried_is_read_already_and_what_was_written_again_is_not()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await ExploredAsync(app, "Alpha", "Beta");
        await FoundAsync(app, url);
        await WithJourneyAsync(app, j =>
        {
            var concept = j.Concepts.Single(c => c.Name == "Alpha");
            j.Refresh(concept, [RewrittenSection.Kept(concept.Sections[0])], DateTime.UtcNow);
        });
        Assert.Equal(0, ToRead(await GetAsync(app, $"{url}/dates")).Concepts);

        // Written again, it is new, and also when an agent's Events there are newer: the record says what was read.
        await WithJourneyAsync(app, j =>
        {
            var concept = j.Concepts.Single(c => c.Name == "Beta");
            j.Refresh(concept, [new("Beta afresh.", "scripted", null, DateTime.UtcNow, [], [], null)], DateTime.UtcNow);
        });
        await ByAgentAsync(app, "Beta");
        Assert.Equal(1, (await GetAsync(app, $"{url}/dates")).GetProperty("toRead").GetProperty("withNewText").GetInt32());
        await FoundAsync(app, url);
        Assert.Equal(["Beta"], model.Groups[^1]);
        Assert.Contains("\n(It has Events already.)\n<written>\nBeta afresh.", model.Asked.Last(a => a.Contains("<written>")).ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task A_topic_whose_Events_were_all_corrected_by_hand_is_read_whole_once()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await ExploredAsync(app, "Alpha");
        await ByAgentAsync(app, "Start", "Alpha");
        await TellMoreAsync(app, "Alpha", "What came of it.");
        await WithJourneyAsync(app, j => j.Concepts.Single(c => c.Name == "Alpha").Events
            .ForEach(e => e.Correct(new("Mended", "1701", DateTime.UtcNow.AddMinutes(1)), new(j.OwnerId, "Ada"))));
        Assert.Equal(0, (await GetAsync(app, $"{url}/dates")).GetProperty("toRead").GetProperty("withNewText").GetInt32());
        await FoundAsync(app, url);
        string input = model.Asked[^1];
        Assert.Contains("Written about Alpha.", input);
        Assert.Contains("What came of it.", input);
        Assert.Equal(["Alpha goes on", "Mended"], (await EventsAsync(app)).Where(e => e.Concept == "Alpha").Select(e => e.Name).Order());
        await TellMoreAsync(app, "Alpha", "And later.");
        await FoundAsync(app, url);
        Assert.DoesNotContain("What came of it.", model.Asked[^1]);
    }

    [Fact]
    public async Task An_Event_given_again_by_its_name_is_left_out_and_none_past_what_a_topic_may_have_is_added()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await ExploredAsync(app, "Alpha", "Full");
        await FoundAsync(app, url);
        await WithJourneyAsync(app, j => j.Concepts.Single(c => c.Name == "Full").Events
            .AddRange(Enumerable.Range(1, DatedEvent.MostGiven - 1).Select(i => new DatedEvent($"Event {i}", "1700", DateTime.UtcNow))));
        await TellMoreAsync(app, "Alpha", "What came of it.");
        await TellMoreAsync(app, "Full", "And more.");
        // There is no room for what its text could add.
        Assert.Equal(1, ToRead(await GetAsync(app, $"{url}/dates")).Concepts);
        string id = (await GetAsync(app, url)).GetProperty("concepts").EnumerateArray().Single(c => c.GetProperty("name").GetString() == "Alpha").GetProperty("id").GetString()!;
        model.Answer = JsonSerializer.Serialize(new
        {
            concepts = new[]
            {
                new
                {
                    conceptId = id,
                    events = Enumerable.Range(1, 21).Select(i => new { name = $"New {i}", date = "1800", quote = "" })
                        .Prepend(new { name = "ALPHA begins", date = "1999", quote = "" }),
                },
            },
        });
        await FoundAsync(app, url);
        var events = (await EventsAsync(app)).Where(e => e.Concept == "Alpha").ToList();
        Assert.Equal(DatedEvent.MostGiven, events.Count);
        Assert.DoesNotContain(events, e => e.Date == "1999");
        Assert.Contains(events, e => e.Name == "Alpha begins");
    }

    [Fact]
    public async Task A_topic_an_agent_dates_during_the_call_is_not_dated_twice()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await ExploredAsync(app, "Alpha");
        await FoundAsync(app, url);
        await TellMoreAsync(app, "Alpha", "What came of it.");
        await PressAsync(app, url);
        model.Hold = new();
        var step = StepAsync(app, url);
        for (int i = 0; i < 100 && model.Groups.Count < 2; i++)
        {
            await Task.Delay(50);
        }

        await ByAgentAsync(app, "Alpha");
        model.Hold.SetResult();
        Assert.DoesNotContain(await EventsAsync(app, step), e => e.Name == "Alpha goes on");
        // It is read again with the agent's Event in view.
        await FoundAsync(app, url, press: false);
        Assert.Contains(" | Alpha by an agent | Alpha", model.Asked[^1]);
    }

    [Fact]
    public async Task Text_that_came_to_a_dated_topic_by_merging_or_from_an_earlier_Version_is_read_once()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await ExploredAsync(app, "Alpha", "Beta", "Gamma");
        await WithJourneyAsync(app, j =>
        {
            var concept = j.Concepts.Single(c => c.Name == "Gamma");
            j.Refresh(concept, [new("Gamma afresh.", "scripted", null, DateTime.UtcNow, [], [], null)], DateTime.UtcNow);
        });
        await ByAgentAsync(app, "Start", "Alpha", "Gamma");
        // Beta, and Gamma, whose earlier Version may have been brought back at any time.
        Assert.Equal(2, ToRead(await GetAsync(app, $"{url}/dates")).Concepts);
        var ids = (await GetAsync(app, url)).GetProperty("concepts").EnumerateArray().ToDictionary(c => c.GetProperty("name").GetString()!, c => c.GetProperty("id").GetString()!);
        (await app.Client.PostAsJsonAsync($"{url}/concepts/{ids["Alpha"]}/merge", new { conceptId = ids["Beta"] })).EnsureSuccessStatusCode();
        (await app.Client.PostAsync($"{url}/concepts/{ids["Gamma"]}/versions/1/restore", null)).EnsureSuccessStatusCode();
        await FoundAsync(app, url);
        Assert.Equal([["Alpha", "Gamma"]], model.Groups);
        Assert.Contains("Written about Beta.", model.Asked[0]);
        Assert.Contains("Written about Gamma.", model.Asked[0]);
        Assert.Equal((0, 0, false), ToRead(await GetAsync(app, $"{url}/dates")));
    }

    [Fact]
    public async Task An_earlier_Version_brought_back_and_then_revised_is_read_once_too()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await ExploredAsync(app, "Alpha");
        await TellMoreAsync(app, "Alpha", "What came of it.");
        await WithJourneyAsync(app, j =>
        {
            var concept = j.Concepts.Single(c => c.Name == "Alpha");
            j.Refresh(concept, [.. new[] { "One.", "Two." }.Select(t => new RewrittenSection(t, "scripted", null, DateTime.UtcNow, [], [], null))], DateTime.UtcNow);
        });
        await ByAgentAsync(app, "Start", "Alpha");
        string id = (await GetAsync(app, url)).GetProperty("concepts").EnumerateArray().Single(c => c.GetProperty("name").GetString() == "Alpha").GetProperty("id").GetString()!;
        (await app.Client.PostAsync($"{url}/concepts/{id}/versions/1/restore", null)).EnsureSuccessStatusCode();
        await WithDatabaseAsync(app, async db =>
        {
            var journey = await db.Journeys.Include(j => j.Concepts).ThenInclude(c => c.Sections).Include(j => j.Concepts).ThenInclude(c => c.EarlierSections).AsSplitQuery().SingleAsync();
            var concept = journey.Concepts.Single(c => c.Name == "Alpha");
            var sections = concept.Sections.OrderBy(s => s.Position).ToList();
            journey.Refresh(concept, [RewrittenSection.Kept(sections[0]), new("Revised.", "scripted", null, DateTime.UtcNow, [], [], null)], DateTime.UtcNow);
            await db.SaveChangesAsync();
        });
        var toRead = (await GetAsync(app, $"{url}/dates")).GetProperty("toRead");
        Assert.Equal((1, 0), (toRead.GetProperty("concepts").GetInt32(), toRead.GetProperty("withNewText").GetInt32()));
        await FoundAsync(app, url);
        Assert.Contains("Written about Alpha.", model.Asked[0]);
        Assert.Equal((0, 0, false), ToRead(await GetAsync(app, $"{url}/dates")));
    }

    [Fact]
    public async Task Reading_new_text_that_adds_nothing_leaves_the_journey_as_it_was()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await ExploredAsync(app, "Alpha");
        await FoundAsync(app, url);
        await TellMoreAsync(app, "Alpha", "What came of it.");
        DateTime before = default, after = default;
        await WithJourneyAsync(app, j => before = j.UpdatedAt);
        model.Answer = "{\"concepts\":[]}";
        await FoundAsync(app, url);
        await WithJourneyAsync(app, j => after = j.UpdatedAt);
        Assert.Equal(before, after);
        Assert.Equal(2, model.Groups.Count);
    }

    [Fact]
    public async Task Events_a_file_says_are_from_later_than_now_end_a_press_all_the_same()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await ExploredAsync(app, "Alpha", "Beta", "Gamma", "Delta");
        await WithJourneyAsync(app, j => j.Concepts.Where(c => c.Sections.Count > 0).ToList()
            .ForEach(c => c.Events.Add(new($"{c.Name} by an agent", "1700", DateTime.UtcNow.AddHours(6)))));
        await FoundAsync(app, url);
        Assert.Single(model.Asked);

        // Imported, they are from now at the latest, and Events after them are news for the Eras.
        var file = System.Text.Json.Nodes.JsonNode.Parse(await app.Client.GetStringAsync($"{url}/export"))!;
        string copy = $"/api/journeys/{(await (await app.Client.PostAsync("/api/journeys/import", new StringContent(file.ToJsonString(), System.Text.Encoding.UTF8, "application/json")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()}";
        await WithDatabaseAsync(app, async db => Assert.All(
            await db.Journeys.Where(j => copy.EndsWith(j.Id.ToString())).SelectMany(j => j.Concepts).SelectMany(c => c.Events).ToListAsync(),
            e => Assert.True(e.WrittenAt <= DateTime.UtcNow)));
    }

    [Fact]
    public async Task The_choice_to_revise_covers_only_the_Eras_it_was_about()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await ExploredAsync(app, "Alpha", "Beta", "Gamma", "Delta");
        static void Draw(KnowledgeJourney j, string name) =>
            j.Eras.Add(new(name, "1000/1900", DateTime.UtcNow) { Model = "opus", Agent = new("Claude Code", j.OwnerId, "Ada"), Concept = j.Concepts.Single(c => c.Name == "Waiting") });
        await WithJourneyAsync(app, j => j.AddPlanned(j.Root, "Waiting", "?", DateTime.UtcNow));
        await WithErasAsync(app, j => Draw(j, "Early"));
        (await app.Client.PostAsJsonAsync($"{url}/dates", new FindDatesRequest(true))).EnsureSuccessStatusCode();
        await WithErasAsync(app, j =>
        {
            j.Eras.Clear();
            Draw(j, "Drawn since");
        });
        Assert.False((await GetAsync(app, $"{url}/dates")).GetProperty("revisesEras").GetBoolean());
        await FoundAsync(app, url, press: false);
        Assert.Equal(["Drawn since"], (await ErasAsync(app)).Select(e => e.Name));
        Assert.Single(model.Asked);

        // One about a topic that isn't explored stays so.
        (await app.Client.PostAsJsonAsync($"{url}/dates", new FindDatesRequest(true))).EnsureSuccessStatusCode();
        model.Eras = ErasOf(("Drawn since", "1000/1950", "waiting"));
        await FoundAsync(app, url, press: false);
        Assert.Equal(("1000/1950", "Waiting"), (await ErasAsync(app)).Select(e => (e.Date, e.Concept)).Single());
    }

    [Fact]
    public async Task Eras_by_the_app_keep_up_with_Events_added_and_corrected()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await ExploredAsync(app, "Alpha", "Beta", "Gamma", "Delta");
        await FoundAsync(app, url);
        var first = await ErasAsync(app);
        Assert.Equal(["The beginning", "What came after"], first.Select(e => e.Name));
        Assert.Equal((0, 0, false), ToRead(await GetAsync(app, $"{url}/dates")));

        // One that still fits stays the one it was.
        model.Eras = ErasOf((first[0].Name, first[0].Date, ""), ("Lately", "1990/2000", "Epsilon"));
        await AddExploredAsync(app, url, "Epsilon");
        await FoundAsync(app, url);
        string input = model.Asked[^1];
        Assert.Contains($"<material>\n{first[0].Date} | The beginning | \n{first[1].Date} | What came after | \n</material>", input.ReplaceLineEndings("\n"));
        Assert.Contains(" | Epsilon begins | Epsilon", input);
        var second = await ErasAsync(app);
        Assert.Equal([first[0], ("Lately", "1990/2000", "Epsilon", second[1].Id)], second);

        // An answer that doesn't hold up changes nothing, and isn't asked for again until something is new.
        foreach (string answer in new[] { ErasOf(), ErasOf(("One", "1900/1950", ""), ("Two", "1940/1960", "")), ErasOf(("One", "1900/1950", ""), ("Two", "soon", "")), "{\"eras\":[null]}" })
        {
            model.Eras = answer;
            await WithJourneyAsync(app, j => j.Concepts.Single(c => c.Name == "Alpha").Events[0].Correct(new("Mended", "1701", DateTime.UtcNow), new(j.OwnerId, "Ada")));
            Assert.Equal((0, 0, true), ToRead(await GetAsync(app, $"{url}/dates")));
            int calls = model.Asked.Count;
            await FoundAsync(app, url);
            Assert.Equal(calls + 1, model.Asked.Count);
            Assert.Equal(second, await ErasAsync(app));
            Assert.Equal((0, 0, false), ToRead(await GetAsync(app, $"{url}/dates")));
        }
    }

    [Fact]
    public async Task Eras_are_looked_for_again_where_there_were_too_few_Events_or_none_held()
    {
        var model = new Dater { Eras = ErasOf() };
        await using var app = await StartAsync(model);
        string url = await ExploredAsync(app, "Alpha", "Beta");
        Assert.Equal(0, (await FoundAsync(app, url)).GetProperty("eras").GetInt32());
        Assert.Single(model.Asked);
        await AddExploredAsync(app, url, "Gamma", "Delta");
        await FoundAsync(app, url);
        Assert.Equal(3, model.Asked.Count);
        await FoundAsync(app, url);
        Assert.Equal(3, model.Asked.Count);
        model.Eras = null;
        await AddExploredAsync(app, url, "Epsilon");
        Assert.Equal(2, (await FoundAsync(app, url)).GetProperty("eras").GetInt32());
    }

    [Theory]
    [InlineData("Claude Code", "opus")]
    [InlineData(null, null)]
    public async Task Eras_by_an_agent_or_a_file_stay_unless_the_reader_says_otherwise_for_that_press(string? agent, string? by)
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await ExploredAsync(app, [.. Enumerable.Range(1, 9).Select(i => $"Topic {i}")]);
        await WithErasAsync(app, j =>
        {
            j.Eras.Add(new("Early", "1000/1400", DateTime.UtcNow) { Model = by, Agent = agent is null ? null : new(agent, j.OwnerId, "Ada") });
            j.Eras.Add(new("Late", "1400/1900", DateTime.UtcNow) { Model = by, Agent = agent is null ? null : new(agent, j.OwnerId, "Ada") });
        });
        var toRead = (await GetAsync(app, $"{url}/dates")).GetProperty("toRead");
        Assert.Equal((false, 2), (toRead.GetProperty("eras").GetBoolean(), toRead.GetProperty("erasToAsk").GetInt32()));
        await FoundAsync(app, url);
        Assert.Equal(["Early", "Late"], (await ErasAsync(app)).Select(e => e.Name));
        Assert.Equal(2, model.Asked.Count);
        // With nothing to read, a press does nothing unless the box is ticked, as Events are newer than they are.
        toRead = (await GetAsync(app, $"{url}/dates")).GetProperty("toRead");
        Assert.Equal((0, 2), (toRead.GetProperty("concepts").GetInt32(), toRead.GetProperty("erasToAsk").GetInt32()));
        Assert.False((await PressAsync(app, url)).GetProperty("underway").GetBoolean());

        await AddExploredAsync(app, url, "Later topic");
        var pressed = await (await app.Client.PostAsJsonAsync($"{url}/dates", new FindDatesRequest(true))).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(pressed.GetProperty("revisesEras").GetBoolean());
        Assert.Equal((1, 1, true), ToRead(pressed));
        // Paused and pressed again, it is as the reader chose.
        await StepAsync(app, url);
        pressed = await PressAsync(app, url);
        Assert.True(pressed.GetProperty("revisesEras").GetBoolean());
        model.Eras = ErasOf(("Early", "1000/1400", ""), ("Lately", "1400/2000", ""));
        var done = await FoundAsync(app, url, press: false);
        Assert.False(done.GetProperty("revisesEras").GetBoolean());
        Assert.Equal(["Early", "Lately"], (await ErasAsync(app)).Select(e => e.Name));
        await WithErasAsync(app, j => Assert.All(j.Eras, e => Assert.Equal((null, "scripted"), (e.AgentName, e.Model))));
        // They are the app's from then on.
        await AddExploredAsync(app, url, "Last topic");
        toRead = (await GetAsync(app, $"{url}/dates")).GetProperty("toRead");
        Assert.Equal((true, 0), (toRead.GetProperty("eras").GetBoolean(), toRead.GetProperty("erasToAsk").GetInt32()));
    }

    [Fact]
    public async Task A_plan_dates_no_topic_twice_and_leaves_Eras_as_they_are()
    {
        var model = new Dater();
        await using var app = await StartAsync(model);
        string url = await CreateAsync(app, "Alpha", "Beta", "Gamma", "Delta");
        await UntilAsync(app, url, p => Progress(p).Tried == 5);
        await TellMoreAsync(app, "Alpha", "What came of it.");
        Assert.True(Dates(await NextAsync(app, url)).GetProperty("finished").GetBoolean());
        Assert.Equal(2, model.Asked.Count);
        // Find dates then reads what the plan leaves.
        await FoundAsync(app, url);
        Assert.Equal(["Alpha"], model.Groups[^1]);
        Assert.True(Dates(await GetAsync(app, $"{url}/plan")).GetProperty("finished").GetBoolean());
    }

    // Setting up.

    /// <summary>Adds a Section, as Tell me more does.</summary>
    private static Task TellMoreAsync(RunningApp app, string name, string text) => WithJourneyAsync(app, j =>
        j.AddSection(j.Concepts.Single(c => c.Name == name), text, "scripted", DateTime.UtcNow, []));

    private static Task ByAgentAsync(RunningApp app, params string[] names) => WithJourneyAsync(app, j => Array.ForEach(names, n =>
        j.Concepts.Single(c => c.Name == n).Events.Add(new($"{n} by an agent", "1700", DateTime.UtcNow) { Agent = new("Claude Code", j.OwnerId, "Ada"), Model = "opus" })));

    private static async Task<List<(string Concept, string Name, string Date, string? Agent, int Id)>> EventsAsync(RunningApp app, Task? after = null)
    {
        await (after ?? Task.CompletedTask);
        List<(string, string, string, string?, int)> events = [];
        await WithJourneyAsync(app, j => events = [.. j.Concepts.SelectMany(c => c.Events.Select(e => (c.Name, e.Name, e.Date, e.AgentName, e.Id)))]);
        return events;
    }

    private static async Task WithErasAsync(RunningApp app, Action<KnowledgeJourney> act) => await WithDatabaseAsync(app, async db =>
    {
        act(await db.Journeys.Include(j => j.Concepts).Include(j => j.Eras).ThenInclude(e => e.Concept).AsSplitQuery().SingleAsync());
        await db.SaveChangesAsync();
    });

    private static async Task<List<(string Name, string Date, string? Concept, int Id)>> ErasAsync(RunningApp app)
    {
        List<(string, string, string?, int)> eras = [];
        await WithErasAsync(app, j => eras = [.. j.Eras.OrderBy(e => e.Date, StringComparer.Ordinal).Select(e => (e.Name, e.Date, e.Concept?.Name, e.Id))]);
        return eras;
    }

    private static string ErasOf(params (string Name, string Date, string Concept)[] eras) =>
        JsonSerializer.Serialize(new { eras = eras.Select(e => new { name = e.Name, date = e.Date, concept = e.Concept }) });
}
