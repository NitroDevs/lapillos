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
            .OrderBy(c => c.ExploredAt).Select(c => new { c.Id, ParentId = EF.Property<int?>(c, "ParentId"), At = c.ExploredAt!.Value }).ToListAsync(ct);
        var highlights = await journey.SelectMany(j => j.Concepts).SelectMany(c => c.Sections).SelectMany(s => s.Highlights)
            .OrderBy(h => h.Id).Select(h => new { TopicId = h.Topic.Id, h.Words }).ToListAsync(ct);
        var visits = await journey.SelectMany(j => j.Visits).Where(v => v.PersonId == personId)
            .OrderBy(v => v.At).Select(v => new { ConceptId = v.Concept.Id, v.At }).ToListAsync(ct);
        var crossLinks = await journey.SelectMany(j => j.CrossLinks)
            .OrderBy(l => l.Id).Select(l => new { l.Id, l.CreatedAt }).ToListAsync(ct);
        var stones = await journey.SelectMany(j => j.Concepts).Where(c => c.BridgeId != null)
            .OrderBy(c => c.SuggestedAt).ThenBy(c => c.Id)
            .Select(c => new { c.Id, ParentId = EF.Property<int?>(c, "ParentId"), BridgeId = c.BridgeId!.Value, c.SuggestedAt }).ToListAsync(ct);

        // A Replay shows each Concept in its final place, so none can come to the map before the one it hangs from now, which
        // merging can have left younger. It then comes, and is visited, right after that one. A Bridge's stone is there from
        // when the Bridge was saved, explored or not.
        var byId = explored.ToDictionary(c => c.Id);
        foreach (var stone in stones)
        {
            var at = byId.TryGetValue(stone.Id, out var own) && own.At < stone.SuggestedAt ? own.At : stone.SuggestedAt;
            byId[stone.Id] = new { stone.Id, stone.ParentId, At = at };
        }

        var firstVisits = visits.GroupBy(v => v.ConceptId).ToDictionary(g => g.Key, g => g.Min(v => v.At));
        var cameAt = new Dictionary<int, DateTime>();
        DateTime NotBefore(int id) => byId.TryGetValue(id, out var c) && c.ParentId is { } parent && byId.ContainsKey(parent)
            ? CameAt(parent).AddMilliseconds(1) : DateTime.MinValue;
        DateTime CameAt(int id)
        {
            // From the top down, so that a deep map takes no deep calls.
            var above = new Stack<int>();
            for (int? at = id; at is { } next && byId.TryGetValue(next, out var c) && !cameAt.ContainsKey(next); at = c.ParentId)
            {
                above.Push(next);
            }

            while (above.TryPop(out int next))
            {
                var own = firstVisits.TryGetValue(next, out var visited) && visited < byId[next].At ? visited : byId[next].At;
                cameAt[next] = Later(own, NotBefore(next));
            }

            return cameAt[id];
        }

        return new(
            [.. explored.Select(c => new ExploredPart(
                View.Id(c.Id), Later(c.At, NotBefore(c.Id)), highlights.FirstOrDefault(h => h.TopicId == c.Id)?.Words))
                .OrderBy(e => e.At)],
            [.. visits.Select(v => new VisitPart(View.Id(v.ConceptId), Later(v.At, NotBefore(v.ConceptId)))).OrderBy(v => v.At)],
            [.. crossLinks.Select(l => new CrossLinkPart($"l{l.Id}", l.CreatedAt))],
            [.. stones.Select(c => new BridgedPart(View.Id(c.Id), c.BridgeId, Later(c.SuggestedAt, NotBefore(c.Id)))).OrderBy(b => b.At)]);
    }

    private static DateTime Later(DateTime a, DateTime b) => a > b ? a : b;
}
