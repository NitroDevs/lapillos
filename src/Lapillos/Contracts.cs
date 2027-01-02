using System.Text.Json.Serialization;

namespace Lapillos;

public enum RequestKind
{
    Explore, TellMeMore, MoreTopics,
    /// <summary>Answers the reader's own question, as a Section.</summary>
    Question,
    /// <summary>Finds the one Related Topic that a Section would be on its own.</summary>
    OwnTopic,
    /// <summary>Finds the one Related Topic that words the reader highlighted stand for.</summary>
    Highlight,
    /// <summary>Writes one Section of a Concept afresh, from its earlier version, with the model and Sources used now.</summary>
    Refresh,
    /// <summary>Names the starting Concept from the reader's Picture.</summary>
    Picture,
    /// <summary>Replies to what a Person says in their own Chat, at a Concept or about the whole journey.</summary>
    Chat,
    /// <summary>
    /// Names what words selected in a Chat's reply stand for: a topic for the map, or the Start of a journey of their own.
    /// </summary>
    ChatTopic,
    /// <summary>Plans a Bridge from an explored Concept to a Loose topic. Counted at the Concept it starts from.</summary>
    Bridge,
    /// <summary>
    /// Adds a Section on how a Concept bears on those that merging another into it joined it to.
    /// </summary>
    TieTogether,
    /// <summary>Looks across a whole planned journey for relationships, once its Concepts are written.</summary>
    Relationships,
    /// <summary>Finds the Events and Eras of a journey's Timeline in its text.</summary>
    Dates,
}

/// <param name="Path">Names of the Concepts leading here, starting at the root. Excludes this one.</param>
/// <param name="OnMap">Names of every other explored Concept in the Knowledge Journey.</param>
/// <param name="Offered">Related Topics this Concept already offers.</param>
/// <param name="Text">
/// What has been written about this Concept so far. Empty when exploring. For <see cref="RequestKind.OwnTopic"/>, only
/// the Section in question.
/// </param>
/// <param name="Sources">The ids of the Sources to write from and cite, in the order their Passages are numbered.</param>
/// <param name="Question">What the reader asks, when they ask something.</param>
/// <param name="Highlight">The words the reader highlighted, when they did.</param>
/// <param name="Earlier">
/// For <see cref="RequestKind.Refresh"/>, the Section being written afresh, as it was. <see cref="Text"/> is then what has
/// been written afresh before it, empty for the first Section.
/// </param>
/// <param name="Anchor">The item of an explorable Source the Concept is tied to, if it is.</param>
/// <param name="Scope">The tie of the Concept, or of its nearest tied ancestor, so that the Source keeps to that part of it.</param>
/// <param name="Grant">
/// The Sources and items the one who asks may write from. A Source they may not use is recorded as Off, and an item they
/// may not use is neither read nor tied to. Everything when left out.
/// </param>
/// <param name="Goal">
/// What the journey's owner wants it to help them understand, which the writing, the Related Topics and the naming keep
/// in mind. Empty for an organic journey.
/// </param>
/// <param name="Bridge">
/// For a stone on a <see cref="Lapillos.Bridge"/>, its Loose topic included, its neighbours on the Bridge, which its
/// text keeps in mind when it is explored or written afresh. Empty for every other Concept, and for other requests.
/// </param>
/// <param name="From">
/// For the Start of a journey started from a topic in another, when the reader chose that it knows where it came from:
/// that topic, which its text keeps in mind so as to say how the two connect. Empty otherwise.
/// </param>
/// <param name="Pages">Web pages the reader gave, to read beside the Sources, the first of them first.</param>
/// <param name="Documents">
/// The PDFs kept with the journey that the reader chose for this Question, or that a Section being written afresh was
/// written from, already read.
/// </param>
/// <param name="Merge">
/// For <see cref="RequestKind.TieTogether"/>, and for text written afresh, after another Concept was merged into this one:
/// what the merging brought it. Empty otherwise.
/// </param>
public record ConceptRequest(
    RequestKind Kind,
    string Concept,
    string[] Path,
    string[] OnMap,
    string[] Offered,
    string Text,
    IReadOnlyList<string>? Sources = null,
    string? Question = null,
    string? Highlight = null,
    string? Earlier = null,
    ConceptAnchor? Anchor = null,
    ConceptAnchor? Scope = null,
    SourceGrant? Grant = null,
    string? Goal = null,
    BridgeNeighbours? Bridge = null,
    CameFrom? From = null,
    IReadOnlyList<string>? Pages = null,
    IReadOnlyList<DocumentText>? Documents = null,
    MergeContext? Merge = null)
{
    public PlannedWriting? Plan { get; init; }
    public string? PlannedQuestion { get; init; }
    /// <summary>
    /// The items of Sources that this Concept, those on the map and those offered from it are tied to. A topic that is one
    /// of them is there already, whatever it is called: "Dune" is the Start "Dune (1984 film)".
    /// </summary>
    public IReadOnlyList<ConceptAnchor> Tied { get; init; } = [];
    /// <summary>Whether what is written draws on PDFs kept with the journey.</summary>
    public bool DrawsOnDocuments => Documents is { Count: > 0 };
}

