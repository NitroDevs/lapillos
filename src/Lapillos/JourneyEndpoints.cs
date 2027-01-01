using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <param name="Sources">
/// The ids of the Sources to write from, in order, as <c>GET /api/sources</c> lists them. When given, it is used instead of
/// <paramref name="UseWikipedia"/> and <paramref name="UseZotero"/>, which the web app sends today.
/// </param>
/// <param name="Anchor">
/// An item of an explorable Source to start from, as that Source's items endpoint gives it. The Concept is then named for
/// it unless named here, and that Source is put first among the journey's.
/// </param>
/// <param name="Picture">
/// A Picture to name the Concept from. <paramref name="Concept"/> is then the reader's question about it, if any.
/// </param>
/// <param name="Goal">
/// What the reader wants the journey to help them understand, in one line, which the AI keeps in mind as it grows the
/// journey. Empty for an organic journey, the default.
/// </param>
public record StartRequest(
    string? Concept, bool UseWikipedia = false, bool UseZotero = false, IReadOnlyList<string>? Sources = null, ConceptAnchor? Anchor = null,
    PictureUpload? Picture = null, string? Goal = null)
{
    /// <summary>Whether the request names no Sources at all, so that the journey starts with the reader's defaults.</summary>
    public bool NamesNoSources => Sources is null && !UseWikipedia && !UseZotero;

    /// <summary>The Sources asked for that this server has, in order.</summary>
    public IReadOnlyList<string> SourcesIn(SourceRegistry registry) => registry.Usable(Sources ??
        [.. UseWikipedia ? [WikipediaSource.Id] : Array.Empty<string>(), .. UseZotero ? [ZoteroSource.Id] : Array.Empty<string>()]);
}
/// <summary>Why a Picture couldn't start a journey, for the reader.</summary>
public record PictureProblem(string Message);
public record LastReadRequest(string ConceptId);
/// <summary>What deleting a Concept took off the map.</summary>
/// <param name="Deleted">The ids of every Concept that went, the one asked for first.</param>
/// <param name="OpenId">The Concept it grew from, to open next.</param>
/// <param name="Returned">The ids of the Loose topics in what went, which are back in the tray.</param>
public record ConceptDeletionView(IReadOnlyList<string> Deleted, string OpenId, IReadOnlyList<Guid>? Returned = null);
/// <param name="ConceptId">The Concept to merge into the one asked of, which goes.</param>
public record MergeRequest(string? ConceptId);
/// <summary>What merging one Concept into another changed on the map.</summary>
/// <param name="ConceptId">The Concept that stayed, to open next.</param>
/// <param name="Removed">
/// The ids of every Concept that went: the merged one first, then Related Topics that both offered, or that were named for
/// either.
/// </param>
/// <param name="Joined">
/// The explored Concepts it is joined to now and wasn't before, for <c>tieTogether</c> and <c>refresh</c>. Empty when
/// merging brought it no new link, when there is nothing to tie together.
/// </param>
public record MergeView(string ConceptId, IReadOnlyList<string> Removed, IReadOnlyList<string> Joined);
/// <param name="Archived">True to archive the journey, false to bring it back to the library's main list.</param>
public record ArchiveRequest(bool? Archived);
/// <param name="Goal">The journey's new goal, in one line, or empty to clear it and explore organically.</param>
public record GoalRequest(string? Goal);

public record RenameJourneyRequest(string? Name);
/// <param name="Visibility"><c>public</c> or <c>personal</c>.</param>
public record VisibilityRequest([property: JsonConverter(typeof(CamelCaseEnum<Visibility>))] Visibility? Visibility);
/// <param name="Sharing"><c>read</c> or <c>edit</c>. Sharing only widens, so <c>private</c> is never taken.</param>
public record SharingRequest([property: JsonConverter(typeof(CamelCaseEnum<Sharing>))] Sharing? Sharing);

/// <summary>Whose journeys the library lists: the Person's own, or other People's journeys shared with everyone.</summary>
public enum Whose { Mine, Shared }
/// <param name="Documents">The PDFs kept with the journey to answer from, by their Assets' ids: at most three.</param>
public record QuestionRequest(string? Question, IReadOnlyList<Guid>? Documents = null);
public record OwnTopicRequest(int Section);
/// <param name="Section">The position of the Section that holds it.</param>
/// <param name="Start">Where in that Section it starts, as <see cref="Highlight.Start"/> counts.</param>
public record HighlightRequest(string? Highlight, int Section, int Start);

/// <summary>The map, without its text: that can be long, and is read one Concept at a time.</summary>
/// <param name="LastReadId">Where the reading Person's own reading stopped. Each Person has their own.</param>
/// <param name="Reader">Who is reading now, so that their own Concepts can be told from another reader's.</param>
/// <param name="Sources">The ids of the Sources each Section is written from, in order.</param>
/// <param name="ReaderId">The Person reading now. A Concept is theirs when its <see cref="ConceptView.ReaderId"/> is this.</param>
/// <param name="Owner">Whose journey it is.</param>
/// <param name="Access">What the reading Person may do with it: <c>owner</c>, <c>edit</c> or <c>read</c>.</param>
/// <param name="Sharing">Who else may read it: <c>private</c>, <c>read</c> or <c>edit</c>, with every Person.</param>
/// <param name="PublicLink">Its public link, for its owner only, while it is on.</param>
/// <param name="Listed">
/// Whether it is on the Public list, where anyone who visits sees it. For everyone who may read it, so that those who add
/// to it know who else will.
/// </param>
/// <param name="ArchivedAt">When its owner archived it, shown to the owner alone. Empty while it isn't archived.</param>
/// <param name="Lock">
/// Who locked it for editing, and until when. While another Person holds it, the reading Person can't change it, even as
/// its owner. Empty while it isn't locked.
/// </param>
/// <param name="LooseTopics">
/// The tray: Loose topics no Concept points at yet, oldest first. Empty for a Person who may only read the journey.
/// </param>
/// <param name="Bridges">Every Bridge on the map, oldest first.</param>
/// <param name="LinksLeftOut">
/// Only in the answer to an import: the Passages whose link was left out, as it isn't one this server may show, and why.
/// </param>
/// <param name="AssetsLeftOut">
/// In the answer to an import only: the titles of the images and PDFs left out, as their files were already missing where
/// the journey was exported. Empty when none was.
/// </param>
public record JourneyView(
    Guid Id, string RootId, string? LastReadId, bool UseWikipedia,
    IEnumerable<ConceptView> Concepts, IEnumerable<CrossLinkView> CrossLinks, bool UseZotero = false, string? Reader = null,
    IReadOnlyList<string>? Sources = null, Guid? ReaderId = null, OwnerView? Owner = null,
    [property: JsonConverter(typeof(CamelCaseEnum<JourneyAccess>))] JourneyAccess Access = JourneyAccess.Owner,
    [property: JsonConverter(typeof(CamelCaseEnum<Sharing>))] Sharing Sharing = Sharing.Private, PublicLinkView? PublicLink = null,
    DateTime? ArchivedAt = null, string? Goal = null, JourneyLockView? Lock = null, IReadOnlyList<JourneyLinkView>? Journeys = null,
    IReadOnlyList<LooseTopicView>? LooseTopics = null, IReadOnlyList<BridgeView>? Bridges = null, DateTime? UpdatedAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? AssetsLeftOut = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ProblemAt>? LinksLeftOut = null,
    bool Listed = false);
