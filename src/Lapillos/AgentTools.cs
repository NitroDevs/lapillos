using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.EntityFrameworkCore;

using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Lapillos;

/// <summary>A Concept's text, as an agent reads it.</summary>
/// <param name="Version">Which Version of its text this is.</param>
public record ConceptTextView(string ConceptId, string Name, int? Version, IReadOnlyList<SectionView> Sections);

/// <summary>One time the Person opened a Concept.</summary>
public record VisitView(string ConceptId, string Name, DateTime At);

/// <summary>Where the Person is reading a journey: their place to pick up again, and their Visits since a time, latest first.</summary>
public record ReadingNowView(string? LastReadId, IReadOnlyList<VisitView> Visits);

/// <summary>What a write tool changed: the Concept or Section it added or wrote again, or the Cross-link it added.</summary>
/// <param name="LinksLeftOut">The Passages of the Section kept without their link, as it isn't one the app may show, and why.</param>
public record AgentWriteView(
    string? ConceptId = null, ConceptView? Concept = null, SectionView? Section = null, CrossLinkView? CrossLink = null,
    int? Version = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ProblemAt>? LinksLeftOut = null);

/// <summary>Why a tool refused, as its result's text: what the api would answer, with every problem a check found.</summary>
/// <param name="RetryAfter">For a limit: in how many seconds to try again.</param>
public record ToolRefusal(int Status, string Code, string Message, IReadOnlyList<ProblemAt>? Problems = null, int? RetryAfter = null);

/// <summary>
/// The tools agents call through <c>/mcp</c> (ADR 0017). Every call is the token's Person, with the same rules as in the
/// app: their own journeys and those shared with everyone, 404 for anything else, 403 on a journey shared to read, 423
/// under someone else's lock and 409 on a Concept being written. What an agent reads keeps personal text back, as a public
/// link does, unless its token was made to include it.
/// </summary>
[McpServerToolType]
public static class AgentTools
{
    private const string Journey = "The journey's id, a GUID.";
    private const string ConceptIdIs = "A Concept's id, such as c12.";
    internal const string ForAsk = "The askId from take_ask or wait_for_ask, when writing for one. Refused once it is cancelled.";

    // Reading.

    [McpServerTool(Name = "list_journeys", ReadOnly = true, Idempotent = true)]
    [Description("The Person's own journeys, or those other People shared with everyone, latest first: like the Library.")]
    public static async Task<CallToolResult> ListJourneys(
        IHttpContextAccessor accessor,
        [Description("mine (the default) or shared.")] string? whose = null,
        [Description("Only journeys of this Subject, such as Physics.")] Subject? subject = null,
        [Description("The archived journeys instead of the rest.")] bool archived = false,
        [Description("How many to skip, to read on.")] int skip = 0,
        [Description("How many to give, at most 60.")] int take = JourneyLibrary.MaxTake,
        CancellationToken ct = default)
    {
        var (http, me) = Caller(accessor);
        if (!Enum.TryParse(whose ?? nameof(Whose.Mine), ignoreCase: true, out Whose which) || !Enum.IsDefined(which))
        {
            return Refused(StatusCodes.Status400BadRequest, JourneyAccessCodes.WhoseInvalid, "Ask for whose mine or shared.");
        }

        return Answer(await JourneyLibrary.FindAsync(
            Db(http), me.Person.Id, DateTime.UtcNow, subject, null, JourneySort.Latest, Math.Max(0, skip), Math.Clamp(take, 1, JourneyLibrary.MaxTake),
            ct, which, archived), JourneyEndpoints.Json);
    }

    [McpServerTool(Name = "search", ReadOnly = true, Idempotent = true)]
    [Description(
        "Finds Concepts by words in their names, summaries and text, across the journeys the Person may read. A Concept with " +
        "a personal Section is found by its text only through a token that includes personal text.")]
    public static async Task<CallToolResult> Search(
        IHttpContextAccessor accessor,
        [Description("The words to look for: at most 500 characters.")] string query,
        [Description("Only journeys of this Subject.")] Subject? subject = null,
        CancellationToken ct = default)
    {
        var (http, me) = Caller(accessor);
        if (query is { Length: > ConceptSearch.MaxText })
        {
            string problem = $"The query is at most {ConceptSearch.MaxText} characters.";
            return Refused(StatusCodes.Status400BadRequest, "queryInvalid", problem, [new("$.query", problem)]);
        }

        return Answer(await ConceptSearch.FindAsync(
            Db(http), me.Person.Id, query, subject, null, ct, withPersonalText: me.IncludesPersonal), JourneyEndpoints.Json);
    }

