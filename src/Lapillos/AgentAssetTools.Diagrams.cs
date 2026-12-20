using System.ComponentModel;
using System.Text.Json.Serialization;

using Microsoft.EntityFrameworkCore;

using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Lapillos;

/// <summary>An Inline Diagram an agent may keep as an Asset: one completed Mermaid fence in a Concept's current text.</summary>
/// <param name="ConceptId">The Concept whose text it is in, such as c12.</param>
/// <param name="SectionId">The Section it is in.</param>
/// <param name="At">Where its opening fence starts in the Section's text, in UTF-16 code units.</param>
/// <param name="Kind">What kind of Diagram it is, as the app labels it, such as Flowchart. Left out for one the app doesn't draw.</param>
/// <param name="Supported">Whether the app draws it, which keeping it as an Asset needs.</param>
/// <param name="Text">Its Mermaid text, without its fences. Left out when it is longer than a Diagram may be, as it can't be kept.</param>
/// <param name="AssetId">The Asset it was kept as, when it was and this token may read that Asset.</param>
public record InlineDiagramView(
    string ConceptId, int SectionId, int At,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Kind, bool Supported,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Text,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? AssetId);

/// <summary>Which Inline Diagram an agent wants kept, as <c>list_diagrams</c> gives it.</summary>
/// <param name="SectionId">The Section it is in.</param>
/// <param name="At">Where its opening fence starts in the Section's text.</param>
/// <param name="Text">Its Mermaid text, as it was read, to be sure it is still the one there.</param>
/// <param name="Title">What to call the Asset, one line. Named for its kind and Concept when left out.</param>
public record AgentDiagramChoice(int? SectionId, int? At, string? Text, string? Title = null);

/// <summary>What became of one Inline Diagram an agent asked to keep.</summary>
/// <param name="Status">
/// <c>saved</c> (kept now), <c>alreadySaved</c> (kept before: the Asset is the one it became), <c>stale</c> (the Section has
/// no such Diagram there now, or for a Concept's, is no longer current), <c>notSupported</c> (the app doesn't draw it),
/// <c>sectionNotFound</c> or <c>full</c> (the journey keeps as many Assets as it may).
/// </param>
/// <param name="Asset">The Asset, when it was saved now or before.</param>
public record ExtractedDiagramView(
    int SectionId, int At, string Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JourneyAssetView? Asset);

/// <summary>What became of each Inline Diagram an agent asked to keep, in the order asked, with how many were kept now and before.</summary>
/// <param name="More">
/// For a Concept's: whether it has more Diagrams than the 50 one call takes. Name the rest in <c>diagrams</c>, as
/// <c>list_diagrams</c> gives them with <c>skip</c>.
/// </param>
public record DiagramExtractionView(int Saved, int AlreadySaved, IReadOnlyList<ExtractedDiagramView> Diagrams, bool More = false);

public static partial class AgentAssetTools
{
    /// <summary>The most Diagrams <c>list_diagrams</c> gives at once.</summary>
    public const int MaxListed = 100;

    /// <summary>The most Diagrams one call may name: as many Assets as a journey keeps.</summary>
    public const int MaxDiagramsPerCall = AssetLimits.MaxPerJourney;

    [McpServerTool(Name = "list_diagrams", ReadOnly = true, Idempotent = true)]
    [Description(
        "The Inline Diagrams in a Concept's current text: each completed Mermaid fence, with its Section, where it starts, " +
        "its text, whether the app draws it and, once kept, its Asset. At most 100, from skip: ask again with skip to read on. " +
        "Pass these to extract_diagrams to keep some of them. Personal Sections only through a token that includes personal text.")]
    public static async Task<CallToolResult> ListDiagrams(
        IHttpContextAccessor accessor,
        [Description(Journey)] Guid journeyId,
        [Description(ConceptIdIs)] string conceptId,
        [Description("How many to skip, to read on.")] int skip = 0,
        CancellationToken ct = default)
    {
        var (http, me) = AgentTools.Caller(accessor);
        if (await AgentTools.CheckAsync(http, me, journeyId, JourneyAccess.Read, ct) is { } refused)
        {
            return refused;
        }

        var db = AgentTools.Db(http);
        if (await InlineDiagramsAsync(db, journeyId, JourneyEndpoints.IdOf(conceptId), me.IncludesPersonal, ct) is not { } found)
        {
            return ConceptNotFound();
        }

        var page = found.Skip(Math.Max(0, skip)).Take(MaxListed).ToList();
        int concept = JourneyEndpoints.IdOf(conceptId);
        var kept = await KeptDiagramsAsync(db, journeyId, concept, page, me, ct);
        var copies = await SectionCopies.OfConceptAsync(db, concept, ct);
        return AgentTools.Answer(
            page.Select(d => View(conceptId, d, kept, copies)).ToList(),
            JourneyEndpoints.Json);
    }