/// <param name="Writing">True until everything asked for has been written and saved, Related Topics included.</param>
/// <param name="Reader">The reader who thought of it, when one was named.</param>
/// <param name="ReaderId">The Person who thought of it. Empty for the AI's, and in a journey imported from a file.</param>
/// <param name="OtherNames">Other names it is known by, which search finds it by too. Empty when it has none, as before it is explored.</param>
/// <param name="BridgeId">The Bridge it is on: a stone the model put there, or the Loose topic at its end.</param>
/// <param name="HopLabel">On a Bridge, what makes "its parent, this label, it" a sentence.</param>
/// <param name="LooseTopicId">The Loose topic it is, at the end of its Bridge.</param>
/// <param name="Pages">Web pages readers added to it. Empty when it has none, and always on a public link.</param>
/// <param name="MergedNames">The names of Concepts merged into it, a topic by one of which leads to it. Empty when there are none.</param>
/// <param name="WikipediaLinked">Whether Wikipedia links the Hop’s articles, if checked.</param>
/// <param name="HopEvidence">The incoming Hop’s Passage assessment, if completed.</param>
public record ConceptView(
    string Id, string Name, string Why, string? ParentId, ConceptOrigin Origin, int Side, int Tone, ExplorationStatus Status, string Summary, bool Opened, bool Writing,
    DateTime? ExploredAt, string? Reader = null, ConceptAnchor? Anchor = null, Guid? ReaderId = null,
    IReadOnlyList<string>? OtherNames = null, Guid? BridgeId = null, string? HopLabel = null, Guid? LooseTopicId = null,
    IReadOnlyList<LinkedPageView>? Pages = null, IReadOnlyList<string>? MergedNames = null, bool? WikipediaLinked = null, HopEvidence? HopEvidence = null);
public record CrossLinkView(string Id, string From, string To, string Label);
/// <summary>Whether each of a journey's exports is larger than an import takes.</summary>
/// <param name="Journey">The reader's own export.</param>
/// <param name="Repository">The one for a repository.</param>
public record ExportsTooLarge(bool Journey, bool Repository);
/// <param name="Topic">The Concept it was made into, if it was.</param>
/// <param name="Model">The model that wrote it, as its provider names it.</param>
/// <param name="Provider">The provider that wrote it, where it was recorded.</param>
/// <param name="Sources">What each Source the journey used gave it. <paramref name="Wikipedia"/> and
/// <paramref name="Zotero"/> say the same for those two, for the web app as it is now.</param>
/// <param name="Id">The Section's own id, which stays as long as it does, for revising it or changing its visibility.</param>
/// <param name="Agent">The agent that wrote it through the MCP server. Null for the app's model.</param>
/// <param name="Visibility">Personal keeps it off a public link.</param>
public record SectionView(
    string Text, DateTime WrittenAt, SourceUse Wikipedia, IReadOnlyList<PassageView> Passages, TopicView? Topic,
    IReadOnlyList<HighlightView> Highlights, AssetView? Asset, SourceUse Zotero = SourceUse.Off, string? Model = null,
    string? Provider = null, IReadOnlyList<SectionSource>? Sources = null, IReadOnlyList<AssetView>? Media = null,
    int Id = 0, AgentWriter? Agent = null,
    [property: JsonConverter(typeof(CamelCaseEnum<Visibility>))] Visibility Visibility = Visibility.Public);
/// <param name="Article">The title of what it is the image of, such as a Wikipedia article.</param>
/// <param name="PageUrl">Where its Source says who made it and how it may be used.</param>
/// <param name="Source">The id of the Source it comes from.</param>
/// <param name="Kind">How to show it: a picture, sound or film to play, or a document to open in a tab of its own.</param>
/// <param name="MediaType">The file's type, such as <c>audio/ogg</c>, when its Source named one.</param>
/// <param name="Width">Zero for sound and documents, and wherever its Source gave none.</param>
public record AssetView(
    string Article, string Url, int Width, int Height, string? Author, string Licence, string PageUrl, string Source = WikipediaSource.Id,
    AssetKind Kind = AssetKind.Image, string? MediaType = null);
public record HighlightView(string Words, int Start, TopicView Topic);
public record TopicView(string Id, string Name);
/// <summary>
/// A cited Passage. Its link is built here by its Source from its ids, never taken from text, and kept only on the
/// Source's link hosts, so that the browser shows only links the server stands behind. A Passage from Zotero has no link:
/// it shows who wrote the item and when, and its citation key.
/// </summary>
/// <param name="ArticleUrl">Wikipedia's article, or another Source's link, for the web app as it is now.</param>
/// <param name="RevisionUrl">Wikipedia only: the revision that was read, as <paramref name="Link"/> is.</param>
/// <param name="Licence">The licence its text is under, for Wikipedia and for films and TV.</param>
/// <param name="Source">The name the web app knows the Source by today: Wikipedia, Zotero, or else the Source's id.</param>
/// <param name="Reference">The same as <paramref name="Byline"/>, for the web app as it is now.</param>
/// <param name="CitationKey">The same as <paramref name="Handle"/>, for the web app as it is now.</param>
/// <param name="SourceId">The id of the Source it comes from, as <c>GET /api/sources</c> lists it.</param>
/// <param name="Presentation">How to draw it.</param>
/// <param name="Link">Where it leads, when its Source gives links.</param>
/// <param name="Locator">Which version of the item was read, such as a Wikipedia revision.</param>
/// <param name="TextKeptBack">
/// True on a public link for a Passage from the owner's own Sources, such as their Zotero library: its title shows, and its
/// <paramref name="Text"/> is empty.
/// </param>
/// <param name="AssetId">
/// For a Passage from a PDF kept with the journey, the Asset it is from, which may have been deleted since. Left out of
/// every other, and where its text is kept back.
/// </param>
/// <param name="Page">The page of that PDF it is on, from 1, as a PDF viewer counts them.</param>
/// <param name="Paraphrased">Its text is an agent's own words for what the item says, not an excerpt.</param>
public record PassageView(
    int Number, string Title, string? Heading, string Text, string? ArticleUrl, string? RevisionUrl, string? Licence,
    string Source = "Wikipedia", string? Reference = null, string? CitationKey = null, string SourceId = WikipediaSource.Id,
    Presentation Presentation = Presentation.Prose, string? Link = null, string? Byline = null, string? Handle = null,
    string? Locator = null, bool TextKeptBack = false,
    [property: JsonConverter(typeof(CamelCaseEnum<Visibility>))] Visibility Visibility = Visibility.Public,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? AssetId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Page = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Paraphrased = false);

/// <summary>What the browser hears while a Concept is being written.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(WritingEvent), "text")]
[JsonDerivedType(typeof(PicturedEvent), "asset")]
[JsonDerivedType(typeof(WrittenEvent), "textComplete")]
[JsonDerivedType(typeof(ConnectedEvent), "connected")]
[JsonDerivedType(typeof(AlreadyOnMapEvent), "alreadyOnMap")]
[JsonDerivedType(typeof(RewritingEvent), "rewriting")]
[JsonDerivedType(typeof(RewrittenEvent), "rewritten")]
[JsonDerivedType(typeof(RefreshedEvent), "refreshed")]
[JsonDerivedType(typeof(ChatRepliedEvent), "replied")]
[JsonDerivedType(typeof(BridgeStepEvent), "step")]
[JsonDerivedType(typeof(BridgedEvent), "bridged")]
[JsonDerivedType(typeof(NoBridgeEvent), "noBridge")]
[JsonDerivedType(typeof(StoneWritingEvent), "writing")]
[JsonDerivedType(typeof(StoneWrittenEvent), "written")]
[JsonDerivedType(typeof(CapReachedEvent), "capReached")]
[JsonDerivedType(typeof(FinishedEvent), "done")]
[JsonDerivedType(typeof(FailedEvent), "error")]
public abstract record JourneyEvent;

