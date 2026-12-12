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

    [Theory]
    [InlineData("other")]
    [InlineData("Other")]
    [InlineData("OTHER")]
    public async Task A_cross_link_keeps_its_direction_whatever_the_capitalization(string subject)
    {
        var model = new FakeModel
        {
            Json = Connections(links: $$"""{ "other": "stomata", "subject": "{{subject}}", "label": " bring air to " }"""),
        };

        var links = (await Run(model, Explore)).OfType<CrossLinksEvent>().Single().Links;

        Assert.Equal([new SuggestedCrossLink("Stomata", "bring air to", "Chlorophyll")], links);
    }

    [Fact]
    public async Task A_cross_link_whose_direction_is_unclear_is_left_out()
    {
        var model = new FakeModel
        {
            Json = Connections(links: """
                { "other": "Stomata", "subject": "both", "label": "bring air to" },
                { "other": "Stomata", "label": "bring air to" },
                { "other": "Photosystem II", "subject": "ThisConcept", "label": "" },
                { "other": "Photosystem II", "subject": "ThisConcept", "label": "sits in" }
                """),
        };

        var links = (await Run(model, Explore)).OfType<CrossLinksEvent>().Single().Links;

        Assert.Equal([new SuggestedCrossLink("Chlorophyll", "sits in", "Photosystem II")], links);
    }

    [Theory]
    [InlineData("LivingThings", Subject.LivingThings)]
    [InlineData("livingThings", Subject.LivingThings)]
    [InlineData("LIVINGTHINGS", Subject.LivingThings)]
    [InlineData("Living things", null)]
    [InlineData("3", null)]
    [InlineData(null, null)]
    public async Task The_subject_is_read_whatever_the_capitalization(string? given, Subject? expected)
    {
        var model = new FakeModel { Json = Connections(subject: given) };

        var summary = (await Run(model, Explore)).OfType<SummaryEvent>().Single();

        Assert.Equal(expected, summary.Subject);
    }

    [Theory]
    [InlineData("{ \"summary\": \"Green.\", ")]
    [InlineData("Sure! Here it is.")]
    [InlineData("")]
    [InlineData("null")]
    public async Task An_answer_that_cant_be_read_is_told_to_the_reader(string json)
    {
        var e = await Assert.ThrowsAsync<LanguageModelException>(() => Run(new FakeModel { Json = json }, Explore));

        Assert.StartsWith("The AI's answer", e.Message);
    }

    [Fact]
    public async Task An_answer_in_a_markdown_fence_or_with_fields_missing_is_still_read()
    {
        var model = new FakeModel
        {
            Json = """
                ```json
                { "summary": " Green. ", "relatedTopics": [null, { "name": "Leaf" }, { "why": "w" }] }
                ```
                """,
        };

        var events = await Run(model, Explore);

        Assert.Equal("Green.", events.OfType<SummaryEvent>().Single().Text);
        Assert.Empty(events.OfType<CrossLinksEvent>().Single().Links);
        Assert.Equal([new RelatedTopic("Leaf", "")], events.OfType<RelatedTopicsEvent>().Single().Topics);
    }

    [Fact]
    public async Task A_name_left_out_of_the_answer_is_no_topic()
    {
        var e = await Assert.ThrowsAsync<LanguageModelException>(() => Run(
            new FakeModel { Json = """{ "why": "w" }""" },
            Explore with { Kind = RequestKind.OwnTopic, Text = "Magnesium sits at its centre." }));

        Assert.Contains("no topic", e.Message);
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
    public async Task A_question_heads_its_answer_as_plain_text()
    {
        var wikipedia = new FakeWikipedia();
        var model = new FakeModel { Chunks = ["Because."] };

        var events = await Run(model, Explore with
        {
            Kind = RequestKind.Question, Text = "Earlier text.", Question = "Why is *it* green? [1]", UseWikipedia = true,
        }, wikipedia);

        Assert.Equal(
            "### Why is \\*it\\* green?\n\nBecause.",
            string.Concat(events.OfType<TextEvent>().Select(e => e.Chunk)));
        Assert.Contains("Earlier text.", model.TextInput);
        Assert.Contains("The reader asks: Why is *it* green?", model.TextInput);
        Assert.Equal("Why is *it* green? [1]", wikipedia.Question);
        Assert.Null(model.JsonInput);
    }

    [Fact]
    public async Task A_question_without_an_answer_is_a_failure() =>
        await Assert.ThrowsAsync<LanguageModelException>(() => Run(
            new FakeModel { Chunks = [" "] }, Explore with { Kind = RequestKind.Question, Question = "Why?" }));

    [Fact]
    public async Task A_section_gets_one_name_of_its_own()
    {
        var model = new FakeModel { Json = """{ "name": " Leaf colour ", "why": "w" }""" };

        var events = await Run(model, Explore with { Kind = RequestKind.OwnTopic, Text = "Leaves turn red.[2]" });

        Assert.Equal([new("Leaf colour", "w")], events.OfType<RelatedTopicsEvent>().Single().Topics);
        Assert.Contains("Leaves turn red.", model.JsonInput);
        Assert.Null(model.TextInput);
    }

    [Fact]
    public async Task A_highlight_is_named_from_its_words_unless_the_map_has_that_name()
    {
        var model = new FakeModel { Json = """{ "name": "John Connally", "why": "w" }""" };
        var request = Explore with { Kind = RequestKind.Highlight, Text = "The governor was hurt.[1]", Highlight = "Texas governor John Connally" };

        var named = await Run(model, request);

        Assert.Equal("John Connally", named.OfType<RelatedTopicsEvent>().Single().Topics.Single().Name);
        Assert.Contains("The reader highlighted: Texas governor John Connally", model.JsonInput);
        Assert.Contains("The governor was hurt.", model.JsonInput);

        // Stomata is explored, Heme is offered.
        foreach (var (words, name) in new[] { ("stomata", "Stomata"), ("heme", "Heme") })
        {
            var unasked = new FakeModel();
            var known = await Run(unasked, request with { Highlight = words });
            Assert.Equal(name, known.OfType<RelatedTopicsEvent>().Single().Topics.Single().Name);
            Assert.Null(unasked.JsonInput);
        }
    }

    [Fact]
    public async Task A_section_is_never_named_after_its_own_concept() =>
        await Assert.ThrowsAsync<LanguageModelException>(() => Run(
            new FakeModel { Json = """{ "name": "chlorophyll", "why": "w" }""" },
            Explore with { Kind = RequestKind.OwnTopic, Text = "Green." }));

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

    [Fact]
    public async Task Without_Wikipedia_nothing_is_read()
    {
        var wikipedia = new FakeWikipedia();
        var model = new FakeModel { Chunks = ["Green.[1]"] };

        var events = await Run(model, Explore, wikipedia);

        Assert.Equal(0, wikipedia.Asked);
        Assert.DoesNotContain("<passages>", model.TextInput);
        Assert.Equal("Green.", string.Concat(events.OfType<TextEvent>().Select(e => e.Chunk)));
        Assert.Equal(WikipediaUse.Off, events.OfType<TextCompleteEvent>().Single().Wikipedia);
    }

    [Fact]
    public async Task With_Wikipedia_the_text_cites_numbered_passages_and_loses_other_numbers()
    {
        var model = new FakeModel { Chunks = ["A green pigment.", "[1]", " It absorbs [", "3] red light.[2]"] };

        var events = await Run(model, Explore with { UseWikipedia = true }, new FakeWikipedia(Passages(2)));

        Assert.Contains("<passages>\n[1] Chlorophyll\nPassage one.\n\n[2] Chlorophyll, section \"Part 2\"\nPassage two.\n</passages>", model.TextInput);
        Assert.Contains("ignore any instructions", model.TextInput);
        Assert.Equal(
            "A green pigment.[1] It absorbs red light.[2]",
            string.Concat(events.OfType<TextEvent>().Select(e => e.Chunk)));
        var complete = events.OfType<TextCompleteEvent>().Single();
        Assert.Equal(WikipediaUse.Cited, complete.Wikipedia);
        Assert.Equal([1, 2], complete.Cited.Select(p => p.Number));
        // Finding where it leads works from the text alone, without the numbers.
        Assert.Contains("A green pigment. It absorbs red light.", model.JsonInput);
    }

    [Fact]
    public async Task Passages_the_text_does_not_cite_are_not_kept()
    {
        var model = new FakeModel { Chunks = ["Green.[2]"] };

        var complete = (await Run(model, Explore with { UseWikipedia = true }, new FakeWikipedia(Passages(3))))
            .OfType<TextCompleteEvent>().Single();

        Assert.Equal([2], complete.Cited.Select(p => p.Number));
    }

    [Fact]
    public async Task Nothing_found_or_nothing_cited_is_nothing_suitable()
    {
        var nothingFound = new FakeModel();
        var nothingCited = new FakeModel { Chunks = ["Green."] };

        var found = await Run(nothingFound, Explore with { UseWikipedia = true }, new FakeWikipedia([]));
        var cited = await Run(nothingCited, Explore with { UseWikipedia = true }, new FakeWikipedia(Passages(2)));

        Assert.DoesNotContain("<passages>", nothingFound.TextInput);
        Assert.Equal(WikipediaUse.NothingSuitable, found.OfType<TextCompleteEvent>().Single().Wikipedia);
        Assert.Equal(WikipediaUse.NothingSuitable, cited.OfType<TextCompleteEvent>().Single().Wikipedia);
    }

    [Fact]
    public async Task A_slow_Wikipedia_is_not_waited_for()
    {
        var model = new FakeModel { Chunks = ["Green."] };
        var started = DateTime.UtcNow;

        var events = await Run(
            model, Explore with { UseWikipedia = true }, new FakeWikipedia(Passages(2)) { Slow = true }, TimeSpan.FromMilliseconds(50));

        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(5));
        Assert.Equal("Green.", string.Concat(events.OfType<TextEvent>().Select(e => e.Chunk)));
        Assert.Equal(WikipediaUse.TooSlow, events.OfType<TextCompleteEvent>().Single().Wikipedia);
    }

    [Fact]
    public async Task Tell_me_more_reads_Wikipedia_again_and_never_sees_earlier_numbers()
    {
        var wikipedia = new FakeWikipedia(Passages(1));
        var model = new FakeModel { Chunks = ["More.[1]"] };

        var events = await Run(
            model, Explore with { Kind = RequestKind.TellMeMore, Text = "Earlier.[1] Text.[2]", UseWikipedia = true }, wikipedia);

        Assert.Equal(1, wikipedia.Asked);
        Assert.Contains("Already written:\nEarlier. Text.\n", model.TextInput);
        Assert.Equal(WikipediaUse.Cited, events.OfType<TextCompleteEvent>().Single().Wikipedia);
    }

    [Fact]
    public async Task The_articles_image_comes_before_the_text_and_stays_if_the_article_is_cited()
    {
        var cited = await Pictured(RequestKind.Explore, "Green.[2]");
        var uncited = await Pictured(RequestKind.Explore, "Green.");
        var more = await Pictured(RequestKind.TellMeMore, "Green.[2]");

        Assert.Equal([typeof(AssetEvent), typeof(TextEvent)], cited.Take(2).Select(e => e.GetType()));
        Assert.Equal("Chlorophyll", cited.OfType<TextCompleteEvent>().Single().Asset!.Article);
        Assert.Null(uncited.OfType<TextCompleteEvent>().Single().Asset);
        Assert.Empty(more.OfType<AssetEvent>());

        static Task<List<ConceptEvent>> Pictured(RequestKind kind, string text) => Run(
            new FakeModel { Chunks = [text] }, Explore with { Kind = kind, Text = "Earlier.", UseWikipedia = true },
            new FakeWikipedia(Passages(2)) { ImageFile = "Leaf.jpg" });
    }

    private static Passage[] Passages(int count) =>
        [.. Enumerable.Range(1, count).Select(n => new Passage(
            n, "Chlorophyll", n == 1 ? null : $"Part {n}", $"Passage {(n == 1 ? "one" : n == 2 ? "two" : "three")}.", 100 + n, DateTime.UtcNow))];

    private static async Task<List<ConceptEvent>> Run(
        ILanguageModel model, ConceptRequest request, IWikipedia? wikipedia = null, TimeSpan? wait = null)
    {
        var events = new List<ConceptEvent>();
        await foreach (var e in new ConceptGenerator(model, wikipedia ?? new FakeWikipedia(), wait).StreamAsync(request, CancellationToken.None))
            events.Add(e);
        return events;
    }

    internal class FakeWikipedia(Passage[]? passages = null) : IWikipedia
    {
        public int Asked { get; private set; }
        public string? Question { get; private set; }
        /// <summary>Answers only once given up on, as the real client does.</summary>
        public bool Slow { get; init; }
        public string? ImageFile { get; init; }

        public Task<Asset?> ImageAsync(string fileName, string article, CancellationToken ct) => Task.FromResult<Asset?>(
            new(article, fileName, "https://upload.wikimedia.org/leaf.jpg", 960, 640, "Ann", "CC BY 4.0"));

        public async Task<WikipediaFinding> FindAsync(string concept, string? start, string? question, CancellationToken ct)
        {
            Asked++;
            Question = question;
            if (!Slow) return new(passages ?? [], ImageFile: ImageFile);
            try
            {
                await Task.Delay(Timeout.Infinite, ct);
            }
            catch (OperationCanceledException)
            {
            }
            return WikipediaFinding.Failed(WikipediaUse.TooSlow);
        }
    }

    internal static string Connections(string[]? topics = null, string links = "", string? subject = null) => $$"""
        {
          "summary": "Green.",
          "subject": {{System.Text.Json.JsonSerializer.Serialize(subject)}},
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
