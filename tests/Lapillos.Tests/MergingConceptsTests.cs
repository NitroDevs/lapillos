using System.Net;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Lapillos.Tests;

/// <summary>Merging two Concepts that turned out to be the same topic under two names.</summary>
public sealed class MergingConceptsTests : IAsyncDisposable
{
    private static readonly DateTime Now = new(2026, 12, 25, 9, 0, 0, DateTimeKind.Utc);
    private RunningApp? app;

    public async ValueTask DisposeAsync()
    {
        if (app is not null)
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public void The_kept_one_stays_and_takes_what_grew_from_the_other_and_its_links()
    {
        var journey = Hanks();
        var (hanks, big, film) = (journey.Root, Named(journey, "Big"), Named(journey, "Big (1988 film)"));
        var marshall = Explored(journey, hanks, "Penny Marshall", 4);
        journey.LinkByAgent(marshall, "directed", film, Now);
        journey.LinkByAgent(film, "is a kind of", big, Now);
        var piano = Explored(journey, film, "Walking piano", 5);
        var deeper = Explored(journey, piano, "FAO Schwarz", 6);

        var done = journey.Merge(big, film, Now);

        Assert.Equal([(film, big)], done.Folded);
        Assert.Equal((big, piano), (piano.Parent, deeper.Parent));
        Assert.Equal((hanks, "Big"), (big.Parent, big.Name));
        // One branch, one side and one colour.
        Assert.All([piano, deeper], c => Assert.Equal((big.Side, big.Tone), (c.Side, c.Tone)));
        // Where the other hung from is the kept one's own parent, so no Cross-link says so again, nor joins it to itself.
        var link = Assert.Single(journey.CrossLinks);
        Assert.Equal((marshall, "directed", big), (link.From, link.Label, link.To));
        Assert.Equal([marshall, piano], done.Joined.OrderBy(c => c.ExploredAt));
        Assert.Equal(["Big (1988 film)", "Big, the film"], big.OtherNames);
    }

    [Fact]
    public void Where_the_other_hung_from_leads_to_the_kept_one_by_a_Cross_link()
    {
        var journey = Hanks();
        var splash = Explored(journey, journey.Root, "Splash", 4);
        var twin = Explored(journey, splash, "Big, a comedy", 5);

        var done = journey.Merge(Named(journey, "Big"), twin, Now);

        var link = Assert.Single(journey.CrossLinks);
        Assert.Equal((splash, "also leads to", Named(journey, "Big")), (link.From, link.Label, link.To));
        Assert.Equal([splash], done.Joined);
    }

    [Fact]
    public void A_kept_one_that_grew_from_the_other_takes_its_place()
    {
        var journey = Hanks();
        var (big, hanks) = (Named(journey, "Big"), journey.Root);
        var marshall = Explored(journey, big, "Penny Marshall", 4);
        var twin = Explored(journey, marshall, "Big, her film", 5);
        var below = Explored(journey, twin, "Body swap", 6);

        journey.Merge(twin, big, Now);

        Assert.Equal((hanks, twin, twin), (twin.Parent, marshall.Parent, below.Parent));
        Assert.Empty(journey.CrossLinks);
        // It was explored as soon as the other was, so nothing that grew from the other came before it.
        Assert.Equal(big.ExploredAt, twin.ExploredAt);
    }

    [Fact]
    public void A_kept_one_can_become_the_Start()
    {
        var journey = Hanks();
        var (start, big) = (journey.Root, Named(journey, "Big"));

        journey.Merge(big, start, Now);

        Assert.Equal((null, ConceptOrigin.Start, 0), (big.Parent, big.Origin, big.Tone));
        Assert.Equal((start.Reader, start.ReaderId), (big.Reader, big.ReaderId));
        Assert.Equal(big, Named(journey, "Big (1988 film)").Parent);
        Assert.InRange(Named(journey, "Big (1988 film)").Tone, 1, 5);
    }

    [Fact]
    public void Topics_both_offered_or_named_for_either_are_folded_and_the_readers_own_growth_stays()
    {
        var journey = Hanks();
        var (big, film) = (Named(journey, "Big"), Named(journey, "Big (1988 film)"));
        journey.Connect(big, "A film.", [], [new("Walking piano", "w"), new("Zoltar", "w")], Now);
        journey.Connect(film, "A film.", [], [new("walking piano", "w"), new("Big", "w"), new("Josh Baskin", "w"), new("Zoltar", "w")], Now);
        var zoltar = journey.Concepts.Last(c => c.Name == "Zoltar");
        journey.AddSection(zoltar, "A machine.", "fake", Now);

        var done = journey.Merge(big, film, Now);

        Assert.Equal(
            [("Big (1988 film)", "Big"), ("Big", "Big"), ("walking piano", "Walking piano"), ("Zoltar", "Zoltar")],
            done.Folded.Select(f => (f.Gone.Name, f.Into.Name)).OrderBy(f => f.Item1 == "Big (1988 film)" ? 0 : f.Item1 == "Big" ? 1 : f.Item1 == "walking piano" ? 2 : 3));
        // The one with text is the one to keep, whichever offered it.
        Assert.Equal(zoltar, done.Folded.Single(f => f.Gone.Name == "Zoltar").Into);
        Assert.DoesNotContain(done.Folded, f => f.Gone.Name == "Josh Baskin");
    }

    [Fact]
    public void A_topic_by_the_name_of_one_merged_away_leads_to_the_kept_one_and_one_by_another_name_does_not()
    {
        var journey = Hanks();
        var (hanks, big, film) = (journey.Root, Named(journey, "Big"), Named(journey, "Big (1988 film)"));
        var splash = Explored(journey, hanks, "Splash", 4);
        journey.Connect(splash, "A film.", [], [new("Big (1988 film)", "w"), new("Big, the film", "w")], Now);
        var (again, other) = (journey.Concepts.Last(c => c.Name == film.Name), Named(journey, "Big, the film"));
        Assert.Equal(ExplorationStatus.Unexplored, again.Status);

        var done = journey.Merge(big, film, Now);
        foreach (var (gone, _) in done.Folded)
        {
            journey.Concepts.Remove(gone);
        }

        Assert.Equal(big, journey.Resolve(again, Now));
        Assert.DoesNotContain(again, journey.Concepts);
        Assert.Contains(journey.CrossLinks, l => (l.From, l.To) == (splash, big));
        // Another name is only the model's word for it.
        Assert.Contains(other.Name, big.OtherNames);
        Assert.Equal(other, journey.Resolve(other, Now));

        // Nor can a Bridge put a stone of that name beside it.
        Hop[] hops = [new(film.Name, "starred in", "w"), new("Toy pianos", "led to", "w")];
        var loose = journey.AddLooseTopic("Toy pianos", null, Now, null, People.Owner);
        Assert.True(BridgePlans.Problem(journey, hanks, hops, loose, new HashSet<int>())?.AskAgain);

        // What was merged into one that is merged in turn is remembered too.
        journey.Merge(splash, big, Now);
        Assert.Equal(["Big", "Big (1988 film)"], splash.MergedNames);
    }

    [Fact]
    public void A_merged_name_leads_to_one_Concept_only()
    {
        var journey = Hanks();
        var (hanks, big, film) = (journey.Root, Named(journey, "Big"), Named(journey, "Big (1988 film)"));
        var splash = Explored(journey, hanks, "Splash", 4);
        journey.Connect(splash, "A film.", [], [new("Big (1988 film)", "w"), new("Big", "w")], Now);
        var (again, spare) = (journey.Concepts.Last(c => c.Name == film.Name), journey.Concepts.Last(c => c.Name == "Big"));
        Forget(journey, journey.Merge(big, film, Now));

        // Kept, the suggestion would bring the merged topic back.
        Assert.Equal(MergeRefusal.NameTaken, journey.WhyNotMerge(again, splash));
        Assert.Null(journey.WhyNotMerge(again, big));

        // Merged into a third, suggestions by names that already mean another leave them that one's.
        Forget(journey, journey.Merge(splash, spare, Now));
        Assert.Empty(splash.MergedNames);
        Assert.Equal(big, journey.FindOnMap("Big"));
        if (journey.Concepts.Contains(again))
        {
            Forget(journey, journey.Merge(splash, again, Now));
        }

        Assert.Empty(splash.MergedNames);
        Assert.Equal(big, journey.FindOnMap(film.Name));
    }

    [Fact]
    public void A_long_Starts_name_is_remembered_and_no_name_is_ever_forgotten()
    {
        string name = $"Why {new string('a', 150)}";
        var journey = KnowledgeJourney.Start(name, People.Owner, Now);
        journey.AddSection(journey.Root, "Because.", "fake", Now);
        var kept = Explored(journey, journey.Root, "Big", 1);
        Forget(journey, journey.Merge(kept, journey.Root, Now));
        Assert.Equal(kept, journey.FindOnMap(name));
        Assert.Empty(kept.OtherNames);

        for (int i = 1; i < MapLimits.MergedNames; i++)
        {
            Forget(journey, journey.Merge(kept, Explored(journey, kept, $"Topic {i}", i + 1), Now));
        }

        var last = Explored(journey, kept, "One too many", 80);
        Assert.Equal(MergeRefusal.TooManyNames, journey.WhyNotMerge(kept, last));
        Assert.Equal(kept, journey.FindOnMap(name));
    }

    [Fact]
    public async Task An_agent_is_led_to_the_kept_one_and_cannot_take_a_merged_name()
    {
        app = await RunningApp.StartAsync();
        var journey = Hanks();
        var (big, film) = (Named(journey, "Big"), Named(journey, "Big (1988 film)"));
        var splash = Explored(journey, journey.Root, "Splash", 4);
        journey.Connect(splash, "A film.", [], [new(film.Name, "w")], Now);
        await SaveAsync(journey);
        var writer = app.Services.GetRequiredService<JourneyWriter>();
        Assert.Null((await writer.MergeConceptsAsync(journey.Id, People.Owner, big.Id, film.Id)).Refused);

        var added = await writer.AddConceptByAgentAsync(journey.Id, People.Owner, journey.Root.Id, film.Name, "w", null, null);
        Assert.Equal((AgentChange.AlreadyThere, big.Id), (added.Change, added.Existing?.Id));
        var renamed = await writer.ReviseConceptByAgentAsync(journey.Id, People.Owner, splash.Id, film.Name, null, null);
        Assert.Equal((AgentChange.AlreadyThere, big.Id), (renamed.Change, renamed.Existing?.Id));
    }

    [Fact]
    public async Task While_a_suggestion_by_the_others_name_is_being_explored_they_are_not_merged()
    {
        app = await RunningApp.StartAsync();
        var journey = Hanks();
        journey.Connect(journey.Root, "An actor.", [], [new("Zoltar", "w")], Now);
        journey.Connect(Named(journey, "Big"), "A film.", [], [new("Zoltar", "w")], Now);
        var zoltars = journey.Concepts.Where(c => c.Name == "Zoltar").ToList();
        await SaveAsync(journey);
        var gate = new TaskCompletionSource();
        var model = new Listening { Gate = gate.Task };
        var writer = new JourneyWriter(
            app.Services.GetRequiredService<IServiceScopeFactory>(), new ConceptGenerator(model, new SourceRegistry([])), model,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<JourneyWriter>.Instance);
        var film = Named(journey, "Big (1988 film)");
        var writing = await writer.AskAsync(journey.Id, People.Owner, zoltars[1].Id, RequestKind.Explore);

        Assert.Equal(MergeRefusal.Busy, (await writer.MergeConceptsAsync(journey.Id, People.Owner, film.Id, zoltars[0].Id)).Refused);
        gate.SetResult();
        await writing.Events!.ReadAllAsync().ToListAsync();
        Assert.Null((await writer.MergeConceptsAsync(journey.Id, People.Owner, film.Id, zoltars[0].Id)).Refused);
        await UseAsync(async db => Assert.Empty((await db.Set<Concept>().SingleAsync(c => c.Id == film.Id)).MergedNames));
    }

    [Fact]
    public async Task A_cost_saved_as_its_Concept_is_merged_away_counts_at_the_kept_one()
    {
        app = await RunningApp.StartAsync();
        var journey = Hanks();
        await SaveAsync(journey);
        var (big, film) = (Named(journey, "Big"), Named(journey, "Big (1988 film)"));
        var writer = app.Services.GetRequiredService<JourneyWriter>();
        Assert.Null((await writer.MergeConceptsAsync(journey.Id, People.Owner, big.Id, film.Id)).Refused);

        // Where it was to count was looked up before the merge.
        await app.Services.GetRequiredService<Spending>().RecordAsync(
            [new ModelUsage("Scripted", "m", 10, 10)], People.Owner, journey.Id, film.Id, RequestKind.Chat, writer.MergedInto);

        await UseAsync(async db =>
        {
            var call = await db.ModelCalls.SingleAsync();
            Assert.Equal((journey.Id, big.Id), (call.JourneyId, call.ConceptId));
        });
    }

    [Fact]
    public async Task A_file_keeps_merged_names_of_a_Concept_without_its_text_and_cannot_give_one_name_to_two()
    {
        app = await RunningApp.StartAsync();
        var journey = Hanks();
        var (big, film) = (Named(journey, "Big"), Named(journey, "Big (1988 film)"));
        var splash = Explored(journey, journey.Root, "Splash", 4);
        journey.Connect(splash, "A film.", [], [new(film.Name, "w")], Now);
        await SaveAsync(journey);
        var writer = app.Services.GetRequiredService<JourneyWriter>();
        Assert.Null((await writer.MergeConceptsAsync(journey.Id, People.Owner, big.Id, film.Id)).Refused);
        await UseAsync(db => db.Set<Section>().Where(s => EF.Property<int?>(s, "ConceptId") == big.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.Visibility, Visibility.Personal)));
        string file = await app.Client.GetStringAsync($"/api/journeys/{journey.Id}/export?personalText=false");

        var imported = await ImportAsync(file);
        Assert.True(imported.StatusCode == HttpStatusCode.OK, await imported.Content.ReadAsStringAsync());
        var id = (await imported.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var copy = (await writer.FindAsync(id, People.Owner))!;
        var kept = Named(copy, "Big");
        Assert.Equal(ExplorationStatus.Unexplored, kept.Status);
        Assert.Equal(kept, copy.Resolve(Named(copy, film.Name), Now));

        var node = System.Text.Json.Nodes.JsonNode.Parse(file)!;
        var other = node["concepts"]!.AsArray().Single(c => (string?)c!["name"] == "Splash")!;
        foreach (string taken in new[] { film.Name, "Tom Hanks" })
        {
            other["mergedNames"] = new System.Text.Json.Nodes.JsonArray(taken);
            var refused = await ImportAsync(node.ToJsonString());
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("another Concept", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        async Task<HttpResponseMessage> ImportAsync(string json)
        {
            using var body = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
            return await app.Client.PostAsync("/api/journeys/import", body);
        }
    }

    [Fact]
    public void What_grew_from_a_suggestion_stays_when_it_leads_to_the_kept_one()
    {
        var journey = Hanks();
        var (hanks, big, film) = (journey.Root, Named(journey, "Big"), Named(journey, "Big (1988 film)"));
        journey.Connect(hanks, "An actor.", [], [new(film.Name, "w")], Now);
        var again = journey.Concepts.Last(c => c.Name == film.Name);
        var grown = Explored(journey, again, "Zoltar", 5);
        Forget(journey, journey.Merge(big, film, Now));

        Assert.Equal(big, journey.Resolve(again, Now));
        Assert.Equal(again, grown.Parent);
        Assert.Contains(again, journey.Concepts);
    }

    [Fact]
    public void One_with_merged_names_and_no_text_keeps_its_own_name_too()
    {
        // As in a journey imported from a file without its personal text.
        var journey = Hanks();
        journey.Connect(journey.Root, "An actor.", [], [new("Zoltar", "w"), new("Zoltar", "w")], Now);
        var zoltars = journey.Concepts.Where(c => c.Name == "Zoltar").ToList();
        zoltars[0].MergedNames.Add("Fortune teller");
        var big = Named(journey, "Big");

        Assert.Equal(zoltars[0], journey.FindOnMap("Zoltar"));
        Assert.Equal(zoltars[0], journey.FindOnMap("Fortune teller"));
        Assert.Equal(zoltars[0], journey.Resolve(zoltars[0], Now));
        Forget(journey, journey.Merge(big, zoltars[1], Now));
        Assert.Empty(big.MergedNames);
        Hop[] hops = [new("Fortune teller", "starred", "w"), new("Toy pianos", "led to", "w")];
        var loose = journey.AddLooseTopic("Toy pianos", null, Now, null, People.Owner);
        Assert.True(BridgePlans.Problem(journey, journey.Root, hops, loose, new HashSet<int>())?.AskAgain);

        // Another explored by its name takes nothing from it.
        var other = Explored(journey, journey.Root, "Zoltar", 9);
        Assert.Equal(other, journey.Resolve(zoltars[0], Now));
        Assert.Equal(zoltars[0], journey.FindOnMap("Fortune teller"));
    }

    [Fact]
    public void Topics_by_a_third_Concepts_merged_name_are_not_folded_into_the_kept_one()
    {
        var journey = Hanks();
        var (big, film) = (Named(journey, "Big"), Named(journey, "Big (1988 film)"));
        var splash = Explored(journey, journey.Root, "Splash", 4);
        journey.Connect(splash, "A film.", [], [new(film.Name, "w")], Now);
        journey.Connect(journey.Root, "An actor.", [], [new(film.Name, "w")], Now);
        var (its, spare) = (journey.Concepts.Find(c => c.Parent == splash)!, journey.Concepts.Last(c => c.Name == film.Name));
        Forget(journey, journey.Merge(big, film, Now));

        var done = journey.Merge(splash, spare, Now);

        Assert.Equal([(spare, splash)], done.Folded);
        Assert.Equal(big, journey.Resolve(its, Now));
    }

    /// <summary>Takes the Concepts that went off the map, as saving a merge does.</summary>
    private static void Forget(KnowledgeJourney journey, Merged done)
    {
        foreach (var (gone, _) in done.Folded)
        {
            journey.Concepts.Remove(gone);
        }
    }

    [Fact]
    public async Task A_journey_started_as_its_Concept_is_merged_away_is_linked_to_the_kept_one()
    {
        app = await RunningApp.StartAsync();
        var (journey, started) = (Hanks(), Hanks());
        await SaveAsync(journey, started);
        var (big, film) = (Named(journey, "Big"), Named(journey, "Big (1988 film)"));
        var writer = app.Services.GetRequiredService<JourneyWriter>();
        Assert.Null((await writer.MergeConceptsAsync(journey.Id, People.Owner, big.Id, film.Id)).Refused);
        // Where it was to be linked was looked up before the merge.
        var link = new JourneyLink
        {
            FromJourneyId = journey.Id,
            FromConceptId = film.Id,
            ToJourneyId = started.Id,
            PersonId = People.Owner,
            At = Now,
        };

        await UseAsync(async db =>
        {
            var log = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
            Assert.Equal(big.Id, (await JourneyLinks.SaveAsync(db, writer, link, log, default)).FromConceptId);
            Assert.Equal(big.Id, (await db.JourneyLinks.SingleAsync()).FromConceptId);
        });
    }

    [Fact]
    public async Task What_is_kept_at_a_leftover_suggestion_moves_to_the_Concept_it_leads_to()
    {
        app = await RunningApp.StartAsync();
        var (journey, started) = (Hanks(), Hanks());
        var (hanks, big) = (journey.Root, Named(journey, "Big"));
        var splash = Explored(journey, hanks, "Splash", 4);
        journey.Connect(splash, "A film.", [], [new("Big", "w")], Now);
        var (film, again) = (Named(journey, "Big (1988 film)"), journey.Concepts.Last(c => c.Name == "Big"));
        journey.LinkByAgent(again, "is told in", film, Now);
        var asset = Diagram(journey, "Plot", [again]);
        await SaveAsync(journey, started);
        await UseAsync(async db =>
        {
            db.JourneyLinks.Add(new JourneyLink
            {
                FromJourneyId = journey.Id,
                FromConceptId = again.Id,
                ToJourneyId = started.Id,
                PersonId = People.Owner,
                At = Now,
            });
            await db.SaveChangesAsync();
        });

        var writer = app.Services.GetRequiredService<JourneyWriter>();
        // Opened before, as when writing it failed.
        Assert.True(await writer.OpenAsync(journey.Id, People.Owner, again.Id));

        await writer.AskAsync(journey.Id, People.Owner, again.Id, RequestKind.Explore);

        await UseAsync(async db =>
        {
            Assert.False(await db.Set<Concept>().AnyAsync(c => c.Id == again.Id));
            Assert.Equal(big.Id, await db.Set<Visit>().Select(v => v.Concept.Id).SingleAsync());
            Assert.Equal(big.Id, (await db.Set<JourneyReading>().SingleAsync()).ConceptId);
            Assert.Equal(big.Id, (await db.JourneyLinks.SingleAsync()).FromConceptId);
            Assert.Equal(big.Id, await db.Assets.Where(a => a.Id == asset.Id).SelectMany(a => a.Associations).Select(a => a.Concept.Id).SingleAsync());
            var links = await db.Set<CrossLink>().Select(l => new { l.Label, From = l.From.Id, To = l.To.Id }).ToListAsync();
            Assert.Contains(links, l => l is { Label: "is told in" } && l.From == big.Id && l.To == film.Id);
            Assert.Contains(links, l => l is { Label: "also leads to" } && l.From == splash.Id && l.To == big.Id);
        });
    }

    [Fact]
    public void Bridges_from_and_to_the_other_are_the_kept_ones()
    {
        var journey = Hanks();
        var (hanks, big, film) = (journey.Root, Named(journey, "Big"), Named(journey, "Big (1988 film)"));
        var loose = journey.AddLooseTopic("Toy pianos", null, Now, null, People.Owner);
        var from = new Bridge(BridgeReach.Close, Now) { From = film };
        var stones = journey.AddBridge(from, [new("Floor keyboards", "made", "w"), new("Toy pianos", "led to", "w")], loose, Now);

        Assert.Equal(MergeRefusal.OnBridge, journey.WhyNotMerge(big, stones[0]));
        Assert.Null(journey.WhyNotMerge(big, film));
        Assert.Null(journey.WhyNotMerge(hanks, big));
        journey.Merge(big, film, Now);

        Assert.Equal(big, from.From);
        Assert.Equal(stones, journey.StonesOf(from));
        Assert.Equal(big, stones[0].Parent);
    }

    [Fact]
    public void A_Bridge_between_the_two_is_refused_until_it_is_cemented_and_then_has_no_end()
    {
        var journey = Hanks();
        var (big, film) = (Named(journey, "Big"), Named(journey, "Big (1988 film)"));
        var bridge = new Bridge(BridgeReach.Close, Now) { From = big, To = film };
        journey.AddBridgeBetween(bridge, [new("Body swap", "is about", "w"), new("Comedy", "is a kind of", "w"), new("Big (1988 film)", "gave us", "w")], Now);
        var stones = journey.StonesOf(bridge);
        Assert.Equal((2, film), (stones.Count, bridge.To));

        Assert.Equal(MergeRefusal.BridgeBetween, journey.WhyNotMerge(big, film));
        journey.AddSection(stones[0], "About it.", "fake", Now);
        Assert.Null(journey.WhyNotMerge(big, film));
        journey.Merge(big, film, Now);

        Assert.Null(bridge.To);
        Assert.Equal(stones, journey.StonesOf(bridge));
        Assert.Empty(journey.CrossLinks);
    }

    [Fact]
    public void A_Bridge_keeps_its_end_when_another_link_joins_the_same_two()
    {
        var journey = Hanks();
        var (hanks, big, film) = (journey.Root, Named(journey, "Big"), Named(journey, "Big (1988 film)"));
        var bridge = new Bridge(BridgeReach.Close, Now) { From = hanks, To = film };
        journey.AddBridgeBetween(bridge, [new("Body swap", "played with", "w"), new("Big (1988 film)", "gave us", "w")], Now);
        journey.LinkByAgent(big, "is about", journey.StonesOf(bridge)[0], Now);

        journey.Merge(big, film, Now);

        Assert.Equal(big, bridge.To);
        Assert.Equal("gave us", Assert.Single(journey.CrossLinks).Label);
        Assert.NotNull(journey.ClosingLinkOf(bridge));
    }

    [Fact]
    public void Two_Bridges_are_not_made_to_close_between_the_same_two()
    {
        var journey = Hanks();
        var film = Named(journey, "Big (1988 film)");
        // S ends a Bridge to the film, and K one to S.
        var toFilm = new Bridge(BridgeReach.Close, Now) { From = journey.Root, To = film };
        journey.AddBridgeBetween(toFilm, [new("Body swap", "played with", "w"), new("Big (1988 film)", "gave us", "w")], Now);
        var s = journey.StonesOf(toFilm)[0];
        var toStone = new Bridge(BridgeReach.Close, Now) { From = Named(journey, "Big"), To = s };
        journey.AddBridgeBetween(toStone, [new("Wishes", "come from", "w"), new("Body swap", "lead to", "w")], Now);
        var k = journey.StonesOf(toStone)[0];

        Assert.Equal(MergeRefusal.OnBridge, journey.WhyNotMerge(k, film));
    }

    [Fact]
    public void The_kept_one_is_written_from_what_it_was_unless_nothing_narrowed_that()
    {
        var (book, other) = (new ConceptAnchor("test", "a"), new ConceptAnchor("test", "b"));
        Concept Kept(ConceptAnchor? above)
        {
            var journey = Hanks();
            var parent = journey.AddByAgent(journey.Root, "Films", "w", Now, null, People.Owner, above);
            var kept = Explored(journey, parent, "The film", 3);
            var merged = journey.AddByAgent(journey.Root, "A film", "w", Now, null, People.Owner, book);
            journey.AddSection(merged, "Its text.", "fake", Now);
            journey.Merge(kept, merged, Now);
            return kept;
        }

        Assert.Equal(book, KnowledgeJourney.ScopeOf(Kept(null)));
        Assert.Equal(other, KnowledgeJourney.ScopeOf(Kept(other)));
    }

    [Theory]
    // The item of the Concept above the other, the other, the one between them, and the kept one.
    [InlineData(null, null, "a", null, true)]
    [InlineData("b", null, "a", null, true)]
    [InlineData(null, "b", "a", null, true)]
    [InlineData(null, null, "a", "b", false)]
    [InlineData(null, "a", "a", null, false)]
    [InlineData("a", null, "a", null, false)]
    [InlineData("a", null, null, null, false)]
    [InlineData(null, "a", null, null, false)]
    [InlineData(null, null, null, null, false)]
    public void One_that_would_leave_the_item_it_is_written_from_is_not_kept(
        string? above, string? other, string? between, string? own, bool refused)
    {
        var journey = Hanks();
        Concept Under(Concept parent, string name, string? item)
        {
            var concept = journey.AddByAgent(parent, name, "w", Now, null, People.Owner, item is null ? null : new("test", item));
            journey.AddSection(concept, "Its text.", "fake", Now);
            return concept;
        }

        var top = Under(journey.Root, "Films", above);
        var upper = Under(top, "Comedies", other);
        var lower = Under(Under(upper, "The film", between), "Funny films", own);
        var scope = KnowledgeJourney.ScopeOf(lower);

        Assert.Equal(refused ? MergeRefusal.LeavesItem : null, journey.WhyNotMerge(lower, upper));
        // The other way round, the kept one stays where it is.
        Assert.Null(journey.WhyNotMerge(upper, lower));
        if (!refused)
        {
            journey.Merge(lower, upper, Now);
            Assert.Equal(scope, KnowledgeJourney.ScopeOf(lower));
        }
    }

    [Fact]
    public async Task A_merge_that_would_leave_an_item_is_refused_in_the_servers_words_and_changes_nothing()
    {
        app = await RunningApp.StartAsync();
        var journey = Hanks();
        var big = Named(journey, "Big");
        var between = journey.AddByAgent(big, "Zoltar", "w", Now, null, People.Owner, new("test", "a"));
        var kept = Explored(journey, between, "The film", 3);
        await SaveAsync(journey);

        var answer = await app.Client.PostAsJsonAsync($"/api/journeys/{journey.Id}/concepts/c{kept.Id}/merge", new { conceptId = $"c{big.Id}" });

        Assert.Equal(HttpStatusCode.Conflict, answer.StatusCode);
        Assert.Equal("mergeLeavesItem", (await answer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        await UseAsync(async db => Assert.True(await db.Set<Concept>().AnyAsync(c => c.Id == big.Id)));
    }

    [Fact]
    public void A_parent_nobody_explored_still_leads_to_the_kept_one()
    {
        var journey = Hanks();
        var parent = journey.AddByAgent(journey.Root, "Comedies", "w", Now, null, People.Owner);
        var twin = Explored(journey, parent, "Big, a comedy", 5);

        journey.Merge(Named(journey, "Big"), twin, Now);

        Assert.Equal((parent, Named(journey, "Big")), (Assert.Single(journey.CrossLinks).From, journey.CrossLinks[0].To));
    }

    [Fact]
    public async Task A_reply_being_written_in_a_Chat_at_the_other_is_saved_at_the_kept_one()
    {
        app = await RunningApp.StartAsync();
        var journey = Hanks();
        await SaveAsync(journey);
        var (big, film) = (Named(journey, "Big"), Named(journey, "Big (1988 film)"));
        var writer = app.Services.GetRequiredService<JourneyWriter>();
        var gate = new TaskCompletionSource();
        var model = new Listening { Gate = gate.Task };
        var chat = new ConceptChat(
            app.Services.GetRequiredService<IServiceScopeFactory>(), model, new ConceptGenerator(model, new SourceRegistry([])), writer,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ConceptChat>.Instance);
        var reply = await chat.SendAsync(journey.Id, People.Owner, film.Id, "Who directed it?");
        var other = await chat.SendAsync(journey.Id, People.Owner, big.Id, "Who wrote it?");

        Assert.Null((await writer.MergeConceptsAsync(journey.Id, People.Owner, big.Id, film.Id)).Refused);
        gate.SetResult();
        // Both are the first in a Chat that is one now, and each makes it if it isn't there.
        Assert.IsType<FinishedEvent>((await reply.Events!.ReadAllAsync().ToListAsync())[^1]);
        Assert.IsType<FinishedEvent>((await other.Events!.ReadAllAsync().ToListAsync())[^1]);

        await UseAsync(async db =>
        {
            var kept = await db.Chats.Include(c => c.Messages.OrderBy(m => m.Id)).SingleAsync();
            Assert.Equal((big.Id, 4), (kept.ConceptId, kept.Messages.Count));
            Assert.All([0, 2], i => Assert.Equal((ChatSpeaker.Reader, "Written."), (kept.Messages[i].Speaker, kept.Messages[i + 1].Text)));
        });
    }

    [Fact]
    public async Task What_a_reply_cost_that_failed_after_its_Concept_was_merged_away_counts_at_the_kept_one()
    {
        app = await RunningApp.StartAsync();
        var journey = Hanks();
        await SaveAsync(journey);
        var (big, film) = (Named(journey, "Big"), Named(journey, "Big (1988 film)"));
        var writer = app.Services.GetRequiredService<JourneyWriter>();
        var gate = new TaskCompletionSource();
        var model = new Failing(gate.Task);
        var chat = new ConceptChat(
            app.Services.GetRequiredService<IServiceScopeFactory>(), model, new ConceptGenerator(model, new SourceRegistry([])), writer,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ConceptChat>.Instance, app.Services.GetRequiredService<Spending>());
        var reply = await chat.SendAsync(journey.Id, People.Owner, film.Id, "Who directed it?");

        Assert.Null((await writer.MergeConceptsAsync(journey.Id, People.Owner, big.Id, film.Id)).Refused);
        gate.SetResult();
        Assert.IsType<FailedEvent>((await reply.Events!.ReadAllAsync().ToListAsync())[^1]);

        await UseAsync(async db => Assert.Equal(big.Id, (await db.ModelCalls.SingleAsync()).ConceptId));
    }

    [Fact]
    public async Task A_Chat_is_busy_while_a_reply_begun_at_a_Concept_merged_into_it_is_being_written()
    {
        app = await RunningApp.StartAsync();
        var journey = Hanks();
        await SaveAsync(journey);
        var (big, film) = (Named(journey, "Big"), Named(journey, "Big (1988 film)"));
        var writer = app.Services.GetRequiredService<JourneyWriter>();
        var gate = new TaskCompletionSource();
        var model = new Listening { Gate = gate.Task };
        var chat = new ConceptChat(
            app.Services.GetRequiredService<IServiceScopeFactory>(), model, new ConceptGenerator(model, new SourceRegistry([])), writer,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ConceptChat>.Instance);
        var reply = await chat.SendAsync(journey.Id, People.Owner, film.Id, "Who directed it?");
        Assert.Null((await writer.MergeConceptsAsync(journey.Id, People.Owner, big.Id, film.Id)).Refused);

        Assert.Equal(ConceptChat.Cleared.Busy, await chat.ClearAsync(journey.Id, People.Owner, big.Id, default));
        Assert.Null((await chat.SendAsync(journey.Id, People.Owner, big.Id, "And who wrote it?")).Events);
        gate.SetResult();
        await reply.Events!.ReadAllAsync().ToListAsync();
        Assert.Equal(ConceptChat.Cleared.Done, await chat.ClearAsync(journey.Id, People.Owner, big.Id, default));
    }

    [Fact]
    public async Task While_a_stone_of_a_Bridge_that_ends_at_one_is_being_written_they_are_not_merged()
    {
        app = await RunningApp.StartAsync();
        var journey = Hanks();
        var (big, film) = (Named(journey, "Big"), Named(journey, "Big (1988 film)"));
        var bridge = new Bridge(BridgeReach.Close, Now) { From = big, To = film };
        journey.AddBridgeBetween(bridge, [new("Body swap", "played with", "w"), new("Big (1988 film)", "gave us", "w")], Now);
        var stone = journey.StonesOf(bridge)[0];
        await SaveAsync(journey);
        var gate = new TaskCompletionSource();
        var model = new Listening { Gate = gate.Task };
        var writer = new JourneyWriter(
            app.Services.GetRequiredService<IServiceScopeFactory>(), new ConceptGenerator(model, new SourceRegistry([])), model,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<JourneyWriter>.Instance);
        var writing = await writer.AskAsync(journey.Id, People.Owner, stone.Id, RequestKind.Explore);

        Assert.Equal(MergeRefusal.Busy, (await writer.MergeConceptsAsync(journey.Id, People.Owner, big.Id, film.Id)).Refused);
        gate.SetResult();
        await writing.Events!.ReadAllAsync().ToListAsync();
        // Its text was written before the rest failed, so the Bridge is part of the map now.
        Assert.Null((await writer.MergeConceptsAsync(journey.Id, People.Owner, big.Id, film.Id)).Refused);
    }

    [Theory]
    [InlineData("AT&amp;T *Big*", "### AT\\&amp;T \\*Big\\*\n\n### Its own\n\nThe film.")]
    [InlineData("Its own", "### Its own\n\nThe film.")]
    public async Task The_others_name_heads_its_text_once_and_shows_as_it_is(string name, string expected)
    {
        app = await RunningApp.StartAsync();
        var journey = Hanks();
        var twin = Explored(journey, journey.Root, name, 5, "### Its own\n\nThe film.");
        await SaveAsync(journey);
        var big = Named(journey, "Big");

        await app.Services.GetRequiredService<JourneyWriter>().MergeConceptsAsync(journey.Id, People.Owner, big.Id, twin.Id);

        var sections = await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{journey.Id}/concepts/c{big.Id}/sections");
        Assert.Equal(expected, sections[1].GetProperty("text").GetString());
    }

    [Fact]
    public void What_cannot_be_merged_is_said()
    {
        var journey = Hanks();
        var (hanks, big) = (journey.Root, Named(journey, "Big"));
        journey.Connect(hanks, "An actor.", [], [new("Apollo 13", "w"), new("Philadelphia", "w"), new("Splash", "w")], Now);
        journey.Connect(big, "A film.", [], [new("Splash", "w")], Now);
        journey.AddSection(journey.Concepts.First(c => c.Name == "Splash"), "A mermaid.", "fake", Now);

        Assert.Equal(MergeRefusal.Same, journey.WhyNotMerge(big, big));
        Assert.Equal(MergeRefusal.NothingWritten, journey.WhyNotMerge(Named(journey, "Apollo 13"), Named(journey, "Philadelphia")));
        Assert.Equal(MergeRefusal.NameTaken, journey.WhyNotMerge(journey.Concepts.Last(c => c.Name == "Splash"), big));
        // An unexplored one can be kept, and becomes explored with the other's text.
        Assert.Null(journey.WhyNotMerge(Named(journey, "Apollo 13"), big));
        Assert.Null(journey.WhyNotMerge(journey.Concepts.Last(c => c.Name == "Splash"), journey.Concepts.First(c => c.Name == "Splash")));
    }

    [Fact]
    public async Task Everything_kept_at_the_other_moves_and_nothing_written_is_lost()
    {
        app = await RunningApp.StartAsync();
        var journey = Hanks();
        var (hanks, big, film) = (journey.Root, Named(journey, "Big"), Named(journey, "Big (1988 film)"));
        // The other's text: written afresh once, with a Diagram, a Highlight and a personal Passage.
        const string Fence = "```mermaid\nflowchart TD\n    Josh --> Zoltar\n```";
        journey.Refresh(film, [new($"A boy grows up.[1]\n\n{Fence}", "fake", null, Now, [], [Cited(1)], null)], Now);
        journey.AddSection(film, "### Why a piano?\n\nIt was in the shop.", "fake", Now);
        var words = journey.MakeTopic(film, film.Sections[0], "boy", 1, new("Boyhood", "w"), Now);
        // Each leads to the other somewhere, and so to itself once they are one.
        journey.MakeTopic(big, big.Sections[0], "film", 5, new("Big (1988 film)", "w"), Now);
        journey.MakeTopic(hanks, hanks.Sections[0], "acts", 3, new("Big (1988 film)", "w"), Now);
        big.Pages.Add(new LinkedPage("https://example.org/big", "Big", Now));
        film.Pages.Add(new LinkedPage("https://example.org/big", "Big", Now));
        film.Pages.Add(new LinkedPage("https://example.org/film", "Film", Now));
        var shared = Diagram(journey, "Shared", [big, film]);
        var its = Diagram(journey, "Its own", [film]);
        its.FromSection = film.Sections[0];
        its.FromConcept = film;
        its.Derivation = new(film.Name, film.Sections[0].Text.IndexOf("```", StringComparison.Ordinal), 2, "fake", null, null, Now, false);
        var started = KnowledgeJourney.Start("Zoltar machines", People.Owner, Now);
        await SaveAsync(journey, started);
        Assert.True(await app.Services.GetRequiredService<JourneyWriter>().OpenAsync(journey.Id, People.Owner, film.Id));
        await UseAsync(async db =>
        {
            db.Add(new Chat { JourneyId = journey.Id, ConceptId = big.Id, PersonId = People.Owner, Messages = [new(ChatSpeaker.Reader, "one", Now)] });
            await db.SaveChangesAsync();
            db.Add(new Chat { JourneyId = journey.Id, ConceptId = film.Id, PersonId = People.Owner, Messages = [new(ChatSpeaker.Reader, "two", Now)] });
            db.Add(new JourneyLink { FromJourneyId = journey.Id, FromConceptId = film.Id, ToJourneyId = started.Id, PersonId = People.Owner, At = Now });
            db.Add(new ModelCall(Now, "p", "m", 1, 0, 1, 0, 0.5m) { JourneyId = journey.Id, ConceptId = film.Id, PersonId = People.Owner, Kind = RequestKind.Explore });
            await db.SaveChangesAsync();
        });

        var answer = await app.Client.PostAsJsonAsync($"/api/journeys/{journey.Id}/concepts/c{big.Id}/merge", new { conceptId = $"c{film.Id}" });

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var merged = await answer.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal($"c{big.Id}", merged.GetProperty("conceptId").GetString());
        Assert.Equal([$"c{film.Id}"], merged.GetProperty("removed").EnumerateArray().Select(r => r.GetString()));
        await UseAsync(async db =>
        {
            Assert.False(await db.Set<Concept>().AnyAsync(c => c.Id == film.Id));
            var kept = await db.Set<Concept>().Where(c => c.Id == big.Id).Include(c => c.Pages)
                .Include(c => c.Sections).ThenInclude(s => s.Passages).Include(c => c.Sections).ThenInclude(s => s.Highlights).ThenInclude(h => h.Topic)
                .Include(c => c.EarlierSections).SingleAsync();
            var text = kept.Sections.OrderBy(s => s.Position).ToList();
            Assert.Equal(
                ["A 1988 film.", $"### Big (1988 film)\n\nA boy grows up.[1]\n\n{Fence}", "### Why a piano?\n\nIt was in the shop."], text.Select(s => s.Text));
            Assert.Equal([0, 1, 2], text.Select(s => s.Position));
            Assert.All(text, s => Assert.Equal(1, s.Version));
            // A Passage's mark, a Highlight and what was copied from the text still fit it.
            Assert.Equal(Visibility.Personal, Assert.Single(text[1].Passages).Visibility);
            var highlight = Assert.Single(text[1].Highlights);
            Assert.Equal(("boy", 1 + "Big(1988film)".Length, words.Id), (highlight.Words, highlight.Start, highlight.Topic.Id));
            Assert.Empty(text[0].Highlights);
            // The other's earlier text can still be brought back, as a Version of its own.
            Assert.Equal([(2, "The film Big.")], kept.EarlierSections.Select(s => (s.Version, s.Text)));
            Assert.Equal(["https://example.org/big", "https://example.org/film"], kept.Pages.Select(p => p.Url).Order());

            Assert.Equal(big.Id, (await db.Set<Highlight>().Include(h => h.Topic).SingleAsync(h => h.Words == "acts")).Topic.Id);
            Assert.Equal([(shared.Id, big.Id), (its.Id, big.Id)], (await db.Set<Association>().Include(a => a.Concept).OrderBy(a => a.Id).ToListAsync())
                .Select(a => (a.AssetId, a.Concept.Id)).OrderBy(a => a.AssetId == shared.Id ? 0 : 1));
            var diagram = await db.Assets.SingleAsync(a => a.Id == its.Id);
            Assert.Equal((text[1].Id, big.Id), (diagram.FromSectionId, diagram.FromConceptId));
            Assert.Equal(text[1].Text.IndexOf("```", StringComparison.Ordinal), diagram.Derivation!.At);

            var chat = await db.Chats.Include(c => c.Messages.OrderBy(m => m.Id)).SingleAsync();
            Assert.Equal((big.Id, "one", "two"), (chat.ConceptId, chat.Messages[0].Text, chat.Messages[1].Text));
            Assert.Equal(big.Id, (await db.JourneyLinks.SingleAsync()).FromConceptId);
            Assert.Equal(big.Id, (await db.ModelCalls.SingleAsync()).ConceptId);
            Assert.Equal(big.Id, (await db.Set<Visit>().Include(v => v.Concept).SingleAsync()).Concept.Id);
            Assert.Equal(big.Id, (await db.Set<JourneyReading>().SingleAsync()).ConceptId);
        });
        // The same Diagram kept again is found, not kept twice.
        var writer = app.Services.GetRequiredService<JourneyWriter>();
        var sections = await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{journey.Id}/concepts/c{big.Id}/sections");
        int second = sections[1].GetProperty("id").GetInt32();
        var again = await writer.ExtractDiagramAsync(
            journey.Id, People.Owner, null, new(second, sections[1].GetProperty("text").GetString()!.IndexOf("```", StringComparison.Ordinal), "flowchart TD\n    Josh --> Zoltar"));
        Assert.Equal((ExtractionChange.Existing, its.Id), (again.Change, again.Asset?.Id));
        // Search finds it by either name and by either text, once.
        foreach (string sought in new[] { "1988 film", "boy grows" })
        {
            var found = await app.Client.GetFromJsonAsync<JsonElement>($"/api/search?q={Uri.EscapeDataString(sought)}");
            Assert.Equal([$"c{big.Id}"], found.EnumerateArray().Select(r => r.GetProperty("conceptId").GetString()).Distinct());
        }
    }

    [Fact]
    public async Task The_Start_can_be_merged_away_and_the_journey_still_exports_imports_replays_and_shows_on_its_public_link()
    {
        app = await RunningApp.StartAsync();
        var journey = Hanks();
        // The one to keep is the youngest on the map, so what it takes over is older than it.
        var late = Explored(journey, Named(journey, "Big"), "Tom Hanks's career", 20);
        await SaveAsync(journey);
        Assert.True(await app.Services.GetRequiredService<JourneyWriter>().OpenAsync(journey.Id, People.Owner, journey.Root.Id));
        string address = $"/api/journeys/{journey.Id}";
        var start = journey.Root;

        Assert.Equal(HttpStatusCode.OK, (await app.Client.PostAsJsonAsync($"{address}/concepts/c{late.Id}/merge", new { conceptId = $"c{start.Id}" })).StatusCode);

        var map = await app.Client.GetFromJsonAsync<JsonElement>(address);
        Assert.Equal(($"c{late.Id}", 3), (map.GetProperty("rootId").GetString(), map.GetProperty("concepts").GetArrayLength()));
        // Nothing comes to a Replay before what it hangs from.
        var history = await app.Client.GetFromJsonAsync<JsonElement>($"{address}/history");
        Assert.Equal($"c{late.Id}", history.GetProperty("explored")[0].GetProperty("conceptId").GetString());
        string file = await app.Client.GetStringAsync($"{address}/export");
        using var body = new StringContent(file, System.Text.Encoding.UTF8, "application/json");
        var imported = await app.Client.PostAsync("/api/journeys/import", body);
        Assert.True(imported.StatusCode == HttpStatusCode.OK, await imported.Content.ReadAsStringAsync());
        await UseAsync(async db =>
        {
            Assert.All(await db.Set<Concept>().Where(c => c.Name == late.Name).ToListAsync(), c => Assert.Equal([start.Name], c.MergedNames));
            string token = Tokens.New();
            (await db.Journeys.SingleAsync(j => j.Id == journey.Id)).TurnPublicLinkOn(token, Now);
            await db.SaveChangesAsync();
            var shown = await app.Client.GetFromJsonAsync<JsonElement>($"/api/public/{token}");
            Assert.Equal(("Tom Hanks's career", 3), (shown.GetProperty("name").GetString(), shown.GetProperty("concepts").GetArrayLength()));
        });
    }

    [Fact]
    public async Task An_unexplored_one_that_is_kept_becomes_explored_with_the_others_text_as_it_was()
    {
        app = await RunningApp.StartAsync();
        var journey = Hanks();
        journey.Connect(journey.Root, "An actor.", [], [new("Big", "w"), new("The movie Big", "w")], Now);
        var topic = Named(journey, "The movie Big");
        var big = Named(journey, "Big");
        await SaveAsync(journey);
        var writer = app.Services.GetRequiredService<JourneyWriter>();

        var done = await writer.MergeConceptsAsync(journey.Id, People.Owner, topic.Id, big.Id);

        Assert.Null(done.Refused);
        // The suggestion named Big was for the Concept that went.
        Assert.Equal([big.Id], done.Removed);
        var saved = (await writer.FindAsync(journey.Id, People.Owner))!;
        Assert.Equal(ExplorationStatus.Reading, saved.Concepts.Single(c => c.Id == topic.Id).Status);
        var sections = await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{journey.Id}/concepts/c{topic.Id}/sections");
        Assert.Equal("A 1988 film.", Assert.Single(sections.EnumerateArray()).GetProperty("text").GetString());
    }

    [Fact]
    public async Task Only_the_owner_merges_and_refusals_say_why()
    {
        app = await RunningApp.StartAsync();
        var journey = Hanks();
        await SaveAsync(journey);
        var (big, film) = (Named(journey, "Big"), Named(journey, "Big (1988 film)"));
        var writer = app.Services.GetRequiredService<JourneyWriter>();

        Assert.Equal(MergeRefusal.NotFound, (await writer.MergeConceptsAsync(journey.Id, Guid.NewGuid(), big.Id, film.Id)).Refused);
        var same = await app.Client.PostAsJsonAsync($"/api/journeys/{journey.Id}/concepts/c{big.Id}/merge", new { conceptId = $"c{big.Id}" });
        Assert.Equal((HttpStatusCode.BadRequest, "mergeSame"), (same.StatusCode, await CodeOf(same)));
        var gone = await app.Client.PostAsJsonAsync($"/api/journeys/{journey.Id}/concepts/c{big.Id}/merge", new { conceptId = "c0" });
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Fact]
    public async Task Bringing_back_the_others_earlier_text_publishes_nothing()
    {
        app = await RunningApp.StartAsync();
        var journey = Hanks();
        var (big, film) = (Named(journey, "Big"), Named(journey, "Big (1988 film)"));
        journey.AddSection(film, "### Cast\n\nTom Hanks.", "fake", Now);
        journey.Refresh(film, [new("Afresh.", "fake", null, Now, [], [], null), new("### Cast\n\nHanks.", "fake", null, Now, [], [], null)], Now);
        await SaveAsync(journey);
        var writer = app.Services.GetRequiredService<JourneyWriter>();
        Assert.Null((await writer.MergeConceptsAsync(journey.Id, People.Owner, big.Id, film.Id)).Refused);

        // Marked only now, in another place than its earlier wording had.
        await UseAsync(async db =>
        {
            int its = await db.Set<Section>().Where(s => EF.Property<int?>(s, "ConceptId") == big.Id && s.Position == 1).Select(s => s.Id).SingleAsync();
            Assert.Equal(VisibilityChange.Done, await writer.SetSectionVisibilityAsync(journey.Id, its, Visibility.Personal));
        });
        // The kept one's text was Version 1, so the other's first Version is the second.
        Assert.Equal(JourneyWriter.Restored.Done, await writer.RestoreAsync(journey.Id, People.Owner, big.Id, 2));

        await UseAsync(async db =>
        {
            var now = await db.Set<Section>().Where(s => EF.Property<int?>(s, "ConceptId") == big.Id).OrderBy(s => s.Position).ToListAsync();
            Assert.Equal(["The film Big.", "### Cast\n\nTom Hanks."], now.Select(s => s.Text));
            Assert.All(now, s => Assert.Equal(Visibility.Personal, s.Visibility));
        });
    }

    [Fact]
    public async Task A_place_with_no_text_now_still_says_what_is_personal_there()
    {
        var journey = Hanks();
        var big = Named(journey, "Big");
        static RewrittenSection New(string text) => new(text, "fake", null, Now, [], [], null);
        // Version 1 has one Section, and Versions 2 and 3 two, the second marked personal once it was written afresh.
        journey.Refresh(big, [New("Once more.")], Now);
        journey.AddSection(big, "The other's.", "fake", Now);
        journey.Refresh(big, [New("Again."), New("The other's, again.")], Now);
        big.Sections[1].Visibility = Visibility.Personal;
        await SetIdsAsync(journey);

        Assert.True(journey.Restore(big, 1, Now));
        Assert.True(journey.Restore(big, 2, Now));

        Assert.Equal([Visibility.Public, Visibility.Personal], big.Sections.Select(s => s.Visibility));
    }

    [Fact]
    public async Task A_Section_marked_personal_while_topics_are_tied_together_keeps_what_was_written_personal()
    {
        app = await RunningApp.StartAsync();
        var journey = Hanks();
        await SaveAsync(journey);
        var big = Named(journey, "Big");
        var gate = new TaskCompletionSource();
        var model = new Listening { Gate = gate.Task };
        var writer = new JourneyWriter(
            app.Services.GetRequiredService<IServiceScopeFactory>(), new ConceptGenerator(model, new SourceRegistry([])), model,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<JourneyWriter>.Instance);
        var writing = await writer.AskAsync(journey.Id, People.Owner, big.Id, RequestKind.TieTogether, joined: [journey.Root.Id]);
        await writer.SetSectionVisibilityAsync(journey.Id, big.Sections[0].Id, Visibility.Personal);
        gate.SetResult();
        await writing.Events!.ReadAllAsync().ToListAsync();

        await UseAsync(async db => Assert.Equal(
            [Visibility.Personal, Visibility.Personal],
            await db.Set<Section>().Where(s => EF.Property<int?>(s, "ConceptId") == big.Id).Select(s => s.Visibility).ToListAsync()));
    }

    [Fact]
    public void Tying_merged_topics_together_draws_on_no_personal_text()
    {
        var journey = Hanks();
        var big = Named(journey, "Big");
        journey.AddSection(big, "My own notes.", "fake", Now, visibility: Visibility.Personal);

        // What is written is public, and could repeat it.
        Assert.Equal("A 1988 film.", journey.RequestFor(big, RequestKind.TieTogether).Text);
    }

    [Fact]
    public void Pages_of_a_topic_made_from_the_others_earlier_text_still_count_where_its_Section_is_now()
    {
        var concept = Named(Hanks(), "Big");
        concept.Sections.Add(new Section(1, "### Cast\n\nHanks.", "fake", Now));
        var led = Named(Hanks(), "Big (1988 film)");
        led.Pages.Add(new LinkedPage("https://example.org/cast", "Cast", Now));
        concept.EarlierSections.Add(new Section(4, "### Cast\n\nTom Hanks.", "fake", Now) { Topic = led });

        Assert.Equal(["https://example.org/cast"], KnowledgeJourney.PagesFor(concept, 1)!);
        Assert.Null(KnowledgeJourney.PagesFor(concept, 0));
        // With two of that heading, only the place tells which it was.
        concept.Sections.Add(new Section(2, "### Cast\n\nOthers.", "fake", Now));
        Assert.Null(KnowledgeJourney.PagesFor(concept, 1));
    }

    [Fact]
    public async Task While_a_Bridge_that_may_start_anywhere_is_being_planned_nothing_is_merged()
    {
        app = await RunningApp.StartAsync();
        var journey = Hanks();
        var loose = journey.AddLooseTopic("Toy pianos", null, Now, null, People.Owner);
        await SaveAsync(journey);
        var gate = new TaskCompletionSource();
        var model = new Listening { Gate = gate.Task };
        var writer = new JourneyWriter(
            app.Services.GetRequiredService<IServiceScopeFactory>(), new ConceptGenerator(model, new SourceRegistry([])), model,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<JourneyWriter>.Instance);
        var planning = await writer.BridgeAsync(journey.Id, People.Owner, loose.Id, BridgeReach.Close, null, null, null);
        var (big, film) = (Named(journey, "Big"), Named(journey, "Big (1988 film)"));

        Assert.Equal(MergeRefusal.Busy, (await writer.MergeConceptsAsync(journey.Id, People.Owner, big.Id, film.Id)).Refused);
        gate.SetResult();
        await planning.Events!.ReadAllAsync().ToListAsync();
        Assert.Null((await writer.MergeConceptsAsync(journey.Id, People.Owner, big.Id, film.Id)).Refused);
    }

    [Fact]
    public async Task While_another_of_the_kept_ones_name_is_being_explored_they_are_not_merged()
    {
        app = await RunningApp.StartAsync();
        var journey = Hanks();
        journey.Connect(journey.Root, "An actor.", [], [new("Zoltar", "w")], Now);
        journey.Connect(Named(journey, "Big"), "A film.", [], [new("Zoltar", "w")], Now);
        var zoltars = journey.Concepts.Where(c => c.Name == "Zoltar").ToList();
        await SaveAsync(journey);
        var gate = new TaskCompletionSource();
        var model = new Listening { Gate = gate.Task };
        var writer = new JourneyWriter(
            app.Services.GetRequiredService<IServiceScopeFactory>(), new ConceptGenerator(model, new SourceRegistry([])), model,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<JourneyWriter>.Instance);
        var film = Named(journey, "Big (1988 film)");
        var writing = await writer.AskAsync(journey.Id, People.Owner, zoltars[1].Id, RequestKind.Explore);

        Assert.Equal(MergeRefusal.Busy, (await writer.MergeConceptsAsync(journey.Id, People.Owner, zoltars[0].Id, film.Id)).Refused);
        gate.SetResult();
        await writing.Events!.ReadAllAsync().ToListAsync();
        Assert.Equal(MergeRefusal.NameTaken, (await writer.MergeConceptsAsync(journey.Id, People.Owner, zoltars[0].Id, film.Id)).Refused);
    }

    [Fact]
    public async Task A_Replay_shows_a_stone_that_was_kept_after_the_stones_before_it()
    {
        app = await RunningApp.StartAsync();
        var journey = Hanks();
        var (big, film) = (Named(journey, "Big"), Named(journey, "Big (1988 film)"));
        var loose = journey.AddLooseTopic("Toy pianos", null, Now.AddHours(1), null, People.Owner);
        var stones = journey.AddBridge(
            new Bridge(BridgeReach.Close, Now.AddHours(1)) { From = big },
            [new("Floor keyboards", "made", "w"), new("Toy pianos", "led to", "w")], loose, Now.AddHours(1));
        await SaveAsync(journey);
        var writer = app.Services.GetRequiredService<JourneyWriter>();

        // The kept stone is explored since the other was, long before there was a Bridge.
        Assert.Null((await writer.MergeConceptsAsync(journey.Id, People.Owner, stones[1].Id, film.Id)).Refused);

        await UseAsync(async db =>
        {
            var history = (await JourneyHistory.FindAsync(db, journey.Id, People.Owner))!;
            var before = history.Bridged.Single(b => b.ConceptId == $"c{stones[0].Id}").At;
            Assert.True(history.Explored.Single(e => e.ConceptId == $"c{stones[1].Id}").At > before);
            Assert.True(history.Bridged.Single(b => b.ConceptId == $"c{stones[1].Id}").At > before);
        });
    }

    [Fact]
    public async Task The_model_can_then_add_a_Section_or_write_it_all_as_one_text()
    {
        app = await RunningApp.StartAsync();
        var journey = Hanks();
        var film = Named(journey, "Big (1988 film)");
        var piano = Explored(journey, film, "Walking piano", 5);
        await SaveAsync(journey);
        string at = $"/api/journeys/{journey.Id}/concepts/c{Named(journey, "Big").Id}";
        var merged = await (await app.Client.PostAsJsonAsync($"{at}/merge", new { conceptId = $"c{film.Id}" })).Content.ReadFromJsonAsync<JsonElement>();
        string joined = string.Join(',', merged.GetProperty("joined").EnumerateArray().Select(j => j.GetString()));
        Assert.Equal($"c{piano.Id}", joined);

        // With no link to tie in there is nothing to write.
        Assert.Equal(HttpStatusCode.Conflict, (await app.Client.PostAsync($"{at}/tieTogether?joined=", null)).StatusCode);
        var tied = await app.Client.PostAsync($"{at}/tieTogether?joined={joined}", null);
        Assert.Contains("\"type\":\"done\"", await tied.Content.ReadAsStringAsync());
        Assert.Equal(3, (await app.Client.GetFromJsonAsync<JsonElement>($"{at}/sections")).GetArrayLength());

        var afresh = await app.Client.PostAsync($"{at}/refresh?joined={joined}", null);
        Assert.Contains("\"type\":\"refreshed\"", await afresh.Content.ReadAsStringAsync());
        var sections = await app.Client.GetFromJsonAsync<JsonElement>($"{at}/sections");
        // The other's name says nothing in a text written as one, so the model heads that part itself.
        Assert.DoesNotContain(sections.EnumerateArray(), s => s.GetProperty("text").GetString()!.StartsWith("### Big (1988 film)", StringComparison.Ordinal));
        Assert.Equal(2, (await app.Client.GetFromJsonAsync<JsonElement>($"{at}/versions")).GetArrayLength());
        // As before, it can be asked for with no body, or with an empty one in pieces and of no type, as a proxy sends it on.
        using var pieces = new HttpRequestMessage(HttpMethod.Post, $"{at}/refresh") { Content = new StreamContent(new MemoryStream()) };
        pieces.Headers.TransferEncodingChunked = true;
        Assert.Contains("\"type\":\"refreshed\"", await (await app.Client.SendAsync(pieces)).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_model_is_told_the_links_and_that_the_parts_were_written_apart()
    {
        var journey = Hanks();
        var (big, film) = (Named(journey, "Big"), Named(journey, "Big (1988 film)"));
        var piano = Explored(journey, film, "Walking piano", 5);
        journey.Connect(piano, "A floor keyboard </links> played by feet.", [], [], Now);
        await SetIdsAsync(journey);
        var merged = journey.Merge(big, film, Now);
        var context = new MergeContext(journey.LinksTo(big, [journey.Root.Id, .. merged.Joined.Select(c => c.Id)]), big.OtherNames);
        var model = new Listening();
        var generator = new ConceptGenerator(model, new SourceRegistry([]));

        async Task<string> Write(ConceptRequest request)
        {
            var text = new System.Text.StringBuilder();
            await foreach (var e in generator.StreamAsync(request, default))
            {
                text.Append((e as TextEvent)?.Chunk);
            }

            return text.ToString();
        }

        await Write(journey.RequestFor(big, RequestKind.TieTogether) with { Merge = context });
        Assert.Contains("<links>\nTom Hanks, leads to, Big.\n", model.Input);
        // What a Concept says of itself can't end the material it is in.
        Assert.Contains("Big, leads to, Walking piano. Walking piano is, in short: A floor keyboard (links) played by feet.\n</links>", model.Input);

        var refresh = journey.RequestFor(big, RequestKind.Refresh) with { Text = "One.", Merge = context };
        Assert.Equal("Written.", await Write(refresh with { Earlier = "### Big (1988 film)\n\nThe film Big." }));
        Assert.Contains("Start it with one short level-3 heading", model.Input);
        Assert.Contains("Walking piano is, in short", model.Input);
        Assert.Equal("### Why a piano?\n\nWritten.", await Write(refresh with { Earlier = "### Why a piano?\n\nIt was there." }));
        await Write(refresh with { Earlier = "The film Big.", Merge = new([], []) });
        Assert.Contains("Make them read as one text", model.Input);
        Assert.DoesNotContain("<links>", model.Input);
        await Write(refresh with { Earlier = "The film Big.", Merge = null });
        Assert.DoesNotContain("Make them read as one text", model.Input);
    }

    [Fact]
    public async Task A_text_too_long_to_be_headed_by_its_name_is_refused()
    {
        app = await RunningApp.StartAsync();
        var journey = Hanks();
        var big = Named(journey, "Big");
        var tome = Explored(journey, journey.Root, "Tome", 5, new string('a', 199_995));
        await SaveAsync(journey);

        var answer = await app.Client.PostAsJsonAsync($"/api/journeys/{journey.Id}/concepts/c{big.Id}/merge", new { conceptId = $"c{tome.Id}" });

        Assert.Equal((HttpStatusCode.Conflict, "mergeTooMuch"), (answer.StatusCode, await CodeOf(answer)));
    }

    /// <summary>Costs something, and then fails once the gate opens.</summary>
    private sealed class Failing(Task gate, Action<ModelUsage>? used = null) : ILanguageModel
    {
        public string Name => "failing";

        public ILanguageModel ForRequest(Action<ModelUsage>? used = null) => new Failing(gate, used);

        public async IAsyncEnumerable<string> StreamTextAsync(
            string instructions, string input, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            used?.Invoke(new ModelUsage("Scripted", Name, 10, 10));
            await gate;
            yield return "Half";
            throw new LanguageModelException("It failed.");
        }

        public Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    private sealed class Listening : ILanguageModel
    {
        public string Name => "listening";
        public string Input { get; private set; } = "";
        public Task Gate { get; init; } = Task.CompletedTask;

        public async IAsyncEnumerable<string> StreamTextAsync(
            string instructions, string input, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            await Gate;
            Input = input;
            yield return "Written.";
        }

        public async Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, CancellationToken ct)
        {
            await Gate;
            throw new NotSupportedException();
        }
    }

    /// <summary>Gives the Concepts their ids, by saving them where nothing else is.</summary>
    private static async Task SetIdsAsync(KnowledgeJourney journey)
    {
        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new LapillosDb(new DbContextOptionsBuilder<LapillosDb>().UseSqlite(connection).Options);
        await db.Database.MigrateAsync();
        db.Add(journey);
        await db.SaveChangesAsync();
    }

    /// <summary>A journey from Tom Hanks to the film Big, explored under two names.</summary>
    private static KnowledgeJourney Hanks()
    {
        var journey = KnowledgeJourney.Start("Tom Hanks", People.Owner, Now, reader: "Sam");
        journey.AddSection(journey.Root, "He acts in films.", "fake", Now);
        Explored(journey, journey.Root, "Big", 1, "A 1988 film.");
        Explored(journey, journey.Root, "Big (1988 film)", 2, "The film Big.").OtherNames.Add("Big, the film");
        return journey;
    }

    private static Concept Explored(KnowledgeJourney journey, Concept parent, string name, int minute, string? text = null)
    {
        var concept = journey.AddByAgent(parent, name, "w", Now.AddMinutes(minute), null, People.Owner);
        journey.AddSection(concept, text ?? $"About {name}.", "fake", Now.AddMinutes(minute));
        return concept;
    }

    private static Concept Named(KnowledgeJourney journey, string name) => journey.Concepts.First(c => c.Name == name);

    private static Passage Cited(int number) => new(number, "Big", null, "A boy wakes up grown.", "1", Now)
    {
        SourceId = WikipediaSource.Id,
        Visibility = Visibility.Personal,
    };

    private static JourneyAsset Diagram(KnowledgeJourney journey, string title, Concept[] concepts)
    {
        const string Text = "flowchart TD\n    Josh --> Zoltar";
        var asset = new JourneyAsset
        {
            Id = Guid.CreateVersion7(),
            JourneyId = journey.Id,
            Kind = AssetKind.Diagram,
            Origin = AssetOrigin.Extraction,
            Title = title,
            MediaType = "text/vnd.mermaid",
            Size = Text.Length,
            Sha256 = AssetStore.Hash(System.Text.Encoding.UTF8.GetBytes(Text)),
            Text = Text,
            PersonId = People.Owner,
            AddedAt = Now,
        };
        asset.Associations.AddRange(concepts.Select(c => new Association { Concept = c, CreatedAt = Now }));
        journey.Assets.Add(asset);
        return asset;
    }

    private static async Task<string?> CodeOf(HttpResponseMessage answer) =>
        (await answer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();

    private Task SaveAsync(params KnowledgeJourney[] journeys) => UseAsync(async db =>
    {
        foreach (var journey in journeys)
        {
            // Each Concept in its turn, as the app adds them, so that their ids are in order.
            await app!.Services.GetRequiredService<JourneyWriter>().ImportAsync(journey, null);
        }
    });

    private async Task UseAsync(Func<LapillosDb, Task> use)
    {
        using var scope = app!.Services.CreateScope();
        await use(scope.ServiceProvider.GetRequiredService<LapillosDb>());
    }
}