public record WritingEvent(string Chunk) : JourneyEvent;
/// <summary>An image to go with the text about to arrive.</summary>
public record PicturedEvent(AssetView Asset) : JourneyEvent;
/// <summary>The text is whole and saved, with the Passages it cites. Without an Asset, one sent before doesn't fit.</summary>
/// <param name="Media">Sound, film and documents that go with it. Null when there are none.</param>
/// <param name="Visibility">Personal for text written from PDFs kept with the journey, until its owner makes it public.</param>
public record WrittenEvent(
    DateTime WrittenAt, SourceUse Wikipedia, IReadOnlyList<PassageView> Passages, AssetView? Asset,
    SourceUse Zotero = SourceUse.Off, string? Model = null, string? Provider = null, IReadOnlyList<SectionSource>? Sources = null,
    IReadOnlyList<AssetView>? Media = null,
    [property: JsonConverter(typeof(CamelCaseEnum<Visibility>))] Visibility Visibility = Visibility.Public)
    : JourneyEvent;
public record ConnectedEvent(
    string Summary, IReadOnlyList<ConceptView> Concepts, IReadOnlyList<CrossLinkView> CrossLinks) : JourneyEvent;
/// <summary>The Related Topic was removed, because this Concept already has its name.</summary>
/// <param name="Stays">It wasn't removed: it is on a Bridge, or something grew from it.</param>
public record AlreadyOnMapEvent(string ConceptId, CrossLinkView? CrossLink, bool Stays = false) : JourneyEvent;
/// <summary>
/// The Section at this position is being written afresh: the text that follows, until it is <see cref="RewrittenEvent"/>,
/// is its new text.
/// </summary>
public record RewritingEvent(int Section) : JourneyEvent;
/// <summary>
/// One Section's new text is whole, with the Passages it cites. It is not saved until the whole Concept is
/// <see cref="RefreshedEvent"/>, and is thrown away if anything after it fails.
/// </summary>
public record RewrittenEvent(
    int Section, SourceUse Wikipedia, IReadOnlyList<PassageView> Passages, AssetView? Asset, SourceUse Zotero,
    IReadOnlyList<SectionSource>? Sources = null, IReadOnlyList<AssetView>? Media = null) : JourneyEvent;
/// <summary>The new text is saved, and is the Concept's text now. The text it replaced is kept as an earlier Version.</summary>
/// <param name="Version">The new text's Version.</param>
/// <param name="Summary">The Concept's new summary, or null when it is as it was.</param>
public record RefreshedEvent(int Version, DateTime WrittenAt, string? Summary = null) : JourneyEvent;
/// <summary>What making a Bridge is doing now, in words for the reader.</summary>
/// <param name="Spent">What the Bridge has cost so far, in US dollars, by the prices set. Calls with no price count as nothing.</param>
public record BridgeStepEvent(string Text, decimal Spent = 0) : JourneyEvent;
/// <summary>The Bridge is checked and saved, on the map now.</summary>
/// <param name="Concepts">
/// Its new Concepts, in order from the stone it starts at, ending with the Loose topic, or for a Bridge between two
/// Concepts, with its last stone.
/// </param>
/// <param name="Replaced">The Bridge it took the place of, removed with everything grown from it, for Try another.</param>
/// <param name="Closing">For a Bridge between two Concepts, its last Hop: the Cross-link from its last stone to where it ends.</param>
public record BridgedEvent(
    Guid BridgeId, IReadOnlyList<ConceptView> Concepts, Guid? Replaced = null, CrossLinkView? Closing = null) : JourneyEvent
{
    public bool? ClosingWikipediaLinked { get; init; }
    public HopEvidence? ClosingEvidence { get; init; }

    /// <summary>
    /// When it replaced a Bridge, the ids of every Concept that went: the replaced Bridge's stones and what grew from
    /// them, and the stones of every other Bridge not yet cemented that ended among them, with theirs. Their Cross-links
    /// and the Bridges left with no stones went too. Empty when nothing was replaced.
    /// </summary>
    public IReadOnlyList<string> Deleted { get; init; } = [];

    /// <summary>The Loose topics among what went, back in the tray, other than one the new Bridge ends on.</summary>
    public IReadOnlyList<Guid> Returned { get; init; } = [];
}
/// <summary>The model found no good Bridge within the Hops asked for, and said why. Nothing changed.</summary>
public record NoBridgeEvent(string Reason) : JourneyEvent;
/// <summary>Write the bridge starts on one of its stones: what exploring it streams comes next.</summary>
public record StoneWritingEvent(string ConceptId) : JourneyEvent;
/// <summary>Write the bridge has written one of its stones, which is saved.</summary>
public record StoneWrittenEvent(string ConceptId) : JourneyEvent;
/// <summary>
/// The first try at a Bridge spent what it may, <c>Bridge:Cap</c>, with no Bridge the map could take. Nothing joined
/// the map. What it found is kept for one more try, which may spend up to <paramref name="More"/>.
/// </summary>
/// <param name="Spent">What it cost, in US dollars, by the prices set.</param>
/// <param name="More">What one more try may spend, in US dollars: <c>Bridge:MoreCap</c>.</param>
public record CapReachedEvent(decimal Spent, decimal More) : JourneyEvent;
/// <summary>Always last when nothing failed, so the browser can tell a finished stream from a dropped one.</summary>
public record FinishedEvent : JourneyEvent;
/// <param name="Code">
/// What kind of failure, when the reader can do something about it, such as <see cref="OutOfQuota"/>, or, when a Daily cap
/// stopped Write the bridge between stones, <see cref="WritingLimitCodes.PersonDailyCap"/> or
/// <see cref="WritingLimitCodes.AppDailyCap"/>.
/// </param>
/// <param name="Provider">The provider that failed.</param>
/// <param name="ResetsAt">When writing starts again, once a Daily cap was reached.</param>
public record FailedEvent(string Message, string? Code = null, string? Provider = null, DateTime? ResetsAt = null) : JourneyEvent
{
    /// <summary>The provider writing is out of credit or quota: the reader can switch to another, or Retry.</summary>
    public const string OutOfQuota = "outOfQuota";
}

public static class View
{
    public static string Id(Concept concept) => Id(concept.Id);
    public static string Id(int conceptId) => $"c{conceptId}";

    /// <summary>The map's Bridges, oldest first, with what removing each would take, from one index of the map.</summary>
    private static List<BridgeView> BridgeViews(KnowledgeJourney journey)
    {
        var index = new RemovalIndex(journey);
        return [.. journey.Bridges.OrderBy(b => b.CreatedAt).Select(b => BridgeView.Of(journey, b, index))];
    }

    /// <summary>The map as its owner sees it.</summary>
    /// <param name="reader">Who is reading now.</param>
    public static JourneyView Of(KnowledgeJourney journey, string? reader = null) => new(
        journey.Id, Id(journey.Root), journey.LastReadBy(journey.OwnerId) is { } id ? Id(id) : null, journey.UseWikipedia,
        journey.Concepts.Select(Of), journey.CrossLinks.Select(Of), journey.UseZotero, reader, journey.Sources, journey.OwnerId,
        Sharing: journey.Sharing, ArchivedAt: journey.ArchivedAt, Goal: journey.Goal,
        LooseTopics: [.. journey.Tray.Select(LooseTopicView.Of)], Bridges: BridgeViews(journey),
        UpdatedAt: journey.UpdatedAt);

