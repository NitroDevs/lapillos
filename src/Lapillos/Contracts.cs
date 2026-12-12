using System.Text.Json.Serialization;

namespace Lapillos;

public enum RequestKind { Explore, TellMeMore, MoreTopics }

/// <param name="Path">Names of the Concepts leading here, starting at the root. Excludes this one.</param>
/// <param name="OnMap">Names of every other explored Concept in the Knowledge Journey.</param>
/// <param name="Offered">Related Topics this Concept already offers.</param>
/// <param name="Text">What has been written about this Concept so far. Empty when exploring.</param>
public record ConceptRequest(
    RequestKind Kind,
    string Concept,
    string[] Path,
    string[] OnMap,
    string[] Offered,
    string Text);

public record RelatedTopic(string Name, string Why);

/// <summary>Reads as a sentence: From, Label, To.</summary>
public record SuggestedCrossLink(string From, string Label, string To);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(TextEvent), "text")]
[JsonDerivedType(typeof(TextCompleteEvent), "textComplete")]
[JsonDerivedType(typeof(SummaryEvent), "summary")]
[JsonDerivedType(typeof(CrossLinksEvent), "crossLinks")]
[JsonDerivedType(typeof(RelatedTopicsEvent), "relatedTopics")]
[JsonDerivedType(typeof(DoneEvent), "done")]
[JsonDerivedType(typeof(ErrorEvent), "error")]
public abstract record ConceptEvent;

public record TextEvent(string Chunk) : ConceptEvent;
public record TextCompleteEvent : ConceptEvent;
public record SummaryEvent(string Text) : ConceptEvent;
public record CrossLinksEvent(IReadOnlyList<SuggestedCrossLink> Links) : ConceptEvent;
public record RelatedTopicsEvent(IReadOnlyList<RelatedTopic> Topics) : ConceptEvent;
/// <summary>Always last when nothing failed, so the client can tell a finished stream from a dropped one.</summary>
public record DoneEvent : ConceptEvent;
public record ErrorEvent(string Message) : ConceptEvent;