    [McpServerTool(Name = "get_journey", ReadOnly = true, Idempotent = true)]
    [Description("A journey's map: its Concepts, Connections, Cross-links and Bridges, without their text.")]
    public static async Task<CallToolResult> GetJourney(
        IHttpContextAccessor accessor, JourneyWriter writer, TimeProvider time, SourceAccess access,
        [Description(Journey)] Guid journeyId,
        CancellationToken ct = default)
    {
        var (http, me) = Caller(accessor);
        var db = Db(http);
        if (await CheckAsync(http, me, journeyId, JourneyAccess.Read, ct) is { } refused)
        {
            return refused;
        }

        if (await writer.FindAsync(journeyId, me.Person.Id) is not { } journey)
        {
            return NotFound();
        }

        var names = await JourneyAccessRules.NamesAsync(db, [journey.OwnerId], ct);
        var view = View.Of(journey, me.Person, new OwnerView(journey.OwnerId, names.GetValueOrDefault(journey.OwnerId, ""))) with
        {
            Lock = await JourneyLocks.ViewAsync(db, JourneyLocks.Of(journey, time.GetUtcNow().UtcDateTime), ct),
            Listed = await PublicLinks.Listed(db).AnyAsync(j => j.Id == journeyId, ct),
        };
        return Answer(ForAgent(view, me.IncludesPersonal ? access.For(me.Person) : null), JourneyEndpoints.Json);
    }

    private static JourneyView ForAgent(JourneyView view, SourceGrant? grant) => view with
    {
        Concepts = [.. view.Concepts.Select(c => grant is null ? WithoutPersonalItem(c)
            : c with { HopEvidence = c.HopEvidence?.ForAgent(grant) })],
        Bridges = view.Bridges?.Select(b => b with { ClosingEvidence = b.ClosingEvidence?.ForAgent(grant) }).ToList(),
    };

    /// <summary>
    /// A Concept without the item of a personal Source it was started from, or the pages readers added, as a public link
    /// shows it.
    /// </summary>
    private static ConceptView WithoutPersonalItem(ConceptView c) => c with
    {
        HopEvidence = c.HopEvidence?.Visible(false),
        Anchor = c.Anchor is { } anchor && SourceCatalog.IsPersonal(anchor.SourceId, anchor.ItemKey) ? null : c.Anchor,
        Pages = null,
    };

    [McpServerTool(Name = "read_concept", ReadOnly = true, Idempotent = true)]
    [Description(
        "A Concept's text: its Sections, each with its id, writer, visibility and the Passages it cites. The current " +
        "Version, or an earlier one. Personal text is kept back unless the token includes it.")]
    public static async Task<CallToolResult> ReadConcept(
        IHttpContextAccessor accessor, SourceAccess access,
        [Description(Journey)] Guid journeyId,
        [Description(ConceptIdIs)] string conceptId,
        [Description("An earlier Version of its text. The current one when left out.")] int? version = null,
        CancellationToken ct = default)
    {
        var (http, me) = Caller(accessor);
        var db = Db(http);
        if (await CheckAsync(http, me, journeyId, JourneyAccess.Read, ct) is { } refused)
        {
            return refused;
        }

        int id = JourneyEndpoints.IdOf(conceptId);
        var concept = await db.Journeys.ReadableBy(me.Person.Id).Where(j => j.Id == journeyId)
            .SelectMany(j => j.Concepts).Where(c => c.Id == id)
            .Select(c => new { c.Name, Version = c.Sections.Select(s => (int?)s.Version).FirstOrDefault() })
            .FirstOrDefaultAsync(ct);
        if (concept is null)
        {
            return NotFound();
        }

        int? shown = version ?? concept.Version;
        var sections = shown is { } v ? await ConceptVersions.SectionsAsync(db, journeyId, me.Person.Id, id, v, ct) : [];
        if (version is not null && sections.Count == 0)
        {
            return NotFound();
        }

        if (!me.IncludesPersonal && shown != concept.Version)
        {
            // The same text is as personal in an earlier Version as in the current one.
            var marks = await SectionMarks.OfConceptAsync(db, id, ct);
            sections.RemoveAll(s => marks.IsPersonal(s.Id));
            foreach (var (s, p) in sections.SelectMany(s => s.Passages.Select(p => (s, p))))
            {
                p.Visibility = p.Visibility == Visibility.Personal || marks.IsPersonal(s.Id, p.Number) ? Visibility.Personal : Visibility.Public;
            }
        }

        var grant = access.For(me.Person);
        return Answer(
            new ConceptTextView(conceptId, concept.Name, shown, [.. sections.Where(s => Shows(me, s)).Select(s => Read(me, grant, s))]),
            JourneyEndpoints.Json);
    }