    /// <summary>The map as one Person sees it: where their own reading stopped, and what they may do with it.</summary>
    public static JourneyView Of(KnowledgeJourney journey, CurrentPerson reader, OwnerView owner) => new(
        journey.Id, Id(journey.Root), journey.LastReadBy(reader.Id) is { } id ? Id(id) : null, journey.UseWikipedia,
        journey.Concepts.Select(Of), journey.CrossLinks.Select(Of), journey.UseZotero, reader.ReaderName, journey.Sources, reader.Id,
        owner, JourneyAccessRules.Of(journey, reader.Id), journey.Sharing,
        ArchivedAt: journey.OwnerId == reader.Id ? journey.ArchivedAt : null, Goal: journey.Goal,
        // The tray is for those who may add to the map.
        LooseTopics: JourneyAccessRules.Of(journey, reader.Id) >= JourneyAccess.Edit ? [.. journey.Tray.Select(LooseTopicView.Of)] : [],
        Bridges: BridgeViews(journey), UpdatedAt: journey.UpdatedAt);

    public static ConceptView Of(Concept c) => new(
        Id(c), c.Name, c.Why, c.Parent is null ? null : Id(c.Parent), c.Origin, c.Side, c.Tone, c.Status, c.Summary, c.OpenedAt is not null, c.IsWriting,
        c.ExploredAt, c.Reader, c.Anchor, c.ReaderId, c.OtherNames.Count == 0 ? null : c.OtherNames, c.BridgeId, c.HopLabel,
        c.LooseTopicId, c.Pages.Count == 0 ? null : [.. c.Pages.Select(LinkedPageView.Of)],
        c.MergedNames.Count == 0 ? null : c.MergedNames, c.WikipediaLinked, c.HopEvidence);

    public static CrossLinkView Of(CrossLink l) => new($"l{l.Id}", Id(l.From), Id(l.To), l.Label);

    public static SectionView Of(Section s) => new(
        s.Text, s.WrittenAt, s.Wikipedia, [.. s.Passages.OrderBy(p => p.Number).Select(Of)], s.Topic is null ? null : Topic(s.Topic),
        [.. s.Highlights.OrderBy(h => h.Id).Select(h => new HighlightView(h.Words, h.Start, Topic(h.Topic)))],
        s.Asset is null ? null : Of(s.Asset), s.Zotero, s.Model, s.Provider, s.Sources, Of(s.Media), s.Id, s.Agent, s.Visibility);

    public static AssetView Of(Asset a) => new(
        a.Title, a.Url, a.Width, a.Height, a.Author, a.Licence,
        a.SourceId == WikipediaSource.Id ? WikipediaClient.ArticleUrl($"File:{a.Key}") : a.Url, a.SourceId, a.Kind, a.MediaType);

    /// <summary>Null when there are none, so that a Section without them reads as it always has.</summary>
    public static IReadOnlyList<AssetView>? Of(IEnumerable<Asset>? media) =>
        media?.Select(Of).ToList() is { Count: > 0 } views ? views : null;

    private static TopicView Topic(Concept c) => new(Id(c), c.Name);

    public static PassageView Of(Passage p)
    {
        string? link = SourceCatalog.LinkOf(p);
        bool wikipedia = p.SourceId == WikipediaSource.Id;
        return new(
            p.Number, p.Title, p.Heading, p.Text, wikipedia ? WikipediaClient.ArticleUrl(p.Title) : link, wikipedia ? link : null,
            SourceCatalog.Find(p.SourceId)?.Licence(p), SourceCatalog.LegacyNameOf(p.SourceId), p.Byline, p.Handle, p.SourceId,
            p.Presentation, link, p.Byline, p.Handle, p.Locator, Visibility: p.Visibility,
            AssetId: SuppliedDocuments.AssetOf(p), Page: SuppliedDocuments.PageOf(p), Paraphrased: p.Paraphrased);
    }

    /// <summary>
    /// A Passage whose text is kept back: it says what it is from, except for a PDF kept with the journey, whose title is
    /// the Asset's own, and is no more shown than a personal Asset is.
    /// </summary>
    public static PassageView KeptBack(Passage p)
    {
        var view = Of(p) with { Text = "", TextKeptBack = true };
        return p.SourceId != SuppliedDocuments.Id ? view : view with
        {
            Title = SuppliedDocuments.KeptBackTitle,
            Heading = null,
            Locator = null,
            // This server gives a PDF's neither, but an agent or an imported file may.
            Byline = null,
            Handle = null,
            Reference = null,
            CitationKey = null,
            AssetId = null,
            Page = null,
        };
    }
}

public static class JourneyEndpoints
{
    internal const int MaxQuestion = 300;
    private const int MaxHighlight = 1_000;
    /// <summary>How many of the Concepts a merge joined are looked at. The writing keeps fewer in mind.</summary>
    private const int MostJoined = 200;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static IResult MergeRefused(MergeRefusal refused) => refused switch
    {
        MergeRefusal.Same => SignIn.Problem(StatusCodes.Status400BadRequest, JourneyAccessCodes.MergeSame,
            "Choose another topic to merge into this one."),
        MergeRefusal.NothingWritten => SignIn.Problem(StatusCodes.Status409Conflict, JourneyAccessCodes.MergeNothingWritten,
            "Neither topic has been explored yet, so there is nothing to merge. Delete one of them instead."),
        MergeRefusal.NameTaken => SignIn.Problem(StatusCodes.Status409Conflict, JourneyAccessCodes.MergeNameTaken,
            "The topic you're keeping isn't explored yet, and another one that is has its name. Merge into that one instead."),
        MergeRefusal.OnBridge => SignIn.Problem(StatusCodes.Status409Conflict, JourneyAccessCodes.MergeOnBridge,
            "One of these topics is part of a Bridge, which this would cut. Try merging them the other way round."),
        MergeRefusal.LeavesItem => SignIn.Problem(StatusCodes.Status409Conflict, JourneyAccessCodes.MergeLeavesItem,
            "The topic you're keeping is written from a source item that a topic between these two is tied to, and this would "
            + "cut it off from that. Try keeping the other one."),
        MergeRefusal.BridgeBetween => SignIn.Problem(StatusCodes.Status409Conflict, JourneyAccessCodes.MergeBridgeBetween,
            "An unexplored Bridge joins these topics. Remove it first."),
        MergeRefusal.Busy => SignIn.Problem(StatusCodes.Status409Conflict, JourneyAccessCodes.ConceptBusy,
            "One of these topics is being written. Try again once it's done."),
        MergeRefusal.TooManySections => SignIn.Problem(StatusCodes.Status409Conflict, JourneyAccessCodes.MergeTooMuch,
            $"Together these topics have more than {JourneyWriter.MostSections} sections, the most one may have."),
        MergeRefusal.TooLong => SignIn.Problem(StatusCodes.Status409Conflict, JourneyAccessCodes.MergeTooMuch,
            "A section of the topic that would go is too long to be headed by its name."),
        MergeRefusal.TooManyPages => SignIn.Problem(StatusCodes.Status409Conflict, JourneyAccessCodes.MergeTooMuch,
            $"Together these topics have more than {LinkedPage.Most} pages, the most one may have. Remove some first."),
        MergeRefusal.TooManyNames => SignIn.Problem(StatusCodes.Status409Conflict, JourneyAccessCodes.MergeTooMuch,
            $"More than {MapLimits.MergedNames} topics would have been merged into this one, the most it may remember."),
        _ => Results.NotFound(),
    };

    private static IResult VisibilityInvalid() => SignIn.Problem(StatusCodes.Status400BadRequest,
        JourneyAccessCodes.VisibilityInvalid, "Say visibility: public or personal.");

    private static IResult Changed(VisibilityChange change) => change switch
    {
        VisibilityChange.Done => Results.NoContent(),
        VisibilityChange.PersonalSource => SignIn.Problem(StatusCodes.Status409Conflict, JourneyAccessCodes.PersonalSource,
            "This Passage comes from one of your own Sources, whose text a public link never shows."),
        _ => Results.NotFound(),
    };

