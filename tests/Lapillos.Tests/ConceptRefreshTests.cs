using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lapillos.Tests;

public sealed class ConceptRefreshTests : IDisposable
{
    private readonly string path = Path.Combine(Path.GetTempPath(), $"lapillos-{Guid.NewGuid()}.db");
    private readonly ServiceProvider services;

    public ConceptRefreshTests()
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
    public async Task A_Section_marked_personal_while_it_is_written_afresh_keeps_those_after_it_personal()
    {
        var model = new Model();
        var writer = Writer(model);
        var journey = await writer.StartAsync("Lava", People.Owner, [WikipediaSource.Id]);
        int lava = journey.Root.Id;
        await Finish(await writer.AskAsync(journey.Id, People.Owner, lava, RequestKind.Explore));
        await Finish(await writer.AskAsync(journey.Id, People.Owner, lava, RequestKind.Question, "Why is it hot?"));
        int first = (await SectionsOf(journey.Id, lava, 1))[0].Id;
        model.Refreshing = true;
        model.WhileSummarizing = () => writer.SetSectionVisibilityAsync(journey.Id, first, Visibility.Personal);

        await Finish(await writer.RefreshAsync(journey.Id, People.Owner, lava));

        Assert.All(await SectionsOf(journey.Id, lava, 2), s => Assert.Equal(Visibility.Personal, s.Visibility));
    }

    [Fact]
    public async Task A_personal_Section_made_public_while_it_is_written_afresh_comes_back_personal()
    {
        var model = new Model();
        var writer = Writer(model);
        var journey = await writer.StartAsync("Lava", People.Owner, [WikipediaSource.Id]);
        int lava = journey.Root.Id;
        await Finish(await writer.AskAsync(journey.Id, People.Owner, lava, RequestKind.Explore));
        await Finish(await writer.AskAsync(journey.Id, People.Owner, lava, RequestKind.Question, "Why is it hot?"));
        var sections = await SectionsOf(journey.Id, lava, 1);
        foreach (var section in sections)
        {
            await writer.SetSectionVisibilityAsync(journey.Id, section.Id, Visibility.Personal);
        }

        model.Refreshing = true;
        var gate = new TaskCompletionSource();
        model.Gate = gate.Task;
        var writing = await writer.RefreshAsync(journey.Id, People.Owner, lava);
        // Its new text was told what the first one's says, which stays personal.
        await writer.SetSectionVisibilityAsync(journey.Id, sections[1].Id, Visibility.Public);
        gate.SetResult();
        await Finish(writing);

        Assert.All(await SectionsOf(journey.Id, lava, 2), s => Assert.Equal(Visibility.Personal, s.Visibility));
    }

    [Fact]
    public async Task A_public_Section_written_afresh_is_not_told_what_a_personal_one_says()
    {
        var model = new Model();
        var writer = Writer(model);
        var journey = await writer.StartAsync("Lava", People.Owner, [WikipediaSource.Id]);
        int lava = journey.Root.Id;
        await Finish(await writer.AskAsync(journey.Id, People.Owner, lava, RequestKind.Explore));
        await Finish(await writer.AskAsync(journey.Id, People.Owner, lava, RequestKind.Question, "Why is it hot?"));
        int first = (await SectionsOf(journey.Id, lava, 1))[0].Id;
        Assert.Equal(VisibilityChange.Done, await writer.SetSectionVisibilityAsync(journey.Id, first, Visibility.Personal));
        model.Refreshing = true;

        await Finish(await writer.RefreshAsync(journey.Id, People.Owner, lava));

        Assert.All(model.Inputs, input => Assert.DoesNotContain("Already written afresh", input));
        Assert.Equal([Visibility.Personal, Visibility.Public], (await SectionsOf(journey.Id, lava, 2)).Select(s => s.Visibility));
    }

