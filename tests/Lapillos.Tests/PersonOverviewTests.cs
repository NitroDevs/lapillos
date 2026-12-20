using System.Net;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;

namespace Lapillos.Tests;

/// <summary>
/// A Person's overview across their journeys: a row for each of their own, what they did in others' they may still read,
/// their spending and reading over time, and totals. Worked out from what is kept, and only ever their own (ADR 0022).
/// </summary>
public sealed class PersonOverviewTests : IDisposable
{
    private static readonly DateTime Start = new(2026, 12, 12, 18, 30, 0, DateTimeKind.Utc);
    private static readonly DateTime Now = new(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Other = Guid.Parse("0193b0a0-0000-7000-8000-000000000002");

    private readonly string path = Path.Combine(Path.GetTempPath(), $"lapillos-{Guid.NewGuid()}.db");

    public PersonOverviewTests()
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

    [Fact]
    public async Task The_overview_gives_a_row_for_each_own_journey_and_only_the_Persons_own_part_of_others()
    {
        // Sam's own: Leaf, shared for reading, which Robin asks in too; and Basalt, imported and archived.
        var leaf = KnowledgeJourney.Start("Leaf", People.Owner, Start, ["wikipedia"], "Sam");
        leaf.AddSection(leaf.Root, "Leaves are green.", "fake", Start);
        leaf.Connect(leaf.Root, "Green.", [], [new("Stomata", "w"), new("Wood", "w")], Start, Subject.LivingThings);
        leaf.Open(leaf.Root, People.Owner, new DateTime(2025, 6, 1, 12, 0, 0, DateTimeKind.Utc));
        leaf.Open(leaf.Root, People.Owner, Start);
        leaf.Share(Sharing.Read, Start);
        var basalt = KnowledgeJourney.Start(
            "Basalt", People.Owner, Start.AddDays(-30), ["zotero"], "Sam", began: new(StartWay.Import, ImportedAt: Start.AddDays(-30)));
        basalt.Archive(Start);
        // Robin's: Coffee, shared, which Sam reads and asks in; and Tea, private now, where Sam asked once while it was shared.
        var coffee = KnowledgeJourney.Start("Coffee", Other, Start.AddDays(-1), [], "Robin");
        coffee.AddSection(coffee.Root, "Roasted beans.", "fake", Start);
        coffee.Open(coffee.Root, People.Owner, Start.AddDays(1).AddHours(5));
        // A Visit dated after now, as an imported file can hold, is no day of the past year.
        coffee.Open(coffee.Root, People.Owner, Now.AddDays(3));
        coffee.Share(Sharing.Read, Start);
        var tea = KnowledgeJourney.Start("Tea", Other, Start.AddDays(-2), [], "Robin");
        tea.Open(tea.Root, People.Owner, Start.AddDays(2));
        // Nobody else's journey turns up: Robin's own, private and never touched by Sam.
        var juice = KnowledgeJourney.Start("Juice", Other, Start, [], "Robin");
        await using (var db = Open())
        {
            db.AddRange(leaf, basalt, coffee, tea, juice);
            await db.SaveChangesAsync();
            db.ModelCalls.AddRange(
                Call(Start, RequestKind.Question, People.Owner, leaf.Id, 0.02m),
                Call(Start, RequestKind.Question, Other, leaf.Id, 0.03m),
                // 31 January in New York, and 31 December 2025: the second is before the months shown.
                Call(new(2026, 2, 1, 2, 0, 0, DateTimeKind.Utc), RequestKind.Explore, People.Owner, leaf.Id, 0.17m),
                Call(new(2026, 1, 1, 2, 0, 0, DateTimeKind.Utc), RequestKind.Explore, People.Owner, leaf.Id, 0.19m),
                Call(Start, RequestKind.Question, People.Owner, coffee.Id, 0.05m),
                Call(Start, RequestKind.Question, People.Owner, tea.Id, 0.07m),
                Call(Start, RequestKind.Question, Other, juice.Id, 0.23m),
                // A journey of Sam's since deleted; and for no journey, a Retry and a Picture named.
                Call(Start, RequestKind.Explore, People.Owner, null, 0.11m),
                Call(Start, null, People.Owner, null, 0.13m),
                Call(Start, RequestKind.Picture, People.Owner, null, 0.29m));
            await db.SaveChangesAsync();
        }

        await using var reading = Open();
        var zone = JourneyOverview.ZoneOf("America/New_York")!;
        var overview = await PersonOverview.FindAsync(reading, People.Owner, zone, Now);

        Assert.Equal("America/New_York", overview.TimeZone);
        Assert.Equal(["Leaf", "Basalt"], overview.Journeys.Select(j => j.Name));
        var leafs = overview.Journeys[0];
        Assert.Equal(
            ((Subject?)Subject.LivingThings, StartWay.Home, Sharing.Read, null),
            (leafs.Subject, leafs.Began, leafs.Sharing, leafs.ArchivedAt));
        Assert.Equal(["wikipedia"], leafs.Sources);
        Assert.Equal((1, 3, (DateTime?)Start), (leafs.Explored, leafs.OnMap, leafs.LastReadAt));
        // The whole cost is everyone's requests in it; Sam's own leaves Robin's out.
        Assert.Equal((0.41m, 4), (leafs.Cost.Cost, leafs.Cost.Calls));
        Assert.Equal((0.38m, 3), (leafs.YourCost.Cost, leafs.YourCost.Calls));
        var basalts = overview.Journeys[1];
        Assert.Equal((StartWay.Import, (DateTime?)Start, null), (basalts.Began, basalts.ArchivedAt, basalts.Subject));
        Assert.Equal((0, 0, null), (basalts.YourCost.Calls, basalts.Cost.Calls, basalts.LastReadAt));

        // Of Robin's journeys, only Coffee: Tea is private now, and Juice was never Sam's to read or ask in.
        var shared = Assert.Single(overview.Shared);
        Assert.Equal((coffee.Id, "Coffee", new OwnerView(Other, "Robin")), (shared.Id, shared.Name, shared.Owner));
        Assert.Equal(Now.AddDays(3), shared.LastReadAt);
        Assert.Equal((0.05m, 1), (shared.YourCost.Cost, shared.YourCost.Calls));

        var spending = overview.Spending;
        Assert.Equal((1.03m, 8), (spending.Total.Cost, spending.Total.Calls));
        Assert.Equal(0.67m, spending.ThisMonth.Cost);
        // Tea's question and the deleted journey's count without a name; the Retry and the Picture for no journey.
        Assert.Equal(0.18m, spending.DeletedJourneys.Cost);
        Assert.Equal(0.42m, spending.NoJourney.Cost);
        Assert.Equal(
            spending.Total.Cost,
            overview.Journeys.Sum(j => j.YourCost.Cost) + overview.Shared.Sum(s => s.YourCost.Cost) + spending.DeletedJourneys.Cost
                + spending.NoJourney.Cost);
        Assert.Equal(PersonOverview.MonthsShown, spending.Months.Count);
        Assert.Equal(("2026-01", "2026-12"), (spending.Months[0].Month, spending.Months[^1].Month));
        Assert.Equal((0.17m, 0.67m), (spending.Months[0].Cost.Cost, spending.Months[^1].Cost.Cost));
        Assert.Equal(0, spending.Months[5].Cost.Calls);
        Assert.Equal([RequestKind.Explore, RequestKind.Picture, RequestKind.Question, null], spending.Kinds.Select(k => k.Kind));
        Assert.Equal(1.03m, Assert.Single(spending.Models).Cost.Cost);

        // Reading on journeys Sam may still read: June 2025 counts in the totals but is before the year shown, and Tea not at all.
        Assert.Equal([new("2026-12-12", 1), new("2026-12-13", 1)], overview.ReadDays);
        Assert.Equal(new PersonOverview.TotalsPart(2, 1, 1, 1, 4), overview.Totals);

        // Robin sees their own, none of Sam's.
        var robins = await PersonOverview.FindAsync(reading, Other, TimeZoneInfo.Utc, Now);
        Assert.Equal(["Juice", "Coffee", "Tea"], robins.Journeys.Select(j => j.Name));
        Assert.Equal(leaf.Id, Assert.Single(robins.Shared).Id);
        Assert.Equal((0.03m, 1), (robins.Shared[0].YourCost.Cost, robins.Shared[0].YourCost.Calls));
        Assert.Equal(0.26m, robins.Spending.Total.Cost);
    }

    [Fact]
    public void The_months_shown_end_with_this_one_in_the_time_zone()
    {
        var newYork = JourneyOverview.ZoneOf("America/New_York")!;
        var newYear = new DateTime(2027, 1, 1, 2, 0, 0, DateTimeKind.Utc);

        Assert.Equal("2026-12", PersonOverview.MonthsBefore(newYear, newYork)[^1]);
        Assert.Equal("2026-01", PersonOverview.MonthsBefore(newYear, newYork)[0]);
        Assert.Equal("2027-01", PersonOverview.MonthsBefore(newYear, TimeZoneInfo.Utc)[^1]);
    }

    [Fact]
    public void The_days_shown_are_counted_on_the_calendar_in_the_time_zone()
    {
        var newYork = JourneyOverview.ZoneOf("America/New_York")!;

        // Half past eleven on 9 March 2027 in New York, in standard time, when a year back was daylight saving time: the
        // same moment a year earlier is already 10 March there, yet the year shown still starts then.
        Assert.Equal(("2026-03-10", "2027-03-09"), PersonOverview.DaysBefore(new(2027, 3, 10, 4, 30, 0, DateTimeKind.Utc), newYork));
        Assert.Equal(("2026-03-11", "2027-03-10"), PersonOverview.DaysBefore(new(2027, 3, 10, 5, 30, 0, DateTimeKind.Utc), newYork));
    }

    [Fact]
    public async Task The_api_answers_for_the_signed_in_Person_with_the_same_total_as_their_costs()
    {
        await using var app = await RunningApp.StartAsync();
        var client = app.Client;
        var started = await client.PostAsJsonAsync("/api/journeys", new { concept = "Lava" });
        Assert.True(started.IsSuccessStatusCode, await started.Content.ReadAsStringAsync());
        string id = (await started.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;

        var overview = await client.GetFromJsonAsync<JsonElement>("/api/me/overview?timeZone=Europe/Paris");
        var costs = await client.GetFromJsonAsync<JsonElement>("/api/me/costs");

        Assert.Equal("Europe/Paris", overview.GetProperty("timeZone").GetString());
        var row = Assert.Single(overview.GetProperty("journeys").EnumerateArray());
        Assert.Equal(id, row.GetProperty("id").GetString());
        Assert.Equal(("home", "private"), (row.GetProperty("began").GetString(), row.GetProperty("sharing").GetString()));
        Assert.Equal(costs.GetProperty("total").GetRawText(), overview.GetProperty("spending").GetProperty("total").GetRawText());
        Assert.Equal(12, overview.GetProperty("spending").GetProperty("months").GetArrayLength());
        Assert.Equal(1, overview.GetProperty("totals").GetProperty("journeys").GetInt32());

        var refused = await client.GetAsync("/api/me/overview?timeZone=Mars/Olympus");
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("timeZoneInvalid", (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    private static ModelCall Call(DateTime at, RequestKind? kind, Guid person, Guid? journey, decimal? cost) =>
        new(at, "Scripted", "scripted", 100, 0, 10, 0, cost) { Kind = kind, JourneyId = journey, PersonId = person };
}
