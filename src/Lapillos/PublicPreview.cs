using System.Text.RegularExpressions;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>
/// What a journey's public link shows, for its owner to read before turning it on and at any time after, and what it leaves
/// out. Worked out from what the public routes answer with, so that the two can't say different things.
/// </summary>
/// <param name="Name">The starting Concept's name.</param>
/// <param name="Topics">How many Concepts the public map shows.</param>
/// <param name="Events">How many dated Events its Timeline shows.</param>
/// <param name="Works">What its text quotes, the most quoted first.</param>
/// <param name="Files">The Assets it shows, each named as it is there, with its address in the app.</param>
/// <param name="Pictures">The pictures, sound and film its text came with from its Sources, each once, with who made it and its licence.</param>
/// <param name="Agents">The agents that wrote parts of its text or dated things, which may draw on things it doesn't show.</param>
public sealed partial record PublicPreview(
    string Name, string? Goal, int Topics, int Events, int Eras, IReadOnlyList<PublicPreview.WorkPart> Works,
    IReadOnlyList<JourneyAssetView> Files, IReadOnlyList<AssetView> Pictures, IReadOnlyList<PublicPreview.AgentPart> Agents, PublicPreview.HiddenPart Hidden)
{
    /// <summary>
    /// An article, a paper, a page or a file, by what the text, and the checks of a Bridge's Hops, quote from it. The same
    /// words count once.
    /// </summary>
    /// <param name="Named">The link says its title. It doesn't for a PDF whose words it leaves out, unless it shows the PDF itself.</param>
    /// <param name="Byline">Who wrote it, when and where, or which site or repository it is from, as its citations say.</param>
    /// <param name="Personal">It is from a Source of the owner's own, such as Zotero, or a PDF kept with the journey.</param>
    /// <param name="KeptBack">How many of its quotes show without their words.</param>
    /// <param name="Topics">How many of the Concepts shown cite it.</param>
    /// <param name="Characters">How long the words shown are together.</param>
    /// <param name="Unattributed">It is a paper from Zotero that doesn't say who wrote it, or when.</param>
    public sealed record WorkPart(
        string SourceId, string Title, string? Byline, bool Named, bool Personal, int Quotes, int KeptBack, int Topics, int Characters, bool Unattributed);

    /// <param name="Name">What its token is called.</param>
    /// <param name="Dates">How many of the Events and Eras shown it gave.</param>
    public sealed record AgentPart(string Name, int Sections, int Dates);

    /// <summary>What belongs to the Concepts shown and is left out, as it is personal.</summary>
    /// <param name="Files">
    /// The personal Assets linked with them, and the PDFs their text cites that are linked with none of them. Those have no Concepts
    /// here, and the link leaves them out even when they are public.
    /// </param>
    /// <param name="HopChecks">How many checks of a Bridge's Hops. The one of a Hop that closes a Bridge never shows.</param>
    /// <param name="StartedFrom">The Concepts that don't say which item of a personal Source they were started from.</param>
    public sealed record HiddenPart(
        IReadOnlyList<SectionPart> Sections, IReadOnlyList<JourneyAssetView> Files, IReadOnlyList<EventPart> Events, int HopChecks,
        IReadOnlyList<AssetUseView> StartedFrom);

    /// <param name="Concept">The Concept whose text it is in.</param>
    /// <param name="FromDocuments">It was written from PDFs kept with the journey.</param>
    /// <param name="Quotes">How many quotes it has, which are left out with it.</param>
    public sealed record SectionPart(int Id, AssetUseView Concept, bool FromDocuments, int Quotes, string? Agent);

    /// <param name="Uncited">It is public, but the words it quotes are no longer in the Concept's text, which leaves it out.</param>
    public sealed record EventPart(int Id, AssetUseView Concept, string Name, string Date, bool Uncited);

    public static void Map(IEndpointRouteBuilder app) =>
        app.MapGet("/api/journeys/{id:guid}/public/preview", async (Guid id, LapillosDb db, AssetStore store, CancellationToken ct) =>
            await FindAsync(db, store, id, ct) is { } preview ? Results.Json(preview, JourneyEndpoints.Json) : Results.NotFound())
            .RequireJourney(JourneyAccess.Owner);

    /// <summary>The journey's, or nothing when there is no such journey. The caller checks that the owner asks.</summary>
    internal static Task<PublicPreview?> FindAsync(LapillosDb db, AssetStore store, Guid journeyId, CancellationToken ct) =>
        // All read as at one moment, so that a part moved meanwhile is neither missing nor there twice.
        db.ReadTogetherAsync(async () =>
        {
            var one = db.Journeys.Where(j => j.Id == journeyId);
            if (await PublicLinks.MapAsync(db, one, ct) is not { } map || await Timelines.LoadAsync(one, ct) is not { } dated)
            {
                return null;
            }

            var names = map.Concepts.ToDictionary(c => c.Id, c => c.Name);
            int[] ids = [.. names.Keys.Select(JourneyEndpoints.IdOf)];
            var concepts = await db.Set<Concept>().AsNoTracking().Where(c => ids.Contains(c.Id)).OrderBy(c => c.Id)
                .Include(c => c.Sections.OrderBy(s => s.Position)).ThenInclude(s => s.Passages)
                .AsSplitQuery().ToListAsync(ct);
            // As on the public link, a Concept nobody explored has no text to show.
            var written = concepts.Where(c => c.ExploredAt is not null).SelectMany(c => c.Sections.Select(s => (Concept: c, Section: s))).ToList();
            var shown = written.Where(w => ShowsSection(w.Section)).ToList();
            var assets = await AssetEndpoints.BesideAsync(db, journeyId, map, ct);
            var cited = written.SelectMany(w => w.Section.Passages).Select(SuppliedDocuments.AssetOf).OfType<Guid>()
                .Except(assets.Select(a => a.Asset.Id)).ToHashSet();
            var onlyCited = cited.Count == 0 ? [] : (await AssetEndpoints.ListAsync(db, journeyId, null, ct)).Where(a => cited.Contains(a.Id));
            var timeline = Timelines.PublicOf(dated, map, ct);
            var events = timeline.Events.Select(e => e.Id).ToHashSet();

            var files = assets.Where(a => AssetEndpoints.ShownPublicly(a.Asset)).ToList();
            var pictures = shown.SelectMany(w => w.Section.Media.Prepend(w.Section.Asset).OfType<Asset>())
                .Where(PublicLinks.ShowsMedia).DistinctBy(m => (m.SourceId, m.Key));
            int closing = await db.Set<Bridge>().CountAsync(b => b.ClosingEvidence != null && db.Set<Concept>().Any(c => ids.Contains(c.Id) && c.BridgeId == b.Id), ct);

            return new PublicPreview(
                map.Name, map.Goal, map.Concepts.Count, timeline.Events.Count, timeline.Eras.Count,
                WorksOf(shown, map, files.ToDictionary(a => a.Asset.Id, a => a.Asset.Title)),
                [.. files.Select(a => FileOf(a) with { Title = AssetEndpoints.PublicTitle(a.Asset, a.Uses) })],
                [.. pictures.Select(View.Of)],
                [.. shown.Select(w => (w.Section.Agent?.Name, Sections: 1, Dates: 0))
                    .Concat(timeline.Events.Select(e => e.Agent).Concat(timeline.Eras.Select(e => e.Agent)).Select(a => (a?.Name, Sections: 0, Dates: 1)))
                    .Where(a => a.Name is not null).GroupBy(a => a.Name!)
                    .Select(g => new AgentPart(g.Key, g.Sum(a => a.Sections), g.Sum(a => a.Dates)))
                    .OrderByDescending(a => a.Sections).ThenByDescending(a => a.Dates).ThenBy(a => a.Name, StringComparer.Ordinal)],
                new(
                    [.. written.Where(w => !ShowsSection(w.Section)).Select(w => new SectionPart(
                        w.Section.Id, Of(w.Concept), w.Section.DrawsOnDocuments, w.Section.Passages.Count, w.Section.Agent?.Name))],
                    [.. assets.Where(a => !AssetEndpoints.ShownPublicly(a.Asset)).Concat(onlyCited.Select(a => (a, (IReadOnlyList<AssetUseView>)[]))).Select(FileOf)],
                    [.. Timelines.Of(dated, Timelines.Reader.OfAll, ct).Events.Where(e => names.ContainsKey(e.ConceptId) && !events.Contains(e.Id))
                        .Select(e => new EventPart(e.Id, new(e.ConceptId, names[e.ConceptId]), e.Name, e.Date,
                            e is { Visibility: Visibility.Public, Citation: null }))],
                    concepts.Count(c => c.HopEvidence is { } checkedHop && checkedHop.Visible(false) is null) + closing,
                    [.. concepts.Where(c => c.Anchor is { } item && SourceCatalog.IsPersonal(item.SourceId, item.ItemKey)).Select(Of)]));

            static AssetUseView Of(Concept c) => new(View.Id(c), c.Name);

            JourneyAssetView FileOf((JourneyAsset Asset, IReadOnlyList<AssetUseView> Uses) a) =>
                JourneyAssetView.Of(a.Asset, JourneyAssetView.UrlOf(journeyId, a.Asset.Id), store, a.Uses);
        }, ct);

    private static readonly Func<Section, bool> ShowsSection = PublicLinks.ShowsSection.Compile();

    /// <summary>Words the link quotes, or a citation it shows without them.</summary>
    /// <param name="Item">What tells its work from the Source's others: its key or, from one that gives none, as Wikipedia, its title.</param>
    /// <param name="Words">Its words or, when the journey doesn't have them, something only this one has.</param>
    private sealed record Quote(string SourceId, string Item, string Title, string? Byline, bool Named, bool Personal, string ConceptId, string Words, bool KeptBack);

    private static List<WorkPart> WorksOf(IEnumerable<(Concept Concept, Section Section)> shown, PublicJourneyView map, Dictionary<Guid, string> files)
    {
        var cited = shown.SelectMany(w => w.Section.Passages.Select(p => new Quote(
            p.SourceId, p.ItemKey ?? $"{p.Byline}\n{p.Title}", p.Title, p.Byline,
            Named: !p.KeptBack() || View.KeptBack(p).Title == p.Title || (SuppliedDocuments.AssetOf(p) is { } pdf && files.GetValueOrDefault(pdf) == p.Title),
            SourceCatalog.IsPersonal(p.SourceId, p.ItemKey), View.Id(w.Concept), p.Text.Length > 0 ? p.Text : $"\n{p.Id}", p.KeptBack() || p.Text.Length == 0))).ToList();
        // What a Hop's check quotes keeps only the title of its work. The text may cite that work too, but a title many have,
        // such as a file's path in two repositories, doesn't say which it is.
        var works = cited.DistinctBy(q => (q.SourceId, q.Item)).ToLookup(q => (q.SourceId, q.Title));
        var checks = map.Concepts.Where(c => c.HopEvidence is { SourceId: not null, Title: not null, Quote.Length: > 0 }).Select(c =>
        {
            var check = c.HopEvidence!;
            return works[(check.SourceId!, check.Title!)].ToList() is [{ Personal: false } same]
                ? same with { ConceptId = c.Id, Words = check.Quote!, KeptBack = false }
                : new Quote(check.SourceId!, $"\n{check.Title}", check.Title!, null, Named: true, Personal: false, c.Id, check.Quote!, KeptBack: false);
        });
        return [.. cited.Concat(checks).GroupBy(q => (q.SourceId, q.Item)).Select(work =>
            {
                var first = work.First();
                var quotes = work.GroupBy(q => q.Words).Select(g => (Words: g.Key, KeptBack: g.All(q => q.KeptBack))).ToList();
                return new WorkPart(
                    first.SourceId, first.Title, first.Byline, work.Any(q => q.Named), first.Personal, quotes.Count, quotes.Count(q => q.KeptBack),
                    work.Select(q => q.ConceptId).Distinct().Count(), quotes.Where(q => !q.KeptBack).Sum(q => q.Words.Length),
                    first.SourceId == ZoteroSource.Id
                        && !(first.Byline?.Split(ZoteroClient.WhereAfter)[0] is { } byline && WhoAndWhen().IsMatch(byline)));
            })
            .OrderByDescending(w => w.Quotes).ThenByDescending(w => w.Characters).ThenBy(w => w.Title, StringComparer.Ordinal)];
    }

    /// <summary>A name and then a year, "Smith et al., 2024", and not where it was published alone, as of a year's conference.</summary>
    [GeneratedRegex(@"\p{L}.*\b\d{4}\)?$")]
    private static partial Regex WhoAndWhen();
}