    internal static IResult GoalInvalid() => SignIn.Problem(StatusCodes.Status400BadRequest, JourneyAccessCodes.GoalInvalid,
        $"Give the goal as one line of at most {MapLimits.Goal} characters, with no web address.");

    internal static IResult StartNameInvalid() => SignIn.Problem(StatusCodes.Status400BadRequest, JourneyAccessCodes.StartNameInvalid,
        $"Give the name a journey starts with as one line of at most {MapLimits.StartName} characters, with no web address.");

    public static void MapJourneys(this IEndpointRouteBuilder app)
    {
        // Searches the Person's own journeys and those shared with everyone, and says whose each result is.
        app.MapGet("/api/search", async (string? q, Subject? subject, JourneyAge? age, LapillosDb db, CurrentPerson me, CancellationToken ct) =>
            Results.Json(await ConceptSearch.FindAsync(db, me.Id, q, subject, age, ct), Json));

        var journeys = app.MapGroup("/api/journeys");
        journeys.MapPost("plan", JourneyPlans.PreviewAsync).LimitWriting();
        journeys.MapPost("planned", JourneyGeneration.CreateAsync);
        // Checks a plan the reader edited. The model isn't asked.
        journeys.MapPost("plan/check", JourneyPlans.Recheck);
        journeys.MapGet("plans", JourneyGeneration.UnfinishedAsync);
        journeys.MapGet("{id:guid}/plan", JourneyGeneration.ProgressAsync).RequireJourney(JourneyAccess.Owner);
        journeys.MapPut("{id:guid}/plan", JourneyGeneration.ChangeAsync).RequireJourney(JourneyAccess.Owner);
        journeys.MapDelete("{id:guid}/plan", JourneyGeneration.DropAsync).RequireJourney(JourneyAccess.Owner);
        journeys.MapPost("{id:guid}/plan/next", JourneyGeneration.NextAsync)
            .RequireJourney(JourneyAccess.Owner, heedLock: true).LimitWriting();
        journeys.MapPost("{id:guid}/plan/proposals", JourneyGeneration.ProposalAsync)
            .RequireJourney(JourneyAccess.Owner, heedLock: true);

        journeys.MapPost("", async (
            StartRequest request, JourneyWriter writer, SourceRegistry sources, SourceAccess access, CurrentPerson me, HttpContext http,
            ILanguageModel model, Spending spending, LapillosDb db) =>
        {
            string? name = request.Concept;
            if (!KnowledgeJourney.GoalFrom(request.Goal, out string? goal))
            {
                return GoalInvalid();
            }
            // A reader's journey can't use personal Sources, unless one is open to everyone.
            var grant = access.For(me);
            // A request that names no Sources gets the reader's defaults, copied now, so changing them later changes nothing here.
            var chosen = request.NamesNoSources && await DefaultSources.OfAsync(db, me.Id, http.RequestAborted) is { } defaults
                ? [.. DefaultSources.Usable(defaults, sources, grant)]
                : request.SourcesIn(sources).Where(grant.MayUse).ToList();
            ConcurrentQueue<ModelUsage> used = [];
            if (request.Picture is { } upload)
            {
                string? question = name?.Trim();
                if (request.Anchor is not null || question?.Length > PictureConcepts.MaxQuestion || PictureConcepts.Read(upload) is not { } picture)
                {
                    return Results.BadRequest();
                }

                try
                {
                    name = await PictureConcepts.NameAsync(model.ForRequest(used.Enqueue), picture, question, http.RequestAborted);
                }
                catch (LanguageModelException e)
                {
                    await spending.RecordAsync(used, me.Id, kind: RequestKind.Picture);
                    return Results.Json(new PictureProblem(e.Message), Json, statusCode: StatusCodes.Status502BadGateway);
                }
                if (name is null)
                {
                    await spending.RecordAsync(used, me.Id, kind: RequestKind.Picture);
                    return Results.Json(
                        new PictureProblem("The AI couldn't tell what the picture shows. Try another, or type what you're curious about."),
                        Json, statusCode: StatusCodes.Status422UnprocessableEntity);
                }
            }
            if (request.Anchor is { } anchor)
            {
                // Only an item the Source has now is a place to start.
                if (anchor.ItemKey is not { Length: > 0 and <= 1_000 } || sources.Find(anchor.SourceId ?? "") is not IExplorableSource source
                    || !grant.MayUseItem(anchor.SourceId, anchor.ItemKey))
                {
                    return Results.BadRequest();
                }

                SourceItem? item;
                try
                {
                    item = await source.ItemAsync(anchor.ItemKey, http.RequestAborted);
                }
                catch (HttpRequestException)
                {
                    return SignIn.Problem(StatusCodes.Status503ServiceUnavailable, SourceCodes.SourceUnavailable,
                        $"{source.Manifest.Name} can't be read just now, so the journey wasn't started. Try again in a while, or type the name instead.");
                }

                if (item is null)
                {
                    return Results.BadRequest();
                }

                if (string.IsNullOrWhiteSpace(name))
                {
                    name = item.Name;
                }

                chosen = [source.Manifest.Id, .. chosen.Where(id => id != source.Manifest.Id)];
            }
            // As an import requires, so that what is exported can come back.
            if (MapLimits.Line(name, MapLimits.StartName) is not { Length: > 0 } line)
            {
                return StartNameInvalid();
            }

            string? reader = me.ReaderName;
            var began = new JourneyBeginning(
                StartWay.Home, request.Picture is not null ? HomeStart.Picture : request.Anchor is not null ? HomeStart.Item : HomeStart.Name);
            var journey = await writer.StartAsync(line, me.Id, chosen, reader, request.Anchor, goal, began);
            // What naming it cost goes with the starting Concept.
            await spending.RecordAsync(used, me.Id, journey.Id, journey.Root.Id, RequestKind.Picture);
            return Results.Json(View.Of(journey, me, new OwnerView(me.Id, me.Name)), Json);
        }).LimitWriting(c => Task.FromResult(c.GetArgument<StartRequest>(0).Picture is null));

        journeys.MapPost("import", JourneyImport.HandleAsync)
            .WithMetadata(new RequestSizeLimitAttribute(JourneyImport.MaxBytes));

        // A copy of the example journey, to explore as any other. The model isn't asked.
        journeys.MapPost("example", ExampleJourney.HandleAsync);

        // whose=mine (the default) lists the Person's own journeys; whose=shared, other People's shared with everyone.
        // archived=true lists the archived ones instead of the rest.
        journeys.MapGet("", async (
            Subject? subject, JourneyAge? age, JourneySort? sort, int? skip, int? take, LapillosDb db, CurrentPerson me,
            CancellationToken ct, string? whose = null, bool archived = false) =>
            Enum.TryParse(whose ?? nameof(Whose.Mine), ignoreCase: true, out Whose which) && Enum.IsDefined(which)
                ? Results.Json(await JourneyLibrary.FindAsync(
                    db, me.Id, DateTime.UtcNow, subject, age, sort ?? JourneySort.Latest, skip ?? 0, take ?? JourneyLibrary.MaxTake, ct,
                    which, archived, links: true), Json)
                : SignIn.Problem(StatusCodes.Status400BadRequest, JourneyAccessCodes.WhoseInvalid, "Ask for whose=mine or whose=shared."));

        journeys.MapGet("{id:guid}", async (
            Guid id, JourneyWriter writer, LapillosDb db, CurrentPerson me, SignInSettings settings, TimeProvider time,
            HttpContext http, CancellationToken ct) =>
        {
            if (await writer.FindAsync(id, me.Id) is not { } journey)
            {
                return Results.NotFound();
            }

            var names = await JourneyAccessRules.NamesAsync(db, [journey.OwnerId], ct);
            var view = View.Of(journey, me, new OwnerView(journey.OwnerId, names.GetValueOrDefault(journey.OwnerId, ""))) with
            {
                Lock = await JourneyLocks.ViewAsync(db, JourneyLocks.Of(journey, time.GetUtcNow().UtcDateTime), ct),
                Journeys = await JourneyLinks.ViewAsync(db, id, me.Id, ct),
                Listed = await PublicLinks.Listed(db).AnyAsync(j => j.Id == id, ct),
            };
            // Only the owner sees the public link: it is theirs to give out or turn off.
            if (journey.OwnerId == me.Id && PublicLink.Of(journey) is { } link)
            {
                view = view with { PublicLink = await PublicLinks.ViewAsync(db, id, link, settings, ct) };
            }

            // Tagged, so that a page with the journey open can ask again every few seconds, for an agent's writes, and is
            // answered 304 with no body while nothing it shows has changed.
            http.Response.Headers.CacheControl = "private, no-cache";
            return PublicLinks.Tagged(http, view);
        }).RequireJourney(JourneyAccess.Read);

        journeys.MapDelete("{id:guid}", async (Guid id, JourneyWriter writer, CurrentPerson me) =>
            await writer.DeleteAsync(id, me.Id) ? Results.NoContent() : Results.NotFound())
            .RequireJourney(JourneyAccess.Owner);

        // Shares the journey with every Person, to read or to edit. It never narrows, and can't be unshared.
        journeys.MapPut("{id:guid}/sharing", async (Guid id, SharingRequest request, JourneyWriter writer, CurrentPerson me) =>
        {
            if (request.Sharing is not ({ } to and not Sharing.Private))
            {
                return SignIn.Problem(StatusCodes.Status400BadRequest, JourneyAccessCodes.SharingInvalid, "Share it to read or to edit.");
            }

            return await writer.ShareAsync(id, me.Id, to) switch
            {
                null => Results.NotFound(),
                false => SignIn.Problem(StatusCodes.Status409Conflict, JourneyAccessCodes.CantNarrow,
                    "This journey is already shared more widely, and sharing can't be narrowed."),
                true => Results.NoContent(),
            };
        }).RequireJourney(JourneyAccess.Owner);

        journeys.MapPut("{id:guid}/name", async (Guid id, RenameJourneyRequest request, JourneyWriter writer, CurrentPerson me) =>
        {
            if (MapLimits.Line(request.Name, MapLimits.StartName) is not { Length: > 0 } name)
            {
                return StartNameInvalid();
            }

            var result = await writer.RenameJourneyAsync(id, me.Id, name);
            return result.Change switch
            {
                AgentChange.Done => Results.Ok(new { name = result.Concept!.Name }),
                AgentChange.AlreadyThere => SignIn.Problem(StatusCodes.Status409Conflict, "nameTaken", "Another Concept on this map already has that name."),
                _ => Results.NotFound(),
            };
        }).RequireJourney(JourneyAccess.Owner, heedLock: true);

        // Sets or clears what the journey is for. Only its owner may: editors write toward the owner's goal.
        journeys.MapPut("{id:guid}/goal", async (Guid id, GoalRequest request, JourneyWriter writer, CurrentPerson me) =>
            !KnowledgeJourney.GoalFrom(request.Goal, out string? goal)
                ? GoalInvalid()
                : await writer.SetGoalAsync(id, me.Id, goal) ? Results.NoContent() : Results.NotFound())
            .RequireJourney(JourneyAccess.Owner, heedLock: true);

        // Archives the journey, or brings it back to the library's main list. Nothing in it changes.
        journeys.MapPut("{id:guid}/archived", async (Guid id, ArchiveRequest request, JourneyWriter writer, CurrentPerson me) =>
            request.Archived is not { } archived
                ? SignIn.Problem(StatusCodes.Status400BadRequest, JourneyAccessCodes.ArchivedInvalid, "Say archived: true or false.")
                : await writer.ArchiveAsync(id, me.Id, archived) ? Results.NoContent() : Results.NotFound())
            .RequireJourney(JourneyAccess.Owner);

        // personalText=false leaves out the text of Passages from the reader's own Sources, such as their Zotero library,
        // and of parts marked personal. Only the owner may have that text: anyone else's export leaves it out, whatever they
        // ask. for=repository makes a file to commit with the code: no personal text and nothing about who read it.
        journeys.MapGet("{id:guid}/export", async (
            Guid id, LapillosDb db, AssetStore assets, CurrentPerson me, HttpContext http, CancellationToken ct, bool personalText = true,
            [FromQuery(Name = "for")] string? purpose = null) =>
        {
            if (purpose is not (null or ExportPurposes.Repository))
            {
                return SignIn.Problem(StatusCodes.Status400BadRequest, JourneyAccessCodes.ExportInvalid,
                    "An export is for=repository, or has no for at all.");
            }

            bool repository = purpose == ExportPurposes.Repository;
            if (await JourneyExport.FindAsync(
                db, id, me.Id, DateTime.UtcNow, ct, personalText && JourneyAccessRules.Found(http) == JourneyAccess.Owner,
                repository, assets) is not { } export)
            {
                return Results.NotFound();
            }

            http.Response.RegisterForDispose(export);
            return Results.Stream(to => export.WriteAsync(to, ct), "application/json", repository
                ? JourneyExport.RepositoryFileName(export.Journey.Name)
                : JourneyExport.FileName(export.Journey.Name, export.ExportedAt));
        }).RequireJourney(JourneyAccess.Read);

        // Whether the reader's exports would be larger than an import takes, for the app to say before the download. Each is
        // measured by writing it, as text and sources count as much as files. The one for a repository holds less than the
        // reader's own, so it is measured only when that is too large.
        journeys.MapGet("{id:guid}/export/tooLarge", async (
            Guid id, LapillosDb db, AssetStore assets, CurrentPerson me, HttpContext http, CancellationToken ct) =>
        {
            async Task<bool?> TooLargeAsync(bool repository)
            {
                // Read afresh, or the second export would get the first one's journey, with its Assets in it already.
                db.ChangeTracker.Clear();
                using var export = await JourneyExport.FindAsync(
                    db, id, me.Id, DateTime.UtcNow, ct, !repository && JourneyAccessRules.Found(http) == JourneyAccess.Owner, repository, assets);
                if (export is null)
                {
                    return null;
                }

                await using var size = new CountingStream();
                await export.WriteAsync(size, ct);
                return size.Written > JourneyImport.MaxBytes;
            }

            return await TooLargeAsync(repository: false) is not { } whole
                ? Results.NotFound()
                : Results.Json(new ExportsTooLarge(whole, whole && await TooLargeAsync(repository: true) == true), Json);
        }).RequireJourney(JourneyAccess.Read);

        // Marks a Section of a Concept's text personal, so that a public link leaves it out, or public again.
        journeys.MapPut("{id:guid}/sections/{sectionId:int}/visibility", async (
            Guid id, int sectionId, VisibilityRequest request, JourneyWriter writer) =>
            request.Visibility is not { } visibility
                ? VisibilityInvalid()
                : Changed(await writer.SetSectionVisibilityAsync(id, sectionId, visibility)))
            .RequireJourney(JourneyAccess.Owner, heedLock: true);

        // Marks one Passage personal, so that a public link keeps its title but not its text, or public again.
        journeys.MapPut("{id:guid}/sections/{sectionId:int}/passages/{number:int}/visibility", async (
            Guid id, int sectionId, int number, VisibilityRequest request, JourneyWriter writer) =>
            request.Visibility is not { } visibility
                ? VisibilityInvalid()
                : Changed(await writer.SetPassageVisibilityAsync(id, sectionId, number, visibility)))
            .RequireJourney(JourneyAccess.Owner, heedLock: true);

        // What the AI has cost this journey so far, Concept by Concept. Estimates, from the prices in the settings.
        journeys.MapGet("{id:guid}/costs", async (Guid id, LapillosDb db, CurrentPerson me, CancellationToken ct) =>
            await Spending.ForJourneyAsync(db, id, me.Id, ct) is { } costs ? Results.Json(costs, Json) : Results.NotFound())
            .RequireJourney(JourneyAccess.Owner);

        // One page about the journey, with no call to the AI: how it began, facts, the pictures' figures and, for its owner,
        // its costs. Days are counted in timeZone, by its IANA name, or UTC.
        journeys.MapGet("{id:guid}/overview", async (
            Guid id, LapillosDb db, CurrentPerson me, CancellationToken ct, string? timeZone = null) =>
            JourneyOverview.ZoneOf(timeZone) is not { } zone
                ? SignIn.Problem(StatusCodes.Status400BadRequest, JourneyAccessCodes.TimeZoneInvalid,
                    "Name the time zone by its IANA name, such as America/New_York, or leave it out for UTC.")
                : await JourneyOverview.FindAsync(db, id, me.Id, zone, ct) is { } overview
                    ? Results.Json(overview, Json)
                    : Results.NotFound())
            .RequireJourney(JourneyAccess.Read);

        // The Replay: what came to the map when, and where the Person watching it went.
        journeys.MapGet("{id:guid}/history", async (Guid id, LapillosDb db, CurrentPerson me, CancellationToken ct) =>
            await JourneyHistory.FindAsync(db, id, me.Id, ct) is { } history ? Results.Json(history, Json) : Results.NotFound())
            .RequireJourney(JourneyAccess.Read);

        journeys.MapGet("{id:guid}/concepts/{conceptId}/sections", async (Guid id, string conceptId, LapillosDb db, CurrentPerson me, CancellationToken ct) =>
            Results.Json((await db.Journeys
                .ReadableBy(me.Id).Where(j => j.Id == id)
                .SelectMany(j => j.Concepts).Where(c => c.Id == IdOf(conceptId))
                .SelectMany(c => c.Sections).OrderBy(s => s.Position)
                .Include(s => s.Passages)
                .Include(s => s.Topic)
                .Include(s => s.Highlights).ThenInclude(h => h.Topic)
                .AsSplitQuery()
                .AsNoTracking()
                .ToListAsync(ct)).Select(View.Of), Json))
            .RequireJourney(JourneyAccess.Read);

        // Each Person's own Visit and place to pick up again, on any journey they may read.
        journeys.MapPut("{id:guid}/last-read", async (Guid id, LastReadRequest request, JourneyWriter writer, CurrentPerson me) =>
            await writer.OpenAsync(id, me.Id, IdOf(request.ConceptId)) ? Results.NoContent() : Results.NotFound())
            .RequireJourney(JourneyAccess.Read);

        journeys.MapGet("{id:guid}/concepts/{conceptId}/versions", async (Guid id, string conceptId, LapillosDb db, CurrentPerson me, CancellationToken ct) =>
            await ConceptVersions.FindAsync(db, id, me.Id, IdOf(conceptId), ct) is { } versions ? Results.Json(versions, Json) : Results.NotFound())
            .RequireJourney(JourneyAccess.Read);

        journeys.MapGet("{id:guid}/concepts/{conceptId}/versions/{version:int}/sections", async (
            Guid id, string conceptId, int version, LapillosDb db, CurrentPerson me, CancellationToken ct) =>
            await ConceptVersions.SectionsAsync(db, id, me.Id, IdOf(conceptId), version, ct) is { Count: > 0 } sections
                ? Results.Json(sections.Select(View.Of), Json)
                : Results.NotFound())
            .RequireJourney(JourneyAccess.Read);

        // Deletes one Concept and everything that grows from it. The owner's alone, as deleting the journey is.
        journeys.MapDelete("{id:guid}/concepts/{conceptId}", async (Guid id, string conceptId, JourneyWriter writer, CurrentPerson me) =>
            await writer.DeleteConceptAsync(id, me.Id, IdOf(conceptId)) switch
            {
                { Result: JourneyWriter.ConceptDeleted.Done } done => Results.Json(
                    new ConceptDeletionView([.. done.Deleted.Select(View.Id)], View.Id(done.ParentId!.Value), done.Returned ?? []), Json),
                { Result: JourneyWriter.ConceptDeleted.Root } => SignIn.Problem(StatusCodes.Status409Conflict, JourneyAccessCodes.ConceptIsRoot,
                    "The starting Concept can't be deleted. Delete the journey instead."),
                { Result: JourneyWriter.ConceptDeleted.Busy } => SignIn.Problem(StatusCodes.Status409Conflict, JourneyAccessCodes.ConceptBusy,
                    "Part of this branch is being written. Try again once it's done."),
                _ => Results.NotFound(),
            })
            .RequireJourney(JourneyAccess.Owner, heedLock: true);

        // Merges another Concept of the journey into this one, for good, with all that is kept at it. Nothing is written, and
        // the model isn't asked: tieTogether or refresh do that after, if the reader wants. The owner's alone, as deleting is.
        journeys.MapPost("{id:guid}/concepts/{conceptId}/merge", async (
            Guid id, string conceptId, MergeRequest request, JourneyWriter writer, CurrentPerson me) =>
            await writer.MergeConceptsAsync(id, me.Id, IdOf(conceptId), IdOf(request.ConceptId)) switch
            {
                { Refused: { } refused } => MergeRefused(refused),
                var done => Results.Json(
                    new MergeView(conceptId, [.. done.Removed!.Select(View.Id)], [.. done.Joined!.Select(View.Id)]), Json),
            })
            .RequireJourney(JourneyAccess.Owner, heedLock: true);

        journeys.MapPost("{id:guid}/concepts/{conceptId}/versions/{version:int}/restore", async (
            Guid id, string conceptId, int version, JourneyWriter writer, LapillosDb db, CurrentPerson me, CancellationToken ct) =>
            await writer.RestoreAsync(id, me.Id, IdOf(conceptId), version) switch
            {
                JourneyWriter.Restored.Done => Results.Json(await ConceptVersions.FindAsync(db, id, me.Id, IdOf(conceptId), ct), Json),
                JourneyWriter.Restored.Busy => Results.Conflict(),
                _ => Results.NotFound(),
            })
            .RequireJourney(JourneyAccess.Edit);

        // Locking it for editing, and unlocking it.
        journeys.MapJourneyLocks();

        // The requests that ask the model to write, and cost money. Each counts against the writing limit.
        MapAsk("explore", RequestKind.Explore);
        MapAsk("tellMeMore", RequestKind.TellMeMore);
        MapAsk("moreTopics", RequestKind.MoreTopics);

        journeys.MapPost("{id:guid}/concepts/{conceptId}/question", async (
            Guid id, string conceptId, QuestionRequest request, JourneyWriter writer, HttpResponse response, CancellationToken ct,
            CurrentPerson me, SourceAccess access, LapillosDb db, DocumentTexts texts) =>
        {
            string question = OnOneLine(request.Question);
            if (question.Length is 0 or > MaxQuestion)
            {
                response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            // The PDFs chosen are read first, so that one that can't be cited is said so, and nothing is written or spent.
            var (chosen, refused) = await ChosenAsync(db, texts, id, request.Documents ?? [], ct);
            if (refused is { } problem)
            {
                await SignIn.RefuseAsync(response.HttpContext, problem.Status, problem.Code, problem.Message);
                return;
            }

            await StreamAsync(await writer.AskAsync(
                id, me.Id, IdOf(conceptId), RequestKind.Question, question, grant: access.For(me), chosen: chosen), response, ct);
        }).RequireJourney(JourneyAccess.Edit).LimitWriting();

        journeys.MapPost("{id:guid}/concepts/{conceptId}/ownTopic", async (
            Guid id, string conceptId, OwnTopicRequest request, JourneyWriter writer, HttpResponse response, CancellationToken ct,
            CurrentPerson me, SourceAccess access) =>
            await StreamAsync(await writer.AskAsync(
                id, me.Id, IdOf(conceptId), RequestKind.OwnTopic, section: request.Section, reader: me.ReaderName,
                grant: access.For(me)), response, ct))
            .RequireJourney(JourneyAccess.Edit)
            // A Section already made into a topic is answered with that topic, and the model is not asked.
            .LimitWriting(c => c.GetArgument<JourneyWriter>(3).HasTopicAsync(
                c.GetArgument<Guid>(0), CurrentPerson.Of(c.HttpContext).Id, IdOf(c.GetArgument<string>(1)), c.GetArgument<OwnTopicRequest>(2).Section));

        journeys.MapPost("{id:guid}/concepts/{conceptId}/highlight", async (
            Guid id, string conceptId, HighlightRequest request, JourneyWriter writer, HttpResponse response, CancellationToken ct,
            CurrentPerson me, SourceAccess access) =>
        {
            string highlight = OnOneLine(request.Highlight);
            if (highlight.Length is 0 or > MaxHighlight || request.Start < 0)
            {
                response.StatusCode = StatusCodes.Status400BadRequest;
            }
            else
            {
                await StreamAsync(await writer.AskAsync(
                id, me.Id, IdOf(conceptId), RequestKind.Highlight, section: request.Section, highlight: highlight, start: request.Start,
                reader: me.ReaderName, grant: access.For(me)), response, ct);
            }
        })
            .RequireJourney(JourneyAccess.Edit)
            // Words highlighted before lead to the topic they were given, and the model is not asked.
            .LimitWriting(c => c.GetArgument<JourneyWriter>(3).HasHighlightTopicAsync(
                c.GetArgument<Guid>(0), CurrentPerson.Of(c.HttpContext).Id, IdOf(c.GetArgument<string>(1)), OnOneLine(c.GetArgument<HighlightRequest>(2).Highlight)));

        journeys.MapPost("{id:guid}/concepts/{conceptId}/refresh", async (
            Guid id, string conceptId, JourneyWriter writer, HttpResponse response, CancellationToken ct, CurrentPerson me,
            SourceAccess access, string? joined = null) =>
            // With joined, even empty, it is written afresh as one text after a merge. It is in the address, as a request that
            // may have no body can't tell none from an empty one that a proxy sends on in pieces.
            await StreamAsync(await writer.RefreshAsync(
                id, me.Id, IdOf(conceptId), access.For(me), joined is null ? null : JoinedIn(joined)), response, ct))
            .RequireJourney(JourneyAccess.Edit)
            // Each Section written afresh counts, as each Section that other requests write does.
            .LimitWriting(pieces: c => c.GetArgument<JourneyWriter>(2).SectionCountAsync(
                c.GetArgument<Guid>(0), CurrentPerson.Of(c.HttpContext).Id, IdOf(c.GetArgument<string>(1))));

        // After a merge, adds a Section on how the Concept bears on those it was joined to.
        journeys.MapPost("{id:guid}/concepts/{conceptId}/tieTogether", async (
            Guid id, string conceptId, JourneyWriter writer, HttpResponse response, CancellationToken ct, CurrentPerson me,
            SourceAccess access, string? joined = null) =>
            await StreamAsync(await writer.AskAsync(
                id, me.Id, IdOf(conceptId), RequestKind.TieTogether, grant: access.For(me), joined: JoinedIn(joined ?? "")), response, ct))
            .RequireJourney(JourneyAccess.Edit).LimitWriting();

        // The Concepts that merging joined one to, as MergeView.Joined gives them, with commas between.
        static List<int> JoinedIn(string joined) =>
            [.. joined.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(MostJoined).Select(IdOf)];

        void MapAsk(string path, RequestKind kind) => journeys.MapPost($"{{id:guid}}/concepts/{{conceptId}}/{path}", async (
            Guid id, string conceptId, JourneyWriter writer, HttpResponse response, CancellationToken ct, CurrentPerson me,
            SourceAccess access) =>
            await StreamAsync(await writer.AskAsync(id, me.Id, IdOf(conceptId), kind, grant: access.For(me)), response, ct))
            .RequireJourney(JourneyAccess.Edit).LimitWriting();
    }

    internal static string OnOneLine(string? text) =>
        string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    /// The text of the PDFs a reader chose among the journey's Assets, once each and in order, or why they can't be cited.
    /// The caller checks that the Person may change the journey, which lets them open every Asset it keeps.
    /// </summary>
    internal static async Task<(IReadOnlyList<DocumentText> Chosen, (int Status, string Code, string Message)? Refused)> ChosenAsync(
        LapillosDb db, DocumentTexts texts, Guid journeyId, IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var wanted = ids.Distinct().ToList();
        if (wanted.Count > SuppliedDocuments.MostChosen)
        {
            return ([], (StatusCodes.Status400BadRequest, DocumentCodes.TooMany,
                $"Choose at most {SuppliedDocuments.MostChosen} PDFs for one question."));
        }

        var found = await db.Assets.AsNoTracking()
            .Where(a => a.JourneyId == journeyId && a.Kind == AssetKind.Document && wanted.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        if (found.Count < wanted.Count)
        {
            return ([], (StatusCodes.Status404NotFound, DocumentCodes.NotFound, "This journey keeps no such PDF. It may have been deleted."));
        }

        List<DocumentText> chosen = [];
        foreach (var asset in wanted.Select(id => found[id]))
        {
            var reading = await texts.ReadAsync(asset, ct);
            if (reading.Problem is { } problem)
            {
                return ([], (DocumentCodes.StatusOf(problem), DocumentCodes.Of(problem), DocumentCodes.MessageOf(problem, asset.Title)));
            }

            chosen.Add(reading.Text!);
        }

        return (chosen, null);
    }

    /// <summary>Streams one JSON event per line: 404 when nothing was found, and 409 when it can't be answered now.</summary>
    internal static async Task StreamAsync(JourneyWriter.Answer answer, HttpResponse response, CancellationToken ct)
    {
        if (answer.FromDocuments)
        {
            await SignIn.RefuseAsync(response.HttpContext, StatusCodes.Status409Conflict, DocumentCodes.Personal, DocumentCodes.PersonalMessage);
            return;
        }

        if (answer.Events is null)
        {
            response.StatusCode = answer.Found ? StatusCodes.Status409Conflict : StatusCodes.Status404NotFound;
            return;
        }
        response.ContentType = "application/x-ndjson";
        try
        {
            await foreach (var e in answer.Events.ReadAllAsync(ct))
            {
                await response.WriteAsync(JsonSerializer.Serialize(e, Json) + "\n", ct);
                await response.Body.FlushAsync(ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The reader left. The writer carries on.
        }
    }

    /// <summary>0, which no Concept has, when it is not an id.</summary>
    internal static int IdOf(string? id) => id?.StartsWith('c') is true && int.TryParse(id.AsSpan(1), out int number) ? number : 0;
}
