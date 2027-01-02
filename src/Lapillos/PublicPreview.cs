using System.Text.RegularExpressions;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>
/// What a journey's public link shows, for its owner to read before turning it on and at any time after. Worked out from what the public routes answer with, so that the two can't say different things.
/// </summary>
/// <param name="Name">The starting Concept's name.</param>
/// <param name="Topics">How many Concepts the public map shows.</param>
/// <param name="Events">How many dated Events its Timeline shows.</param>
/// <param name="Works">What its text quotes, the most quoted first.</param>
/// <param name="Files">The Assets it shows, each named as it is there, with its address in the app.</param>
/// <param name="Pictures">The pictures, sound and film its text came with from its Sources, each once, with who made it and its licence.</param>
/// <param name="Agents">The agents that wrote parts of its text or dated things, which may draw on code and notes of the owner's.</param>
public sealed partial record PublicPreview(
    string Name, string? Goal, int Topics, int Events, int Eras, IReadOnlyList<PublicPreview.WorkPart> Works,
    IReadOnlyList<JourneyAssetView> Files, IReadOnlyList<AssetView> Pictures, IReadOnlyList<PublicPreview.AgentPart> Agents)
{
    /// <summary>
    /// An article, a paper, a page or a file, by what the text, and the checks of a Bridge's Hops, quote from it. The same
    /// words count once.
    /// </summary>
    /// <param name="Byline">Who wrote it, when and where, or which site or repository it is from, as its citations say.</param>
    /// <param name="Personal">It is from a Source of the owner's own, such as Zotero, or a PDF kept with the journey.</param>
    /// <param name="Topics">How many of the Concepts shown cite it.</param>
    /// <param name="Characters">How long the words shown are together.</param>
    /// <param name="WithoutWords">How many of its quotes the journey doesn't have the words of, as a file of before version 48 could leave them out.</param>
    /// <param name="Unattributed">It is a paper from Zotero that doesn't say who wrote it, or when.</param>
    public sealed record WorkPart(
        string SourceId, string Title, string? Byline, bool Personal, int Quotes, int WithoutWords, int Topics, int Characters,
        bool Unattributed);

    /// <param name="Name">What its token is called.</param>
    /// <param name="Dates">How many of the Events and Eras shown it gave.</param>
    public sealed record AgentPart(string Name, int Sections, int Dates);

    public static void Map(IEndpointRouteBuilder app) =>
        app.MapGet("/api/journeys/{id:guid}/public/preview", async (Guid id, LapillosDb db, AssetStore store, CancellationToken ct) =>
            await FindAsync(db, store, id, ct) is { } preview ? Results.Json(preview, JourneyEndpoints.Json) : Results.NotFound())
            .RequireJourney(JourneyAccess.Owner);

    /// <summary>The journey's, or nothing when there is no such journey. The caller checks that the owner asks.</summary>
    internal static Task<PublicPreview?> FindAsync(LapillosDb db, AssetStore store, Guid journeyId, CancellationToken ct) =>
        // All read as at one moment, so that its counts are of the same journey.
        db.ReadTogetherAsync(async () =>
        {
            var one = db.Journeys.Where(j => j.Id == journeyId);
            if (await PublicLinks.MapAsync(db, one, ct) is not { } map || await Timelines.LoadAsync(one, ct) is not { } dated)
            {
                return null;
            }

            int[] ids = [.. map.Concepts.Select(c => JourneyEndpoints.IdOf(c.Id))];
            var concepts = await db.Set<Concept>().AsNoTracking().Where(c => ids.Contains(c.Id)).OrderBy(c => c.Id)
                .Include(c => c.Sections.OrderBy(s => s.Position)).ThenInclude(s => s.Passages)
                .AsSplitQuery().ToListAsync(ct);
            // As on the public link, a Concept nobody explored has no text to show.
            var shown = concepts.Where(c => c.ExploredAt is not null).SelectMany(c => c.Sections.Select(s => (Concept: c, Section: s))).ToList();
            var files = await AssetEndpoints.BesideAsync(db, journeyId, map, ct);
            var timeline = Timelines.PublicOf(dated, map, ct);
            var pictures = shown.SelectMany(w => w.Section.Media.Prepend(w.Section.Asset).OfType<Asset>())
                .DistinctBy(m => (m.SourceId, m.Key));

            return new PublicPreview(
                map.Name, map.Goal, map.Concepts.Count, timeline.Events.Count, timeline.Eras.Count,
                WorksOf(shown, map),
                [.. files.Select(a => JourneyAssetView.Of(a.Asset, JourneyAssetView.UrlOf(journeyId, a.Asset.Id), store, a.Uses)
                    with { Title = AssetEndpoints.PublicTitle(a.Asset, a.Uses) })],
                [.. pictures.Select(View.Of)],
                [.. shown.Select(w => (w.Section.Agent?.Name, Sections: 1, Dates: 0))
                    .Concat(timeline.Events.Select(e => e.Agent).Concat(timeline.Eras.Select(e => e.Agent)).Select(a => (a?.Name, Sections: 0, Dates: 1)))
                    .Where(a => a.Name is not null).GroupBy(a => a.Name!)
                    .Select(g => new AgentPart(g.Key, g.Sum(a => a.Sections), g.Sum(a => a.Dates)))
                    .OrderByDescending(a => a.Sections).ThenByDescending(a => a.Dates).ThenBy(a => a.Name, StringComparer.Ordinal)]);
        }, ct);

    /// <summary>Words the link quotes.</summary>
    /// <param name="Item">What tells its work from the Source's others: its key or, from one that gives none, as Wikipedia, its title.</param>
    /// <param name="Text">Its words. None when the journey doesn't have them, as after an import that left them out.</param>
    /// <param name="Words">Its words, or something only this one has.</param>
    private sealed record Quote(string SourceId, string Item, string Title, string? Byline, bool Personal, string ConceptId, string Text, string Words);

    private static List<WorkPart> WorksOf(IEnumerable<(Concept Concept, Section Section)> shown, PublicJourneyView map)
    {
        var cited = shown.SelectMany(w => w.Section.Passages.Select(p => new Quote(
            p.SourceId, p.ItemKey ?? $"{p.Byline}\n{p.Title}", p.Title, p.Byline,
            SourceCatalog.IsPersonal(p.SourceId, p.ItemKey), View.Id(w.Concept), p.Text, p.Text.Length > 0 ? p.Text : $"\n{p.Id}"))).ToList();
        // What a Hop's check quotes keeps only the title of its work. The text may cite that work too, but a title many have,
        // such as a file's path in two repositories, doesn't say which it is.
        var works = cited.DistinctBy(q => (q.SourceId, q.Item)).ToLookup(q => (q.SourceId, q.Title));
        var checks = map.Concepts.Where(c => c.HopEvidence is { SourceId: not null, Title: not null, Quote.Length: > 0 }).Select(c =>
        {
            var check = c.HopEvidence!;
            bool own = SourceCatalog.IsOwn(check.SourceId!, check.OwnSource);
            return works[(check.SourceId!, check.Title!)].Where(w => w.Personal == own).ToList() is [var same]
                ? same with { ConceptId = c.Id, Text = check.Quote!, Words = check.Quote! }
                : new Quote(check.SourceId!, $"\n{own}\n{check.Title}", check.Title!, null, own, c.Id, check.Quote!, check.Quote!);
        });
        return [.. cited.Concat(checks).GroupBy(q => (q.SourceId, q.Item)).Select(work =>
            {
                var first = work.First();
                var quotes = work.DistinctBy(q => q.Words).ToList();
                return new WorkPart(
                    first.SourceId, first.Title, first.Byline, first.Personal, quotes.Count, quotes.Count(q => q.Text.Length == 0),
                    work.Select(q => q.ConceptId).Distinct().Count(), quotes.Sum(q => q.Text.Length),
                    first.SourceId == ZoteroSource.Id
                        && !(first.Byline?.Split(ZoteroClient.WhereAfter)[0] is { } byline && WhoAndWhen().IsMatch(byline)));
            })
            .OrderByDescending(w => w.Quotes).ThenByDescending(w => w.Characters).ThenBy(w => w.Title, StringComparer.Ordinal)];
    }

    /// <summary>A name and then a year, "Smith et al., 2024", and not where it was published alone, as of a year's conference.</summary>
    [GeneratedRegex(@"\p{L}.*[,(]\s*\d{4}\)?$")]
    private static partial Regex WhoAndWhen();
}