    [McpServerTool(Name = "reading_now", ReadOnly = true, Idempotent = true)]
    [Description(
        "Where the Person is reading a journey: their place to pick up again, and the Concepts they opened since a time, " +
        "latest first. Ask again to follow them.")]
    public static async Task<CallToolResult> ReadingNow(
        IHttpContextAccessor accessor, JourneyWriter writer,
        [Description(Journey)] Guid journeyId,
        [Description("Visits since this time, in UTC. The last day when left out.")] DateTime? since = null,
        CancellationToken ct = default)
    {
        var (http, me) = Caller(accessor);
        var db = Db(http);
        if (await CheckAsync(http, me, journeyId, JourneyAccess.Read, ct) is { } refused)
        {
            return refused;
        }

        if (await writer.FindAsync(journeyId, me.Person.Id) is not { } journey)
        {
            return NotFound();
        }

        var from = since?.ToUniversalTime() ?? DateTime.UtcNow.AddDays(-1);
        var visits = await db.Journeys.Where(j => j.Id == journeyId).SelectMany(j => j.Visits)
            .Where(v => v.PersonId == me.Person.Id && v.At >= from)
            .OrderByDescending(v => v.At).Take(100)
            .Select(v => new VisitView("c" + v.Concept.Id, v.Concept.Name, v.At))
            .ToListAsync(ct);
        return Answer(
            new ReadingNowView(journey.LastReadBy(me.Person.Id) is { } last ? View.Id(last) : null, visits), JourneyEndpoints.Json);
    }

    [McpServerTool(Name = "export_journey", ReadOnly = true, Idempotent = true)]
    [Description(
        "A whole journey as one file, in the shape get_schema gives, with its Assets: each Diagram and map whole, and each image or " +
        "PDF as a reference whose bytes get_asset gives, which only this server can follow. withFiles puts the bytes in the " +
        "file instead, as the app's export does, to keep, edit or import anywhere: up to 20 MB, so ask for it only to save " +
        "it. One whose file is missing from the server is there by its title, with neither reference nor data, and an import " +
        "leaves it out. Personal Assets only for the journey's owner through a token that includes personal text. forRepository gives " +
        "a file to commit with code as name.lapillos.json: public Assets with their bytes, in a stable order, without " +
        "personal text or who read it. A file larger than an import takes is refused, never cut short.")]
    public static async Task<CallToolResult> ExportJourney(
        IHttpContextAccessor accessor, AssetStore store, SourceAccess access,
        [Description(Journey)] Guid journeyId,
        [Description("A file to commit with a repository's code, which carries the bytes of public images and PDFs.")] bool forRepository = false,
        [Description("Each image's and PDF's bytes in the file, in base64, instead of a reference.")] bool withFiles = false,
        CancellationToken ct = default)
    {
        var (http, me) = Caller(accessor);
        var db = Db(http);
        var (found, refusal) = await JourneyAccessRules.CheckAsync(
            db, http.RequestServices.GetRequiredService<TimeProvider>(), journeyId, me.Person.Id, JourneyAccess.Read, heedLock: false, ct);
        if (refusal is not null)
        {
            return Refused(refusal);
        }

        // Only the owner has personal text in an export, and only through a token that includes it.
        bool personal = me.IncludesPersonal && found == JourneyAccess.Owner;
        if (await JourneyExport.FindAsync(
            db, journeyId, me.Person.Id, DateTime.UtcNow, ct, personal, forRepository, store, assetReferences: !withFiles) is not { } export)
        {
            return NotFound();
        }

        if (personal && access.For(me.Person) is { All: false } grant)
        {
            export = export with
            {
                Concepts = [.. export.Concepts.Select(c => c with { HopEvidence = c.HopEvidence?.ForAgent(grant) })],
                Bridges = export.Bridges?.Select(b => b with { ClosingEvidence = b.ClosingEvidence?.ForAgent(grant) }).ToList(),
            };
        }

        http.Response.RegisterForDispose(export);
        await using var size = new CountingStream();
        await export.WriteAsync(size, ct);
        // Whole or not at all: a file larger than an import takes is refused, never cut short.
        return size.Written > JourneyImport.MaxBytes
            ? Refused(StatusCodes.Status413PayloadTooLarge, "exportTooLarge",
                $"This journey's file would be larger than {JourneyImport.MaxBytes / 1024 / 1024} MB, the most an import takes, " +
                "so it isn't given. Read it in parts with get_journey, read_concept and get_asset.")
            : new CallToolResult { Content = [new TextContentBlock { Text = AnswerFile.Of(http, export.WriteAsync) }] };
    }

    [McpServerTool(Name = "get_schema", ReadOnly = true, Idempotent = true)]
    [Description(
        "The JSON Schema of a journey file, which import_journey takes and export_journey gives, and whose parts the other " +
        "tools take and give. It changes with the data version.")]
    public static CallToolResult GetSchema() =>
        new() { Content = [new TextContentBlock { Text = JourneyImport.Schema().ToJsonString(new JsonSerializerOptions { WriteIndented = true }) }] };

    // Writing, with a write token while Mcp:Write is on.

