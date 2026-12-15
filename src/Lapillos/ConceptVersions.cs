using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>Who wrote a Version's text: a model, and its provider when that is known.</summary>
/// <param name="Agent">The agent that wrote it through the MCP server, with <paramref name="Model"/> as it said. Null for the app's model.</param>
public record WriterView(string Model, string? Provider, AgentWriter? Agent = null);

/// <summary>One of a Concept's texts: the one it has now, or one it had before it was written afresh.</summary>
/// <param name="Current">True for the text the Concept has now.</param>
/// <param name="WrittenAt">When its first Section was written.</param>
/// <param name="Writers">Every model that wrote some of it, in the order of its Sections.</param>
public record VersionView(int Version, bool Current, int Sections, DateTime WrittenAt, IReadOnlyList<WriterView> Writers);

/// <summary>The texts a Concept has had, and can have again.</summary>
public static class ConceptVersions
{
    private sealed record Row(
        int Version, int Position, DateTime WrittenAt, string Model, string? Provider, string? AgentName, Guid? AgentReaderId,
        string? AgentReader);

    /// <summary>
    /// Every Version of a Concept's text, newest first. Empty for a Concept with no text yet, and nothing when there is no
    /// such Concept in a journey the Person may read.
    /// </summary>
    public static async Task<IReadOnlyList<VersionView>?> FindAsync(
        LapillosDb db, Guid journeyId, Guid personId, int conceptId, CancellationToken ct = default)
    {
        var concept = ConceptOf(db, journeyId, personId, conceptId);
        if (!await concept.AnyAsync(ct))
        {
            return null;
        }

        var current = await concept.SelectMany(c => c.Sections)
            .Select(s => new Row(s.Version, s.Position, s.WrittenAt, s.Model, s.Provider, s.AgentName, s.AgentReaderId, s.AgentReader)).ToListAsync(ct);
        var earlier = await concept.SelectMany(c => c.EarlierSections)
            .Select(s => new Row(s.Version, s.Position, s.WrittenAt, s.Model, s.Provider, s.AgentName, s.AgentReaderId, s.AgentReader)).ToListAsync(ct);
        int? now = current.FirstOrDefault()?.Version;
        return [.. current.Concat(earlier)
            .GroupBy(r => r.Version)
            .OrderByDescending(v => v.Key)
            .Select(v => v.OrderBy(r => r.Position).ToList())
            .Select(v => new VersionView(
                v[0].Version, v[0].Version == now, v.Count, v[0].WrittenAt,
                [.. v.Select(r => new WriterView(
                    r.Model, r.Provider, r.AgentName is null ? null : new AgentWriter(r.AgentName, r.AgentReaderId, r.AgentReader))).Distinct()]))];
    }

    /// <summary>The Sections of one Version of a Concept's text, in order, ready to show. Empty when there is no such Version.</summary>
    public static async Task<List<Section>> SectionsAsync(
        LapillosDb db, Guid journeyId, Guid personId, int conceptId, int version, CancellationToken ct = default)
    {
        var concept = ConceptOf(db, journeyId, personId, conceptId);
        var current = concept.SelectMany(c => c.Sections).Where(s => s.Version == version);
        var earlier = concept.SelectMany(c => c.EarlierSections).Where(s => s.Version == version);
        var sections = await Shown(current).ToListAsync(ct);
        return sections.Count > 0 ? sections : await Shown(earlier).ToListAsync(ct);
    }

    private static IQueryable<Concept> ConceptOf(LapillosDb db, Guid journeyId, Guid personId, int conceptId) =>
        db.Journeys.ReadableBy(personId).Where(j => j.Id == journeyId).SelectMany(j => j.Concepts).Where(c => c.Id == conceptId);

    private static IQueryable<Section> Shown(IQueryable<Section> sections) => sections
        .OrderBy(s => s.Position)
        .Include(s => s.Passages)
        .Include(s => s.Topic)
        .Include(s => s.Highlights).ThenInclude(h => h.Topic)
        .AsSplitQuery()
        .AsNoTracking();
}
