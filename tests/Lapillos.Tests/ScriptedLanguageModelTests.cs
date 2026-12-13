namespace Lapillos.Tests;

public class ScriptedLanguageModelTests
{
    [Fact]
    public async Task Explores_any_Concept_by_name()
    {
        var request = new ConceptRequest(RequestKind.Explore, "Volcano", [], ["Volcano"], [], "");

        var events = await Run(request);

        Assert.StartsWith("Volcano is explained", string.Concat(events.OfType<TextEvent>().Select(e => e.Chunk)));
        Assert.Equal("A scripted summary of Volcano.", events.OfType<SummaryEvent>().Single().Text);
        Assert.Equal(["Obsidian", "Pumice", "Tephra", "Scoria"],
            events.OfType<RelatedTopicsEvent>().Single().Topics.Select(t => t.Name));
    }

    [Fact]
    public async Task Never_offers_a_Related_Topic_twice()
    {
        var request = new ConceptRequest(
            RequestKind.MoreTopics, "Obsidian", ["Volcano"], ["Volcano", "Obsidian"], ["Pumice", "Tephra", "Scoria"],
            "Earlier text.");

        var topics = (await Run(request)).OfType<RelatedTopicsEvent>().Single().Topics;

        Assert.Equal(["Caldera", "Fumarole", "Basalt"], topics.Select(t => t.Name));
    }

    [Theory]
    [InlineData("molten rock", "molten rock")]
    [InlineData("A whole paragraph of highlighted text, far longer than any name that fits on the map.", "Ignimbrite")]
    public async Task Highlighted_words_are_named_as_the_map_can_take_them(string words, string name)
    {
        var request = new ConceptRequest(
            RequestKind.Highlight, "Volcano", [], ["Volcano"], [], "Earlier text.", Highlight: words);

        var topic = (await Run(request)).OfType<RelatedTopicsEvent>().Single().Topics.Single();

        Assert.Equal(name, topic.Name);
    }

    [Fact]
    public async Task Tell_me_more_adds_a_Section()
    {
        var request = new ConceptRequest(RequestKind.TellMeMore, "Volcano", [], ["Volcano"], [], "Earlier text.");

        string text = string.Concat((await Run(request)).OfType<TextEvent>().Select(e => e.Chunk));

        Assert.Contains("### More about Volcano", text);
    }

    [Fact]
    public async Task With_Wikipedia_it_cites_the_first_passage_and_loses_a_made_up_number()
    {
        var request = new ConceptRequest(RequestKind.Explore, "Volcano", [], [], [], "", Sources: [WikipediaSource.Id]);

        var events = await Run(request);

        string text = string.Concat(events.OfType<TextEvent>().Select(e => e.Chunk));
        Assert.Contains("drawn from Wikipedia.[1] This one cites a passage that was never given.", text);
        Assert.DoesNotContain("[99]", text);
        var complete = events.OfType<TextCompleteEvent>().Single();
        Assert.Equal(SourceUse.Cited, complete.Wikipedia);
        Assert.Equal([1], complete.Cited.Select(p => p.Number));
    }

    [Fact]
    public async Task A_Concept_named_out_of_quota_fails_as_a_provider_out_of_quota_would()
    {
        var request = new ConceptRequest(RequestKind.Explore, "Out of quota", [], [], [], "");

        var failed = await Assert.ThrowsAsync<LanguageModelException>(() => Run(request));

        Assert.Equal(ModelProblem.OutOfQuota, failed.Problem);
        Assert.Equal("Scripted", failed.Provider);
    }

    [Fact]
    public async Task The_spare_writes_it_so_that_switching_can_be_tried()
    {
        var request = new ConceptRequest(RequestKind.Explore, "Out of quota", [], [], [], "");

        var events = await Run(request, new ScriptedLanguageModel("Scripted spare"));

        Assert.StartsWith("Out of quota is explained", string.Concat(events.OfType<TextEvent>().Select(e => e.Chunk)));
    }

    private static async Task<List<ConceptEvent>> Run(ConceptRequest request, ScriptedLanguageModel? model = null)
    {
        var events = new List<ConceptEvent>();
        await foreach (var e in new ConceptGenerator(model ?? new ScriptedLanguageModel(), new ScriptedWikipedia()).StreamAsync(request, CancellationToken.None))
        {
            events.Add(e);
        }

        return events;
    }
}