    [McpServerTool(Name = "extract_diagrams", Destructive = false, Idempotent = true)]
    [Description(
        "Keeps Inline Diagrams as Assets of the journey, each linked with its Concept, without changing the text or asking a " +
        "model: the Diagrams named in diagrams, as list_diagrams gives them, or the first 50 in a Concept's current text. " +
        "Asking again for one already kept answers alreadySaved with its Asset. Only Diagrams the app draws are kept. Each " +
        "Asset starts personal, so this needs a token that includes personal text.")]
    public static async Task<CallToolResult> ExtractDiagrams(
        IHttpContextAccessor accessor, JourneyWriter writer,
        [Description(Journey)] Guid journeyId,
        [Description(
            "The Diagrams to keep, at most 50, each { sectionId, at, text, title }, with sectionId, at and text as list_diagrams " +
            "gives them. title, one line, is optional. Give this or conceptId.")] AgentDiagramChoice[]? diagrams = null,
        [Description("Keeps the first 50 Inline Diagrams in this Concept's current text, such as c12; more says when it has others. Give this or diagrams.")] string? conceptId = null,
        CancellationToken ct = default)
    {
        var (http, me) = AgentTools.Caller(accessor);
        if (await AgentTools.CheckAsync(http, me, journeyId, JourneyAccess.Edit, ct) is { } refused)
        {
            return refused;
        }

        // Every kept Diagram starts personal, and one from a personal Section stays so: a token that can't read personal
        // Assets would keep what it can't then read, link or name, from text it may not read either.
        if (!me.IncludesPersonal)
        {
            return AgentTools.Refused(StatusCodes.Status403Forbidden, PersonalTextNeeded,
                "Keeping Diagrams needs a token that includes personal text, as each one starts personal.");
        }

        List<DiagramOccurrence> wanted;
        bool more = false;
        if (conceptId is not null && diagrams is null)
        {
            if (await InlineDiagramsAsync(AgentTools.Db(http), journeyId, JourneyEndpoints.IdOf(conceptId), personal: true, ct) is not { } found)
            {
                return ConceptNotFound();
            }

            more = found.Count > MaxDiagramsPerCall;
            wanted = [.. found.Take(MaxDiagramsPerCall).Select(d => new DiagramOccurrence(d.SectionId, d.Fence.At, d.Fence.Text, CurrentOnly: true))];
        }
        else if (diagrams is not null && conceptId is null)
        {
            if (Check(diagrams) is { Count: > 0 } problems)
            {
                return AgentTools.Refused(StatusCodes.Status400BadRequest, AssetCodes.DiagramRequestInvalid,
                    $"Name 1 to {MaxDiagramsPerCall} Diagrams, each with its sectionId, at and text, as list_diagrams gives them.", problems);
            }

            wanted = [.. diagrams.Select(d => new DiagramOccurrence(d.SectionId!.Value, d.At!.Value, d.Text!, d.Title is null ? null : AssetTitles.From(d.Title, null)))];
        }
        else
        {
            return AgentTools.Refused(StatusCodes.Status400BadRequest, AssetCodes.DiagramRequestInvalid,
                "Give diagrams, the Diagrams to keep, or conceptId, to keep its first 50 Diagrams: one of them.");
        }

        // Both ways name 50 Diagrams at most, so the writer reads 50 Sections at most. A Concept's Diagrams that the app doesn't
        // draw are answered without reading them again.
        var results = new List<ExtractedDiagramView>(wanted.Count);
        foreach (var occurrence in wanted)
        {
            if (conceptId is not null && !Supported(occurrence.Text))
            {
                results.Add(new(occurrence.SectionId, occurrence.At, "notSupported", null));
                continue;
            }

            var result = await writer.ExtractDiagramAsync(journeyId, me.Person.Id, me.Person.ReaderName, occurrence, me.Name, ct);
            results.Add(new(
                occurrence.SectionId, occurrence.At, StatusOf(result.Change),
                result.Asset is { } asset ? JourneyAssetView.Of(asset, JourneyAssetView.UrlOf(journeyId, asset.Id)) : null));
        }

        return AgentTools.Answer(
            new DiagramExtractionView(results.Count(r => r.Status == "saved"), results.Count(r => r.Status == "alreadySaved"), results, more),
            JourneyEndpoints.Json);
    }

    /// <summary>403: the tool keeps what starts personal, and the token doesn't include personal text.</summary>
    public const string PersonalTextNeeded = "personalTextNeeded";

    private sealed record FoundDiagram(int SectionId, MermaidFence Fence);

    /// <summary>
    /// The completed Mermaid fences in the Concept's current Sections, in order, leaving out personal Sections unless
    /// <paramref name="personal"/>; nothing when the journey has no such Concept.
    /// </summary>
    private static async Task<List<FoundDiagram>?> InlineDiagramsAsync(LapillosDb db, Guid journeyId, int conceptId, bool personal, CancellationToken ct)
    {
        var concepts = db.Journeys.Where(j => j.Id == journeyId).SelectMany(j => j.Concepts).Where(c => c.Id == conceptId);
        if (conceptId <= 0 || !await concepts.AnyAsync(ct))
        {
            return null;
        }

        var sections = await concepts.SelectMany(c => c.Sections)
            .Where(s => personal || s.Visibility == Visibility.Public)
            .OrderBy(s => s.Position).Select(s => new { s.Id, s.Text }).ToListAsync(ct);
        return [.. sections.SelectMany(s => MermaidFences.Find(s.Text, ct).Select(f => new FoundDiagram(s.Id, f)))];
    }

