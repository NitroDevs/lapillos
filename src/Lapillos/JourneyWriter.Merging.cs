using System.Collections.Concurrent;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

public partial class JourneyWriter
{
    /// <summary>
    /// The Concept that each one merged away since the server started went into, for what was under way there and is saved
    /// after, such as a Chat's reply.
    /// </summary>
    private readonly ConcurrentDictionary<int, int> mergedInto = [];

    /// <summary>The Concept that one that has gone was merged into, or nothing when it wasn't since the server started.</summary>
    public int? MergedInto(int conceptId)
    {
        int? into = null;
        while (mergedInto.TryGetValue(into ?? conceptId, out int next))
        {
            into = next;
        }

        return into;
    }

    /// <param name="Removed">Every Concept that went, the merged one first, then Related Topics both offered.</param>
    /// <param name="Joined">The explored Concepts the kept one is joined to now and wasn't before.</param>
    public record ConceptMerge(MergeRefusal? Refused, IReadOnlyList<int>? Removed = null, IReadOnlyList<int>? Joined = null);

    /// <summary>
    /// Merges one Concept into another of the same journey, for good: <see cref="KnowledgeJourney.Merge"/> brings them
    /// together on the map, and everything kept at the one that goes moves to the one that stays. Its text follows the kept
    /// one's, headed by its name, and its earlier Versions follow the kept one's earlier Versions. Its Linked pages, Assets,
    /// Highlights, Chats, Visits, costs and the journeys started from it move too. The model is asked for nothing. Only the
    /// owner can, as only they delete a Concept.
    /// </summary>
    public async Task<ConceptMerge> MergeConceptsAsync(Guid journeyId, Guid ownerId, int keptId, int mergedId)
    {
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            // No Concept has the id 0, so no text is loaded: it is moved where it is.
            var journey = await LoadAsync(db, journeyId, ownerId, 0, JourneyAccess.Owner);
            if (journey?.Concepts.Find(c => c.Id == keptId) is not { } kept || journey.Concepts.Find(c => c.Id == mergedId) is not { } merged)
            {
                return new(MergeRefusal.NotFound);
            }

            if (IsBusy(journey, kept, merged))
            {
                return new(MergeRefusal.Busy);
            }

            if (journey.WhyNotMerge(kept, merged) is { } refused)
            {
                return new(refused);
            }

            int[] both = [keptId, mergedId];
            if (await db.Set<Section>().CountAsync(s => both.Contains(EF.Property<int?>(s, "ConceptId")!.Value)) > MostSections)
            {
                return new(MergeRefusal.TooManySections);
            }

            if (kept.ExploredAt is not null && await IsTooLongAsync(db, merged))
            {
                return new(MergeRefusal.TooLong);
            }

            if (kept.Pages.Concat(merged.Pages).DistinctBy(p => p.Url, StringComparer.Ordinal).Count() > LinkedPage.Most)
            {
                return new(MergeRefusal.TooManyPages);
            }

            await using var transaction = await db.Database.BeginTransactionAsync();
            await MoveTextAsync(db, merged, kept);
            // It leaves the journey's one place for a Start, and for an explored Concept of its name, before the kept one may
            // take either.
            await db.Set<Concept>().Where(c => c.Id == mergedId).ExecuteUpdateAsync(set => set
                .SetProperty(c => EF.Property<int?>(c, "ParentId"), keptId)
                .SetProperty(c => c.ExploredAt, (DateTime?)null));
            var done = journey.Merge(kept, merged, DateTime.UtcNow);
            await db.SaveChangesAsync();
            foreach (var (gone, into) in done.Folded)
            {
                await MoveKeptAsync(db, gone.Id, into.Id);
            }

            // Counted again now that nothing else can write: a page may have been added since.
            if (await db.Set<LinkedPage>().CountAsync(p => EF.Property<int>(p, "ConceptId") == keptId) > LinkedPage.Most)
            {
                return new(MergeRefusal.TooManyPages);
            }

            await UnlinkFromItselfAsync(db, keptId);
            List<int> removed = [.. done.Folded.Select(f => f.Gone.Id)];
            await db.RemoveFromSearchAsync(removed);
            await db.Set<Concept>().Where(c => removed.Contains(c.Id)).ExecuteDeleteAsync();
            // Read with a query of its own, as the Concept counts as loaded with the text it was asked for with, which was none.
            await db.Set<Section>().Where(s => EF.Property<int?>(s, "ConceptId") == keptId).LoadAsync();
            await db.IndexAsync(kept);
            // Known before it is saved, so that nothing finds a Concept gone and not where to, and unknown again if that fails.
            foreach (var (gone, into) in done.Folded)
            {
                mergedInto[gone.Id] = into.Id;
            }

            try
            {
                await transaction.CommitAsync();
            }
            catch
            {
                removed.ForEach(id => mergedInto.TryRemove(id, out _));
                throw;
            }

            return new(null, removed, [.. done.Joined.Select(c => c.Id)]);
        }
        finally
        {
            changing.Release();
        }
    }

    /// <summary>Whether the heading a Concept's text gets in another's makes its first Section, or a copy, longer than a file may hold.</summary>
    private static async Task<bool> IsTooLongAsync(LapillosDb db, Concept merged)
    {
        int? first = await db.Set<Section>().Where(s => EF.Property<int?>(s, "ConceptId") == merged.Id)
            .OrderBy(s => s.Position).Select(s => (int?)s.Id).FirstOrDefaultAsync();
        if (first is null)
        {
            return false;
        }

        int most = JourneyImport.Long - ConceptGenerator.MergedHeading(merged.Name).Length - 2;
        var copies = (await SectionCopies.OfConceptAsync(db, merged.Id)).With(first.Value);
        // Measured here, as SQLite counts characters where a file's limit counts UTF-16 units.
        return (await db.Set<Section>().Where(s => copies.Contains(s.Id)).Select(s => s.Text).ToListAsync()).Exists(t => t.Length > most);
    }

    /// <summary>
    /// Whether either Concept, or another by a name the kept one takes, is being written or a Bridge is being made from or
    /// to it, or a Bridge that starts, ends or passes there is being written, whose next stone may start at any moment, or
    /// any stone of it is, which counts as cemented only if that ends well.
    /// </summary>
    private bool IsBusy(KnowledgeJourney journey, Concept kept, Concept merged)
    {
        Concept[] both = [kept, merged];
        // One being explored by a name the kept one takes would find it taken once it is written, and paid for.
        var names = merged.Keys.ToHashSet();
        if (kept.ExploredAt is null)
        {
            names.Add(kept.NameKey);
        }

        bool namesake = journey.Concepts.Exists(c => names.Contains(c.NameKey) && _writing.ContainsKey(c.Id));
        // A Bridge to a Loose topic from wherever fits best may be about to start at either.
        bool fromAnywhere = journey.LooseTopics.Exists(l => _bridging.TryGetValue(l.Id, out int from) && from == 0);
        return namesake || fromAnywhere || both.Any(c => _writing.ContainsKey(c.Id) || _bridging.Values.Contains(c.Id) || _bridgingTo.Values.Contains(c.Id))
            || journey.Bridges.Exists(b => (both.Contains(b.From) || both.Contains(b.To) || kept.BridgeId == b.Id)
                && (_bridgeWriting.ContainsKey(b.Id) || journey.StonesOf(b).Exists(s => _writing.ContainsKey(s.Id))));
    }

    /// <summary>
    /// Puts a Concept's text after another's, as Sections added to the text it has now, and its earlier Versions after the
    /// other's. The Sections move as they are, with their Passages, media, Highlights and marks, and what was kept from
    /// them still leads to them. The first is headed by the name of the Concept it was about, so that the two texts can be
    /// told apart, and so is every copy of it in an earlier Version.
    /// </summary>
    private static async Task MoveTextAsync(LapillosDb db, Concept from, Concept to)
    {
        var sections = db.Set<Section>();
        var now = await sections.Where(s => EF.Property<int?>(s, "ConceptId") == to.Id).Select(s => s.Version).ToListAsync();
        var first = await sections.AsNoTracking().Where(s => EF.Property<int?>(s, "ConceptId") == from.Id)
            .OrderBy(s => s.Position).Select(s => new { s.Id, s.Text }).FirstOrDefaultAsync();
        if (now.Count == 0)
        {
            // Nothing to put it after: it has no earlier text either, so each Version keeps its number.
            await sections.Where(s => EF.Property<int?>(s, "ConceptId") == from.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(s => EF.Property<int?>(s, "ConceptId"), to.Id));
            await sections.Where(s => EF.Property<int?>(s, "EarlierConceptId") == from.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(s => EF.Property<int?>(s, "EarlierConceptId"), to.Id));
            return;
        }

        if (first is not null && ConceptGenerator.HeadingOf(first.Text) != ConceptGenerator.MergedHeading(from.Name))
        {
            var copies = (await SectionCopies.OfConceptAsync(db, from.Id)).With(first.Id);
            string heading = $"{ConceptGenerator.MergedHeading(from.Name)}\n\n";
            // Places in a Section's text move along: a Highlight's counts what shows, without spaces, and a Diagram's counts all.
            int shown = CitationFilter.Strip(from.Name).Count(c => !char.IsWhiteSpace(c));
            await sections.Where(s => copies.Contains(s.Id)).ExecuteUpdateAsync(set => set.SetProperty(s => s.Text, s => heading + s.Text));
            await db.Set<Highlight>().Where(h => copies.Contains(EF.Property<int>(h, "SectionId")))
                .ExecuteUpdateAsync(set => set.SetProperty(h => h.Start, h => h.Start + shown));
            await db.Assets.Where(a => a.FromSectionId != null && copies.Contains(a.FromSectionId.Value) && a.Derivation != null)
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.Derivation!.At, a => a.Derivation!.At + heading.Length));
        }

        // Bringing a Version back publishes nothing, which is told by what is in the same place now. No place in the one text
        // tells it of these, so they are personal until the owner, who may bring them back, says otherwise.
        await sections.Where(s => EF.Property<int?>(s, "EarlierConceptId") == from.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.Visibility, Visibility.Personal));

        int last = Math.Max(now[0], await sections.Where(s => EF.Property<int?>(s, "EarlierConceptId") == to.Id).MaxAsync(s => (int?)s.Version) ?? 0);
        await sections.Where(s => EF.Property<int?>(s, "EarlierConceptId") == from.Id).ExecuteUpdateAsync(set => set
            .SetProperty(s => EF.Property<int?>(s, "EarlierConceptId"), to.Id)
            .SetProperty(s => s.Version, s => s.Version + last));
        await sections.Where(s => EF.Property<int?>(s, "ConceptId") == from.Id).ExecuteUpdateAsync(set => set
            .SetProperty(s => EF.Property<int?>(s, "ConceptId"), to.Id)
            .SetProperty(s => s.Position, s => s.Position + now.Count)
            .SetProperty(s => s.Version, now[0]));
    }

    /// <summary>Moves everything the database keeps at a Concept, but for its text, to another, before it is deleted.</summary>
    private static async Task MoveKeptAsync(LapillosDb db, int from, int to)
    {
        await db.Set<Section>().Where(s => EF.Property<int?>(s, "TopicId") == from)
            .ExecuteUpdateAsync(set => set.SetProperty(s => EF.Property<int?>(s, "TopicId"), to));
        await db.Set<Highlight>().Where(h => EF.Property<int>(h, "TopicId") == from)
            .ExecuteUpdateAsync(set => set.SetProperty(h => EF.Property<int>(h, "TopicId"), to));

        // A page added to both, and an Asset linked with both, is there already.
        var pages = db.Set<LinkedPage>();
        await pages.Where(p => EF.Property<int>(p, "ConceptId") == from && pages.Any(q => EF.Property<int>(q, "ConceptId") == to && q.Url == p.Url))
            .ExecuteDeleteAsync();
        await pages.Where(p => EF.Property<int>(p, "ConceptId") == from)
            .ExecuteUpdateAsync(set => set.SetProperty(p => EF.Property<int>(p, "ConceptId"), to));
        // Both may date the same thing. An Event of the one that stays is kept, however the other quotes it,
        // unless only the other's was corrected by hand.
        var events = db.Set<DatedEvent>();
        var there = await events.AsNoTracking().Where(e => EF.Property<int>(e, "ConceptId") == to).ToListAsync();
        var twiceDated = (await events.AsNoTracking().Where(e => EF.Property<int>(e, "ConceptId") == from).ToListAsync())
            .Select(e => (Moved: e, Same: there.FindAll(e.IsSame))).Where(e => e.Same.Count > 0)
            .SelectMany(e => e.Moved.CorrectedBy is not null && e.Same.TrueForAll(s => s.CorrectedBy is null) ? e.Same : [e.Moved])
            .Select(e => e.Id).ToList();
        await events.Where(e => twiceDated.Contains(e.Id)).ExecuteDeleteAsync();
        await events.Where(e => EF.Property<int>(e, "ConceptId") == from)
            .ExecuteUpdateAsync(set => set.SetProperty(e => EF.Property<int>(e, "ConceptId"), to));
        await db.Set<Era>().Where(e => EF.Property<int?>(e, "ConceptId") == from)
            .ExecuteUpdateAsync(set => set.SetProperty(e => EF.Property<int?>(e, "ConceptId"), to));
        var links = db.Set<Association>();
        await links.Where(a => EF.Property<int>(a, "ConceptId") == from && links.Any(b => EF.Property<int>(b, "ConceptId") == to && b.AssetId == a.AssetId))
            .ExecuteDeleteAsync();
        await links.Where(a => EF.Property<int>(a, "ConceptId") == from)
            .ExecuteUpdateAsync(set => set.SetProperty(a => EF.Property<int>(a, "ConceptId"), to));
        await db.Assets.Where(a => a.FromConceptId == from).ExecuteUpdateAsync(set => set.SetProperty(a => a.FromConceptId, to));

        await db.Set<Visit>().Where(v => EF.Property<int>(v, "ConceptId") == from)
            .ExecuteUpdateAsync(set => set.SetProperty(v => EF.Property<int>(v, "ConceptId"), to));
        await db.Set<JourneyReading>().Where(r => r.ConceptId == from).ExecuteUpdateAsync(set => set.SetProperty(r => r.ConceptId, to));
        await db.JourneyLinks.Where(l => l.FromConceptId == from).ExecuteUpdateAsync(set => set.SetProperty(l => l.FromConceptId, to));
        await db.ModelCalls.Where(c => c.ConceptId == from).ExecuteUpdateAsync(set => set.SetProperty(c => c.ConceptId, to));

        // Each Person has one Chat at a Concept: two become one, its messages in the order they were said.
        var twice = await db.Chats.Where(c => c.ConceptId == from)
            .Join(db.Chats.Where(c => c.ConceptId == to), c => c.PersonId, c => c.PersonId, (gone, kept) => new { Gone = gone.Id, Kept = kept.Id })
            .ToListAsync();
        foreach (var chat in twice)
        {
            await db.Set<ChatEntry>().Where(m => EF.Property<int?>(m, "ChatId") == chat.Gone)
                .ExecuteUpdateAsync(set => set.SetProperty(m => EF.Property<int?>(m, "ChatId"), chat.Kept));
            await db.Chats.Where(c => c.Id == chat.Gone).ExecuteDeleteAsync();
        }

        await db.Chats.Where(c => c.ConceptId == from).ExecuteUpdateAsync(set => set.SetProperty(c => c.ConceptId, to));
    }

    /// <summary>
    /// Takes away what in a Concept's own text leads to the Concept itself: a Section made into the topic now merged with it
    /// is a Section like any other again, and highlighted words that led there lead nowhere.
    /// </summary>
    private static async Task UnlinkFromItselfAsync(LapillosDb db, int conceptId)
    {
        var own = db.Set<Section>().Where(s => EF.Property<int?>(s, "ConceptId") == conceptId || EF.Property<int?>(s, "EarlierConceptId") == conceptId);
        await db.Set<Highlight>()
            .Where(h => EF.Property<int>(h, "TopicId") == conceptId && own.Any(s => s.Id == EF.Property<int>(h, "SectionId")))
            .ExecuteDeleteAsync();
        await own.Where(s => EF.Property<int?>(s, "TopicId") == conceptId)
            .ExecuteUpdateAsync(set => set.SetProperty(s => EF.Property<int?>(s, "TopicId"), (int?)null));
    }
}
