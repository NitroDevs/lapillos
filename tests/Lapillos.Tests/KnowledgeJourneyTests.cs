using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Lapillos.Tests;

public sealed class KnowledgeJourneyTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Later = Now.AddDays(3);

    private readonly SqliteConnection connection = new("Data Source=:memory:");

    public KnowledgeJourneyTests()
    {
        connection.Open();
        using var db = Db();
        db.Database.Migrate();
    }

    public void Dispose() => connection.Dispose();

    private LapillosDb Db() => new(new DbContextOptionsBuilder<LapillosDb>().UseSqlite(connection).Options);

    [Fact]
    public void Branches_alternate_sides_and_colours_and_pass_them_on()
    {
        var journey = Started("History", "Costs", "Limits", "Myths", "People", "Uses");
        Explore(journey, "Costs", topics: ["Budgets"]);

        Assert.Equal([1, -1, 1, -1, 1, -1], journey.ChildrenOf(journey.Root).Select(c => c.Side));
        Assert.Equal([1, 2, 3, 4, 5, 1], journey.ChildrenOf(journey.Root).Select(c => c.Tone));
        Assert.Equal((-1, 2), (Get(journey, "Budgets").Side, Get(journey, "Budgets").Tone));
        Assert.Equal(0, journey.Root.Tone);
    }

    [Fact]
    public void A_topic_already_on_the_map_becomes_a_cross_link()
    {
        var journey = Started("History", "Costs");
        Explore(journey, "Costs");
        Explore(journey, "History", topics: ["costs "]);
        var topic = journey.ChildrenOf(Get(journey, "History")).Single();

        var shown = journey.Resolve(topic, Later);

        Assert.Same(Get(journey, "Costs"), shown);
        Assert.DoesNotContain(topic, journey.Concepts);
        var link = Assert.Single(journey.CrossLinks);
        Assert.Equal(("History", "also leads to", "Costs"), (link.From.Name, link.Label, link.To.Name));
    }

    [Fact]
    public void A_concept_still_being_written_counts_as_on_the_map()
    {
        var journey = Started("History", "Costs");
        Get(journey, "Costs").IsWriting = true;
        Explore(journey, "History", topics: ["Costs"]);

        var shown = journey.Resolve(journey.ChildrenOf(Get(journey, "History")).Single(), Later);

        Assert.Equal(ExplorationStatus.Loading, shown.Status);
    }

    [Fact]
    public void Cross_links_never_repeat_or_follow_a_connection()
    {
        var journey = Started("History", "Costs");
        Explore(journey, "Costs");
        Explore(journey, "History", links:
        [
            new("History", "raised", "Costs"),
            new("Costs", "shaped", "History"),
            new("History", "began", "Leads"),
            new("History", "mentions", "Nothing known"),
        ]);

        Assert.Equal("raised", Assert.Single(journey.CrossLinks).Label);
    }

    [Fact]
    public void The_request_describes_the_route_and_the_map()
    {
        var journey = Started("History", "Costs");
        Explore(journey, "History", topics: ["Origins", "People"]);
        Explore(journey, "Origins", topics: ["Trade"]);

        var request = journey.RequestFor(Get(journey, "Origins"), RequestKind.TellMeMore);

        Assert.Equal(["Leads", "History"], request.Path);
        Assert.Equal(["Leads", "History"], request.OnMap);
        Assert.Equal(["Trade"], request.Offered);
        Assert.Equal("About Origins", request.Text);
    }

    [Fact]
    public async Task A_saved_journey_comes_back_the_same()
    {
        var journey = Started("History", "Costs", "Limits");
        Explore(journey, "Costs");
        Explore(journey, "History", links: [new("History", "raised", "Costs")], topics: ["Origins", "People"]);
        journey.AddSection(Get(journey, "History"), "More", "model-b", Later);
        await using (var db = Db())
        {
            db.Add(journey);
            await db.SaveChangesAsync();
            journey.Open(Get(journey, "History"), People.Owner, Later);
            await db.SaveChangesAsync();
        }

        await using var fresh = Db();
        var found = (await fresh.FindJourneyAsync(journey.Id, People.Owner, Get(journey, "History").Id))!;

        Assert.Empty(Get(found, "Costs").Sections);
        Assert.Equal(journey.Concepts.Select(Describe), found.Concepts.Select(Describe));
        Assert.Equal(["Leads", "History", "Costs", "Limits", "Origins", "People"], found.Concepts.Select(c => c.Name));
        var history = Get(found, "History");
        Assert.Equal([("About History", "model-a"), ("More", "model-b")], history.Sections.Select(s => (s.Text, s.Model)));
        Assert.Equal(history.Id, found.LastReadBy(People.Owner));
        Assert.Equal((Now, Later), (found.StartedAt, found.UpdatedAt));
        Assert.Equal(DateTimeKind.Utc, found.UpdatedAt.Kind);
        Assert.Equal("Costs", Assert.Single(found.CrossLinks).To.Name);

        static object Describe(Concept c) => (c.Id, c.Name, c.Why, c.Parent?.Id, c.Side, c.Tone, c.Summary, c.Status, c.OpenedAt);
    }

    [Fact]
    public async Task A_reopened_journey_keeps_growing()
    {
        var id = await Save(Started("History", "Costs"));
        await using (var db = Db())
        {
            var journey = (await db.FindJourneyAsync(id, People.Owner))!;
            Explore(journey, "Costs");
            Explore(journey, "History", topics: ["Costs", "Origins"]);
            await db.SaveChangesAsync();
            journey.Resolve(journey.ChildrenOf(Get(journey, "History")).First(), Later);
            await db.SaveChangesAsync();
        }

        await using var fresh = Db();
        var found = (await fresh.FindJourneyAsync(id, People.Owner))!;

        Assert.Equal(["Leads", "History", "Costs", "Origins"], found.Concepts.Select(c => c.Name));
        Assert.Single(found.CrossLinks);
    }

    [Fact]
    public async Task Every_visit_is_kept_but_a_reload_is_not_one()
    {
        var id = await Save(Started("History", "Costs"));
        (string Name, DateTime At)[] opened =
        [
            ("Leads", Now), ("Leads", Now.AddMinutes(5)), ("History", Now.AddMinutes(6)), ("Leads", Now.AddMinutes(7)),
            ("Leads", Now.AddDays(2)),
        ];
        foreach (var (name, at) in opened)
        {
            await using var db = Db();
            var journey = (await db.FindJourneyAsync(id, People.Owner))!;
            journey.Open(Get(journey, name), People.Owner, at);
            await db.SaveChangesAsync();
        }

        await using var fresh = Db();
        var visits = (await JourneyExport.FindAsync(fresh, id, People.Owner, Later))!.Visits;

        Assert.Equal([Now, Now.AddMinutes(6), Now.AddMinutes(7), Now.AddDays(2)], visits.Select(v => v.At));
        Assert.Equal(2, visits.Select(v => v.ConceptId).Distinct().Count());
    }

    [Fact]
    public void A_concept_remembers_who_thought_of_it()
    {
        var journey = Started("History");
        var leads = Get(journey, "Leads");
        journey.AddSection(leads, "More", "model-a", Now);

        var section = journey.MakeTopic(leads, leads.Sections[1], new("Lawyers", "w"), Now);
        var highlight = journey.MakeTopic(leads, leads.Sections[0], "the courts", 3, new("Courts", "w"), Now);
        var suggested = journey.MakeTopic(leads, leads.Sections[0], "its past", 9, new("History", "w"), Now);

        Assert.Equal(
            [ConceptOrigin.Start, ConceptOrigin.Section, ConceptOrigin.Highlight, ConceptOrigin.Suggested],
            new[] { leads, section, highlight, suggested }.Select(c => c.Origin));
    }

    [Fact]
    public async Task Text_that_never_finished_leaves_the_concept_unexplored()
    {
        var journey = Started("History");
        Get(journey, "History").IsWriting = true;
        var id = await Save(journey);

        await using var db = Db();
        Assert.Equal(ExplorationStatus.Unexplored, Get((await db.FindJourneyAsync(id, People.Owner))!, "History").Status);
    }

    [Fact]
    public async Task Nobody_else_can_load_a_journey()
    {
        var id = await Save(Started());

        await using var db = Db();
        Assert.Null(await db.FindJourneyAsync(id, Guid.NewGuid()));
    }

    [Fact]
    public async Task The_database_refuses_a_second_explored_concept_with_the_same_name()
    {
        var journey = Started("History", "Costs");
        Explore(journey, "History", topics: ["costs"]);
        Explore(journey, "Costs");
        journey.AddSection(journey.Concepts[^1], "A second copy", "model-a", Now);

        await Assert.ThrowsAsync<DbUpdateException>(() => Save(journey));
    }

    [Fact]
    public void Sharing_widens_and_never_narrows_and_remembers_when_it_last_widened()
    {
        var journey = Started("History");
        Assert.Equal((Sharing.Private, null), (journey.Sharing, journey.SharedAt));

        Assert.True(journey.Share(Sharing.Read, Now));
        Assert.True(journey.Share(Sharing.Read, Later));
        Assert.Equal((Sharing.Read, (DateTime?)Now), (journey.Sharing, journey.SharedAt));
        Assert.True(journey.Share(Sharing.Edit, Later));
        Assert.False(journey.Share(Sharing.Read, Later.AddDays(1)));
        Assert.False(journey.Share(Sharing.Private, Later.AddDays(1)));

        Assert.Equal((Sharing.Edit, (DateTime?)Later), (journey.Sharing, journey.SharedAt));
    }

    [Fact]
    public void Each_Person_has_their_own_place_to_pick_up_again()
    {
        var journey = Started("History", "Costs");
        var (ada, bea) = (Guid.NewGuid(), Guid.NewGuid());

        journey.Open(Get(journey, "History"), ada, Now);
        journey.Open(Get(journey, "Costs"), bea, Now);
        journey.Open(Get(journey, "Costs"), bea, Now.AddMinutes(1));

        Assert.Equal(Get(journey, "History").Id, journey.LastReadBy(ada));
        Assert.Equal(Get(journey, "Costs").Id, journey.LastReadBy(bea));
        Assert.Null(journey.LastReadBy(Guid.NewGuid()));
        Assert.Equal([ada, bea], journey.Visits.Select(v => v.PersonId));
    }

    private static KnowledgeJourney Started(params string[] topics)
    {
        var journey = KnowledgeJourney.Start("Leads", People.Owner, Now);
        Explore(journey, "Leads", topics: topics);
        return journey;
    }

    private static void Explore(
        KnowledgeJourney journey, string name, SuggestedCrossLink[]? links = null, string[]? topics = null)
    {
        var concept = Get(journey, name);
        journey.AddSection(concept, $"About {name}", "model-a", Now);
        journey.Connect(concept, $"What {name} is", links ?? [], (topics ?? []).Select(t => new RelatedTopic(t, "Why")), Now);
    }

    private static Concept Get(KnowledgeJourney journey, string name) => journey.Concepts.First(c => c.Name == name);

    private async Task<Guid> Save(KnowledgeJourney journey)
    {
        await using var db = Db();
        db.Add(journey);
        await db.SaveChangesAsync();
        return journey.Id;
    }
}
