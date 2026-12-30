using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>What an export is for, as <c>?for=</c> names it.</summary>
public static class ExportPurposes
{
    /// <summary>A file to commit with a repository's code (ADR 0017).</summary>
    public const string Repository = "repository";
}

/// <summary>
/// A whole Knowledge Journey in one file, readable on its own: every Concept with all the Sections of its text now (not
/// the earlier Versions it had before it was written afresh) and the Passages they cite, every Cross-link, and where the reader went. Concepts are listed in the order they were added, so a parent always comes before
/// its children, and point to each other by id.
/// </summary>
/// <param name="Format">Says what the file is, for anyone who finds it later.</param>
/// <param name="Version">The <see cref="DataVersion"/> of the build that exported it.</param>
/// <param name="Eras">The stretches its Timeline is divided into, none overlapping another. Not before version 42.</param>
public sealed record JourneyExport(
    string Format, int Version, DateTime ExportedAt, JourneyExport.JourneyPart Journey,
    IReadOnlyList<JourneyExport.ConceptPart> Concepts, IReadOnlyList<JourneyExport.CrossLinkPart> CrossLinks,
    IReadOnlyList<JourneyExport.VisitPart> Visits, IReadOnlyList<JourneyExport.LooseTopicPart>? LooseTopics = null,
    IReadOnlyList<JourneyExport.BridgePart>? Bridges = null, IReadOnlyList<JourneyExport.AssetPart>? Assets = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<JourneyExport.EraPart>? Eras = null) : IDisposable
{
    public const string FormatName = "lapillos-journey";
    /// <summary>The version a file is exported with: the same number as the database's.</summary>
    public const int CurrentVersion = DataVersion.Current;
    /// <summary>
    /// The oldest version an import still reads. Version 6 added who thought of a Concept, and 7 the provider of the model
    /// that wrote a Section. Version 8 changed only the database, so its files are shaped as 7's are. Version 9 lists each
    /// journey's and Section's Sources by id, and gives every Passage the same fields whatever its Source. Version 10 adds
    /// the item of an explorable Source a Concept is tied to. Version 26 adds Loose topics and Bridges. Version 27 adds
    /// Section ids, the agent that wrote a Section, the Agent Origin, and the visibility of Sections and Passages. Version
    /// 30 adds Assets, with their files and the Concepts each supports. Version 31 adds Diagram Assets, with their text and
    /// where they were found. Version 34 adds Document Assets, PDFs, with their files, and lets an
    /// image or PDF be named by a reference to where its file is, as an agent's export does. Version 39 adds Map Assets.
    /// Version 42 adds the Events that Concepts date, and Eras.
    /// </summary>
    public const int OldestReadable = 5;

    /// <summary>
    /// Meant to be read by people too, so it is indented, and keeps characters such as &amp;, ' and č as they are. The
    /// file is downloaded, never put in a page, so nothing needs escaping for HTML.
    /// </summary>
    private static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { DataFromFiles } },
    };

    /// <summary>
    /// Writes each Asset's <c>data</c> from its file as its turn comes, so that however many a journey has, one of them is
    /// in memory at a time: a small server has too little for a journey's files as text (issue 104).
    /// </summary>
    private static void DataFromFiles(JsonTypeInfo type)
    {
        if (type.Type != typeof(AssetPart))
        {
            return;
        }

        var written = type.Properties.Single(p => p.Name == "data");
        var bytes = type.CreateJsonPropertyInfo(typeof(byte[]), written.Name);
        bytes.Get = part => ((AssetPart)part).Bytes();
        type.Properties[type.Properties.IndexOf(written)] = bytes;
    }

    /// <summary>The file's content, as UTF-8 JSON.</summary>
    public byte[] ToJson() => JsonSerializer.SerializeToUtf8Bytes(this, Json);

    /// <summary>Writes the file's content, as UTF-8 JSON, without holding it whole.</summary>
    public Task WriteAsync(Stream to, CancellationToken ct) => JsonSerializer.SerializeAsync(to, this, Json, ct);

    /// <summary>Closes the Assets' files, which stay open until then so that one deleted meanwhile still goes in whole.</summary>
    public void Dispose()
    {
        foreach (var asset in Assets ?? [])
        {
            asset.File?.Dispose();
        }
    }

    /// <param name="Name">The starting Concept's name.</param>
    /// <param name="Subject">The broad field it belongs to. Empty until its starting Concept has been written.</param>
    /// <param name="LastReadConceptId">
    /// Where the exporting Person's reading last stopped. Empty until they have opened a Concept.
    /// </param>
    /// <param name="UseWikipedia">Whether <paramref name="Sources"/> holds Wikipedia. Kept for files before version 9.</param>
    /// <param name="UseZotero">Whether <paramref name="Sources"/> holds Zotero. Kept for files before version 9.</param>
    /// <param name="Sources">The ids of the Sources its Sections are written from, in order. Not before version 9.</param>
    /// <param name="Goal">What its owner wanted it to help them understand. Empty for an organic one, and before version 21.</param>
    public record JourneyPart(
        Guid Id, string Name, DateTime StartedAt, DateTime UpdatedAt, Subject? Subject, bool UseWikipedia, string? LastReadConceptId,
        bool UseZotero, IReadOnlyList<string>? Sources = null, string? Goal = null);

    /// <param name="Origin">Whether the reader or the AI thought of it.</param>
    /// <param name="Status">Unexplored or Reading. Text still being written is not saved, so it is not here.</param>
    /// <param name="Reader">The reader who thought of it, when one was named. Not in version 5.</param>
    /// <param name="OtherNames">Other names it is known by, as the model gave them. Not before version 18.</param>
    /// <param name="BridgeId">The Bridge it is a stone of, if it is one. Not before version 26.</param>
    /// <param name="HopLabel">How the Concept above it leads to it, on a Bridge. Not before version 26.</param>
    /// <param name="LooseTopicId">The Loose topic it is, at the end of its Bridge. Not before version 26.</param>
    /// <param name="Pages">Web pages readers added to it. Left out without personal text. Not before version 36.</param>
    /// <param name="MergedNames">The names of the Concepts merged into it, the latest first. Not before version 37.</param>
    /// <param name="Events">What its text dates, for the journey's Timeline. Not before version 42.</param>
    /// <param name="WikipediaLinked">Wikipedia link check for the incoming Hop, from version 44.</param>
    /// <param name="HopEvidence">The incoming Hop’s assessment, from version 45.</param>
    public record ConceptPart(
        string Id, string Name, string Why, string? ParentId, ConceptOrigin Origin, int Side, int Tone, ExplorationStatus Status, string Summary,
        DateTime SuggestedAt, DateTime? ExploredAt, DateTime? OpenedAt, IReadOnlyList<SectionPart> Sections, string? Reader = null,
        ConceptAnchor? Anchor = null, IReadOnlyList<string>? OtherNames = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BridgeId = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? HopLabel = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LooseTopicId = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<LinkedPagePart>? Pages = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? MergedNames = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<EventPart>? Events = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? WikipediaLinked = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] HopEvidence? HopEvidence = null);

    /// <summary>Something in time that a Concept's text describes. Not before version 42.</summary>
    /// <param name="Name">One line of at most 60 characters.</param>
    /// <param name="Date">
    /// A day 1841-03-04, a month 1841-03, a year 1841, a decade 163X or a century 17XX, each with ~ after it for about or ?
    /// for disputed. A stretch is 1789/1801, or 1789/.. when it still goes on. A year before the common era is negative,
    /// with 0000 for 1 BCE.
    /// </param>
    /// <param name="Quote">Words of a Passage the Concept cites that say so, at most 300 characters. Without it, the Event is its writer's claim.</param>
    /// <param name="Visibility"><c>personal</c> keeps it off a public link, and out of an export without personal text.</param>
    /// <param name="Agent">The agent that gave it, when one did.</param>
    /// <param name="Model">The model that agent said it was.</param>
    public record EventPart(
        string Name, string Date, DateTime WrittenAt,
        [property: JsonConverter(typeof(CamelCaseEnum<Visibility>))] Visibility Visibility,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Quote = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AgentWriter? Agent = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Model = null);

    /// <summary>A named stretch of the journey's time. Not before version 42.</summary>
    /// <param name="Name">One line of at most 60 characters.</param>
    /// <param name="Date">When it ran, as an Event's date is given.</param>
    /// <param name="ConceptId">The Concept it is about, if one is on the map.</param>
    /// <param name="Agent">The agent that gave it, when one did.</param>
    /// <param name="Model">The model that agent said it was.</param>
    public record EraPart(
        string Name, string Date, DateTime WrittenAt,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ConceptId = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AgentWriter? Agent = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Model = null);

    /// <summary>A web page a reader added to a Concept, for what is written there to draw on. Not before version 36.</summary>
    /// <param name="Url">Its address, over https.</param>
    /// <param name="Reader">The reader who added it, when one was named.</param>
    public record LinkedPagePart(string Url, string Title, string? Reader, DateTime AddedAt);

    /// <summary>A topic named apart from the map: in the tray, or the Concept that points at it. Not before version 26.</summary>
    /// <param name="Reader">The reader who named it, when one was named.</param>
    public record LooseTopicPart(string Id, string Name, string? Why, string? Reader, DateTime CreatedAt);

    /// <summary>
    /// A Bridge from an explored Concept to a Loose topic, or to another explored Concept. Its stones say which they are.
    /// Not before version 26.
    /// </summary>
    /// <param name="FromId">The Concept its first stone hangs from.</param>
    /// <param name="Reader">The reader who asked for it, when one was named.</param>
    /// <param name="ToId">
    /// For a Bridge between two Concepts, the explored Concept it ends on: one Cross-link runs from its last stone to it.
    /// Null for a Bridge to a Loose topic. Not before version 29.
    /// </param>
    /// <param name="Why">For a Bridge between two Concepts, the reader's steer, when they gave one. Not before version 29.</param>
    /// <param name="ClosingWikipediaLinked">Wikipedia link check for the closing Hop, from version 44.</param>
    /// <param name="ClosingEvidence">The closing Hop’s assessment, from version 45.</param>
    public record BridgePart(
        string Id, string FromId, BridgeReach Reach, string? Reader, DateTime CreatedAt, string? ToId = null, string? Why = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? ClosingWikipediaLinked = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] HopEvidence? ClosingEvidence = null);

    /// <summary>
    /// An Asset kept with the journey, with its file, and the Concepts it supports (ADR 0024). Not before version 30.
    /// </summary>
    /// <param name="ConceptIds">The Concepts it supports, in the order they were linked.</param>
    /// <param name="Data">
    /// Its file, in base64. An import checks it again, and takes only an image it would take itself. Null, with no
    /// <paramref name="Reference"/> either, when its file was missing from the server that exported it, such as after the
    /// database alone was put back: an import then leaves the Asset out, and names it in its answer.
    /// </param>
    /// <param name="Visibility"><c>personal</c> keeps it off a public link, and out of an export without personal text.</param>
    /// <param name="Reader">Who supplied it, when one was named.</param>
    /// <param name="Agent">The agent's token that supplied it, when an agent did.</param>
    /// <param name="Text">A Diagram's Mermaid text, which is the Diagram: it has no <paramref name="Data"/>. Not before version 31.</param>
    /// <param name="Derivation">Where an extracted Asset was found and who wrote it. Not before version 31.</param>
    /// <param name="Map">What a Map is, whole: it has no <paramref name="Data"/>, and no link, which the server that shows it builds. Not before version 39.</param>
    public record AssetPart(
        string Id, AssetKind Kind, AssetOrigin Origin, string Title, string MediaType, int Width, int Height, DateTime AddedAt,
        IReadOnlyList<string> ConceptIds, string? Data,
        [property: JsonConverter(typeof(CamelCaseEnum<Visibility>))] Visibility Visibility,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reader = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Agent = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Text = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DerivationPart? Derivation = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ReferencePart? Reference = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MapDefinition? Map = null)
    {
        /// <summary>In an export, its file, open to read, which goes in the journey's file as <see cref="Data"/>.</summary>
        internal FileStream? File { get; init; }

        internal byte[]? Bytes()
        {
            if (File is null)
            {
                return Data is null ? null : Convert.FromBase64String(Data);
            }

            byte[] bytes = new byte[File.Length];
            File.Position = 0;
            File.ReadExactly(bytes);
            return bytes;
        }
    }

    /// <summary>
    /// Where an image's or PDF's file is, in a file that names it rather than carrying it, as an agent's export does: the
    /// journey and Asset it is kept as, which <c>get_asset</c> gives, and what its bytes must be. An import reads it from
    /// there only for a Person who may read it, or takes it from <c>data</c> when the file carries that too. Not before
    /// version 34.
    /// </summary>
    /// <param name="Size">Its size in bytes.</param>
    /// <param name="Sha256">The SHA-256 of its bytes, in lower-case hex: an import takes only those bytes.</param>
    /// <param name="Retrieve">The MCP tool that gives its bytes.</param>
    public record ReferencePart(Guid JourneyId, Guid AssetId, long Size, string Sha256, string Retrieve = "get_asset");

    /// <summary>Where an extracted Asset was found, and who wrote the Section it was copied from. Not before version 31.</summary>
    /// <param name="ConceptId">The Concept it was found in, while that Concept was on the map.</param>
    /// <param name="ConceptName">That Concept's name when the Asset was copied.</param>
    /// <param name="SectionId">The Section it was found in, as that Section's <c>id</c> in the file, while it was kept.</param>
    /// <param name="At">Where its fence started in that Section's text.</param>
    /// <param name="Version">Which Version of the Concept's text that Section belonged to.</param>
    /// <param name="Model">The AI model that wrote that Section.</param>
    /// <param name="Agent">The agent's token that wrote that Section, when one did.</param>
    /// <param name="Personal">Whether that Section was personal when the Asset was copied.</param>
    public record DerivationPart(
        string? ConceptId, string ConceptName, int? SectionId, int At, int Version, string Model, string? Provider, string? Agent,
        DateTime WrittenAt, bool Personal);

    /// <param name="Model">The AI model that wrote it.</param>
    /// <param name="Wikipedia">What Wikipedia gave it.</param>
    /// <param name="Zotero">What the reader's Zotero library gave it.</param>
    /// <param name="TopicId">The Concept it was made into, if it was.</param>
    /// <param name="Provider">The provider of the model that wrote it, when it is known. Not before version 7.</param>
    /// <param name="Sources">What each of the journey's Sources gave it. Not before version 9.</param>
    /// <param name="Media">Sound, film and documents that go with it, as addresses. Null when none. Not before version 19.</param>
    /// <param name="Id">Its id where it was exported. An import gives it a new one. Not before version 27.</param>
    /// <param name="Agent">
    /// The agent that wrote it through the MCP server, when one did; <paramref name="Model"/> is then what the agent said
    /// it was. Not before version 27.
    /// </param>
    /// <param name="Visibility">
    /// <c>personal</c> keeps it off a public link. Not before version 27: a file without it reads as <c>public</c>.
    /// </param>
    public record SectionPart(
        int Position, string Text, string Model, DateTime WrittenAt, SourceUse Wikipedia, string? TopicId,
        IReadOnlyList<HighlightPart> Highlights, IReadOnlyList<PassagePart> Passages, AssetView? Asset, SourceUse Zotero,
        string? Provider = null, IReadOnlyList<SectionSource>? Sources = null, IReadOnlyList<AssetView>? Media = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Id = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AgentWriter? Agent = null,
        [property: JsonConverter(typeof(CamelCaseEnum<Visibility>))] Visibility? Visibility = null);

    /// <param name="Start">How many characters of the Section come before it, not counting spaces or citations.</param>
    public record HighlightPart(string Words, int Start, string TopicId, DateTime CreatedAt);

    /// <param name="Number">The number the Section's text cites it by.</param>
    /// <param name="Source">
    /// The id of its Source, such as <c>wikipedia</c>. Files before version 9 name Wikipedia or Zotero instead.
    /// </param>
    /// <param name="Text">Empty when <paramref name="TextKeptBack"/>.</param>
    /// <param name="Locator">Which version of the item was read, such as a Wikipedia revision. Not before version 9.</param>
    /// <param name="ItemKey">What the Source knows the item by, such as a Zotero item's key or a page's path.</param>
    /// <param name="Link">Where it leads, built as the browser is given it. Not before version 9.</param>
    /// <param name="TextKeptBack">
    /// Whoever exported it chose to leave the text of the reader's own Sources out of the file. Not before version 9.
    /// </param>
    /// <param name="RevisionId">Files before version 9 only: the Wikipedia revision, or the Zotero item's version.</param>
    /// <param name="ArticleUrl">Wikipedia only, like <paramref name="RevisionUrl"/>.</param>
    /// <param name="CitationKey">Files before version 9 only, where <paramref name="Handle"/> is now.</param>
    /// <param name="Reference">Files before version 9 only, where <paramref name="Byline"/> is now.</param>
    /// <param name="Visibility">
    /// <c>personal</c> keeps its text off a public link. Not before version 27: a file without it reads as <c>public</c>.
    /// A Passage from a personal Source is kept back whatever this says.
    /// </param>
    /// <param name="Paraphrased">
    /// True when its text is an agent's own words for what the item says, not an excerpt. Not before version 41.
    /// </param>
    public record PassagePart(
        int Number, string Source, string Title, string? Heading, string Text, DateTime RetrievedAt,
        string? Locator = null, string? ItemKey = null, string? Byline = null, string? Handle = null,
        Presentation Presentation = Presentation.Prose, string? Link = null, bool TextKeptBack = false,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? RevisionId = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ArticleUrl = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RevisionUrl = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Licence = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CitationKey = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reference = null,
        [property: JsonConverter(typeof(CamelCaseEnum<Visibility>))] Visibility? Visibility = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Paraphrased = false)
    {
        /// <summary>With the same links the browser is given.</summary>
        /// <param name="keepText">
        /// False to leave out its text, if its Source is one of the reader's own or it is marked personal.
        /// </param>
        public static PassagePart From(Passage p, bool keepText = true)
        {
            var shown = View.Of(p);
            bool keptBack = !keepText && p.KeptBack();
            if (keptBack && p.SourceId == SuppliedDocuments.Id)
            {
                // Not even which PDF, whose title is the Asset's own.
                return new(
                    p.Number, p.SourceId, SuppliedDocuments.KeptBackTitle, null, "", p.RetrievedAt, Presentation: p.Presentation,
                    TextKeptBack: true, Visibility: p.Visibility);
            }

            bool wikipedia = p.SourceId == WikipediaSource.Id;
            return new(
                p.Number, p.SourceId, p.Title, p.Heading, keptBack ? "" : p.Text, p.RetrievedAt, p.Locator, p.ItemKey, p.Byline,
                p.Handle, p.Presentation, shown.Link, keptBack,
                ArticleUrl: wikipedia ? shown.ArticleUrl : null, RevisionUrl: shown.RevisionUrl, Licence: shown.Licence,
                Visibility: p.Visibility, Paraphrased: p.Paraphrased);
        }
    }

    /// <param name="Reads">The Cross-link as the sentence it stands for: from, label, to.</param>
    public record CrossLinkPart(string Id, string From, string To, string Label, string Reads, DateTime CreatedAt);

    /// <summary>One time the exporting Person opened a Concept. Other People's Visits stay theirs.</summary>
    public record VisitPart(string ConceptId, DateTime At);

    /// <summary>
    /// Everything in a Knowledge Journey the Person may read, with their own Visits and place, or nothing if there is no such
    /// journey for them.
    /// </summary>
    /// <param name="personalText">
    /// False to leave out the text of Passages from the reader's own Sources, such as their Zotero library, or marked
    /// personal, and Sections marked personal. Whoever exports decides: what those Passages are, and where they come from,
    /// stays.
    /// </param>
    /// <param name="forRepository">
    /// True for a file to commit to a repository: no personal text, no Visits, no place to pick up, no Readers' names or
    /// ids, and dated when the journey last changed, so that exporting it again unchanged gives the same file.
    /// </param>
    /// <param name="assets">
    /// Where the files of its Assets are kept. Without it, and without <paramref name="assetReferences"/>, the file has no
    /// Assets. An Asset whose file is missing goes in with no data, and no reference, so that the file says so.
    /// </param>
    /// <param name="assetReferences">
    /// True for what an agent reads on this server, unless it asks for the files: each image and PDF goes in as a reference
    /// to where its file is, not its bytes, and each Diagram and Map whole. Never for a repository, whose file must be read where
    /// this server isn't.
    /// </param>
    public static Task<JourneyExport?> FindAsync(
        LapillosDb db, Guid journeyId, Guid personId, DateTime now, CancellationToken ct = default, bool personalText = true,
        bool forRepository = false, AssetStore? assets = null, bool assetReferences = false) =>
        // The map and the Assets are as they were at one moment, so that no Asset names a Concept the file hasn't.
        db.ReadTogetherAsync(
            () => ReadAsync(db, journeyId, personId, now, ct, personalText, forRepository, assets, assetReferences), ct);

    private static async Task<JourneyExport?> ReadAsync(
        LapillosDb db, Guid journeyId, Guid personId, DateTime now, CancellationToken ct, bool personalText,
        bool forRepository, AssetStore? assets, bool assetReferences)
    {
        assetReferences &= !forRepository;
        var journey = await db.Journeys.ReadableBy(personId)
            .Include(j => j.Concepts.OrderBy(c => c.Id))
            .ThenInclude(c => c.Sections.OrderBy(s => s.Position))
            .ThenInclude(s => s.Passages.OrderBy(p => p.Number))
            .Include(j => j.Concepts).ThenInclude(c => c.Sections).ThenInclude(s => s.Highlights)
            .Include(j => j.Concepts).ThenInclude(c => c.Pages)
            .Include(j => j.Concepts).ThenInclude(c => c.Events)
            .Include(j => j.Eras)
            .Include(j => j.Visits.Where(v => v.PersonId == personId))
            .Include(j => j.Readings.Where(r => r.PersonId == personId))
            .Include(j => j.CrossLinks.OrderBy(l => l.Id))
            .Include(j => j.LooseTopics.OrderBy(l => l.CreatedAt))
            .Include(j => j.Bridges.OrderBy(b => b.CreatedAt))
            .AsSplitQuery()
            .SingleOrDefaultAsync(j => j.Id == journeyId, ct);
        if (journey is null)
        {
            return null;
        }

        var missing = new HashSet<Guid>();
        if (assets is not null || assetReferences)
        {
            bool personal = personalText && !forRepository;
            journey.Assets.AddRange((await AssetEndpoints.ListAsync(db, journeyId, null, ct)).Where(a => personal || a.Visibility == Visibility.Public));
            // One cut short is as good as missing: an import would refuse the whole journey for it.
            missing.UnionWith(journey.Assets.Where(a => a.Kind.HasFile() && assets?.Has(journeyId, a.Id, a.Size) == false).Select(a => a.Id));
        }

        var carriedTo = await CarriedToAsync(db, journey, ct);
        var files = new Dictionary<Guid, FileStream?>();
        try
        {
            // A Diagram is its text, and a Map its definition, which go in the file whole: neither has a file of its own. A
            // reference names where the file is instead of carrying it.
            foreach (var asset in journey.Assets)
            {
                files[asset.Id] = asset.Kind.HasFile() && !assetReferences && !missing.Contains(asset.Id) ? assets!.Open(journeyId, asset.Id) : null;
            }

            return Of(journey, now, personalText, personId, forRepository, files, carriedTo, assetReferences, missing);
        }
        catch
        {
            // Nobody has the export yet to close them.
            foreach (var file in files.Values.OfType<FileStream>())
            {
                await file.DisposeAsync();
            }

            throw;
        }
    }

    /// <summary>
    /// For each Diagram kept from a Section of an earlier Version, which no file carries, the current Section carried from
    /// it unchanged, if there is one: the file names that copy as where it was found, so that an import binds it again and
    /// keeping that Diagram there finds it rather than making another.
    /// </summary>
    private static async Task<Dictionary<Guid, int>> CarriedToAsync(LapillosDb db, KnowledgeJourney journey, CancellationToken ct)
    {
        var current = journey.Concepts.SelectMany(c => c.Sections).Select(s => s.Id).ToHashSet();
        var carried = new Dictionary<Guid, int>();
        var copies = new Dictionary<int, SectionCopies>();
        foreach (var asset in journey.Assets)
        {
            if (asset is not { FromSectionId: { } from, FromConceptId: { } concept } || current.Contains(from))
            {
                continue;
            }

            if (!copies.TryGetValue(concept, out var ofConcept))
            {
                copies[concept] = ofConcept = await SectionCopies.OfConceptAsync(db, concept, ct);
            }

            if (ofConcept.With(from).Where(current.Contains).Order().FirstOrDefault() is var copy and > 0)
            {
                carried[asset.Id] = copy;
            }
        }

        return carried;
    }

    /// <param name="personId">Whose Visits and place go in the file: the owner's when left out.</param>
    /// <param name="assetFiles">
    /// The journey's Assets that go in the file, by Asset, with their open files, or null for one whose file is missing. Those not
    /// here stay out.
    /// </param>
    /// <param name="carriedTo">
    /// For a Diagram kept from a Section of an earlier Version, the current Section carried from it, named in its place.
    /// </param>
    /// <param name="assetReferences">Whether each image and PDF goes in as a reference to its file rather than its bytes.</param>
    /// <param name="missing">Those whose file is missing, which get no reference: there is nothing to refer to.</param>
    public static JourneyExport Of(
        KnowledgeJourney journey, DateTime now, bool personalText = true, Guid? personId = null, bool forRepository = false,
        IReadOnlyDictionary<Guid, FileStream?>? assetFiles = null, IReadOnlyDictionary<Guid, int>? carriedTo = null,
        bool assetReferences = false, IReadOnlySet<Guid>? missing = null)
    {
        personalText &= !forRepository;
        var whose = personId ?? journey.OwnerId;
        // A Concept whose whole text stays out is one the reader of the file has yet to explore, and no Bridge ends on it.
        var untold = personalText
            ? []
            : journey.Concepts.Where(c => c.ExploredAt is not null && c.Sections.TrueForAll(s => s.Visibility == Visibility.Personal)).ToHashSet();
        return new(
            FormatName, CurrentVersion, forRepository ? journey.UpdatedAt : now,
            new(journey.Id, journey.Root.Name, journey.StartedAt, journey.UpdatedAt, journey.Subject, journey.UseWikipedia,
                !forRepository && journey.LastReadBy(whose) is { } id ? View.Id(id) : null, journey.UseZotero, journey.Sources,
                journey.Goal),
            // A file has each Concept after the one it grew from.
            [.. KnowledgeJourney.ParentsFirst(journey.Concepts).Select(c => new ConceptPart(
                View.Id(c), c.Name, c.Why, c.Parent is null ? null : View.Id(c.Parent), c.Origin, c.Side, c.Tone,
                c.ExploredAt is null || untold.Contains(c) ? ExplorationStatus.Unexplored : ExplorationStatus.Reading, c.Summary,
                c.SuggestedAt, untold.Contains(c) ? null : c.ExploredAt, c.OpenedAt,
                [.. c.Sections.Where(s => personalText || s.Visibility == Visibility.Public)
                    .OrderBy(s => s.Position)
                    .Select((s, position) => new SectionPart(
                    position, s.Text, s.Model, s.WrittenAt, s.Wikipedia, s.Topic is null ? null : View.Id(s.Topic),
                    [.. s.Highlights.OrderBy(h => h.Id).Select(h => new HighlightPart(h.Words, h.Start, View.Id(h.Topic), h.CreatedAt))],
                    [.. s.Passages.OrderBy(p => p.Number).Select(p => PassagePart.From(p, personalText))],
                    s.Asset is null ? null : View.Of(s.Asset),
                    s.Zotero,
                    s.Provider,
                    s.Sources,
                    View.Of(s.Media),
                    s.Id,
                    Writer(s.Agent),
                    s.Visibility))],
                forRepository ? null : c.Reader,
                personalText || c.Anchor is not { } item || !SourceCatalog.IsPersonal(item.SourceId, item.ItemKey) ? c.Anchor : null,
                c.OtherNames.Count == 0 ? null : c.OtherNames,
                c.BridgeId is { } bridgeId ? $"b{bridgeId:N}" : null,
                c.HopLabel,
                c.LooseTopicId is { } looseId ? $"t{looseId:N}" : null,
                !personalText || c.Pages.Count == 0 ? null
                    : [.. c.Pages.OrderBy(p => p.Id).Select(p => new LinkedPagePart(p.Url, p.Title, p.Reader, p.AddedAt))],
                c.MergedNames.Count == 0 ? null : c.MergedNames,
                Timelines.Shown(c.Events, new(c.Sections), personalText ? Timelines.Reader.OfAll : Timelines.Reader.OfPublic) is not { Count: > 0 } events ? null
                    : [.. events.Select(e => new EventPart(
                        e.Event.Name, e.Event.Date, e.Event.WrittenAt, e.Event.Visibility, e.Event.Quote, Writer(e.Event.Agent), e.Event.Model))], c.WikipediaLinked, c.HopEvidence?.Visible(personalText)))],
            [.. journey.CrossLinks.Select(l => new CrossLinkPart(
                $"l{l.Id}", View.Id(l.From), View.Id(l.To), l.Label, $"{l.From.Name} {l.Label} {l.To.Name}", l.CreatedAt))],
            forRepository ? [] : [.. journey.Visits.Where(v => v.PersonId == whose).OrderBy(v => v.Id).Select(v => new VisitPart(View.Id(v.Concept), v.At))],
            [.. journey.LooseTopics.OrderBy(l => l.CreatedAt).ThenBy(l => l.Id)
                .Select(l => new LooseTopicPart($"t{l.Id:N}", l.Name, l.Why, forRepository ? null : l.Reader, l.CreatedAt))],
            [.. journey.Bridges.OrderBy(b => b.CreatedAt).ThenBy(b => b.Id)
                .Select(b => new BridgePart(
                    $"b{b.Id:N}", View.Id(b.From), b.Reach, forRepository ? null : b.Reader, b.CreatedAt,
                    b.To is { } to && !untold.Contains(to) ? View.Id(to) : null, b.Why,
                    b.To is not null && !untold.Contains(b.To) ? b.ClosingWikipediaLinked : null,
                    b.To is not null && !untold.Contains(b.To) ? b.ClosingEvidence?.Visible(personalText) : null))],
            [.. journey.Assets.OrderBy(a => a.AddedAt).ThenBy(a => a.Id)
                .Where(a => (personalText || a.Visibility == Visibility.Public) && assetFiles?.ContainsKey(a.Id) == true)
                .Select(a => new AssetPart(
                    $"a{a.Id:N}", a.Kind, a.Origin, a.Title, a.MediaType, a.Width, a.Height, a.AddedAt,
                    [.. a.Associations.OrderBy(x => x.Id).Select(x => View.Id(x.Concept))],
                    null,
                    a.Visibility, forRepository ? null : a.Reader, a.AgentName, a.Text,
                    a.Derivation is { } from
                        ? new DerivationPart(
                            a.FromConceptId is { } concept ? View.Id(concept) : null, from.ConceptName,
                            carriedTo?.TryGetValue(a.Id, out int copy) == true ? copy : a.FromSectionId, from.At,
                            from.Version, from.Model, from.Provider, from.Agent, from.WrittenAt, from.Personal)
                        : null,
                    assetReferences && a.Kind.HasFile() && missing?.Contains(a.Id) != true ? new ReferencePart(journey.Id, a.Id, a.Size, a.Sha256) : null,
                    a.Map)
                { File = assetFiles![a.Id] })],
            journey.Eras.Count == 0 ? null
                : [.. Timelines.InOrder(journey.Eras).Select(e => new EraPart(
                    e.Name, e.Date, e.WrittenAt, e.Concept is null ? null : View.Id(e.Concept), Writer(e.Agent), e.Model))]);

        AgentWriter? Writer(AgentWriter? agent) => forRepository && agent is not null ? agent with { ReaderId = null, Reader = null } : agent;
    }

    /// <summary>
    /// A name for the downloaded file, from the starting Concept and the day, such as
    /// <c>lapillos-black-holes-2026-12-12.json</c>. Keeps letters and digits in any script, and nothing a file system
    /// might refuse.
    /// </summary>
    public static string FileName(string journeyName, DateTime day) => $"lapillos-{Slug(journeyName)}-{day:yyyy-MM-dd}.json";

    /// <summary>A name for a file to commit to a repository, such as <c>black-holes.lapillos.json</c>, with no date.</summary>
    public static string RepositoryFileName(string journeyName) => $"{Slug(journeyName)}.lapillos.json";

    private static string Slug(string journeyName)
    {
        var name = new StringBuilder();
        foreach (char c in journeyName.Normalize(NormalizationForm.FormC))
        {
            if (char.IsLetterOrDigit(c))
            {
                name.Append(char.ToLowerInvariant(c));
            }
            else if (name.Length > 0 && name[^1] != '-')
            {
                name.Append('-');
            }
        }
        string slug = name.ToString().Trim('-');
        if (slug.Length > 60)
        {
            slug = slug[..60].TrimEnd('-');
        }

        return slug.Length == 0 ? "journey" : slug;
    }
}
