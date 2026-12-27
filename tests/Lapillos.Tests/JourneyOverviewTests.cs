using System.Net;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Lapillos.Tests;

/// <summary>
/// A journey's overview: how it began, facts about what it has become, the figures its pictures are drawn from, and,
/// for its owner, what it cost. Worked out from what is kept, with no call to the AI; reading is the asking Person's own.
/// </summary>
public sealed class JourneyOverviewTests : IDisposable
{
    private static readonly DateTime Start = new(2026, 12, 12, 18, 30, 0, DateTimeKind.Utc);
    private static readonly Guid Other = Guid.Parse("0193b0a0-0000-7000-8000-000000000002");

    private readonly string path = Path.Combine(Path.GetTempPath(), $"lapillos-{Guid.NewGuid()}.db");

    public JourneyOverviewTests()
    {
        using var db = Open();
        db.Database.Migrate();
        db.People.Add(new Person { Id = Other, Name = "Robin", Role = PersonRole.Reader, CreatedAt = Start });
        db.SaveChanges();
    }

    public void Dispose()
    {
        foreach (string? file in new[] { path, path + "-wal", path + "-shm" })
        {
            File.Delete(file);
        }
    }

    private LapillosDb Open() =>
        new(new DbContextOptionsBuilder<LapillosDb>().UseSqlite($"Data Source={path};Pooling=False").Options);

    private static Passage Cited(int number, string source) =>
        new(number, "A page", null, "Text.", null, Start) { SourceId = source };

