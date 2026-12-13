using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>When each part of a Knowledge Journey came to the map and where the reader went, for replaying it.</summary>
public record JourneyHistory(
    IReadOnlyList<JourneyHistory.ExploredPart> Explored, IReadOnlyList<JourneyHistory.VisitPart> Visits,
    IReadOnlyList<JourneyHistory.CrossLinkPart> CrossLinks)
{
    /// <param name="Words">The words first highlighted that lead to this Concept, if any do.</param>
    public record ExploredPart(string ConceptId, DateTime At, string? Words);
    public record VisitPart(string ConceptId, DateTime At);
    public record CrossLinkPart(string Id, DateTime At);

    /// <summary>The history of one Owner's Knowledge Journey, or nothing if there is no such journey for them.</summary>
    public static async Task<JourneyHistory?> FindAsync(LapillosDb db, Guid journeyId, Guid ownerId, CancellationToken ct = default)
    {
        var journey = db.Journeys.AsNoTracking().Where(j => j.Id == journeyId && j.OwnerId == ownerId);
        if (!await journey.AnyAsync(ct))
        {
            return null;
        }

        var explored = await journey.SelectMany(j => j.Concepts).Where(c => c.ExploredAt != null)
            .OrderBy(c => c.ExploredAt).Select(c => new { c.Id, At = c.ExploredAt!.Value }).ToListAsync(ct);
        var highlights = await journey.SelectMany(j => j.Concepts).SelectMany(c => c.Sections).SelectMany(s => s.Highlights)
            .OrderBy(h => h.Id).Select(h => new { TopicId = h.Topic.Id, h.Words }).ToListAsync(ct);
        var visits = await journey.SelectMany(j => j.Visits)
            .OrderBy(v => v.At).Select(v => new { ConceptId = v.Concept.Id, v.At }).ToListAsync(ct);
        var crossLinks = await journey.SelectMany(j => j.CrossLinks)
            .OrderBy(l => l.Id).Select(l => new { l.Id, l.CreatedAt }).ToListAsync(ct);

        return new(
            [.. explored.Select(c => new ExploredPart(View.Id(c.Id), c.At, highlights.FirstOrDefault(h => h.TopicId == c.Id)?.Words))],
            [.. visits.Select(v => new VisitPart(View.Id(v.ConceptId), v.At))],
            [.. crossLinks.Select(l => new CrossLinkPart($"l{l.Id}", l.CreatedAt))]);
    }
}