    [McpServerTool(Name = "import_journey", Destructive = false)]
    [Description(
        "Makes a new journey of the Person's from a whole journey file, as Import in the app does. Every problem is " +
        "reported with where it is. assetsLeftOut in the answer names the images and PDFs whose files were already missing " +
        "where the journey was exported, which the new journey is without, and " +
        "linksLeftOut the Passages kept without their link, and why.")]
    public static async Task<CallToolResult> ImportJourney(
        IHttpContextAccessor accessor, JourneyWriter writer, SourceRegistry sources, SourceAccess access, AssetStore store,
        [Description("The journey file, as get_schema describes it.")] JsonElement journey, CancellationToken ct = default)
    {
        var (http, me) = Caller(accessor);
        // As it was sent, so that an export within the limit isn't pushed past it by escaping its text again.
        byte[] file = System.Text.Encoding.UTF8.GetBytes(journey.GetRawText());
        if (file.Length > JourneyImport.MaxBytes)
        {
            return Refused(StatusCodes.Status413PayloadTooLarge, "tooLarge",
                $"This journey is larger than {JourneyImport.MaxBytes / 1024 / 1024} MB, the most a journey can be.");
        }

        try
        {
            var grant = access.For(me.Person);
            var export = JourneyImport.Read(file);
            var (made, lastRead) = JourneyImport.Build(
                export, me.Person.Id, DateTime.UtcNow, [.. sources.All.Select(s => s.Manifest.Id).Where(grant.MayUse)],
                JourneyImport.MayLink(sources), agent: me.Name);
            // An image or PDF named by reference is read where it is kept, as get_asset would give it to this token.
            await JourneyImport.ReadReferencedAsync(made, Db(http), store, me.Person.Id, me.IncludesPersonal, ct);
            await writer.ImportAsync(made, lastRead);
            return Answer(
                ForAgent(View.Of(made, me.Person, new OwnerView(me.Person.Id, me.Person.Name)), me.IncludesPersonal ? grant : null) with
                {
                    AssetsLeftOut = JourneyImport.LeftOut(export),
                    LinksLeftOut = JourneyImport.LinksLeftOut(export, JourneyImport.MayLink(sources)),
                },
                JourneyEndpoints.Json);
        }
        catch (ImportException e)
        {
            return Invalid(e);
        }
    }

    [McpServerTool(Name = "start_journey", Destructive = false)]
    [Description("Starts a new journey of the Person's with one Concept, unexplored, ready for add_section and add_concept.")]
    public static async Task<CallToolResult> StartJourney(
        IHttpContextAccessor accessor, JourneyWriter writer, SourceRegistry registry, SourceAccess access,
        [Description("The starting Concept's name, at most 200 characters.")] string name,
        [Description("The ids of Sources the app writes from later, such as git or wikipedia. The Person's defaults when left out.")]
        IReadOnlyList<string>? sources = null,
        [Description("What the journey should help its reader understand: one line of at most 300 characters.")] string? goal = null,
        CancellationToken ct = default)
    {
        var (http, me) = Caller(accessor);
        if (!KnowledgeJourney.GoalFrom(goal, out string? kept))
        {
            return Refused(StatusCodes.Status400BadRequest, JourneyAccessCodes.GoalInvalid,
                $"A goal is one line of at most {MapLimits.Goal} characters, with no web address.");
        }

        if (MapLimits.Line(name, MapLimits.StartName) is not { Length: > 0 } line)
        {
            return Refused(StatusCodes.Status400BadRequest, "nameInvalid",
                $"A journey starts with a name of at most {MapLimits.StartName} characters on one line, with no web address.");
        }

        var grant = access.For(me.Person);
        var chosen = sources is null && await DefaultSources.OfAsync(Db(http), me.Person.Id, ct) is { } defaults
            ? [.. DefaultSources.Usable(defaults, registry, grant)]
            : registry.Usable(sources).Where(grant.MayUse).ToList();
        var journey = await writer.StartAsync(
            line, me.Person.Id, chosen, me.Person.ReaderName, null, kept, new(StartWay.Agent, Agent: me.Name));
        return Answer(View.Of(journey, me.Person, new OwnerView(me.Person.Id, me.Person.Name)), JourneyEndpoints.Json);
    }