    [Fact]
    public async Task The_overview_tells_how_the_journey_grew_and_how_each_reader_read_it()
    {
        var journey = KnowledgeJourney.Start(
            "Leaf", People.Owner, Start, ["wikipedia", "zotero"], "Sam", goal: "How plants breathe");
        var leaf = journey.Root;
        journey.Open(leaf, People.Owner, Start);
        journey.AddSection(leaf, "Leaves are green [1] and thin [2].", "gemini-flash", Start.AddSeconds(5),
            cited: [Cited(1, "wikipedia"), Cited(2, "zotero")], provider: "Gemini");
        journey.AddSection(leaf, "They make food.", "gemini-flash", Start.AddSeconds(6), provider: "Gemini");
        journey.Connect(leaf, "Green.", [], [new("Stomata", "w"), new("Wood", "w"), new("Bark", "w")], Start.AddSeconds(8));
        var stomata = journey.Concepts[1];
        journey.Open(stomata, People.Owner, Start.AddMinutes(3));
        journey.AddSection(stomata, "Pores [1].", "claude-small", Start.AddMinutes(4), cited: [Cited(1, "wikipedia")], provider: "Anthropic");
        // Sam highlights in the Start's text, and Robin elsewhere; each sees only their own.
        var green = journey.MakeTopic(leaf, leaf.Sections[0], "green", 0, new("Chlorophyll", "w"), Start.AddMinutes(4), "Sam", People.Owner);
        journey.MakeTopic(stomata, stomata.Sections[0], "Pores", 0, new("Pore", "w"), Start.AddMinutes(4), "Robin", Other);
        journey.AddSection(green, "A pigment.", "gemini-flash", Start.AddMinutes(4).AddSeconds(30), provider: "Gemini");
        journey.Connect(stomata, "Pores.", [new("Stomata", "lies beside", "Chlorophyll")], [new("Guard cell", "w")], Start.AddMinutes(5));
        var guard = journey.Concepts.Single(c => c.Name == "Guard cell");
        journey.AddSection(guard, "Two cells.", "agent-model", Start.AddDays(1), agent: new("Claude Code", People.Owner, "Sam"));
        // Sam reads on two days in New York, the second only just after midnight UTC.
        journey.Open(leaf, People.Owner, Start.AddDays(1).AddHours(5));
        journey.Open(stomata, Other, Start.AddDays(2));
        journey.Share(Sharing.Read, Start);
        await using (var db = Open())
        {
            db.Add(journey);
            await db.SaveChangesAsync();
            db.ModelCalls.AddRange(
                Call(Start.AddMinutes(9), RequestKind.Question, People.Owner, stomata.Id, 0.02m),
                Call(Start.AddMinutes(9), RequestKind.Question, People.Owner, stomata.Id, 0.01m),
                Call(Start.AddMinutes(20), RequestKind.Question, People.Owner, leaf.Id, 0.01m),
                Call(Start.AddMinutes(21), RequestKind.Question, Other, leaf.Id, 0.03m),
                Call(Start.AddDays(1).AddHours(5), RequestKind.Explore, People.Owner, guard.Id, null));
            db.Chats.Add(new Chat { JourneyId = journey.Id, ConceptId = leaf.Id, PersonId = People.Owner });
            db.Chats.Add(new Chat { JourneyId = journey.Id, ConceptId = leaf.Id, PersonId = Other });
            await db.SaveChangesAsync();
        }

        ModelCall Call(DateTime at, RequestKind kind, Guid person, int concept, decimal? cost) =>
            new(at, "Gemini", "gemini-flash", 100, 0, 10, 0, cost) { Kind = kind, JourneyId = journey.Id, ConceptId = concept, PersonId = person };

        await using var reading = Open();
        var zone = JourneyOverview.ZoneOf("America/New_York")!;
        var sams = (await JourneyOverview.FindAsync(reading, journey.Id, People.Owner, zone))!;

        Assert.Equal("America/New_York", sams.TimeZone);
        var began = sams.Setup.Began;
        Assert.Equal((StartWay.Home, HomeStart.Name, null), (began.Way, began.From, began.Item));
        Assert.Equal("How plants breathe", sams.Setup.Goal);
        Assert.Equal(["wikipedia", "zotero"], sams.Setup.Sources);
        Assert.Equal(
            [new("Gemini", "gemini-flash", 2, 3), new("Anthropic", "claude-small", 1, 1)],
            sams.Setup.Models);
        Assert.True(sams.Setup.Writers.App);
        Assert.Equal([new JourneyOverview.AgentPart("Claude Code", 1, 1)], sams.Setup.Writers.Agents);
        Assert.Equal(
            [new JourneyOverview.PersonPart(People.Owner, "Sam", 2), new(Other, "Robin", 1)],
            sams.Setup.Writers.People);

        var facts = sams.Facts;
        Assert.Equal(Start.AddDays(1).AddHours(5), facts.LastReadAt);
        Assert.Equal(2, facts.DaysReadOn);
        Assert.Equal((4, journey.Concepts.Count), (facts.Explored, facts.OnMap));
        Assert.Equal(new JourneyOverview.DepthPart(new(View.Id(guard), "Guard cell"), 2), facts.Deepest);
        Assert.Equal(new JourneyOverview.CountPart(new(View.Id(leaf), "Leaf"), 4), facts.MostRelated);
        Assert.Equal((1, 0, 0), (facts.CrossLinks, facts.Bridges, facts.JourneysStarted));
        Assert.Equal(3, facts.Passages);
        Assert.Equal(5 + 3 + 1 + 2 + 2, facts.Words);
        // Sam's own: one Highlight, two questions (the first made of two calls), one Chat.
        Assert.Equal((1, 2, 1), (facts.Highlights, facts.Questions, facts.Chats));
        Assert.Equal(new JourneyOverview.CountPart(new(View.Id(leaf), "Leaf"), 2), facts.MostRead);
        Assert.Equal(new JourneyOverview.ReadAtPart(new(View.Id(stomata), "Stomata"), Start.AddMinutes(3)), facts.ReadLongestAgo);
        Assert.Equal([new("2026-12-12", 2), new("2026-12-13", 1)], sams.ReadDays);

        var shape = sams.Shape;
        var root = shape.Concepts[0];
        Assert.Equal("Leaf", root.Name);
        Assert.Equal((View.Id(leaf), null, 0, ConceptOrigin.Start, 1, true, 2, 1, 1),
            (root.Id, root.Parent, root.Depth, root.Origin, root.Explored, root.Read, root.Visits, root.Highlights, root.Questions));
        var stomataPart = shape.Concepts.Single(c => c.Id == View.Id(stomata));
        Assert.Equal((View.Id(leaf), 1, 2, true, 0, 1), (stomataPart.Parent, stomataPart.Depth, stomataPart.Explored, stomataPart.Read,
            stomataPart.Highlights, stomataPart.Questions));
        var wood = shape.Concepts.Single(c => c.Id == View.Id(journey.Concepts.Single(c => c.Name == "Wood")));
        Assert.Equal((null, false), (wood.Explored, wood.Read));
        Assert.Equal([new(View.Id(stomata), View.Id(green))], shape.CrossLinks);

        Assert.Equal([new("wikipedia", 2), new("zotero", 1)], sams.WrittenFrom.Sources);
        Assert.Equal((3, 5), (sams.WrittenFrom.ModelAlone, sams.WrittenFrom.Sections));

        // The owner sees the costs, by kind and by day in their time zone; a call with no price counts as unpriced.
        var costs = sams.Costs!;
        Assert.Equal((0.07m, 5, 1), (costs.Total.Cost, costs.Total.Calls, costs.Total.Unpriced));
        Assert.Equal([RequestKind.Question, RequestKind.Explore], costs.Kinds.Select(k => k.Kind));
        Assert.Equal(["2026-12-12", "2026-12-13"], costs.Days.Select(d => d.Day));

        // Robin reads the same journey: the same setup and shape, their own reading, and no costs.
        var robins = (await JourneyOverview.FindAsync(reading, journey.Id, Other, TimeZoneInfo.Utc))!;
        Assert.Null(robins.Costs);
        Assert.Equal((1, 1, 1), (robins.Facts.Highlights, robins.Facts.Questions, robins.Facts.Chats));
        Assert.Equal([new("2026-12-14", 1)], robins.ReadDays);
        Assert.Equal(new JourneyOverview.CountPart(new(View.Id(stomata), "Stomata"), 1), robins.Facts.MostRead);
        Assert.False(robins.Shape.Concepts[0].Read);
        Assert.Equal(sams.Setup.Models, robins.Setup.Models);
    }

