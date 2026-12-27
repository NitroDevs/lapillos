using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using FakeModel = Lapillos.Tests.ConceptGeneratorTests.FakeModel;

namespace Lapillos.Tests;

public sealed class JourneyExportTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 12, 18, 30, 0, DateTimeKind.Utc);

    private readonly string path = Path.Combine(Path.GetTempPath(), $"lapillos-{Guid.NewGuid()}.db");
    private readonly ServiceProvider services;

    public JourneyExportTests()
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
    public async Task An_export_holds_every_Concept_Section_Passage_and_Cross_link()
    {
        var writer = Writer(new()
        {
            Chunks = ["Green.[2]", " Wet.[9]"],
            Json = ConceptGeneratorTests.Connections(topics: ["Stomata", "Chlorophyll"]),
        });
        var other = await writer.StartAsync("Rivers", People.Owner);
        await Ask(writer, other.Id, other.Root.Id, RequestKind.Explore);
        var journey = await writer.StartAsync("Leaf", People.Owner, [WikipediaSource.Id]);
        int leaf = journey.Root.Id;
        await Ask(writer, journey.Id, leaf, RequestKind.Explore);
        await Ask(writer, journey.Id, leaf, RequestKind.TellMeMore);
        int[] leafChildren = await Children(journey.Id, leaf);
        var (stomata, chlorophyll) = (leafChildren[0], leafChildren[1]);
        await Ask(writer, journey.Id, chlorophyll, RequestKind.Explore);
        await Ask(writer, journey.Id, stomata, RequestKind.Explore);
        // Stomata is on the map by now, so exploring Chlorophyll's own "Stomata" adds a Cross-link instead.
        int laterStomata = (await Children(journey.Id, chlorophyll))[0];
        await Ask(writer, journey.Id, laterStomata, RequestKind.Explore);
        Assert.True(await writer.OpenAsync(journey.Id, People.Owner, chlorophyll));

        var export = (await Export(journey.Id, People.Owner))!;

        Assert.Equal(("lapillos-journey", DataVersion.Current, Now), (export.Format, export.Version, export.ExportedAt));
        var saved = (await writer.FindAsync(journey.Id, People.Owner))!;
        Assert.Equal(
            new JourneyExport.JourneyPart(journey.Id, "Leaf", saved.StartedAt, saved.UpdatedAt, null, true, $"c{chlorophyll}", false),
            export.Journey with { Sources = null });
        Assert.Equal([WikipediaSource.Id], export.Journey.Sources!);

        // Every Concept, parents first, with the Related Topics nobody explored yet.
        Assert.Equal(saved.Concepts.Select(c => (View.Id(c), c.Name)), export.Concepts.Select(c => (c.Id, c.Name)));
        var root = export.Concepts[0];
        Assert.Null(root.ParentId);
        Assert.All(export.Concepts.Skip(1), c => Assert.Contains(export.Concepts.TakeWhile(p => p != c), p => p.Id == c.ParentId));
        Assert.Equal(
            [ExplorationStatus.Reading, ExplorationStatus.Reading, ExplorationStatus.Reading],
            export.Concepts.Where(c => c.Sections.Count > 0).Select(c => c.Status));
        Assert.All(export.Concepts.Where(c => c.Sections.Count == 0), c =>
        {
            Assert.Equal(ExplorationStatus.Unexplored, c.Status);
            Assert.Null(c.ExploredAt);
            Assert.Equal("w", c.Why);
        });
        Assert.Equal("Green.", root.Summary);
        Assert.NotNull(root.ExploredAt);
        Assert.NotNull(export.Concepts.Single(c => c.Id == $"c{chlorophyll}").OpenedAt);

        // All the text, in order, with what each Section cited.
        Assert.Equal([0, 1], root.Sections.Select(s => s.Position));
        var first = root.Sections[0];
        Assert.Equal(("Green.[2] Wet.", "fake", SourceUse.Cited), (first.Text, first.Model, first.Wikipedia));
        var passage = Assert.Single(first.Passages);
        Assert.Equal(
            (2, "Leaf", "History", "A second scripted passage, as if from the History section of the article on Leaf.", "1"),
            (passage.Number, passage.Title, passage.Heading, passage.Text, passage.Locator));
        Assert.Equal(
            ("https://en.wikipedia.org/wiki/Leaf", "https://en.wikipedia.org/w/index.php?oldid=1", "CC BY-SA 4.0"),
            (passage.ArticleUrl, passage.RevisionUrl, passage.Licence));
        Assert.Equal((WikipediaSource.Id, null, null), (passage.Source, passage.ItemKey, passage.Handle));
        Assert.Equal("https://en.wikipedia.org/w/index.php?oldid=1", passage.Link);
        Assert.Equal(SourceUse.Off, first.Zotero);
        Assert.NotEqual(default, passage.RetrievedAt);

        var link = Assert.Single(export.CrossLinks);
        Assert.Equal(
            (View.Of(saved.CrossLinks.Single()).Id, $"c{chlorophyll}", $"c{stomata}", "also leads to", "Chlorophyll also leads to Stomata"),
            (link.Id, link.From, link.To, link.Label, link.Reads));
        Assert.NotEqual(default, link.CreatedAt);
        Assert.Equal($"c{chlorophyll}", Assert.Single(export.Visits).ConceptId);
        Assert.Equal([ConceptOrigin.Start, ConceptOrigin.Suggested], export.Concepts.Select(c => c.Origin).Distinct());
    }

    [Fact]
    public async Task A_journey_just_started_exports_its_one_Concept()
    {
        var journey = await Writer(new()).StartAsync("Basalt", People.Owner);

        var export = (await Export(journey.Id, People.Owner))!;

        var concept = Assert.Single(export.Concepts);
        Assert.Equal(("Basalt", ExplorationStatus.Unexplored, false), (concept.Name, concept.Status, export.Journey.UseWikipedia));
        Assert.Empty(concept.Sections);
        Assert.Empty(export.CrossLinks);
        Assert.Null(export.Journey.LastReadConceptId);
    }

    [Fact]
    public async Task Someone_elses_journey_or_none_at_all_exports_nothing()
    {
        var journey = await Writer(new()).StartAsync("Basalt", People.Owner);

        Assert.Null(await Export(journey.Id, Guid.NewGuid()));
        Assert.Null(await Export(Guid.NewGuid(), People.Owner));
    }

    [Fact]
    public async Task The_file_is_indented_JSON_with_names_people_can_read()
    {
        var writer = Writer(new() { Chunks = ["Green.[1]"] });
        var journey = await writer.StartAsync("Leaf", People.Owner, [WikipediaSource.Id]);
        await Ask(writer, journey.Id, journey.Root.Id, RequestKind.Explore);

        byte[] json = (await Export(journey.Id, People.Owner))!.ToJson();

        string text = System.Text.Encoding.UTF8.GetString(json);
        Assert.Contains("\n  \"format\": \"lapillos-journey\"", text);
        using var file = JsonDocument.Parse(json);
        var top = file.RootElement;
        Assert.Equal(["format", "version", "exportedAt", "journey", "concepts", "crossLinks", "visits", "looseTopics", "bridges", "assets"], top.EnumerateObject().Select(p => p.Name));
        Assert.Equal("Leaf", top.GetProperty("journey").GetProperty("name").GetString());
        var concept = top.GetProperty("concepts")[0];
        Assert.Equal("Reading", concept.GetProperty("status").GetString());
        var section = concept.GetProperty("sections")[0];
        Assert.Equal("Cited", section.GetProperty("wikipedia").GetString());
        Assert.Equal("Leaf", section.GetProperty("passages")[0].GetProperty("title").GetString());
        Assert.Equal("2026-12-12T18:30:00Z", top.GetProperty("exportedAt").GetString());
    }

    [Fact]
    public async Task Names_keep_their_characters_in_the_file()
    {
        var journey = await Writer(new()).StartAsync("Rock & roll's čas", People.Owner);

        string text = System.Text.Encoding.UTF8.GetString((await Export(journey.Id, People.Owner))!.ToJson());

        Assert.Contains("\"name\": \"Rock & roll's čas\"", text);
    }

    [Theory]
    [InlineData("Black holes", "lapillos-black-holes-2026-12-12.json")]
    [InlineData("C++ / Rust: a comparison!", "lapillos-c-rust-a-comparison-2026-12-12.json")]
    [InlineData("Čeština", "lapillos-čeština-2026-12-12.json")]
    [InlineData("  ?!  ", "lapillos-journey-2026-12-12.json")]
    public void The_file_is_named_after_the_journey_and_the_day(string name, string expected) =>
        Assert.Equal(expected, JourneyExport.FileName(name, Now));

    [Fact]
    public async Task Queries_read_together_dont_see_what_is_saved_between_them()
    {
        var writer = Writer(new());
        await writer.StartAsync("Leaf", People.Owner);
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();

        var (before, after) = await db.ReadTogetherAsync(
            async () =>
            {
                int first = await db.Journeys.CountAsync();
                await writer.StartAsync("Rivers", People.Owner);
                return (first, await db.Journeys.CountAsync());
            }, default);

        Assert.Equal((1, 1), (before, after));
        Assert.Equal(2, await db.Journeys.CountAsync());
    }

    [Fact]
    public void A_long_name_is_shortened()
    {
        string fileName = JourneyExport.FileName(string.Join(' ', Enumerable.Repeat("word", 40)), Now);

        Assert.StartsWith("lapillos-word-word-", fileName);
        Assert.EndsWith("word-2026-12-12.json", fileName);
        Assert.True(fileName.Length <= "lapillos-".Length + 60 + "-2026-12-12.json".Length);
    }

    private JourneyWriter Writer(FakeModel model) => new(
        services.GetRequiredService<IServiceScopeFactory>(), new ConceptGenerator(model, new ScriptedWikipedia()), model,
        NullLogger<JourneyWriter>.Instance);

    private async Task<JourneyExport?> Export(Guid journeyId, Guid ownerId)
    {
        await using var scope = services.CreateAsyncScope();
        return await JourneyExport.FindAsync(scope.ServiceProvider.GetRequiredService<LapillosDb>(), journeyId, ownerId, Now);
    }

    private static async Task Ask(JourneyWriter writer, Guid journeyId, int conceptId, RequestKind kind)
    {
        var answer = await writer.AskAsync(journeyId, People.Owner, conceptId, kind);
        await foreach (var _ in answer.Events!.ReadAllAsync())
        {
            // Read to the end, when the writing has finished.
        }
    }

    /// <summary>The ids of a Concept's children, in the order they were added.</summary>
    private async Task<int[]> Children(Guid journeyId, int parentId)
    {
        var saved = (await Writer(new()).FindAsync(journeyId, People.Owner))!;
        return [.. saved.ChildrenOf(saved.Concepts.Single(c => c.Id == parentId)).Select(c => c.Id)];
    }
}