    [Fact]
    public async Task Every_Section_is_written_afresh_and_the_old_text_is_kept_as_an_earlier_Version()
    {
        var model = new Model();
        var writer = Writer(model);
        var journey = await writer.StartAsync("Lava", People.Owner, [WikipediaSource.Id]);
        int lava = journey.Root.Id;
        await Finish(await writer.AskAsync(journey.Id, People.Owner, lava, RequestKind.Explore));
        await Finish(await writer.AskAsync(journey.Id, People.Owner, lava, RequestKind.Question, "Why is it hot?"));
        model.Refreshing = true;

        var events = await Finish(await writer.RefreshAsync(journey.Id, People.Owner, lava));

        Assert.Equal(
            [
                // The first Section is pictured again, as when the Concept was first explored.
                typeof(RewritingEvent), typeof(PicturedEvent), typeof(WritingEvent), typeof(RewrittenEvent),
                typeof(RewritingEvent), typeof(WritingEvent), typeof(WritingEvent), typeof(RewrittenEvent),
                typeof(RefreshedEvent), typeof(FinishedEvent),
            ],
            events.Select(e => e.GetType()));
        Assert.Equal([0, 1], events.OfType<RewritingEvent>().Select(e => e.Section));
        Assert.Equal(2, events.OfType<RefreshedEvent>().Single().Version);
        var first = events.OfType<RewrittenEvent>().First();
        Assert.Equal((0, SourceUse.Cited), (first.Section, first.Wikipedia));
        Assert.Equal("Lava", Assert.Single(first.Passages).Title);
        // The reader's question still heads its answer, word for word, and the model writes only what goes under it.
        Assert.Equal(["Fresh.[1]", "### Why is it hot?\n\nFresh.[1]"], await TextOf(journey.Id, lava));
        Assert.Contains("It goes under the heading \"Why is it hot?\"", model.Inputs[^1]);
        Assert.Contains("Already written afresh, before this part:\nFresh.\n", model.Inputs[^1]);
        // The earlier text is given without its citations, which name passages the model isn't given again.
        Assert.Contains("<earlier>\nOld.\n</earlier>", model.Inputs[^1]);
        Assert.DoesNotContain("Already written afresh", model.Inputs[^2]);

        var versions = (await Versions(journey.Id, lava))!;
        Assert.Equal([(2, true, 2), (1, false, 2)], versions.Select(v => (v.Version, v.Current, v.Sections)));
        Assert.Equal([new WriterView("test", "Test")], versions[0].Writers);
        Assert.Equal(["Old.[1]", "### Why is it hot?\n\nOld.[1]"], (await SectionsOf(journey.Id, lava, 1)).Select(s => s.Text));
        // The map is left as it was, and the summary is written again from the new text, without its citations.
        var saved = (await writer.FindAsync(journey.Id, People.Owner))!;
        Assert.Equal(5, saved.Concepts.Count);
        Assert.Equal("Molten rock.", saved.Root.Summary);
        Assert.Equal("Molten rock.", events.OfType<RefreshedEvent>().Single().Summary);
        Assert.Contains("Text written afresh:\nFresh.\n\n### Why is it hot?\n\nFresh.\n", Assert.Single(model.Summarized).ReplaceLineEndings("\n"));
        Assert.False(saved.Root.IsWriting);
    }

    [Fact]
    public async Task The_summary_is_never_written_from_a_Section_kept_off_public_links()
    {
        var model = new Model();
        var writer = Writer(model);
        var journey = await writer.StartAsync("Lava", People.Owner);
        int lava = journey.Root.Id;
        await Finish(await writer.AskAsync(journey.Id, People.Owner, lava, RequestKind.Explore));
        await Finish(await writer.AskAsync(journey.Id, People.Owner, lava, RequestKind.Question, "Why is it hot?"));
        model.Refreshing = true;

        await MakePersonalAsync(s => s.Position == 0);
        await Finish(await writer.RefreshAsync(journey.Id, People.Owner, lava));
        Assert.Contains("Text written afresh:\n### Why is it hot?", Assert.Single(model.Summarized).ReplaceLineEndings("\n"));

        await MakePersonalAsync(_ => true);
        var events = await Finish(await writer.RefreshAsync(journey.Id, People.Owner, lava));
        Assert.Single(model.Summarized);
        Assert.Null(events.OfType<RefreshedEvent>().Single().Summary);
        Assert.Equal("Molten rock.", (await writer.FindAsync(journey.Id, People.Owner))!.Root.Summary);

        async Task MakePersonalAsync(Func<Section, bool> which)
        {
            await using var scope = services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var found = await db.FindJourneyAsync(journey.Id, People.Owner, lava);
            foreach (var section in found!.Concepts.Single(c => c.Id == lava).Sections.Where(which))
            {
                section.Visibility = Visibility.Personal;
            }

            Assert.True(await db.SaveChangesAsync() > 0);
        }
    }

