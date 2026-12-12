namespace Lapillos;

public enum RequestKind { Explore, TellMeMore, MoreTopics }

/// <param name="Path">Names of the Concepts leading here, starting at the root. Excludes this one.</param>
/// <param name="OnMap">Names of every other explored Concept in the Knowledge Journey.</param>
/// <param name="Offered">Related Topics this Concept already offers.</param>
/// <param name="Text">What has been written about this Concept so far. Empty when exploring.</param>
/// <param name="UseWikipedia">Write from Wikipedia's passages, and cite them.</param>
public record ConceptRequest(
    RequestKind Kind,
    string Concept,
    string[] Path,
    string[] OnMap,
    string[] Offered,
    string Text,
    bool UseWikipedia = false);

public record RelatedTopic(string Name, string Why);

/// <summary>Reads as a sentence: From, Label, To.</summary>
public record SuggestedCrossLink(string From, string Label, string To);

/// <summary>What the generator reports as it works.</summary>
public abstract record ConceptEvent;

public record TextEvent(string Chunk) : ConceptEvent;
/// <param name="Cited">The Passages the text cites, with the numbers it cites them by.</param>
public record TextCompleteEvent(WikipediaUse Wikipedia, IReadOnlyList<Passage> Cited) : ConceptEvent;
/// <param name="Subject">Null when the AI named none the app knows.</param>
public record SummaryEvent(string Text, Subject? Subject) : ConceptEvent;
public record CrossLinksEvent(IReadOnlyList<SuggestedCrossLink> Links) : ConceptEvent;
public record RelatedTopicsEvent(IReadOnlyList<RelatedTopic> Topics) : ConceptEvent;
public record DoneEvent : ConceptEvent;
