using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>
/// When each part of a Knowledge Journey came to the map and where the Person watching went, for replaying it.
/// </summary>
public record JourneyHistory(
    IReadOnlyList<JourneyHistory.ExploredPart> Explored, IReadOnlyList<JourneyHistory.VisitPart> Visits,
    IReadOnlyList<JourneyHistory.CrossLinkPart> CrossLinks, IReadOnlyList<JourneyHistory.BridgedPart> Bridged)
{
    /// <param name="Words">The words first highlighted that lead to this Concept, if any do.</param>
    public record ExploredPart(string ConceptId, DateTime At, string? Words);
    public record VisitPart(string ConceptId, DateTime At);
    public record CrossLinkPart(string Id, DateTime At);
    /// <summary>A Bridge's stone, its Loose topic's last, as it came to the map when the Bridge was saved.</summary>
    public record BridgedPart(string ConceptId, Guid BridgeId, DateTime At);

    /// <summary>
    /// The history of a Knowledge Journey the Person may read, with their own Visits, or nothing if there is no such journey
    /// for them.
    /// </summary>
    public static async Task<JourneyHistory?> FindAsync(LapillosDb db, Guid journeyId, Guid personId, CancellationToken ct = default)
    {
        var journey = db.Journeys.AsNoTracking().ReadableBy(personId).Where(j => j.Id == journeyId);
        if (!await journey.AnyAsync(ct))
        {
            return null;
        }

        var explored = await journey.SelectMany(j => j.Concepts).Where(c => c.ExploredAt != null)
            .OrderBy(c => c.ExploredAt).Select(c => new { c.Id, At = c.ExploredAt!.Value }).ToListAsync(ct);
        var highlights = await journey.SelectMany(j => j.Concepts).SelectMany(c => c.Sections).SelectMany(s => s.Highlights)
            .OrderBy(h => h.Id).Select(h => new { TopicId = h.Topic.Id, h.Words }).ToListAsync(ct);
        var visits = await journey.SelectMany(j => j.Visits).Where(v => v.PersonId == personId)
            .OrderBy(v => v.At).Select(v => new { ConceptId = v.Concept.Id, v.At }).ToListAsync(ct);
        var crossLinks = await journey.SelectMany(j => j.CrossLinks)
            .OrderBy(l => l.Id).Select(l => new { l.Id, l.CreatedAt }).ToListAsync(ct);
        var stones = await journey.SelectMany(j => j.Concepts).Where(c => c.BridgeId != null)
            .OrderBy(c => c.SuggestedAt).ThenBy(c => c.Id).Select(c => new { c.Id, BridgeId = c.BridgeId!.Value, c.SuggestedAt }).ToListAsync(ct);

        return new(
            [.. explored.Select(c => new ExploredPart(View.Id(c.Id), c.At, highlights.FirstOrDefault(h => h.TopicId == c.Id)?.Words))],
            [.. visits.Select(v => new VisitPart(View.Id(v.ConceptId), v.At))],
            [.. crossLinks.Select(l => new CrossLinkPart($"l{l.Id}", l.CreatedAt))],
            [.. stones.Select(c => new BridgedPart(View.Id(c.Id), c.BridgeId, c.SuggestedAt))]);
    }
}