    [Fact]
    public async Task The_summary_stays_when_a_Section_it_was_written_from_is_hidden_meanwhile()
    {
        var model = new Model();
        var writer = Writer(model);
        var journey = await writer.StartAsync("Lava", People.Owner);
        int lava = journey.Root.Id;
        await Finish(await writer.AskAsync(journey.Id, People.Owner, lava, RequestKind.Explore));
        model.Refreshing = true;
        model.WhileSummarizing = async () =>
        {
            await using var scope = services.CreateAsyncScope();
            int section = await scope.ServiceProvider.GetRequiredService<LapillosDb>().Set<Section>().Select(s => s.Id).SingleAsync();
            Assert.Equal(VisibilityChange.Done, await writer.SetSectionVisibilityAsync(journey.Id, section, Visibility.Personal));
        };

        var events = await Finish(await writer.RefreshAsync(journey.Id, People.Owner, lava));

        Assert.Single(model.Summarized);
        Assert.Null(events.OfType<RefreshedEvent>().Single().Summary);
        Assert.Equal(["Fresh."], await TextOf(journey.Id, lava));
        Assert.Equal("Green.", (await writer.FindAsync(journey.Id, People.Owner))!.Root.Summary);
    }

    [Fact]
    public async Task The_summary_is_written_without_a_Section_that_cites_a_personal_Passage_once_more()
    {
        var model = new Model { Uncited = "Why is it hot?" };
        var writer = Writer(model);
        var journey = await writer.StartAsync("Lava", People.Owner, [WikipediaSource.Id]);
        int lava = journey.Root.Id;
        await Finish(await writer.AskAsync(journey.Id, People.Owner, lava, RequestKind.Explore));
        await Finish(await writer.AskAsync(journey.Id, People.Owner, lava, RequestKind.Question, "Why is it hot?"));
        await using (var scope = services.CreateAsyncScope())
        {
            int first = await scope.ServiceProvider.GetRequiredService<LapillosDb>().Set<Section>().Where(s => s.Position == 0).Select(s => s.Id).SingleAsync();
            Assert.Equal(VisibilityChange.Done, await writer.SetPassageVisibilityAsync(journey.Id, first, 1, Visibility.Personal));
        }

        model.Refreshing = true;
        var events = await Finish(await writer.RefreshAsync(journey.Id, People.Owner, lava));

        Assert.Equal(["Fresh.[1]", "### Why is it hot?\n\nFresh."], await TextOf(journey.Id, lava));
        Assert.Contains("Text written afresh:\n### Why is it hot?", Assert.Single(model.Summarized).ReplaceLineEndings("\n"));
        Assert.Equal("Molten rock.", events.OfType<RefreshedEvent>().Single().Summary);
    }

    [Theory]
    [InlineData("Obsidian", null, "Green.")]
    [InlineData(null, "Black rock.", "Black rock.")]
    public async Task The_summary_stays_when_an_agent_revises_the_Concept_meanwhile(string? name, string? summary, string kept)
    {
        var model = new Model();
        var writer = Writer(model);
        var journey = await writer.StartAsync("Lava", People.Owner);
        await Finish(await writer.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.Explore));
        int added = (await writer.AddConceptByAgentAsync(journey.Id, People.Owner, journey.Root.Id, "Gabbro", "It cools slowly", null, null)).Concept!.Id;
        await Finish(await writer.AskAsync(journey.Id, People.Owner, added, RequestKind.Explore));
        model.Refreshing = true;
        model.WhileSummarizing = async () =>
            Assert.Equal(AgentChange.Done, (await writer.ReviseConceptByAgentAsync(journey.Id, People.Owner, added, name, null, summary)).Change);

        var events = await Finish(await writer.RefreshAsync(journey.Id, People.Owner, added));

