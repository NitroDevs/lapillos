using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using FakeModel = Lapillos.Tests.ConceptGeneratorTests.FakeModel;

namespace Lapillos.Tests;

public sealed class ConceptSearchTests : IDisposable
{
    private readonly string path = Path.Combine(Path.GetTempPath(), $"lapillos-{Guid.NewGuid()}.db");
    private readonly ServiceProvider services;

    public ConceptSearchTests()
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

    [Theory]
    [InlineData("pores", "\"pores\"*")]
    [InlineData("  C++  AND ", "\"C++\" \"AND\"*")]
    [InlineData("say \"hi\"", "\"say\" \"\"\"hi\"\"\"*")]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public void Every_word_is_quoted_and_the_last_is_a_prefix(string? typed, string? query) =>
        Assert.Equal(query, ConceptSearch.QueryOf(typed));

    [Fact]
    public async Task Results_are_concepts_with_their_journey_route_and_excerpt()
    {
        var leaf = await Leaf();

        var results = await Search("pore");

        Assert.Equal(["Guard cells", "Stomata"], results.Select(r => r.Name).Order());
        var guardCells = results.Single(r => r.Name == "Guard cells");
        Assert.Equal((leaf, "Leaf"), (guardCells.JourneyId, guardCells.JourneyName));
        Assert.Equal(["Leaf", "Stomata"], guardCells.Route);
        Assert.Equal("They open and close the \u0002pores\u0003 of the stomata.", guardCells.Excerpt);
        Assert.Matches("^c[0-9]+$", guardCells.ConceptId);
        Assert.Equal(["Leaf"], results.Single(r => r.Name == "Stomata").Route);
    }

    [Fact]
    public async Task A_match_in_the_name_ranks_above_one_in_the_text()
    {
        await Leaf();

        Assert.Equal(["Stomata", "Guard cells"], (await Search("stomata")).Select(r => r.Name));
    }

    [Fact]
    public async Task Personal_text_neither_finds_a_Concept_nor_raises_it_where_it_may_not_be_read()
    {
        foreach (string text in new[] { "Lava, lava, lava, lava, lava, lava and yet more lava, said a private note on it.", "It cools and it is grey, said a book on rock." })
        {
            var writer = Writer(text);
            var journey = await writer.StartAsync(text.StartsWith("Lava", StringComparison.Ordinal) ? "Basalt lava" : "Cooled lava", People.Owner);
            await Explore(writer, journey.Id, journey.Root.Id);
        }

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        async Task<IEnumerable<string>> FindAsync(string words, bool withPersonalText) =>
            (await ConceptSearch.FindAsync(db, People.Owner, words, withPersonalText: withPersonalText)).Select(r => r.Name);
        Assert.Equal(["Cooled lava", "Basalt lava"], await FindAsync("lava", false));

        await db.Set<Section>().Where(s => s.Text.Contains("private")).ExecuteUpdateAsync(u => u.SetProperty(s => s.Visibility, Visibility.Personal));

        Assert.Equal(["Basalt lava", "Cooled lava"], await FindAsync("lava", true));
        Assert.Equal(["Cooled lava", "Basalt lava"], await FindAsync("lava", false));
        // Public text is still found.
        Assert.Equal(["Cooled lava"], await FindAsync("grey", false));
        Assert.Equal(["Basalt lava"], await FindAsync("private", true));
        Assert.Empty(await FindAsync("private", false));
    }

    [Fact]
    public async Task A_Concept_is_found_by_another_name_and_says_which()
    {
        var model = new FakeModel { Chunks = ["Leaves hold chlorophyll."], Json = ConceptGeneratorTests.Connections(otherNames: ["Foliage", "Blade"]) };
        var writer = new JourneyWriter(
            services.GetRequiredService<IServiceScopeFactory>(), new ConceptGenerator(model, new ScriptedWikipedia()), model, NullLogger<JourneyWriter>.Instance);
        var journey = await writer.StartAsync("Leaf", People.Owner);
        await Explore(writer, journey.Id, journey.Root.Id);

        var byOtherName = Assert.Single(await Search("blade"));
        var byName = Assert.Single(await Search("leaf"));

        Assert.Equal(("Leaf", "Blade"), (byOtherName.Name, byOtherName.AlsoCalled));
        Assert.Null(byName.AlsoCalled);
        Assert.Equal(["Foliage", "Blade"], (await writer.FindAsync(journey.Id, People.Owner))!.Root.OtherNames);
    }