/// <summary>The topic in another journey that a journey was started from, for its Start's text to keep in mind.</summary>
/// <param name="Topic">The topic's name.</param>
/// <param name="Summary">The topic's one-line summary, empty when it has none.</param>
/// <param name="Goal">
/// The goal of the journey the topic is in, only when the reader starting the new journey owns it (ADR 0011). Empty
/// otherwise.
/// </param>
public record CameFrom(string Topic, string Summary, string? Goal);

/// <summary>
/// Where a stone stands on its <see cref="Bridge"/>: how the Bridge comes into it and goes on from it, so that
/// its text can say how it links the two sides, as a journey's goal steers the writing.
/// </summary>
/// <param name="Before">The stone before it, or the explored Concept the Bridge starts from.</param>
/// <param name="Label">The Hop's label into it: "Before, Label, this" reads as a sentence.</param>
/// <param name="Next">The stone after it. Empty for the Loose topic, which the Bridge ends on.</param>
/// <param name="NextLabel">The Hop's label out of it, to <paramref name="Next"/>.</param>
/// <param name="EndsOn">The Loose topic the Bridge ends on.</param>
/// <param name="Why">What the reader who named the Loose topic said about why it interests them, if they did.</param>
/// <param name="BeforeText">What the reader read of the stone before, trimmed, when it is explored. Empty when it isn't.</param>
/// <param name="NextText">
/// For the last stone of a Bridge between two Concepts, the start of the text of the Concept it leads on to, trimmed.
/// </param>
/// <param name="EndsOnMap">
/// Whether the Bridge ends on a Concept already on the map, by another way than the one that joins it to the start, so that
/// <paramref name="Why"/> is the reader's steer for the Bridge.
/// </param>
public record BridgeNeighbours(
    string Before, string? Label, string? Next, string? NextLabel, string EndsOn, string? Why, string? BeforeText,
    string? NextText = null, bool EndsOnMap = false);

public record RelatedTopic(string Name, string Why)
{
    /// <summary>
    /// The item of an explorable Source the topic names, tied by the server when a name matches one of its items. Never
    /// read from the model's answer.
    /// </summary>
    [JsonIgnore]
    public ConceptAnchor? Anchor { get; init; }
}

/// <summary>Reads as a sentence: From, Label, To.</summary>
public record SuggestedCrossLink(string From, string Label, string To);

/// <summary>What the generator reports as it works.</summary>
public abstract record ConceptEvent;

public record TextEvent(string Chunk) : ConceptEvent;
/// <summary>Comes before the text, so that a picture above it never pushes it down.</summary>
public record AssetEvent(Asset Asset) : ConceptEvent;
/// <param name="Sources">What each Source the request named gave the text, in the request's order.</param>
/// <param name="Cited">The Passages the text cites, with the numbers it cites them by.</param>
/// <param name="Asset">Null when the text cites nothing of its item, which may then be about something else.</param>
/// <param name="Model">The model that wrote it.</param>
/// <param name="Provider">The provider of that model, when it is known.</param>
/// <param name="Media">Sound, film and documents from the items the text cites. Null when there are none.</param>
public record TextCompleteEvent(
    IReadOnlyList<SectionSource> Sources, IReadOnlyList<Passage> Cited, Asset? Asset = null, string? Model = null,
    string? Provider = null, IReadOnlyList<Asset>? Media = null)
    : ConceptEvent
{
    public SourceUse Wikipedia => Sources.UseOf(WikipediaSource.Id);
    public SourceUse Zotero => Sources.UseOf(ZoteroSource.Id);
}
/// <param name="Subject">Null when the AI named none the app knows.</param>
/// <param name="OtherNames">Other names the Concept is known by. Empty when the model gave none.</param>
public record SummaryEvent(string Text, Subject? Subject, IReadOnlyList<string>? OtherNames = null) : ConceptEvent;
public record CrossLinksEvent(IReadOnlyList<SuggestedCrossLink> Links) : ConceptEvent;
public record RelatedTopicsEvent(IReadOnlyList<RelatedTopic> Topics) : ConceptEvent;
public record DoneEvent : ConceptEvent;