        Assert.Null(events.OfType<RefreshedEvent>().Single().Summary);
        Assert.Equal(["Fresh."], await TextOf(journey.Id, added));
        Assert.Equal(kept, (await writer.FindAsync(journey.Id, People.Owner))!.Concepts.Single(c => c.Id == added).Summary);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("See https://example.com/lava")]
    public async Task A_summary_that_cant_be_written_leaves_the_new_text_saved_and_the_old_summary(string? answer)
    {
        var model = new Model { Summary = answer };
        var writer = Writer(model);
        var journey = await writer.StartAsync("Lava", People.Owner);
        await Finish(await writer.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.Explore));
        model.Refreshing = true;

        var events = await Finish(await writer.RefreshAsync(journey.Id, People.Owner, journey.Root.Id));

        Assert.IsType<FinishedEvent>(events[^1]);
        Assert.Null(events.OfType<RefreshedEvent>().Single().Summary);
        Assert.Equal(["Fresh."], await TextOf(journey.Id, journey.Root.Id));
        var saved = (await writer.FindAsync(journey.Id, People.Owner))!.Root;
        Assert.Equal(("Green.", false), (saved.Summary, saved.IsWriting));
    }

    [Fact]
    public async Task One_model_writes_the_whole_Concept_afresh()
    {
        var model = new Model();
        var writer = Writer(model);
        var journey = await writer.StartAsync("Lava", People.Owner);
        await Finish(await writer.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.Explore));
        await Finish(await writer.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.TellMeMore));
        await Finish(await writer.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.TellMeMore));
        int before = model.Chosen;
        model.Refreshing = true;

        await Finish(await writer.RefreshAsync(journey.Id, People.Owner, journey.Root.Id));

        Assert.Equal(before + 1, model.Chosen);
    }

    [Fact]
    public async Task When_writing_afresh_fails_part_way_nothing_changes()
    {
        var model = new Model();
        var writer = Writer(model);
        var journey = await writer.StartAsync("Lava", People.Owner);
        await Finish(await writer.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.Explore));
        await Finish(await writer.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.TellMeMore));
        model.Refreshing = true;
        model.FailAfter = 1;

        var events = await Finish(await writer.RefreshAsync(journey.Id, People.Owner, journey.Root.Id));

        var failed = Assert.IsType<FailedEvent>(events[^1]);
        Assert.Equal((FailedEvent.OutOfQuota, "Test"), (failed.Code, failed.Provider));
        Assert.Single(events.OfType<RewrittenEvent>());
        Assert.DoesNotContain(events, e => e is RefreshedEvent);
        Assert.Equal(["Old.", "Old."], await TextOf(journey.Id, journey.Root.Id));
        Assert.Equal([1], (await Versions(journey.Id, journey.Root.Id))!.Select(v => v.Version));

        // The Concept is free again, so the reader can try again.
        model.FailAfter = null;
        Assert.IsType<FinishedEvent>((await Finish(await writer.RefreshAsync(journey.Id, People.Owner, journey.Root.Id)))[^1]);
    }

    [Fact]
    public async Task An_earlier_Version_comes_back_and_the_newer_one_is_kept()
    {
        var model = new Model();
        var writer = Writer(model);
        var journey = await writer.StartAsync("Lava", People.Owner);
        int lava = journey.Root.Id;
        await Finish(await writer.AskAsync(journey.Id, People.Owner, lava, RequestKind.Explore));
        model.Refreshing = true;
        await Finish(await writer.RefreshAsync(journey.Id, People.Owner, lava));

        Assert.Equal(JourneyWriter.Restored.Done, await writer.RestoreAsync(journey.Id, People.Owner, lava, 1));

        Assert.Equal(["Old."], await TextOf(journey.Id, lava));
        Assert.Equal([(2, false), (1, true)], (await Versions(journey.Id, lava))!.Select(v => (v.Version, v.Current)));
        Assert.Equal(1, await SearchCount("old"));
        Assert.Equal(0, await SearchCount("fresh"));

        // More asked for now joins the text brought back.
        model.Refreshing = false;
        await Finish(await writer.AskAsync(journey.Id, People.Owner, lava, RequestKind.TellMeMore));
        Assert.Equal([(2, false, 1), (1, true, 2)], (await Versions(journey.Id, lava))!.Select(v => (v.Version, v.Current, v.Sections)));

        Assert.Equal(JourneyWriter.Restored.Done, await writer.RestoreAsync(journey.Id, People.Owner, lava, 2));
        Assert.Equal(["Fresh."], await TextOf(journey.Id, lava));
        Assert.Equal(JourneyWriter.Restored.Done, await writer.RestoreAsync(journey.Id, People.Owner, lava, 2));
        Assert.Equal(JourneyWriter.Restored.NotFound, await writer.RestoreAsync(journey.Id, People.Owner, lava, 3));
        Assert.Equal(JourneyWriter.Restored.NotFound, await writer.RestoreAsync(journey.Id, Guid.NewGuid(), lava, 1));

        // Writing it afresh again makes a third Version.
        model.Refreshing = true;
        Assert.Equal(3, (await Finish(await writer.RefreshAsync(journey.Id, People.Owner, lava))).OfType<RefreshedEvent>().Single().Version);
        Assert.Equal([3, 2, 1], (await Versions(journey.Id, lava))!.Select(v => v.Version));
    }

    [Fact]
    public async Task A_Section_made_a_topic_still_leads_there_and_highlights_stay_in_the_text_they_were_made_in()
    {
        var model = new Model();
        var writer = Writer(model);
        var journey = await writer.StartAsync("Lava", People.Owner);
        int lava = journey.Root.Id;
        await Finish(await writer.AskAsync(journey.Id, People.Owner, lava, RequestKind.Explore));
        await Finish(await writer.AskAsync(journey.Id, People.Owner, lava, RequestKind.TellMeMore));
        model.TopicName = "Magma";
        await Finish(await writer.AskAsync(journey.Id, People.Owner, lava, RequestKind.OwnTopic, section: 1));
        model.TopicName = "Pumice";
        await Finish(await writer.AskAsync(journey.Id, People.Owner, lava, RequestKind.Highlight, section: 0, highlight: "Old", start: 0));
        model.Refreshing = true;

        await Finish(await writer.RefreshAsync(journey.Id, People.Owner, lava));

        var now = await SectionsOf(journey.Id, lava, 2);
        Assert.Equal([null, "Magma"], now.Select(s => s.Topic?.Name));
        Assert.All(now, s => Assert.Empty(s.Highlights));
        var before = await SectionsOf(journey.Id, lava, 1);
        Assert.Equal("Pumice", Assert.Single(before[0].Highlights).Topic.Name);
        // Asking again for the topic of the rewritten Section names no new one.
        Assert.True(await writer.HasTopicAsync(journey.Id, People.Owner, lava, 1));

        Assert.Equal(JourneyWriter.Restored.Done, await writer.RestoreAsync(journey.Id, People.Owner, lava, 1));
        Assert.True(await writer.HasHighlightTopicAsync(journey.Id, People.Owner, lava, "Old"));
    }

    [Fact]
    public async Task A_Section_written_afresh_reads_the_pages_of_the_topics_it_led_to_after_the_Concepts_own()
    {
        var model = new Model();
        var generator = new ConceptGenerator(model, new SourceRegistry([]), pages: new GivenPages(new ScriptedGivenPages(), NullLogger<GivenPages>.Instance));
        var writer = new JourneyWriter(services.GetRequiredService<IServiceScopeFactory>(), generator, model, NullLogger<JourneyWriter>.Instance);
        var journey = await writer.StartAsync("Dahmer", People.Owner);
        int dahmer = journey.Root.Id;
        await Finish(await writer.AskAsync(journey.Id, People.Owner, dahmer, RequestKind.Explore));
        await Finish(await writer.AskAsync(journey.Id, People.Owner, dahmer, RequestKind.Question, "How is Munsey tied to this?"));
        await Finish(await writer.AskAsync(journey.Id, People.Owner, dahmer, RequestKind.TellMeMore));
        model.TopicName = "Munsey";
        await Finish(await writer.AskAsync(journey.Id, People.Owner, dahmer, RequestKind.Highlight, section: 1, highlight: "Old", start: 0));
        model.TopicName = "Milwaukee";
        await Finish(await writer.AskAsync(journey.Id, People.Owner, dahmer, RequestKind.OwnTopic, section: 2));
        await AddPageAsync("Munsey", "https://example.com/munsey");
        await AddPageAsync("Milwaukee", "https://example.com/milwaukee");
        // Offered below Dahmer, but not from any one Section.
        await AddPageAsync("Basalt", "https://example.com/basalt");
        model.Refreshing = true;

        Assert.Equal(["", "munsey", "milwaukee"], await ReadAsync());
        // The highlight stays with the Version it was made in, and still counts, once the Concept has a page of its own too.
        await AddPageAsync("Dahmer", "https://example.com/dahmer");
        Assert.Equal(["dahmer", "dahmer munsey", "dahmer milwaukee"], await ReadAsync());

        // Which pages each Section was written from, in the order it was given them.
        async Task<string[]> ReadAsync()
        {
            int before = model.Inputs.Count;
            Assert.IsType<FinishedEvent>((await Finish(await writer.RefreshAsync(journey.Id, People.Owner, dahmer)))[^1]);
            return [.. model.Inputs.Skip(before).Select(input => string.Join(' ', new[] { "dahmer", "munsey", "milwaukee", "basalt" }
                .Select(name => (Name: name, At: input.IndexOf($"{name} | Scripted site", StringComparison.OrdinalIgnoreCase)))
                .Where(p => p.At >= 0).OrderBy(p => p.At).Select(p => p.Name)))];
        }
    }

    [Fact]
    public async Task A_Section_reads_no_pages_from_another_that_had_its_place_in_a_Version_since_replaced()
    {
        var model = new Model();
        var generator = new ConceptGenerator(model, new SourceRegistry([]), pages: new GivenPages(new ScriptedGivenPages(), NullLogger<GivenPages>.Instance));
        var writer = new JourneyWriter(services.GetRequiredService<IServiceScopeFactory>(), generator, model, NullLogger<JourneyWriter>.Instance);
        var journey = await writer.StartAsync("Lava", People.Owner);
        int lava = journey.Root.Id;
        await Finish(await writer.AskAsync(journey.Id, People.Owner, lava, RequestKind.Explore));
        await Finish(await writer.RefreshAsync(journey.Id, People.Owner, lava));
        await Finish(await writer.AskAsync(journey.Id, People.Owner, lava, RequestKind.Question, "Who saw it?"));
        model.TopicName = "Pliny";
        await Finish(await writer.AskAsync(journey.Id, People.Owner, lava, RequestKind.OwnTopic, section: 1));
        await AddPageAsync("Pliny", "https://example.com/pliny");
        Assert.Equal(JourneyWriter.Restored.Done, await writer.RestoreAsync(journey.Id, People.Owner, lava, 1));
        await Finish(await writer.AskAsync(journey.Id, People.Owner, lava, RequestKind.Question, "Why is it hot?"));
        model.Inputs.Clear();

        await Finish(await writer.RefreshAsync(journey.Id, People.Owner, lava));

        Assert.Equal(2, model.Inputs.Count);
        Assert.All(model.Inputs, input => Assert.DoesNotContain("Scripted site", input));
    }

    private async Task AddPageAsync(string topic, string url)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        var concept = await db.Set<Concept>().SingleAsync(c => c.Name == topic);
        concept.Pages.Add(new LinkedPage(url, topic, DateTime.UtcNow) { PersonId = People.Owner });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Only_an_explored_Concept_nobody_is_writing_can_be_written_afresh_or_brought_back()
    {
        var gate = new TaskCompletionSource();
        var model = new Model();
        var writer = Writer(model);
        var journey = await writer.StartAsync("Lava", People.Owner);
        int lava = journey.Root.Id;

        var unexplored = await writer.RefreshAsync(journey.Id, People.Owner, lava);
        Assert.Equal((true, null), (unexplored.Found, unexplored.Events));
        Assert.False((await writer.RefreshAsync(journey.Id, Guid.NewGuid(), lava)).Found);
        Assert.False((await writer.RefreshAsync(journey.Id, People.Owner, 999)).Found);

        await Finish(await writer.AskAsync(journey.Id, People.Owner, lava, RequestKind.Explore));
        model.Refreshing = true;
        await Finish(await writer.RefreshAsync(journey.Id, People.Owner, lava));
        model.Gate = gate.Task;
        var writing = await writer.RefreshAsync(journey.Id, People.Owner, lava);

        Assert.Null((await writer.RefreshAsync(journey.Id, People.Owner, lava)).Events);
        Assert.Null((await writer.AskAsync(journey.Id, People.Owner, lava, RequestKind.TellMeMore)).Events);
        Assert.Equal(JourneyWriter.Restored.Busy, await writer.RestoreAsync(journey.Id, People.Owner, lava, 1));
        Assert.Equal(ExplorationStatus.Reading, (await writer.FindAsync(journey.Id, People.Owner))!.Root.Status);
        Assert.Equal(["Fresh."], await TextOf(journey.Id, lava));
        gate.SetResult();
        await Finish(writing);
        Assert.Equal(JourneyWriter.Restored.Done, await writer.RestoreAsync(journey.Id, People.Owner, lava, 1));
    }

    [Fact]
    public async Task Deleting_a_journey_deletes_its_earlier_text_too()
    {
        var model = new Model();
        var writer = Writer(model);
        var journey = await writer.StartAsync("Lava", People.Owner, [WikipediaSource.Id]);
        await Finish(await writer.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.Explore));
        model.Refreshing = true;
        await Finish(await writer.RefreshAsync(journey.Id, People.Owner, journey.Root.Id));

        Assert.True(await writer.DeleteAsync(journey.Id, People.Owner));

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        Assert.Equal(0, await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS Value FROM Sections").SingleAsync());
        Assert.Equal(0, await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS Value FROM Passages").SingleAsync());
    }

    [Fact]
    public async Task An_export_holds_the_text_as_it_is_now_with_who_wrote_it_and_imports_again()
    {
        var model = new Model();
        var writer = Writer(model);
        var journey = await writer.StartAsync("Lava", People.Owner);
        await Finish(await writer.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.Explore));
        model.Refreshing = true;
        await Finish(await writer.RefreshAsync(journey.Id, People.Owner, journey.Root.Id));

        await using var scope = services.CreateAsyncScope();
        var export = (await JourneyExport.FindAsync(
            scope.ServiceProvider.GetRequiredService<LapillosDb>(), journey.Id, People.Owner, DateTime.UtcNow))!;

        var section = Assert.Single(export.Concepts[0].Sections);
        Assert.Equal(("Fresh.", "test", "Test"), (section.Text, section.Model, section.Provider));
        var (imported, _) = JourneyImport.Build(JourneyImport.Read(export.ToJson()), People.Owner, DateTime.UtcNow, usable: [WikipediaSource.Id]);
        await writer.ImportAsync(imported, null);
        var version = Assert.Single((await Versions(imported.Id, imported.Root.Id))!);
        Assert.Equal((1, true, 1), (version.Version, version.Current, version.Sections));
        Assert.Equal([new WriterView("test", "Test")], version.Writers);
    }

    [Fact]
    public async Task The_server_writes_afresh_lists_Versions_and_brings_one_back()
    {
        await using var app = await RunningApp.StartAsync();
        var started = await (await app.Client.PostAsJsonAsync("/api/journeys", new { concept = "Lava" })).Content.ReadFromJsonAsync<JsonElement>();
        var (id, root) = (started.GetProperty("id").GetString(), started.GetProperty("rootId").GetString());
        string concept = $"/api/journeys/{id}/concepts/{root}";
        Assert.Equal(HttpStatusCode.Conflict, (await app.Client.PostAsync($"{concept}/refresh", null)).StatusCode);
        Assert.Equal("[]", await app.Client.GetStringAsync($"{concept}/versions"));
        await Lines(await app.Client.PostAsync($"{concept}/explore", null));

        var refreshed = await app.Client.PostAsync($"{concept}/refresh", null);

        Assert.Equal("application/x-ndjson", refreshed.Content.Headers.ContentType?.MediaType);
        var types = (await Lines(refreshed)).Select(e => e.GetProperty("type").GetString()).Distinct();
        Assert.Equal(["rewriting", "text", "rewritten", "refreshed", "done"], types);
        var section = (await app.Client.GetFromJsonAsync<JsonElement>($"{concept}/sections"))[0];
        string? text = section.GetProperty("text").GetString();
        Assert.StartsWith("Lava is written afresh here by the scripted model", text);
        Assert.Equal(("scripted", "Scripted"), (section.GetProperty("model").GetString(), section.GetProperty("provider").GetString()));

        var versions = await app.Client.GetFromJsonAsync<JsonElement>($"{concept}/versions");
        Assert.Equal(2, versions.GetArrayLength());
        Assert.Equal((2, true), (versions[0].GetProperty("version").GetInt32(), versions[0].GetProperty("current").GetBoolean()));
        var writer = versions[0].GetProperty("writers")[0];
        Assert.Equal(("scripted", "Scripted"), (writer.GetProperty("model").GetString(), writer.GetProperty("provider").GetString()));
        var earlier = await app.Client.GetFromJsonAsync<JsonElement>($"{concept}/versions/1/sections");
        Assert.StartsWith("Lava is explained here", earlier[0].GetProperty("text").GetString());

        var restored = await app.Client.PostAsync($"{concept}/versions/1/restore", null);

        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        Assert.True((await restored.Content.ReadFromJsonAsync<JsonElement>())[1].GetProperty("current").GetBoolean());
        text = (await app.Client.GetFromJsonAsync<JsonElement>($"{concept}/sections"))[0].GetProperty("text").GetString();
        Assert.StartsWith("Lava is explained here", text);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.PostAsync($"{concept}/versions/9/restore", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync($"{concept}/versions/9/sections")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync($"/api/journeys/{id}/concepts/c999/versions")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.PostAsync($"/api/journeys/{id}/concepts/c999/refresh", null)).StatusCode);
    }

    private static async Task<List<JsonElement>> Lines(HttpResponseMessage response) =>
        [.. (await response.Content.ReadAsStringAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonDocument.Parse(l).RootElement)];

    private JourneyWriter Writer(Model model) => new(
        services.GetRequiredService<IServiceScopeFactory>(), new ConceptGenerator(model, new ScriptedWikipedia()), model,
        NullLogger<JourneyWriter>.Instance);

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
        return [.. journey!.Concepts.Single(c => c.Id == conceptId).Sections.OrderBy(s => s.Position).Select(s => s.Text)];
    }

    private async Task<IReadOnlyList<VersionView>?> Versions(Guid journeyId, int conceptId)
    {
        await using var scope = services.CreateAsyncScope();
        return await ConceptVersions.FindAsync(scope.ServiceProvider.GetRequiredService<LapillosDb>(), journeyId, People.Owner, conceptId);
    }

    private async Task<List<SectionView>> SectionsOf(Guid journeyId, int conceptId, int version)
    {
        await using var scope = services.CreateAsyncScope();
        return [.. (await ConceptVersions.SectionsAsync(
            scope.ServiceProvider.GetRequiredService<LapillosDb>(), journeyId, People.Owner, conceptId, version)).Select(View.Of)];
    }

    private async Task<int> SearchCount(string word)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<LapillosDb>().Database
            .SqlQuery<int>($"SELECT COUNT(*) AS Value FROM ConceptSearch WHERE ConceptSearch MATCH {word}").SingleAsync();
    }

    /// <summary>
    /// Writes "Old." until <see cref="Refreshing"/>, then "Fresh.", citing the first passage when given any. Counts the
    /// models chosen for requests, and can run out of quota part way through writing afresh.
    /// </summary>
    private class Model : IProviderModel
    {
        public string Name => "test";
        public string Provider => "Test";
        public bool Refreshing { get; set; }
        /// <summary>How many Sections it writes afresh before it runs out of quota.</summary>
        public int? FailAfter { get; set; }
        public Task Gate { get; set; } = Task.CompletedTask;
        /// <summary>What it names a topic made from a Section or from highlighted words.</summary>
        public string TopicName { get; set; } = "";
        public List<string> Inputs { get; } = [];
        /// <summary>What it was given to write a summary again from.</summary>
        public List<string> Summarized { get; } = [];
        /// <summary>The summary it writes again, or null to run out of quota.</summary>
        public string? Summary { get; set; } = "Molten rock.";
        /// <summary>Words that, in what it is given, have it cite nothing.</summary>
        public string? Uncited { get; init; }
        public Func<Task> WhileSummarizing { get; set; } = () => Task.CompletedTask;
        public int Chosen { get; private set; }

        public ILanguageModel ForRequest(Action<ModelUsage>? used = null)
        {
            Chosen++;
            return this;
        }

        public Task CheckKeyAsync(CancellationToken ct) => Task.CompletedTask;

        public Task CheckCreditAsync(Action<ModelUsage>? used, CancellationToken ct) => Task.CompletedTask;

        public async IAsyncEnumerable<string> StreamTextAsync(
            string instructions, string input, [EnumeratorCancellation] CancellationToken ct)
        {
            Inputs.Add(input);
            await Gate;
            if (FailAfter is { } after && Inputs.Count(i => i.Contains("<earlier>")) > after)
            {
                throw new LanguageModelException("Out of quota.", problem: ModelProblem.OutOfQuota, provider: Provider);
            }

            string cites = input.Contains("<passages>") && (Uncited is null || !input.Contains(Uncited)) ? "[1]" : "";
            yield return Refreshing ? $"Fresh.{cites}" : $"Old.{cites}";
        }

        public async Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, CancellationToken ct)
        {
            if (input.Contains("Text written afresh:"))
            {
                Summarized.Add(input);
                await WhileSummarizing();
                return Summary is null
                    ? throw new LanguageModelException("Out of quota.", problem: ModelProblem.OutOfQuota, provider: Provider)
                    : JsonSerializer.Serialize(new { summary = Summary });
            }

            return input.Contains("Name the one topic")
                ? JsonSerializer.Serialize(new { name = TopicName, why = "w" })
                : ConceptGeneratorTests.Connections(topics: ["Basalt", "Tuff", "Ash", "Scoria"]);
        }
    }
}
