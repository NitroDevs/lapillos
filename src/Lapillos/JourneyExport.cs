using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>
/// A whole Knowledge Journey in one file, readable on its own: every Concept with all its Sections and the Passages
/// they cite, every Cross-link, and where the reader went. Concepts are listed in the order they were added, so a parent always comes before
/// its children, and point to each other by id.
/// </summary>
/// <param name="Format">Says what the file is, for anyone who finds it later.</param>
/// <param name="Version">Goes up when the shape changes.</param>
public record JourneyExport(
    string Format, int Version, DateTime ExportedAt, JourneyExport.JourneyPart Journey,
    IReadOnlyList<JourneyExport.ConceptPart> Concepts, IReadOnlyList<JourneyExport.CrossLinkPart> CrossLinks,
    IReadOnlyList<JourneyExport.VisitPart> Visits)
{
    public const string FormatName = "lapillos-journey";
    public const int CurrentVersion = 4;

    /// <summary>
    /// Meant to be read by people too, so it is indented, and keeps characters such as &amp;, ' and č as they are. The
    /// file is downloaded, never put in a page, so nothing needs escaping for HTML.
    /// </summary>
    private static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>The file's content, as UTF-8 JSON.</summary>
    public byte[] ToJson() => JsonSerializer.SerializeToUtf8Bytes(this, Json);

    /// <param name="Name">The starting Concept's name.</param>
    /// <param name="Subject">The broad field it belongs to. Empty until its starting Concept has been written.</param>
    /// <param name="LastReadConceptId">Where reading last stopped. Empty until a Concept has been opened.</param>
    public record JourneyPart(
        Guid Id, string Name, DateTime StartedAt, DateTime UpdatedAt, Subject? Subject, bool UseWikipedia, string? LastReadConceptId);

    /// <param name="Origin">Whether the reader or the AI thought of it.</param>
    /// <param name="Status">Unexplored or Reading. Text still being written is not saved, so it is not here.</param>
    public record ConceptPart(
        string Id, string Name, string Why, string? ParentId, ConceptOrigin Origin, int Side, int Tone, ExplorationStatus Status, string Summary,
        DateTime SuggestedAt, DateTime? ExploredAt, DateTime? OpenedAt, IReadOnlyList<SectionPart> Sections);

    /// <param name="Model">The AI model that wrote it.</param>
    /// <param name="Wikipedia">What Wikipedia gave it.</param>
    /// <param name="TopicId">The Concept it was made into, if it was.</param>
    public record SectionPart(
        int Position, string Text, string Model, DateTime WrittenAt, WikipediaUse Wikipedia, string? TopicId,
        IReadOnlyList<HighlightPart> Highlights, IReadOnlyList<PassagePart> Passages, AssetView? Asset);

    /// <param name="Start">How many characters of the Section come before it, not counting spaces or citations.</param>
    public record HighlightPart(string Words, int Start, string TopicId, DateTime CreatedAt);

    /// <param name="Number">The number the Section's text cites it by.</param>
    public record PassagePart(
        int Number, string Title, string? Heading, string Text, long RevisionId, DateTime RetrievedAt,
        string ArticleUrl, string RevisionUrl, string Licence);

    /// <param name="Reads">The Cross-link as the sentence it stands for: from, label, to.</param>
    public record CrossLinkPart(string Id, string From, string To, string Label, string Reads, DateTime CreatedAt);

    /// <summary>One time the reader opened a Concept.</summary>
    public record VisitPart(string ConceptId, DateTime At);

    /// <summary>Everything in one Owner's Knowledge Journey, or nothing if there is no such journey for them.</summary>
    public static async Task<JourneyExport?> FindAsync(
        LapillosDb db, Guid journeyId, string ownerId, DateTime now, CancellationToken ct = default)
    {
        var journey = await db.Journeys
            .Include(j => j.Concepts.OrderBy(c => c.Id))
            .ThenInclude(c => c.Sections.OrderBy(s => s.Position))
            .ThenInclude(s => s.Passages.OrderBy(p => p.Number))
            .Include(j => j.Concepts).ThenInclude(c => c.Sections).ThenInclude(s => s.Highlights)
            .Include(j => j.Visits)
            .Include(j => j.CrossLinks.OrderBy(l => l.Id))
            .AsSplitQuery()
            .SingleOrDefaultAsync(j => j.Id == journeyId && j.OwnerId == ownerId, ct);
        return journey is null ? null : Of(journey, now);
    }

    public static JourneyExport Of(KnowledgeJourney journey, DateTime now) => new(
        FormatName, CurrentVersion, now,
        new(journey.Id, journey.Root.Name, journey.StartedAt, journey.UpdatedAt, journey.Subject, journey.UseWikipedia,
            journey.LastReadConceptId is { } id ? View.Id(id) : null),
        [.. journey.Concepts.Select(c => new ConceptPart(
            View.Id(c), c.Name, c.Why, c.Parent is null ? null : View.Id(c.Parent), c.Origin, c.Side, c.Tone,
            c.ExploredAt is null ? ExplorationStatus.Unexplored : ExplorationStatus.Reading, c.Summary,
            c.SuggestedAt, c.ExploredAt, c.OpenedAt,
            [.. c.Sections.OrderBy(s => s.Position).Select(s => new SectionPart(
                s.Position, s.Text, s.Model, s.WrittenAt, s.Wikipedia, s.Topic is null ? null : View.Id(s.Topic),
                [.. s.Highlights.OrderBy(h => h.Id).Select(h => new HighlightPart(h.Words, h.Start, View.Id(h.Topic), h.CreatedAt))],
                [.. s.Passages.OrderBy(p => p.Number).Select(p => new PassagePart(
                    p.Number, p.Title, p.Heading, p.Text, p.RevisionId, p.RetrievedAt,
                    WikipediaClient.ArticleUrl(p.Title), WikipediaClient.RevisionUrl(p.RevisionId), WikipediaClient.Licence))],
                s.Asset is null ? null : View.Of(s.Asset)))]))],
        [.. journey.CrossLinks.Select(l => new CrossLinkPart(
            $"l{l.Id}", View.Id(l.From), View.Id(l.To), l.Label, $"{l.From.Name} {l.Label} {l.To.Name}", l.CreatedAt))],
        [.. journey.Visits.OrderBy(v => v.Id).Select(v => new VisitPart(View.Id(v.Concept), v.At))]);

    /// <summary>
    /// A name for the downloaded file, from the starting Concept and the day, such as
    /// <c>lapillos-black-holes-2026-12-12.json</c>. Keeps letters and digits in any script, and nothing a file system
    /// might refuse.
    /// </summary>
    public static string FileName(string journeyName, DateTime day)
    {
        var name = new StringBuilder();
        foreach (var c in journeyName.Normalize(NormalizationForm.FormC))
        {
            if (char.IsLetterOrDigit(c)) name.Append(char.ToLowerInvariant(c));
            else if (name.Length > 0 && name[^1] != '-') name.Append('-');
        }
        var slug = name.ToString().Trim('-');
        if (slug.Length > 60) slug = slug[..60].TrimEnd('-');
        return $"lapillos-{(slug.Length == 0 ? "journey" : slug)}-{day:yyyy-MM-dd}.json";
    }
}
