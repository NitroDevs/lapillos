using Microsoft.EntityFrameworkCore;

namespace Lapillos.Tests;

public sealed class JourneyHistoryTests : IDisposable
{
    private static readonly DateTime Start = new(2026, 12, 12, 18, 30, 0, DateTimeKind.Utc);

    private readonly string path = Path.Combine(Path.GetTempPath(), $"lapillos-{Guid.NewGuid()}.db");

    public JourneyHistoryTests()
    {
        using var db = Open();
        db.Database.Migrate();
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
    public async Task A_history_tells_when_everything_came_to_the_map_and_where_the_reader_went()
    {
        var journey = KnowledgeJourney.Start("Leaf", People.Owner, Start);
        var leaf = journey.Root;
        journey.Open(leaf, People.Owner, Start);
        journey.AddSection(leaf, "Green.", "fake", Start.AddSeconds(5));
        journey.Connect(leaf, "Green.", [], [new("Stomata", "w"), new("Wood", "w")], Start.AddSeconds(8));
        var stomata = journey.Concepts[1];
        var green = journey.MakeTopic(leaf, leaf.Sections[0], "Green", 0, new("Chlorophyll", "w"), Start.AddMinutes(1));
        journey.AddSection(green, "A pigment.", "fake", Start.AddMinutes(2));
        journey.Open(stomata, People.Owner, Start.AddMinutes(3));
        journey.AddSection(stomata, "Pores.", "fake", Start.AddMinutes(4));
        journey.Connect(stomata, "Pores.", [new("Stomata", "lies beside", "Chlorophyll")], [], Start.AddMinutes(5));
        journey.Open(leaf, People.Owner, Start.AddMinutes(6));
        await using (var db = Open())
        {
            db.Add(journey);
            await db.SaveChangesAsync();
        }

        await using var reading = Open();
        var history = (await JourneyHistory.FindAsync(reading, journey.Id, People.Owner))!;

        Assert.Equal(
            [
                new(View.Id(leaf), Start.AddSeconds(5), null),
                new(View.Id(green), Start.AddMinutes(2), "Green"),
                new(View.Id(stomata), Start.AddMinutes(4), null),
            ],
            history.Explored);
        Assert.Equal(
            [new(View.Id(leaf), Start), new(View.Id(stomata), Start.AddMinutes(3)), new(View.Id(leaf), Start.AddMinutes(6))],
            history.Visits);
        Assert.Equal([new($"l{journey.CrossLinks[0].Id}", Start.AddMinutes(5))], history.CrossLinks);
        Assert.All(history.Visits, v => Assert.Equal(DateTimeKind.Utc, v.At.Kind));
        Assert.Null(await JourneyHistory.FindAsync(reading, journey.Id, Guid.NewGuid()));
    }
}