    [Fact]
    public async Task The_last_word_matches_while_it_is_being_typed()
    {
        await Leaf();

        Assert.Equal("Leaf", Assert.Single(await Search("leaf chloro")).Name);
    }

    [Fact]
    public async Task Related_topics_that_were_never_explored_are_not_found()
    {
        var writer = Writer("Stomata dot every leaf.", "Stomata");
        var journey = await writer.StartAsync("Leaf", People.Owner);
        await Explore(writer, journey.Id, journey.Root.Id);

        Assert.Equal("Leaf", Assert.Single(await Search("stomata")).Name);
    }

    [Fact]
    public async Task Symbols_in_names_like_cpp_are_part_of_the_word()
    {
        var writer = Writer("C++ adds templates to C.");
        var cpp = await writer.StartAsync("C++", People.Owner);
        await Explore(writer, cpp.Id, cpp.Root.Id);
        var cobol = Writer("Cobol came first.");
        var other = await cobol.StartAsync("Cobol", People.Owner);
        await Explore(cobol, other.Id, other.Root.Id);

        Assert.Equal("C++", Assert.Single(await Search("c++")).Name);
        Assert.Empty(await Search("AND OR NOT"));
    }

    [Fact]
    public async Task More_text_is_found_once_it_is_written()
    {
        var writer = Writer("Leaves hold chlorophyll.");
        var journey = await writer.StartAsync("Leaf", People.Owner);
        await Explore(writer, journey.Id, journey.Root.Id);
        Assert.Empty(await Search("autumn"));

        var more = Writer("In autumn the green fades.");
        await Finish(await more.AskAsync(journey.Id, People.Owner, journey.Root.Id, RequestKind.TellMeMore));

        Assert.Equal("Leaf", Assert.Single(await Search("autumn")).Name);
        Assert.Equal("Leaf", Assert.Single(await Search("chlorophyll")).Name);
    }

    [Fact]
    public async Task A_deleted_journey_leaves_search()
    {
        var leaf = await Leaf();

        await Writer("").DeleteAsync(leaf, People.Owner);

        Assert.Empty(await Search("leaf"));
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        Assert.Equal(0, await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS Value FROM ConceptSearch").SingleAsync());
    }

    [Fact]
    public async Task Someone_elses_journeys_are_not_searched()
    {
        await Leaf();

        await using var scope = services.CreateAsyncScope();
        Assert.Empty(await ConceptSearch.FindAsync(scope.ServiceProvider.GetRequiredService<LapillosDb>(), Guid.NewGuid(), "leaf"));
    }

    /// <summary>Leaf, then Stomata, then Guard cells, each explored.</summary>
    private async Task<Guid> Leaf()
    {
        var writer = Writer("Leaves hold chlorophyll.", "Stomata");
        var journey = await writer.StartAsync("Leaf", People.Owner);
        await Explore(writer, journey.Id, journey.Root.Id);
        int stomata = await Explore(Writer("Pores that let air into a leaf.", "Guard cells"), journey.Id, await ChildOf(journey.Root.Id));
        await Explore(Writer("They open and close the pores of the stomata."), journey.Id, await ChildOf(stomata));
        return journey.Id;

        async Task<int> ChildOf(int parentId)
        {
            var saved = (await writer.FindAsync(journey.Id, People.Owner))!;
            return saved.ChildrenOf(saved.Concepts.Single(c => c.Id == parentId)).Single().Id;
        }
    }

    private static async Task<int> Explore(JourneyWriter writer, Guid journeyId, int conceptId)
    {
        await Finish(await writer.AskAsync(journeyId, People.Owner, conceptId, RequestKind.Explore));
        return conceptId;
    }

    private async Task<List<SearchResult>> Search(string text)
    {
        await using var scope = services.CreateAsyncScope();
        return await ConceptSearch.FindAsync(scope.ServiceProvider.GetRequiredService<LapillosDb>(), People.Owner, text);
    }

    private JourneyWriter Writer(string text, params string[] topics)
    {
        var model = new FakeModel { Chunks = [text], Json = ConceptGeneratorTests.Connections(topics: topics) };
        return new(services.GetRequiredService<IServiceScopeFactory>(), new ConceptGenerator(model, new ScriptedWikipedia()), model, NullLogger<JourneyWriter>.Instance);
    }

    private static async Task Finish(JourneyWriter.Answer answer)
    {
        await foreach (var _ in answer.Events!.ReadAllAsync())
        {
            // Read to the end, when the writing has finished.
        }
    }
}
