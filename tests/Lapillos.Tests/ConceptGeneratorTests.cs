using System.Runtime.CompilerServices;
using Lapillos;

namespace Lapillos.Tests;

public class ConceptGeneratorTests
{
    private static readonly ConceptRequest Explore = new(
        RequestKind.Explore, "Chlorophyll", ["Photosynthesis"], ["Photosynthesis", "Photosystem II", "Stomata"], ["Heme"], "");

    [Fact]
    public async Task Exploring_streams_the_text_before_anything_else()
    {
        var model = new FakeModel { Chunks = ["A green ", "pigment."], Json = Connections() };

        var events = await Run(model, Explore);

        Assert.Equal(
            [typeof(TextEvent), typeof(TextEvent), typeof(TextCompleteEvent), typeof(SummaryEvent),
             typeof(CrossLinksEvent), typeof(RelatedTopicsEvent), typeof(DoneEvent)],
            events.Select(e => e.GetType()));
        Assert.Contains("A green pigment.", model.JsonInput);
    }

    [Fact]
    public async Task Related_topics_exclude_known_names_and_repeats()
    {
        var model = new FakeModel
        {
            Json = Connections(topics: ["Stomata", "heme", "CHLOROPHYLL", "Carotenoid", "carotenoid", "Magnesium", "Leaf", "Algae", "Extra"]),
        };

        var topics = (await Run(model, Explore)).OfType<RelatedTopicsEvent>().Single().Topics;

        Assert.Equal(["Carotenoid", "Magnesium", "Leaf", "Algae"], topics.Select(t => t.Name));
    }

    [Fact]
    public async Task Cross_links_only_join_concepts_on_the_map_and_never_the_parent()
    {
        var model = new FakeModel
        {
            Json = Connections(links: """
                { "other": "Photosynthesis", "subject": "thisConcept", "label": "drives" },
                { "other": "Invented", "subject": "thisConcept", "label": "resembles" },
                { "other": "Photosystem II", "subject": "thisConcept", "label": "sits in" },
                { "other": "Stomata", "subject": "other", "label": "bring air to" }
                """),
        };

        var links = (await Run(model, Explore)).OfType<CrossLinksEvent>().Single().Links;

        Assert.Equal(
            [new("Chlorophyll", "sits in", "Photosystem II"), new("Stomata", "bring air to", "Chlorophyll")],
            links);
    }

    [Fact]
    public async Task Tell_me_more_only_writes()
    {
        var model = new FakeModel { Chunks = ["More."] };

        var events = await Run(model, Explore with { Kind = RequestKind.TellMeMore, Text = "Earlier text." });

        Assert.Equal([typeof(TextEvent), typeof(TextCompleteEvent), typeof(DoneEvent)], events.Select(e => e.GetType()));
        Assert.Contains("Earlier text.", model.TextInput);
    }

    [Fact]
    public async Task More_topics_uses_the_existing_text()
    {
        var model = new FakeModel { Json = Connections(topics: ["One", "Two", "Three", "Four"]) };

        var events = await Run(model, Explore with { Kind = RequestKind.MoreTopics, Text = "Earlier text." });

        Assert.Null(model.TextInput);
        Assert.Contains("Earlier text.", model.JsonInput);
        Assert.Equal(3, events.OfType<RelatedTopicsEvent>().Single().Topics.Count);
    }

    [Fact]
    public async Task Empty_text_is_a_failure() =>
        await Assert.ThrowsAsync<LanguageModelException>(() => Run(new FakeModel { Chunks = [" "] }, Explore));

    private static async Task<List<ConceptEvent>> Run(ILanguageModel model, ConceptRequest request)
    {
        var events = new List<ConceptEvent>();
        await foreach (var e in new ConceptGenerator(model).StreamAsync(request, CancellationToken.None)) events.Add(e);
        return events;
    }

    internal static string Connections(string[]? topics = null, string links = "") => $$"""
        {
          "summary": "Green.",
          "relatedTopics": [{{string.Join(",", (topics ?? ["Leaf"]).Select(t => $$"""{ "name": "{{t}}", "why": "w" }"""))}}],
          "crossLinks": [{{links}}]
        }
        """;

    internal class FakeModel : ILanguageModel
    {
        public string Name => "fake";
        /// <summary>Holds back the text until it completes.</summary>
        public Task Gate { get; init; } = Task.CompletedTask;
        public string[] Chunks { get; init; } = ["Text."];
        public string Json { get; init; } = Connections();
        public string? TextInput { get; private set; }
        public string? JsonInput { get; private set; }

        public async IAsyncEnumerable<string> StreamTextAsync(
            string instructions, string input, [EnumeratorCancellation] CancellationToken ct)
        {
            TextInput = input;
            await Gate;
            foreach (var chunk in Chunks)
            {
                await Task.Yield();
                yield return chunk;
            }
        }

        public Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, CancellationToken ct)
        {
            JsonInput = input;
            return Task.FromResult(Json);
        }
    }
}
