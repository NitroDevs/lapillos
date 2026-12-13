using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using FakeModel = Lapillos.Tests.ConceptGeneratorTests.FakeModel;

namespace Lapillos.Tests;

public sealed class JourneyWriterTests : IDisposable
{
    private readonly string path = Path.Combine(Path.GetTempPath(), $"lapillos-{Guid.NewGuid()}.db");
    private readonly ServiceProvider services;

    public JourneyWriterTests()
    {
        services = new ServiceCollection()
            .AddDbContext<LapillosDb>(o => o.UseSqlite($"Data Source={path};Pooling=False"))
            .BuildServiceProvider();
        using var scope = services.CreateScope();
        scope.ServiceProvider.GetRequiredService<LapillosDb>().Database.Migrate();
    }

    public void Dispose()
    {
        services.Dispose();
        foreach (string? file in new[] { path, path + "-wal", path + "-shm" })
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task Exploring_streams_and_saves()
    {
        var writer = Writer(new() { Chunks = ["A green ", "pigment."], Json = ConceptGeneratorTests.Connections(topics: ["Heme", "Leaf"]) });
        var journey = await writer.StartAsync("  chlorophyll ", People.Owner);

        var events = await Finish(await writer.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.Explore));

        Assert.Equal(
            [typeof(WritingEvent), typeof(WritingEvent), typeof(WrittenEvent), typeof(ConnectedEvent), typeof(FinishedEvent)],
            events.Select(e => e.GetType()));
        var saved = (await Writer(new()).FindAsync(journey.Id, People.Owner))!;
        Assert.Equal(["Chlorophyll", "Heme", "Leaf"], saved.Concepts.Select(c => c.Name));
        Assert.Equal(ExplorationStatus.Reading, saved.Root.Status);
        Assert.Equal(
            saved.Concepts.Skip(1).Select(View.Of), events.OfType<ConnectedEvent>().Single().Concepts);
        Assert.Equal(["A green pigment."], await TextOf(journey.Id, saved.Root.Id));
    }

    [Fact]
    public async Task Writing_finishes_without_a_reader_and_takes_one_request_at_a_time()
    {
        var gate = new TaskCompletionSource();
        var writer = Writer(new() { Gate = gate.Task });
        var journey = await writer.StartAsync("Leaf", People.Owner);
        await writer.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.Explore);

