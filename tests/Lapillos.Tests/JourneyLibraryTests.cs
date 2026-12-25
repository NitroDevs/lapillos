using System.Text.Json;

using Microsoft.EntityFrameworkCore;

namespace Lapillos.Tests;

public sealed class JourneyLibraryTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);

    private readonly string path = Path.Combine(Path.GetTempPath(), $"lapillos-{Guid.NewGuid()}.db");
    private readonly LapillosDb db;

    public JourneyLibraryTests()
    {
        db = new(new DbContextOptionsBuilder<LapillosDb>().UseSqlite($"Data Source={path};Pooling=False").Options);
        db.Database.Migrate();
    }

    public void Dispose()
    {
        db.Dispose();
        foreach (string? file in new[] { path, path + "-wal", path + "-shm" })
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task A_journey_is_summed_up_by_its_start_and_what_else_was_explored()
    {
        await Save("leaf", Subject.LivingThings, daysAgo: 0, "Stomata", "Cuticle");

        var leaf = Assert.Single((await Find()).Journeys);

        Assert.Equal(("Leaf", "About leaf.", Subject.LivingThings, 3), (leaf.Name, leaf.Summary, leaf.Subject, leaf.Explored));
        Assert.Equal(["Stomata", "Cuticle"], leaf.Includes);
    }

    [Theory]
    [InlineData(JourneySort.Latest, "Jazz,Basalt,Algebra")]
    [InlineData(JourneySort.Oldest, "Algebra,Basalt,Jazz")]
    [InlineData(JourneySort.Largest, "Basalt,Jazz,Algebra")]
    [InlineData(JourneySort.Name, "Algebra,Basalt,Jazz")]
    public async Task Journeys_come_in_the_order_asked_for(JourneySort sort, string names)
    {
        await SaveThree();

        Assert.Equal(names, string.Join(',', (await Find(sort: sort)).Journeys.Select(j => j.Name)));
    }

    [Theory]
    [InlineData(JourneyAge.PastWeek, "Jazz")]
    [InlineData(JourneyAge.PastMonth, "Jazz,Basalt")]
    [InlineData(JourneyAge.PastYear, "Jazz,Basalt")]
    [InlineData(JourneyAge.Older, "Algebra")]
    public async Task Age_is_counted_from_the_last_change(JourneyAge age, string names)
    {
        await SaveThree();

        Assert.Equal(names, string.Join(',', (await Find(age: age)).Journeys.Select(j => j.Name)));
    }

    [Fact]
    public async Task Choosing_a_subject_narrows_the_journeys_but_not_the_counts_to_choose_from()
    {
        await SaveThree();
        await Save("Not written yet", null, daysAgo: 1);

        var page = await Find(Subject.Arts);

        Assert.Equal("Jazz", Assert.Single(page.Journeys).Name);
        Assert.Equal(1, page.Total);
        Assert.Equal(4, page.Subjects.Sum(s => s.Count));
        Assert.Contains(new SubjectCount(null, 1), page.Subjects);
    }

    [Fact]
    public async Task Pages_follow_each_other_without_gaps()
    {
        await SaveThree();

        var first = await JourneyLibrary.FindAsync(db, People.Owner, Now, take: 2);
        var second = await JourneyLibrary.FindAsync(db, People.Owner, Now, skip: 2, take: 2);

        Assert.Equal(3, first.Total);
        Assert.Equal(["Jazz", "Basalt", "Algebra"], first.Journeys.Concat(second.Journeys).Select(j => j.Name));
    }

    [Fact]
    public async Task Only_the_owners_journeys_are_found()
    {
        await SaveThree();

        var page = await JourneyLibrary.FindAsync(db, Guid.NewGuid(), Now);

        Assert.Equal((0, 0, 0), (page.Total, page.Subjects.Count, page.Journeys.Count));
    }

    [Fact]
    public async Task Search_can_be_narrowed_by_subject_and_age()
    {
        await SaveThree();

        Assert.Equal(3, (await ConceptSearch.FindAsync(db, People.Owner, "about")).Count);
        Assert.Equal("Jazz", Assert.Single(await ConceptSearch.FindAsync(db, People.Owner, "about", Subject.Arts)).Name);
        // Measured from today rather than from Now, so only the order of magnitude matters.
        Assert.Empty(await ConceptSearch.FindAsync(db, People.Owner, "about", Subject.MathsAndComputing, JourneyAge.PastWeek));
    }

    [Fact]
    public async Task Archived_journeys_leave_the_main_list_for_one_of_their_own()
    {
        await SaveThree();
        var basalt = await db.Journeys.SingleAsync(j => j.Concepts.Any(c => c.Name == "Basalt"));
        var changed = basalt.UpdatedAt;
        basalt.Archive(Now);
        await db.SaveChangesAsync();

        var main = await Find();
        var archived = await JourneyLibrary.FindAsync(db, People.Owner, Now, archived: true);

        Assert.Equal(["Jazz", "Algebra"], main.Journeys.Select(j => j.Name));
        Assert.Equal((2, 1), (main.Total, main.Archived));
        Assert.DoesNotContain(main.Subjects, s => s.Subject == Subject.EarthAndSpace);
        var shown = Assert.Single(archived.Journeys);
        Assert.Equal(("Basalt", Now, changed), (shown.Name, shown.ArchivedAt, shown.UpdatedAt));
        Assert.Equal((1, 1), (archived.Total, archived.Archived));
    }

    [Fact]
    public async Task An_archived_journey_comes_back_as_it_was()
    {
        await SaveThree();
        var basalt = await db.Journeys.SingleAsync(j => j.Concepts.Any(c => c.Name == "Basalt"));
        basalt.Archive(Now);
        basalt.Archive(Now.AddDays(1));
        Assert.Equal(Now, basalt.ArchivedAt);

        basalt.Unarchive();
        await db.SaveChangesAsync();

        Assert.Equal(["Jazz", "Basalt", "Algebra"], (await Find()).Journeys.Select(j => j.Name));
        Assert.Equal(0, (await Find()).Archived);
    }

    [Fact]
    public async Task Search_still_finds_archived_journeys_and_says_so()
    {
        await SaveThree();
        var jazz = await db.Journeys.SingleAsync(j => j.Concepts.Any(c => c.Name == "Jazz"));
        jazz.Archive(Now);
        await db.SaveChangesAsync();

        var results = await ConceptSearch.FindAsync(db, People.Owner, "about");

        Assert.Equal(3, results.Count);
        Assert.Equal(["Jazz"], results.Where(r => r.Archived).Select(r => r.Name));
    }

    [Fact]
    public void The_subject_comes_from_the_start_and_is_kept()
    {
        var journey = KnowledgeJourney.Start("Leaf", People.Owner, Now);
        journey.AddSection(journey.Root, "Text.", "fake", Now);
        journey.Connect(journey.Root, "Green.", [], [new("Paper", "w")], Now, Subject.LivingThings);
        var paper = journey.Concepts[1];
        journey.AddSection(paper, "Text.", "fake", Now);
        journey.Connect(paper, "Flat.", [], [], Now, Subject.Technology);
        journey.Connect(journey.Root, "Green.", [], [], Now, Subject.Arts);

        Assert.Equal(Subject.LivingThings, journey.Subject);
    }

    [Fact]
    public async Task Journeys_say_which_they_were_started_from_and_led_to_naming_only_those_the_Person_may_read()
    {
        await SaveThree();
        var journeys = await db.Journeys.Include(j => j.Concepts).ToListAsync();
        var algebra = journeys.Single(j => j.Root.Name == "Algebra");
        var basalt = journeys.Single(j => j.Root.Name == "Basalt");
        var jazz = journeys.Single(j => j.Root.Name == "Jazz");
        var ada = new Person { Id = Guid.NewGuid(), Name = "Ada", Email = "ada@example.com" };
        var hidden = KnowledgeJourney.Start("Hidden", ada.Id, Now);
        var shown = KnowledgeJourney.Start("Shown", ada.Id, Now);
        shown.Share(Sharing.Read, Now);
        db.AddRange(ada, hidden, shown);
        await db.SaveChangesAsync();
        // Saved in the other order than they were made: the first made is named first.
        Link(algebra, jazz, minutes: 1);
        await db.SaveChangesAsync();
        Link(algebra, basalt);
        Link(algebra, hidden);
        Link(basalt, shown);
        Link(hidden, algebra);
        await db.SaveChangesAsync();

        var page = await JourneyLibrary.FindAsync(db, People.Owner, Now, links: true);

        var found = page.Journeys.ToDictionary(j => j.Name);
        Assert.Null(found["Algebra"].StartedFrom);
        Assert.Equal(["Basalt", "Jazz"], found["Algebra"].LedTo!.Select(l => l.Name));
        Assert.Equal(new JourneyName(algebra.Id, "Algebra"), found["Basalt"].StartedFrom);
        Assert.Equal([new JourneyName(shown.Id, "Shown")], found["Basalt"].LedTo!);
        Assert.Empty(found["Jazz"].LedTo!);
        // Not asked for, they aren't given: an agent's list has none.
        Assert.All((await Find()).Journeys, j =>
        {
            string said = JsonSerializer.Serialize(j, JsonSerializerOptions.Web);
            Assert.DoesNotContain("startedFrom", said);
            Assert.DoesNotContain("ledTo", said);
        });

        void Link(KnowledgeJourney from, KnowledgeJourney to, int minutes = 0) => db.JourneyLinks.Add(new()
        {
            FromJourneyId = from.Id,
            FromConceptId = from.Root.Id,
            ToJourneyId = to.Id,
            PersonId = to.OwnerId,
            At = Now.AddMinutes(minutes),
        });
    }

    private async Task SaveThree()
    {
        await Save("Algebra", Subject.MathsAndComputing, daysAgo: 500);
        await Save("Basalt", Subject.EarthAndSpace, daysAgo: 20, "Olivine", "Columnar jointing");
        await Save("Jazz", Subject.Arts, daysAgo: 2, "Blue note");
    }

    private async Task Save(string name, Subject? subject, int daysAgo, params string[] others)
    {
        var at = Now.AddDays(-daysAgo);
        var journey = KnowledgeJourney.Start(name, People.Owner, at);
        if (subject is not null)
        {
            Write(journey.Root);
            journey.Connect(journey.Root, $"About {name}.", [], others.Append("Never explored").Select(o => new RelatedTopic(o, "w")), at, subject);
            foreach (string other in others)
            {
                Write(journey.Concepts.Single(c => c.Name == other));
            }
        }
        db.Add(journey);
        await db.SaveChangesAsync();
        await db.IndexAsync(journey.Root);

        void Write(Concept concept) => journey.AddSection(concept, "Text.", "fake", at);
    }

    private Task<LibraryPage> Find(Subject? subject = null, JourneyAge? age = null, JourneySort sort = JourneySort.Latest) =>
        JourneyLibrary.FindAsync(db, People.Owner, Now, subject, age, sort);
}