    [McpServerTool(Name = "add_concept", Destructive = false)]
    [Description(
        "Adds a Concept under one on the map, marked as an agent's, unexplored until add_section gives it text. Refused " +
        "when the map has a Concept by that name already: its id comes back.")]
    public static async Task<CallToolResult> AddConcept(
        IHttpContextAccessor accessor, JourneyWriter writer,
        [Description(Journey)] Guid journeyId,
        [Description("The Concept it goes under, such as c12.")] string parentId,
        [Description("Its name: one line of at most 60 characters.")] string name,
        [Description("Why it is worth a look from its parent: one line of at most 80 characters.")] string why,
        [Description("The item of an explorable Source it is about, such as a project in a repository.")] ConceptAnchor? anchor = null,
        [Description(ForAsk)] Guid? askId = null,
        CancellationToken ct = default)
    {
        var (http, me) = Caller(accessor);
        if (await CheckAsync(http, me, journeyId, JourneyAccess.Edit, ct) is { } refused)
        {
            return refused;
        }

        var (ask, notYours) = await AgentAskTools.ForAsync(http, me, askId, journeyId, adds: true, ct);
        if (notYours is not null)
        {
            return notYours;
        }

        if (ask is { Kind: not Ask.Explore } && (ask.Kind != Ask.Topics || !ask.ConceptIds.Contains(JourneyEndpoints.IdOf(parentId))))
        {
            return Refused(StatusCodes.Status409Conflict, "wrongAsk", "Use add_concept under the Concept of a More topics ask.");
        }

        // A call can give null for either.
        (name, why) = ($"{name}", $"{why}");
        if (Lines(("name", name, MapLimits.Name, true), ("why", why, MapLimits.Why, false)) is { } invalid)
        {
            return invalid;
        }

        ConceptAnchor? checkedAnchor;
        try
        {
            checkedAnchor = JourneyImport.AgentAnchor(anchor, name);
        }
        catch (ImportException e)
        {
            return Invalid(e);
        }

        return Written(await writer.AddConceptByAgentAsync(
            journeyId, me.Person.Id, JourneyEndpoints.IdOf(parentId), name.Trim(), why.Trim(), me.Person.ReaderName, checkedAnchor, ask));
    }

    [McpServerTool(Name = "add_section", Destructive = false)]
    [Description(
        "Adds a Section to the end of a Concept's text, marked as written by this agent. The first makes an unexplored " +
        "Concept explored. Each Passage it cites, and the Section itself, must say whether it is public or personal. A " +
        "Passage from search_sources or search_document can be cited as { ref, number } instead, which the server fills in. " +
        "For a page on the public web, give source \"pages\", its https address as itemKey and the site as byline, and set " +
        "paraphrased when the text is your own words rather than an excerpt. linksLeftOut in the answer names each Passage " +
        "kept without its link, and why. One that cites a PDF kept with the journey is personal: only the owner may add it as public, through a token that " +
        "includes personal text.")]
    public static async Task<CallToolResult> AddSection(
        IHttpContextAccessor accessor, JourneyWriter writer, SourceRegistry sources, AgentPassageRefs refs,
        [Description(Journey)] Guid journeyId,
        [Description(ConceptIdIs)] string conceptId,
        [Description("The Section: its text, the model that wrote it, its visibility and the Passages it cites.")] AgentSectionPart section,
        [Description("For the first public Section, supply a public one-sentence description for the stone, including the starting Concept. At most 160 characters. Ignored on later Sections or when already set.")] string? summary = null,
        [Description(ForAsk)] Guid? askId = null,
        CancellationToken ct = default)
    {
        var (http, me) = Caller(accessor);
        if (await CheckAsync(http, me, journeyId, JourneyAccess.Edit, ct) is { } refused)
        {
            return refused;
        }

        var (ask, notYours) = await AgentAskTools.ForAsync(http, me, askId, journeyId, adds: true, ct);
        if (notYours is not null)
        {
            return notYours;
        }

        if (ask is { Kind: not Ask.Explore } && (ask.Kind == Ask.Topics || !ask.ConceptIds.Contains(JourneyEndpoints.IdOf(conceptId)) || ask.WrittenAt is not null))
        {
            return Refused(StatusCodes.Status409Conflict, "wrongAsk", "Add one Section to the Concept of a Question or Tell me more ask.");
        }

        if (ask is { Kind: Ask.Question, Words: { } words } && !string.IsNullOrWhiteSpace(section.Text))
        {
            section = section with
            {
                Text = $"### {ConceptGenerator.AsPlainText(words)}\n\n{section.Text}",
                Visibility = ask.Documents is { Count: > 0 } ? Visibility.Personal : section.Visibility,
            };
        }

        if (Lines(("summary", summary, MapLimits.Summary, summary is not null)) is { } invalid)
        {
            return invalid;
        }

        Section checkedSection;
        try
        {
            checkedSection = JourneyImport.AgentSection(Filled(refs, me, section), conceptId, DateTime.UtcNow, JourneyImport.MayLink(sources));
        }
        catch (ImportException e)
        {
            return Invalid(e);
        }

        // Even an answer without a citation may use the chosen PDFs. Keep it out of later non-PDF requests.
        if (ask?.Documents is { Count: > 0 } && !checkedSection.DrawsOnDocuments)
        {
            checkedSection.Sources.Add(new(SuppliedDocuments.Id, SourceUse.NothingSuitable));
        }

        int concept = JourneyEndpoints.IdOf(conceptId);
        var result = await writer.AddSectionByAgentAsync(
            journeyId, new(me.Person.Id, me.IncludesPersonal), concept, checkedSection, me.Writer, summary?.Trim(), ask);
        return result.Change == AgentChange.WrittenByOthers
            ? await AgentAskTools.ExploredMeanwhileAsync(http, me, ask!, ct)
            : Written(result, linksLeftOut: JourneyImport.LinksLeftOut(section, JourneyImport.MayLink(sources)));
    }