    /// <summary>
    /// The Diagram Assets these occurrences of one Concept became, that this token may read, by the Section (as
    /// <see cref="SectionCopies"/> groups its copies), where the fence starts and its text's hash.
    /// </summary>
    private static async Task<Dictionary<(int, int, string), Guid>> KeptDiagramsAsync(
        LapillosDb db, Guid journeyId, int conceptId, List<FoundDiagram> found, AgentCaller me, CancellationToken ct)
    {
        if (found.Count == 0)
        {
            return [];
        }

        var copies = await SectionCopies.OfConceptAsync(db, conceptId, ct);
        var sections = found.SelectMany(d => copies.With(d.SectionId)).Distinct().ToList();
        var kept = await db.Assets.AsNoTracking()
            .Where(a => a.JourneyId == journeyId && a.Kind == AssetKind.Diagram && a.FromSectionId != null && sections.Contains(a.FromSectionId.Value))
            .Where(a => me.IncludesPersonal || a.Visibility == Visibility.Public)
            // The oldest, as the writer finds it, should an import have brought two of the same occurrence.
            .OrderBy(a => a.AddedAt).ThenBy(a => a.Id)
            .Select(a => new { Section = a.FromSectionId!.Value, a.Derivation!.At, a.Sha256, a.Id })
            .ToListAsync(ct);
        var byOccurrence = new Dictionary<(int, int, string), Guid>();
        foreach (var a in kept)
        {
            byOccurrence.TryAdd((copies.Of(a.Section), a.At, a.Sha256), a.Id);
        }

        return byOccurrence;
    }

    private static string Hash(string text) => AssetStore.Hash(System.Text.Encoding.UTF8.GetBytes(text));

    /// <summary>Whether the app draws it and keeps it: within the limit as it stands, as the writer and an import check it.</summary>
    private static bool Supported(string text) => JourneyWriter.Keepable(text);

    private static InlineDiagramView View(string conceptId, FoundDiagram d, Dictionary<(int, int, string), Guid> kept, SectionCopies copies)
    {
        bool drawn = Supported(d.Fence.Text);
        return new(
            conceptId, d.SectionId, d.Fence.At, drawn ? DiagramTitles.KindOf(d.Fence.Text) : null, drawn,
            d.Fence.Text.Length <= AssetLimits.MaxDiagramText ? d.Fence.Text : null,
            kept.TryGetValue((copies.Of(d.SectionId), d.Fence.At, Hash(d.Fence.Text)), out var asset) ? asset : null);
    }

    /// <summary>Every problem with the Diagrams an agent named, each at its JSON path.</summary>
    private static List<ProblemAt> Check(AgentDiagramChoice[] diagrams)
    {
        if (diagrams.Length is 0 or > MaxDiagramsPerCall)
        {
            return [new("$.diagrams", $"Name 1 to {MaxDiagramsPerCall} Diagrams.")];
        }

        var problems = new List<ProblemAt>();
        for (int i = 0; i < diagrams.Length; i++)
        {
            string at = $"$.diagrams[{i}]";
            if (diagrams[i] is not { } d)
            {
                problems.Add(new(at, "Name a Diagram here."));
                continue;
            }

            if (d.SectionId is not > 0)
            {
                problems.Add(new($"{at}.sectionId", "Say the Section's id, as list_diagrams gives it."));
            }

            if (d.At is not >= 0)
            {
                problems.Add(new($"{at}.at", "Say where the Diagram's fence starts, as list_diagrams gives it."));
            }

            // An empty fence is listed, so it may be named: it is answered notSupported, not refused.
            if (d.Text is not { Length: <= AssetLimits.MaxDiagramText })
            {
                problems.Add(new($"{at}.text", $"Give the Diagram's text, of at most {AssetLimits.MaxDiagramText} characters, as list_diagrams gives it."));
            }

            if (d.Title is not null && (string.IsNullOrWhiteSpace(d.Title) || AssetTitles.From(d.Title, null) is null))
            {
                problems.Add(new($"{at}.title", $"A title is one line of 1 to {AssetLimits.Title} characters, with no web address."));
            }
        }

        return problems;
    }

    private static string StatusOf(ExtractionChange change) => change switch
    {
        ExtractionChange.Created => "saved",
        ExtractionChange.Existing => "alreadySaved",
        ExtractionChange.Stale => "stale",
        ExtractionChange.NotSupported => "notSupported",
        ExtractionChange.Full => "full",
        _ => "sectionNotFound",
    };
}