        var second = await writer.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.Explore);

        Assert.True(second.Found);
        Assert.Null(second.Events);
        Assert.Equal(ExplorationStatus.Loading, (await writer.FindAsync(journey.Id, People.Owner))!.Root.Status);
        gate.SetResult();
        for (int i = 0; i < 100 && await Status() != ExplorationStatus.Reading; i++)
        {
            await Task.Delay(50);
        }

        Assert.Equal(ExplorationStatus.Reading, await Status());
        for (int i = 0; i < 100 && await IsWriting(); i++)
        {
            await Task.Delay(50);
        }

        Assert.False(await IsWriting());

        async Task<bool> IsWriting() => (await writer.FindAsync(journey.Id, People.Owner))!.Root.IsWriting;
        async Task<ExplorationStatus> Status() => (await writer.FindAsync(journey.Id, People.Owner))!.Root.Status;
    }

    [Fact]
    public async Task Parallel_branches_all_land()
    {
        var writer = Writer(new() { Json = ConceptGeneratorTests.Connections(topics: ["One", "Two", "Three", "Four"]) });
        var journey = await writer.StartAsync("Leaf", People.Owner);
        await Finish(await writer.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.Explore));
        var branches = (await writer.FindAsync(journey.Id, People.Owner))!.Concepts.Skip(1).ToList();

        var events = await Task.WhenAll(branches.Select(async b =>
            await Finish(await writer.AskAsync(journey.Id, People.Owner, b.Id, RequestKind.Explore))));

        Assert.All(events, e => Assert.IsType<FinishedEvent>(e[^1]));
        var saved = (await writer.FindAsync(journey.Id, People.Owner))!;
        Assert.Equal(5, saved.Concepts.Count(c => c.Status == ExplorationStatus.Reading));
    }

    [Fact]
    public async Task A_failure_frees_the_concept_to_try_again()
    {
        var writer = Writer(new() { Chunks = [] });
        var journey = await writer.StartAsync("Leaf", People.Owner);

        for (int attempt = 0; attempt < 2; attempt++)
        {
            var events = await Finish(await writer.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.Explore));
            Assert.Equal(new FailedEvent("The AI returned no text."), Assert.Single(events));
        }
        Assert.Equal(ExplorationStatus.Unexplored, (await writer.FindAsync(journey.Id, People.Owner))!.Root.Status);
    }

    [Fact]
    public async Task Tell_me_more_adds_a_section_and_sees_the_earlier_text()
    {
        var model = new FakeModel { Chunks = ["Words."] };
        var writer = Writer(model);
        var journey = await writer.StartAsync("Leaf", People.Owner);
        await Finish(await writer.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.Explore));

        await Finish(await writer.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.TellMeMore));

        Assert.Equal(["Words.", "Words."], await TextOf(journey.Id, journey.Root.Id));
        Assert.Contains("Already written:", model.TextInput);
        Assert.Contains("Words.", model.TextInput);
    }

    [Fact]
    public async Task An_answer_is_a_section_that_can_become_a_topic_once()
    {
        var writer = Writer(new() { Chunks = ["Words."], Json = ConceptGeneratorTests.Connections(topics: ["Stomata"]) });
        var journey = await writer.StartAsync("Leaf", People.Owner);
        await Finish(await writer.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.Explore));

        await Finish(await writer.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.Question, "Why green?"));

        Assert.Equal(["Words.", "### Why green?\n\nWords."], await TextOf(journey.Id, journey.Root.Id));

        // Stomata is there already, as a Related Topic. The answer leads to that one, not to a second.
        var naming = Writer(new() { Json = """{ "name": "stomata", "why": "w" }""" });
        var events = await Finish(await naming.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.OwnTopic, section: 1));

        Assert.Equal("Stomata", Assert.Single(events.OfType<ConnectedEvent>().Single().Concepts).Name);
        Assert.Equal(["Leaf", "Stomata"], (await writer.FindAsync(journey.Id, People.Owner))!.Concepts.Select(c => c.Name));
        Assert.Null((await naming.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.OwnTopic, section: 9)).Events);

        // Asked again, it leads to the same one, whatever the AI would have called it this time.
        var renaming = new FakeModel { Json = """{ "name": "Leaf colour", "why": "w" }""" };
        events = await Finish(await Writer(renaming).AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.OwnTopic, section: 1));

        Assert.Equal("Stomata", Assert.Single(events.OfType<ConnectedEvent>().Single().Concepts).Name);
        Assert.Null(renaming.JsonInput);
        Assert.Equal(2, (await writer.FindAsync(journey.Id, People.Owner))!.Concepts.Count);
    }

    [Fact]
    public async Task Highlighted_words_become_a_topic_or_a_cross_link()
    {
        var writer = Writer(new() { Json = ConceptGeneratorTests.Connections(topics: ["Stomata", "Sap"]) });
        var journey = await writer.StartAsync("Leaf", People.Owner);
        await Finish(await writer.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.Explore));
        var concepts = (await writer.FindAsync(journey.Id, People.Owner))!.Concepts;
        var (stomata, sap) = (concepts.Single(c => c.Name == "Stomata"), concepts.Single(c => c.Name == "Sap"));
        var plain = Writer(new() { Json = """{ "summary": "s", "relatedTopics": [], "crossLinks": [] }""" });
        await Finish(await plain.AskAsync(journey.Id, People.Owner, stomata.Id, RequestKind.Explore));
        await Finish(await plain.AskAsync(journey.Id, People.Owner, sap.Id, RequestKind.Explore));
        var naming = Writer(new() { Json = """{ "name": "Cuticle", "why": "w" }""" });

        var made = await Finish(await naming.AskAsync(journey.Id, People.Owner, stomata.Id, RequestKind.Highlight, section: 0, highlight: "waxy cuticle", start: 4));
        var linked = await Finish(await naming.AskAsync(journey.Id, People.Owner, stomata.Id, RequestKind.Highlight, section: 0, highlight: "sap"));

        var cuticle = Assert.Single(made.OfType<ConnectedEvent>().Single().Concepts);
        Assert.Equal(("Cuticle", View.Id(stomata), ConceptOrigin.Highlight), (cuticle.Name, cuticle.ParentId, cuticle.Origin));
        var connected = linked.OfType<ConnectedEvent>().Single();
        Assert.Equal(View.Id(sap), Assert.Single(connected.Concepts).Id);
        Assert.Equal((View.Id(stomata), View.Id(sap)), (connected.CrossLinks.Single().From, connected.CrossLinks.Single().To));

        // The same words again, elsewhere in the text, lead to the same topic, whatever the AI would call it now.
        var renaming = new FakeModel { Json = """{ "name": "Wax", "why": "w" }""" };
        var again = await Finish(await Writer(renaming).AskAsync(
            journey.Id, People.Owner, stomata.Id, RequestKind.Highlight, section: 0, highlight: "Waxy cuticle", start: 90));
        Assert.Equal(cuticle.Id, Assert.Single(again.OfType<ConnectedEvent>().Single().Concepts).Id);
        Assert.Null(renaming.JsonInput);
        await using var scope = services.CreateAsyncScope();
        var saved = (await scope.ServiceProvider.GetRequiredService<LapillosDb>().FindJourneyAsync(journey.Id, People.Owner, stomata.Id))!;
        Assert.Equal(
            [("waxy cuticle", 4, "Cuticle"), ("sap", 0, "Sap"), ("Waxy cuticle", 90, "Cuticle")],
            saved.Concepts.Single(c => c.Id == stomata.Id).Sections.Single().Highlights.Select(h => (h.Words, h.Start, h.Topic.Name)));
        Assert.Null((await naming.AskAsync(journey.Id, People.Owner, stomata.Id, RequestKind.Highlight, section: 7, highlight: "sap")).Events);
        Assert.True(await writer.DeleteAsync(journey.Id, People.Owner));
    }

    [Fact]
    public async Task A_highlights_topic_explored_elsewhere_first_leads_there_instead()
    {
        var writer = Writer(new() { Json = ConceptGeneratorTests.Connections(topics: ["Stomata"]) });
        var journey = await writer.StartAsync("Leaf", People.Owner);
        await Finish(await writer.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.Explore));
        var naming = Writer(new() { Json = """{ "name": "Guard cell", "why": "w" }""" });
        await Finish(await naming.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.Highlight, section: 0, highlight: "guards"));
        var stomata = (await writer.FindAsync(journey.Id, People.Owner))!.Concepts.Single(c => c.Name == "Stomata");
        var branching = Writer(new() { Json = ConceptGeneratorTests.Connections(topics: ["Guard cell"]) });
        await Finish(await branching.AskAsync(journey.Id, People.Owner, stomata.Id, RequestKind.Explore));
        var guardCells = (await writer.FindAsync(journey.Id, People.Owner))!.Concepts.Where(c => c.Name == "Guard cell").ToList();
        var (made, elsewhere) = (guardCells.Single(c => c.Parent!.Name == "Leaf"), guardCells.Single(c => c.Parent!.Name == "Stomata"));
        await Finish(await writer.AskAsync(journey.Id, People.Owner, elsewhere.Id, RequestKind.Explore));

        await Finish(await writer.AskAsync(journey.Id, People.Owner, made.Id, RequestKind.Explore));

        var again = await Finish(await naming.AskAsync(
            journey.Id, People.Owner, journey.Root.Id, RequestKind.Highlight, section: 0, highlight: "guards"));
        Assert.Equal(View.Id(elsewhere), Assert.Single(again.OfType<ConnectedEvent>().Single().Concepts).Id);
    }

    [Fact]
    public async Task An_answers_topic_explored_elsewhere_first_leads_there_instead()
    {
        var writer = Writer(new() { Json = ConceptGeneratorTests.Connections(topics: ["Stomata"]) });
        var journey = await writer.StartAsync("Leaf", People.Owner);
        await Finish(await writer.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.Explore));
        await Finish(await writer.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.Question, "Why green?"));
        var naming = Writer(new() { Json = """{ "name": "Guard cell", "why": "w" }""" });
        await Finish(await naming.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.OwnTopic, section: 1));
        var stomata = (await writer.FindAsync(journey.Id, People.Owner))!.Concepts.Single(c => c.Name == "Stomata");
        var branching = Writer(new() { Json = ConceptGeneratorTests.Connections(topics: ["Guard cell"]) });
        await Finish(await branching.AskAsync(journey.Id, People.Owner, stomata.Id, RequestKind.Explore));
        var guardCells = (await writer.FindAsync(journey.Id, People.Owner))!.Concepts.Where(c => c.Name == "Guard cell").ToList();
        var (made, elsewhere) = (guardCells.Single(c => c.Parent!.Name == "Leaf"), guardCells.Single(c => c.Parent!.Name == "Stomata"));
        await Finish(await writer.AskAsync(journey.Id, People.Owner, elsewhere.Id, RequestKind.Explore));

        await Finish(await writer.AskAsync(journey.Id, People.Owner, made.Id, RequestKind.Explore));

        var again = await Finish(await naming.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.OwnTopic, section: 1));
        Assert.Equal(View.Id(elsewhere), Assert.Single(again.OfType<ConnectedEvent>().Single().Concepts).Id);
        Assert.True(await writer.DeleteAsync(journey.Id, People.Owner));
    }

    [Fact]
    public async Task Someone_elses_journey_is_not_found()
    {
        var writer = Writer(new());
        var journey = await writer.StartAsync("Leaf", People.Owner);

        Assert.False((await writer.AskAsync(journey.Id, Guid.NewGuid(), journey.Root.Id, RequestKind.Explore)).Found);
        Assert.False(await writer.OpenAsync(journey.Id, Guid.NewGuid(), journey.Root.Id));
        Assert.Null(await writer.FindAsync(journey.Id, Guid.NewGuid()));
    }

    [Fact]
    public async Task Deleting_a_journey_removes_everything_in_it_and_nothing_else()
    {
        var writer = Writer(new() { Json = ConceptGeneratorTests.Connections(topics: ["Stomata", "Chlorophyll"]) });
        var kept = await writer.StartAsync("Rivers", People.Owner);
        await Finish(await writer.AskAsync(kept.Id, People.Owner, kept.Root.Id, RequestKind.Explore));
        var journey = await writer.StartAsync("Leaf", People.Owner);
        await Explore(journey.Root.Id);
        var (stomata, chlorophyll) = await Child(journey.Root.Id, "Stomata", "Chlorophyll");
        await Explore(chlorophyll);
        var (laterStomata, _) = await Child(chlorophyll, "Stomata", "Stomata");
        await Explore(stomata);
        // Stomata is on the map by now, so exploring Chlorophyll's own "Stomata" adds a Cross-link instead.
        await Explore(laterStomata);
        Assert.Single((await writer.FindAsync(journey.Id, People.Owner))!.CrossLinks);

        Assert.True(await writer.DeleteAsync(journey.Id, People.Owner));

        Assert.Null(await writer.FindAsync(journey.Id, People.Owner));
        Assert.False(await writer.DeleteAsync(journey.Id, People.Owner));
        Assert.Equal(3, (await writer.FindAsync(kept.Id, People.Owner))!.Concepts.Count);
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        Assert.Equal(1, await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS Value FROM Sections").SingleAsync());
        Assert.Equal(0, await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS Value FROM CrossLinks").SingleAsync());
        Assert.Equal(3, await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS Value FROM Concepts").SingleAsync());

        async Task Explore(int conceptId) => await Finish(await writer.AskAsync(journey.Id, People.Owner, conceptId, RequestKind.Explore));
        async Task<(int, int)> Child(int parentId, string first, string second)
        {
            var saved = (await writer.FindAsync(journey.Id, People.Owner))!;
            var children = saved.ChildrenOf(saved.Concepts.Single(c => c.Id == parentId)).ToList();
            return (children.Single(c => c.Name == first).Id, children.Single(c => c.Name == second).Id);
        }
    }

    [Fact]
    public async Task Someone_elses_journey_cannot_be_deleted()
    {
        var writer = Writer(new());
        var journey = await writer.StartAsync("Leaf", People.Owner);

        Assert.False(await writer.DeleteAsync(journey.Id, Guid.NewGuid()));
        Assert.NotNull(await writer.FindAsync(journey.Id, People.Owner));
    }

    [Fact]
    public async Task Writing_for_a_deleted_journey_ends_without_saving_anything()
    {
        var gate = new TaskCompletionSource();
        var writer = Writer(new() { Gate = gate.Task });
        var journey = await writer.StartAsync("Leaf", People.Owner);
        var answer = await writer.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.Explore);

        Assert.True(await writer.DeleteAsync(journey.Id, People.Owner));
        gate.SetResult();
        await Finish(answer);

        Assert.Null(await writer.FindAsync(journey.Id, People.Owner));
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        Assert.Equal(0, await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS Value FROM Concepts").SingleAsync());
    }

    [Fact]
    public async Task A_journey_that_uses_Wikipedia_saves_the_passages_its_text_cites()
    {
        var writer = Writer(new() { Chunks = ["Green.[2]", " Wet.[5]"] });
        var journey = await writer.StartAsync("Leaf", People.Owner, [WikipediaSource.Id]);

        var events = await Finish(await writer.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.Explore));

        var written = events.OfType<WrittenEvent>().Single();
        Assert.Equal(SourceUse.Cited, written.Wikipedia);
        var passage = Assert.Single(written.Passages);
        Assert.Equal(
            new PassageView(2, "Leaf", "History", "A second scripted passage, as if from the History section of the article on Leaf.",
                "https://en.wikipedia.org/wiki/Leaf", "https://en.wikipedia.org/w/index.php?oldid=1", "CC BY-SA 4.0",
                Link: "https://en.wikipedia.org/w/index.php?oldid=1", Locator: "1"),
            passage);
        Assert.True((await writer.FindAsync(journey.Id, People.Owner))!.UseWikipedia);
        await using var scope = services.CreateAsyncScope();
        var section = await scope.ServiceProvider.GetRequiredService<LapillosDb>().Journeys
            .Where(j => j.Id == journey.Id).SelectMany(j => j.Concepts).SelectMany(c => c.Sections)
            .Include(s => s.Passages).SingleAsync();
        var saved = View.Of(section);
        Assert.Equal(("Green.[2] Wet.", SourceUse.Cited), (saved.Text, saved.Wikipedia));
        Assert.Equal([passage], saved.Passages);

        Assert.True(await writer.DeleteAsync(journey.Id, People.Owner));
        Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<LapillosDb>().Database
            .SqlQuery<int>($"SELECT COUNT(*) AS Value FROM Passages").SingleAsync());
    }

    private JourneyWriter Writer(FakeModel model) => new(
        services.GetRequiredService<IServiceScopeFactory>(), new ConceptGenerator(model, new ScriptedWikipedia()), model, NullLogger<JourneyWriter>.Instance);

    private static async Task<List<JourneyEvent>> Finish(JourneyWriter.Answer answer)
    {
        var events = new List<JourneyEvent>();
        await foreach (var e in answer.Events!.ReadAllAsync())
        {
            events.Add(e);
        }

        return events;
    }

    private async Task<string[]> TextOf(Guid journeyId, int conceptId)
    {
        await using var scope = services.CreateAsyncScope();
        var journey = await scope.ServiceProvider.GetRequiredService<LapillosDb>().FindJourneyAsync(journeyId, People.Owner, conceptId);
        return [.. journey!.Concepts.Single(c => c.Id == conceptId).Sections.Select(s => s.Text)];
    }
}