    [McpServerTool(Name = "add_cross_link", Destructive = false)]
    [Description(
        "Joins two Concepts with a Cross-link, which reads as a sentence: from, label, to. Refused when they are already " +
        "joined, by a Connection or a Cross-link.")]
    public static async Task<CallToolResult> AddCrossLink(
        IHttpContextAccessor accessor, JourneyWriter writer,
        [Description(Journey)] Guid journeyId,
        [Description(ConceptIdIs)] string fromId,
        [Description(ConceptIdIs)] string toId,
        [Description("A verb phrase of at most 60 characters, such as \"is measured by\".")] string label,
        CancellationToken ct = default)
    {
        var (http, me) = Caller(accessor);
        if (await CheckAsync(http, me, journeyId, JourneyAccess.Edit, ct) is { } refused)
        {
            return refused;
        }

        return Lines(("label", label, MapLimits.Label, true)) is { } invalid
            ? invalid
            : Written(await writer.AddCrossLinkByAgentAsync(
                journeyId, me.Person.Id, JourneyEndpoints.IdOf(fromId), JourneyEndpoints.IdOf(toId), label.Trim()));
    }

    [McpServerTool(Name = "revise_section", Destructive = false)]
    [Description(
        "Writes one of this agent's own Sections again. The Concept's text becomes a new Version, and the text it had is " +
        "kept as an earlier one. Only a Section an agent wrote for this Person, in the current text, can be. A personal one " +
        "is made public only for the journey's owner, through a token that includes personal text.")]
    public static async Task<CallToolResult> ReviseSection(
        IHttpContextAccessor accessor, JourneyWriter writer, SourceRegistry sources, AgentPassageRefs refs,
        [Description(Journey)] Guid journeyId,
        [Description("The Section's id, as read_concept gives it.")] int sectionId,
        [Description("The Section as it should be now, whole.")] AgentSectionPart section,
        CancellationToken ct = default)
    {
        var (http, me) = Caller(accessor);
        if (await CheckAsync(http, me, journeyId, JourneyAccess.Edit, ct) is { } refused)
        {
            return refused;
        }

        Section checkedSection;
        try
        {
            checkedSection = JourneyImport.AgentSection(Filled(refs, me, section), $"section {sectionId}", DateTime.UtcNow, JourneyImport.MayLink(sources));
        }
        catch (ImportException e)
        {
            return Invalid(e);
        }

        return Written(await writer.ReviseSectionByAgentAsync(
            journeyId, new(me.Person.Id, me.IncludesPersonal), sectionId, checkedSection, me.Writer),
            linksLeftOut: JourneyImport.LinksLeftOut(section, JourneyImport.MayLink(sources)));
    }

    [McpServerTool(Name = "rename_journey", Destructive = false, Idempotent = true)]
    [Description("Renames the journey and its Start together. Only the owner may do this. Existing text stays as written.")]
    public static async Task<CallToolResult> RenameJourney(
        IHttpContextAccessor accessor, JourneyWriter writer,
        [Description(Journey)] Guid journeyId,
        [Description("The new name, up to 200 characters with no web address.")] string name,
        CancellationToken ct = default)
    {
        var (http, me) = Caller(accessor);
        if (await CheckAsync(http, me, journeyId, JourneyAccess.Owner, ct) is { } refused)
        {
            return refused;
        }

        return MapLimits.Line(name, MapLimits.StartName) is { Length: > 0 } line
            ? Written(await writer.RenameJourneyAsync(journeyId, me.Person.Id, line), me.IncludesPersonal)
            : Refused(StatusCodes.Status400BadRequest, JourneyAccessCodes.StartNameInvalid,
                $"Give the journey a name of up to {MapLimits.StartName} characters with no web address.");
    }

    [McpServerTool(Name = "revise_concept", Destructive = false)]
    [Description("Changes the name, the reason or the summary of a Concept an agent added for this Person. What is left out stays.")]
    public static async Task<CallToolResult> ReviseConcept(
        IHttpContextAccessor accessor, JourneyWriter writer,
        [Description(Journey)] Guid journeyId,
        [Description(ConceptIdIs)] string conceptId,
        [Description("Its new name: one line of at most 60 characters.")] string? name = null,
        [Description("Why it is worth a look: one line of at most 80 characters.")] string? why = null,
        [Description("What it is, in one sentence: at most 160 characters.")] string? summary = null,
        CancellationToken ct = default)
    {
        var (http, me) = Caller(accessor);
        if (await CheckAsync(http, me, journeyId, JourneyAccess.Edit, ct) is { } refused)
        {
            return refused;
        }

        return Lines(("name", name, MapLimits.Name, name is not null), ("why", why, MapLimits.Why, false), ("summary", summary, MapLimits.Summary, false))
            is { } invalid
            ? invalid
            : Written(await writer.ReviseConceptByAgentAsync(
                journeyId, me.Person.Id, JourneyEndpoints.IdOf(conceptId), name?.Trim(), why?.Trim(), summary?.Trim()), me.IncludesPersonal);
    }

