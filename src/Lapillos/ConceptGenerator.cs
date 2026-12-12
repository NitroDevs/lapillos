using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Lapillos;

/// <summary>Writes about a Concept, then works out where it leads.</summary>
public class ConceptGenerator(ILanguageModel model)
{
    private const int FirstTopics = 4;
    private const int MoreTopics = 3;
    private const int MaxCrossLinks = 2;

    private const string WritingRules = """
        You write for Lapillos, an app where one curious adult explores Concepts on a map.

        Write clear, specific, accurate prose that rewards close reading. Prefer concrete facts, mechanisms and
        examples over generalities. Say so where something is uncertain or disputed. Never invent facts.

        Format as markdown. Use bold or italics sparingly. Use a short list or a small table only where it
        explains better than prose. Do not use images, links, citations, HTML or LaTeX; write formulas in plain
        Unicode. Do not address the reader, introduce the text or sum it up at the end.
        """;

    private const string ConnectingRules = """
        You help build a map of Concepts for Lapillos, an app where one curious adult explores by branching from
        topic to topic. You are given the text the reader has just read about one Concept.

        summary: what the Concept is, in one plain sentence of at most 14 words, without repeating its name.

        relatedTopics: places to go next. Each must be a real, specific topic that stands on its own and grows out
        of this text. Make them differ from each other: mix going deeper, sideways and somewhere surprising.
        name: 1 to 4 words, in sentence case, as an encyclopedia title. why: at most 7 words on what makes it
        worth a look. Never offer a topic listed as already on the map or already offered, or a rewording of one.

        crossLinks: direct, factual relationships between this Concept and ones listed as linkable. Most
        Concepts have none. Include one only if a knowledgeable reader would find it informative; a shared
        theme is not enough. label is a verb phrase of at most 6 words, such that "subject label object" reads
        as a true sentence. other must be copied exactly from the linkable list.
        """;

    private const string ConnectionsSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["summary", "relatedTopics", "crossLinks"],
          "properties": {
            "summary": { "type": "string" },
            "relatedTopics": {
              "type": "array",
              "items": {
                "type": "object",
                "additionalProperties": false,
                "required": ["name", "why"],
                "properties": { "name": { "type": "string" }, "why": { "type": "string" } }
              }
            },
            "crossLinks": {
              "type": "array",
              "items": {
                "type": "object",
                "additionalProperties": false,
                "required": ["other", "subject", "label"],
                "properties": {
                  "other": { "type": "string" },
                  "subject": { "type": "string", "enum": ["thisConcept", "other"] },
                  "label": { "type": "string" }
                }
              }
            }
          }
        }
        """;

    private record Connections(string Summary, RelatedTopic[] RelatedTopics, ConnectionsLink[] CrossLinks);
    private record ConnectionsLink(string Other, string Subject, string Label);

    public async IAsyncEnumerable<ConceptEvent> StreamAsync(
        ConceptRequest request, [EnumeratorCancellation] CancellationToken ct)
    {
        var text = request.Text;

        if (request.Kind != RequestKind.MoreTopics)
        {
            var written = new System.Text.StringBuilder();
            await foreach (var chunk in model.StreamTextAsync(WritingRules, WritingTask(request), ct))
            {
                written.Append(chunk);
                yield return new TextEvent(chunk);
            }
            if (string.IsNullOrWhiteSpace(written.ToString()))
                throw new LanguageModelException("The AI returned no text.");
            text = written.ToString();
            yield return new TextCompleteEvent();
        }

        if (request.Kind != RequestKind.TellMeMore)
        {
            var count = request.Kind == RequestKind.Explore ? FirstTopics : MoreTopics;
            var json = await model.GetJsonAsync(ConnectingRules, ConnectingTask(request, text, count), ConnectionsSchema, ct);
            var found = JsonSerializer.Deserialize<Connections>(json, JsonSerializerOptions.Web)!;

            yield return new SummaryEvent(found.Summary);
            yield return new CrossLinksEvent(UsableLinks(request, found.CrossLinks));
            yield return new RelatedTopicsEvent(NewTopics(request, found.RelatedTopics, count));
        }

        yield return new DoneEvent();
    }

    private static string WritingTask(ConceptRequest request) => request.Kind == RequestKind.Explore
        ? $"""
           Concept: {request.Concept}
           {Route(request)}

           Explain this Concept in 2 to 4 paragraphs, about 180 to 280 words in all. Begin with what it is. Do not
           use headings. If the name is ambiguous, take the meaning that fits the route.
           """
        : $"""
           Concept: {request.Concept}
           {Route(request)}

           Already written:
           {request.Text}

           Continue with 2 more paragraphs, about 120 to 200 words, under one short level-3 heading. Add depth on
           something the text leaves out or only touches on. Do not repeat what is already there.
           """;

    private static string ConnectingTask(ConceptRequest request, string text, int count) => $"""
        Concept: {request.Concept}
        {Route(request)}

        Text:
        {text}

        Already on the map: {List(request.OnMap)}
        Already offered: {List(request.Offered)}
        Linkable: {List(Linkable(request))}

        Give exactly {count} relatedTopics and at most {MaxCrossLinks} crossLinks.
        """;

    private static string Route(ConceptRequest request) => request.Path.Length == 0
        ? "This is where the reader is starting."
        : $"Route the reader took here: {string.Join(" > ", request.Path)}";

    private static string List(IEnumerable<string> names) =>
        string.Join("; ", names) is { Length: > 0 } list ? list : "(none)";

    /// <summary>The parent is already joined to this Concept by a Connection.</summary>
    private static IEnumerable<string> Linkable(ConceptRequest request) =>
        request.OnMap.Where(name => request.Path.Length == 0 || !Same(name, request.Path[^1]));

    private static List<RelatedTopic> NewTopics(ConceptRequest request, RelatedTopic[] topics, int count)
    {
        var taken = new HashSet<string>([request.Concept, .. request.OnMap, .. request.Offered], StringComparer.OrdinalIgnoreCase);
        return [.. topics
            .Select(t => t with { Name = t.Name.Trim() })
            .Where(t => t.Name.Length > 0 && taken.Add(t.Name))
            .Take(count)];
    }

    private static List<SuggestedCrossLink> UsableLinks(ConceptRequest request, ConnectionsLink[] links) =>
        [.. links
            .Where(link => Linkable(request).Any(name => Same(name, link.Other)))
            .DistinctBy(link => link.Other, StringComparer.OrdinalIgnoreCase)
            .Take(MaxCrossLinks)
            .Select(link => link.Subject == "other"
                ? new SuggestedCrossLink(link.Other, link.Label, request.Concept)
                : new SuggestedCrossLink(request.Concept, link.Label, link.Other))];

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
