using System.Globalization;
using System.Net;
using System.Text.Json;

namespace Lapillos.Tests;

/// <summary>
/// The journey that comes with Lapillos and explains it. It is written by hand, in docs/example, so that what is wrong with
/// it is found here rather than by whoever opens it in a release.
/// </summary>
public sealed class ExampleJourneyTests
{
    private static readonly DateTime Now = new(2026, 12, 27, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void It_imports_with_every_topic_link_and_picture()
    {
        var file = ExampleJourney.Read(Now);

        // The file as anyone would export and import it, so that its size is held to what an import takes too.
        byte[] json = file.ToJson();
        Assert.InRange(json.LongLength, 1, JourneyImport.MaxBytes);
        var (journey, _) = JourneyImport.Build(JourneyImport.Read(json), People.Owner, Now, [], (_, _) => true);

        Assert.Equal(file.Concepts.Count, journey.Concepts.Count);
        Assert.Equal(file.CrossLinks.Count, journey.CrossLinks.Count);
        Assert.Equal(file.Assets!.Count, journey.Assets.Count);
        Assert.All(journey.Assets, a => Assert.Equal(("image/webp", Visibility.Public), (a.MediaType, a.Visibility)));
        Assert.Equal(Now, journey.UpdatedAt);
        Assert.NotEmpty(journey.LooseTopics);
    }

    [Fact]
    public void Every_topic_has_a_name_of_its_own_and_says_what_it_is()
    {
        var concepts = ExampleJourney.Read(Now).Concepts;

        Assert.Empty(concepts.GroupBy(c => c.Name.ToUpperInvariant()).Where(g => g.Count() > 1).Select(g => g.Key));
        Assert.Contains(concepts, c => c.Status == ExplorationStatus.Unexplored);
        Assert.All(concepts, c => Assert.True(c.ParentId is null || c.Why.Length > 0, $"{c.Name} doesn't say why it is there."));
        Assert.All(concepts.Where(c => c.Status == ExplorationStatus.Reading), c => Assert.NotEmpty(c.Summary));
    }

    [Fact]
    public void Its_features_are_dated_and_each_falls_in_an_era()
    {
        var file = ExampleJourney.Read(Now);
        var (journey, _) = JourneyImport.Build(JourneyImport.Read(file.ToJson()), People.Owner, Now, [], (_, _) => true);
        var events = file.Concepts.SelectMany(c => c.Events ?? []).ToList();

        Assert.NotEmpty(events);
        Assert.Equal(events.Count, journey.Concepts.Sum(c => c.Events.Count));
        Assert.Equal(file.Eras!.Count, journey.Eras.Count);
        Assert.All(events, e =>
        {
            Assert.True(DateOnly.TryParseExact(e.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _), $"{e.Name} isn't dated by a day: {e.Date}.");
            Assert.Contains(file.Eras, era => era.Date.Split('/') is [var from, var to]
                && string.CompareOrdinal(from, e.Date) <= 0 && string.CompareOrdinal(e.Date, to) <= 0);
        });
    }

    /// <summary>What isn't explored yet is written from these, and would otherwise be made up.</summary>
    [Fact]
    public void Every_topic_leads_to_documentation_that_is_there()
    {
        string root = Root();

        Assert.All(ExampleJourney.Read(Now).Concepts, c =>
        {
            Assert.NotNull(c.Pages);
            Assert.All(c.Pages, p => Assert.True(
                File.Exists(Path.Combine(root, p.Url[(p.Url.IndexOf("/blob/", StringComparison.Ordinal) + "/blob/".Length)..].Split('/', 2)[1])),
                $"{c.Name} leads to {p.Url}, which isn't in the repository."));
        });
    }

    [Fact]
    public async Task Anyone_opens_a_copy_of_their_own_with_its_pictures_and_diagrams()
    {
        await using var app = await RunningApp.StartAsync(_ => { });

        var ids = new List<string>();
        for (int n = 0; n < 2; n++)
        {
            var response = await app.Client.PostAsync("/api/journeys/example", null);
            Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
            ids.Add((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!);
        }

        Assert.NotEqual(ids[0], ids[1]);
        var assets = await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{ids[0]}/assets");
        Assert.Equal(ExampleJourney.Read(Now).Assets!.Count, assets.GetArrayLength());
        // Written as the app draws them. e2e/example.spec.ts has the server draw each.
        Assert.All(
            ExampleJourney.Read(Now).Concepts.SelectMany(c => c.Sections).SelectMany(s => s.Text.Split("```mermaid\n").Skip(1)).Select(t => t.Split("\n```")[0]),
            diagram => Assert.True(Diagrams.Supported(diagram), diagram));
    }

    private static string Root()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Lapillos.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("The tests aren't running in the repository.");
    }
}