    [McpServerTool(Name = "set_visibility", Destructive = false, Idempotent = true)]
    [Description(
        "Marks one of this agent's own Sections, or one Passage it cites, public or personal. Making a personal one public " +
        "is for the journey's owner, through a token that includes personal text. A Passage of a personal Source can't be " +
        "made public.")]
    public static async Task<CallToolResult> SetVisibility(
        IHttpContextAccessor accessor, JourneyWriter writer,
        [Description(Journey)] Guid journeyId,
        [Description("The Section's id, as read_concept gives it.")] int sectionId,
        [Description("public or personal.")] string visibility,
        [Description("One Passage of the Section, by its number. The whole Section when left out.")] int? passage = null,
        CancellationToken ct = default)
    {
        var (http, me) = Caller(accessor);
        if (await CheckAsync(http, me, journeyId, JourneyAccess.Edit, ct) is { } refused)
        {
            return refused;
        }

        if (!Enum.TryParse(visibility, ignoreCase: true, out Visibility to) || !Enum.IsDefined(to))
        {
            return Refused(StatusCodes.Status400BadRequest, JourneyAccessCodes.VisibilityInvalid, "Give public or personal.");
        }

        var rights = new AgentRights(me.Person.Id, me.IncludesPersonal);
        var result = passage is { } number
            ? await writer.SetPassageVisibilityAsync(journeyId, sectionId, number, to, rights)
            : await writer.SetSectionVisibilityAsync(journeyId, sectionId, to, rights);
        return result switch
        {
            VisibilityChange.Done => Answer(new { sectionId, passage, visibility = to.ToString().ToLowerInvariant() }, JourneyEndpoints.Json),
            VisibilityChange.PersonalSource => Refused(StatusCodes.Status409Conflict, JourneyAccessCodes.PersonalSource,
                "This Passage comes from a personal Source, so it can't be made public."),
            VisibilityChange.PersonalText => PersonalText(),
            VisibilityChange.OwnerOnly => OwnerOnly(),
            _ => NotFound(),
        };
    }

    // What the tools share.

    internal static CallToolResult Refused(
        int status, string code, string message, IReadOnlyList<ProblemAt>? problems = null, int? retryAfter = null) => new()
        {
            IsError = true,
            Content = [new TextContentBlock { Text = JsonSerializer.Serialize(new ToolRefusal(status, code, message, problems, retryAfter), McpServer.Json) }],
        };

    private static CallToolResult Refused(JourneyAccessRules.Refusal refusal) => Refused(refusal.Status, refusal.Code, refusal.Message);

    internal static CallToolResult NotFound() =>
        Refused(StatusCodes.Status404NotFound, "notFound", "There is no such journey, Concept or Section that this token may use.");

    internal static CallToolResult PersonalText() => Refused(StatusCodes.Status403Forbidden, AgentAssetTools.PersonalTextNeeded,
        "This is personal. Making it public needs a token that includes personal text.");

    internal static CallToolResult OwnerOnly() => Refused(StatusCodes.Status403Forbidden, JourneyAccessCodes.OwnerOnly,
        "This is personal. Only the journey's owner may make it public.");

    internal static CallToolResult Invalid(ImportException e) =>
        Refused(StatusCodes.Status400BadRequest, "journeyInvalid", e.Message, e.Problems);

    internal static CallToolResult Answer<T>(T value, JsonSerializerOptions options) =>
        new() { Content = [new TextContentBlock { Text = JsonSerializer.Serialize(value, options) }] };