    [Fact]
    public async Task A_journey_with_a_Bridge_shows_it_across_the_tree_and_one_never_read_has_no_reading()
    {
        var journey = KnowledgeJourney.Start("Leaf", People.Owner, Start);
        var leaf = journey.Root;
        journey.AddSection(leaf, "Green.", "fake", Start);
        var loose = journey.AddLooseTopic("Photosynthesis", null, Start, "Sam", People.Owner);
        var stones = journey.AddBridge(
            new Bridge(BridgeReach.Close, Start) { From = leaf, PersonId = People.Owner },
            [new("Light", "needs", "w"), new("Photosynthesis", "makes", "w")], loose, Start.AddMinutes(1));
        await using (var db = Open())
        {
            db.Add(journey);
            await db.SaveChangesAsync();
        }

        await using var reading = Open();
        var overview = (await JourneyOverview.FindAsync(reading, journey.Id, People.Owner, TimeZoneInfo.Utc))!;

        Assert.Equal([new(View.Id(leaf), View.Id(stones[^1]))], overview.Shape.Bridges);
        Assert.Equal(1, overview.Facts.Bridges);
        Assert.Equal(2, overview.Shape.Concepts.Single(c => c.Id == View.Id(stones[^1])).Depth);
        Assert.Null(overview.Facts.LastReadAt);
        Assert.Null(overview.Facts.MostRead);
        Assert.Null(overview.Facts.ReadLongestAgo);
        Assert.Null(overview.Facts.Deepest);
        Assert.Empty(overview.ReadDays);
        Assert.Null(await JourneyOverview.FindAsync(reading, journey.Id, Other, TimeZoneInfo.Utc));
    }

    [Fact]
    public async Task A_journey_started_from_an_item_names_the_item()
    {
        var journey = KnowledgeJourney.Start(
            "README.md", People.Owner, Start, ["git"], "Sam", new ConceptAnchor("git", "lapillos/README.md"),
            began: new(StartWay.Home, HomeStart.Item));
        await using (var db = Open())
        {
            db.Add(journey);
            await db.SaveChangesAsync();
        }

        await using var reading = Open();
        var began = (await JourneyOverview.FindAsync(reading, journey.Id, People.Owner, TimeZoneInfo.Utc))!.Setup.Began;

        Assert.Equal((StartWay.Home, HomeStart.Item), (began.Way, began.From));
        Assert.Equal(new JourneyOverview.ItemPart("git", "lapillos/README.md", "README.md"), began.Item);
        Assert.Null(began.Link);
    }

    [Fact]
    public async Task The_api_answers_a_reader_names_how_each_journey_began_and_refuses_an_unknown_time_zone()
    {
        await using var app = await RunningApp.StartAsync();
        var client = app.Client;

        var typed = await JsonAsync(await client.PostAsJsonAsync("/api/journeys", new { concept = "Lava" }));
        string id = typed.GetProperty("id").GetString()!;
        var overview = await client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/overview?timeZone=Europe/Paris");
        Assert.Equal("Europe/Paris", overview.GetProperty("timeZone").GetString());
        var began = overview.GetProperty("setup").GetProperty("began");
        Assert.Equal(("home", "name"), (began.GetProperty("way").GetString(), began.GetProperty("from").GetString()));
        // Nothing has been spent yet, and the owner sees that.
        Assert.Equal(0, overview.GetProperty("costs").GetProperty("total").GetProperty("calls").GetInt32());

        var refused = await client.GetAsync($"/api/journeys/{id}/overview?timeZone=Mars/Olympus");
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("timeZoneInvalid", (await JsonAsync(refused)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/journeys/{Guid.NewGuid()}/overview")).StatusCode);

        // An imported journey says when it came, and when its file was exported.
        byte[] file = await client.GetByteArrayAsync($"/api/journeys/{id}/export");
        string exportedAt = JsonDocument.Parse(file).RootElement.GetProperty("exportedAt").GetString()!;
        var imported = await JsonAsync(await client.PostAsync("/api/journeys/import", new ByteArrayContent(file)
        {
            Headers = { ContentType = new("application/json") },
        }));
        var importedBegan = (await client.GetFromJsonAsync<JsonElement>($"/api/journeys/{imported.GetProperty("id").GetString()}/overview"))
            .GetProperty("setup").GetProperty("began");
        Assert.Equal("import", importedBegan.GetProperty("way").GetString());
        Assert.Equal(DateTime.Parse(exportedAt, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind),
            importedBegan.GetProperty("exportedAt").GetDateTime());
        Assert.Equal(JsonValueKind.String, importedBegan.GetProperty("importedAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, importedBegan.GetProperty("agent").ValueKind);

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        Assert.Equal(StartWay.Home, (await db.Journeys.SingleAsync(j => j.Id == Guid.Parse(id))).Began.Way);
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