    /// <param name="withPersonalItem">Whether the item of a personal Source the Concept was started from is in the answer.</param>
    private static CallToolResult Written(
        AgentResult result, bool withPersonalItem = true, IReadOnlyList<ProblemAt>? linksLeftOut = null) => result switch
        {
            { Change: AgentChange.Done } => Answer(new AgentWriteView(
                result.Concept is { } c ? View.Id(c) : null,
                result.Section is null && result.Concept is { } concept
                    ? withPersonalItem ? View.Of(concept) : WithoutPersonalItem(View.Of(concept))
                    : null,
                result.Section is { } s ? View.Of(s) : null,
                result.Link is { } l ? View.Of(l) : null,
                result.Section?.Version,
                linksLeftOut), JourneyEndpoints.Json),
            { Change: AgentChange.CannotReviseStart } => Refused(StatusCodes.Status400BadRequest, "cannotReviseStart",
                "The Start cannot be revised this way. Its owner can use rename_journey to change its name."),
            { Change: AgentChange.AskClosed } => Refused(StatusCodes.Status409Conflict, AskCodes.AskNotYours, "The Ask has ended or been answered already."),
            { Change: AgentChange.Busy } => Refused(StatusCodes.Status409Conflict, JourneyAccessCodes.ConceptBusy,
                "This Concept is being written. Try again once it's done."),
            { Change: AgentChange.AlreadyThere, Existing: { } existing } => Refused(StatusCodes.Status409Conflict, "alreadyOnMap",
                $"The map already has \"{existing.Name}\", as {View.Id(existing)}."),
            { Change: AgentChange.AlreadyThere } => Refused(StatusCodes.Status409Conflict, "alreadyJoined",
                "These Concepts are already joined, by a Connection or a Cross-link, or are one."),
            { Change: AgentChange.PersonalText } => PersonalText(),
            { Change: AgentChange.OwnerOnly } => OwnerOnly(),
            { Change: AgentChange.DocumentNotFound } => Refused(StatusCodes.Status404NotFound, DocumentCodes.NotFound,
                "This journey keeps no such PDF as a Passage cites. Search one of its own, or leave out itemKey."),
            { Change: AgentChange.Full } => Refused(StatusCodes.Status409Conflict, "tooManySections",
                $"This Concept has {JourneyWriter.MostSections} Sections, as many as one may."),
            _ => NotFound(),
        };

    /// <summary>Lines that show on the map: one line each, within its limit, with no web address.</summary>
    internal static CallToolResult? Lines(params (string Name, string? Value, int Max, bool Required)[] lines)
    {
        var problems = lines
            .Where(l => l.Value is null
                ? l.Required
                : !MapLimits.Fits(l.Value.Trim(), l.Max) || (l.Required && l.Value.Trim().Length == 0))
            .Select(l => new ProblemAt($"$.{l.Name}", $"The {l.Name} is one line of 1 to {l.Max} characters, with no web address."))
            .ToList();
        return problems.Count == 0 ? null : Refused(StatusCodes.Status400BadRequest, "journeyInvalid", problems[0].Message, problems);
    }

    /// <summary>The Section with the Passages it cites by ref filled in from search_sources (ADR 0019).</summary>
    /// <exception cref="ImportException">A ref is unknown, has run out, or was given with fields of its own.</exception>
    private static AgentSectionPart Filled(AgentPassageRefs refs, AgentCaller me, AgentSectionPart section)
    {
        var problems = new List<ProblemAt>();
        var filled = refs.Fill(section, me.TokenId, problems);
        return problems.Count > 0 ? throw new ImportException(problems[0].Message, problems[0].Path) { Problems = problems } : filled;
    }

    internal static (HttpContext Http, AgentCaller Me) Caller(IHttpContextAccessor accessor)
    {
        var http = accessor.HttpContext ?? throw new InvalidOperationException("An agent's tool ran outside a request to /mcp.");
        return (http, AgentCaller.Find(http) ?? throw new InvalidOperationException("An agent's tool ran without a token's Person."));
    }

    internal static LapillosDb Db(HttpContext http) => http.RequestServices.GetRequiredService<LapillosDb>();

    internal static async Task<CallToolResult?> CheckAsync(HttpContext http, AgentCaller me, Guid journeyId, JourneyAccess need, CancellationToken ct)
    {
        var (_, refusal) = await JourneyAccessRules.CheckAsync(
            Db(http), http.RequestServices.GetRequiredService<TimeProvider>(), journeyId, me.Person.Id, need, heedLock: need >= JourneyAccess.Edit, ct);
        return refusal is null ? null : Refused(refusal);
    }

    /// <summary>A Section marked personal is read only through a token that includes personal text.</summary>
    private static bool Shows(AgentCaller me, Section s) => me.IncludesPersonal || s.Visibility == Visibility.Public;

    /// <summary>
    /// A Section as this agent may read it: the text of a Passage that is kept back where personal text is, and anything
    /// from a personal Source, only through a token that includes personal text, of a Person who may use that Source.
    /// </summary>
    private static SectionView Read(AgentCaller me, SourceGrant grant, Section s)
    {
        bool May(string? sourceId, string? key) => me.IncludesPersonal && grant.MayUseItem(sourceId, key);
        var view = View.Of(s);
        return view with
        {
            Passages = [.. s.Passages.OrderBy(p => p.Number).Select(p => !p.KeptBack() || May(p.SourceId, p.ItemKey)
                ? View.Of(p)
                : View.KeptBack(p))],
            Asset = s.Asset is { } asset && (!SourceCatalog.IsPersonal(asset.SourceId, asset.Key) || May(asset.SourceId, asset.Key)) ? view.Asset : null,
            Media = View.Of(s.Media.Where(m => !SourceCatalog.IsPersonal(m.SourceId, m.Key) || May(m.SourceId, m.Key))),
        };
    }
}
