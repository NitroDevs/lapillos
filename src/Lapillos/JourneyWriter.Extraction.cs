using Microsoft.EntityFrameworkCore;

namespace Lapillos;

public partial class JourneyWriter
{
    /// <summary>
    /// Keeps one Inline Diagram, as <see cref="ExtractDiagramsAsync"/> keeps several. The caller checks that the Person may
    /// change the journey.
    /// </summary>
    public async Task<ExtractionResult> ExtractDiagramAsync(
        Guid journeyId, Guid personId, string? reader, DiagramOccurrence wanted, string? agent = null, CancellationToken ct = default) =>
        (await ExtractDiagramsAsync(journeyId, personId, reader, [wanted], agent, heedLock: false, ct))[0];

    /// <summary>
    /// Keeps Inline Diagrams from stored Sections as Diagram Assets of the journey, each linked with its Section's Concept
    /// (ADR 0024). The Sections are read here, not taken from the request, and stay as they were: no Version is made and no
    /// model is asked. Keeping the same occurrence again finds the Asset it became, while that Asset is kept and the Section
    /// is too; an identical fence elsewhere is another occurrence. The caller checks that the Person may change the journey.
    /// </summary>
    /// <remarks>
    /// The Sections, what was kept before and the room left are read once for them all (issue 89), and every new Asset is
    /// saved in one change: all of them, or none if saving fails.
    /// </remarks>
    /// <param name="heedLock">
    /// Whether a lock another Person has taken since the caller checked stops it. Writing already under way when a journey is
    /// locked finishes, so what it keeps of its own doesn't heed one.
    /// </param>
    /// <returns>What became of each, in the order asked.</returns>
    public async Task<IReadOnlyList<ExtractionResult>> ExtractDiagramsAsync(
        Guid journeyId, Guid personId, string? reader, IReadOnlyList<DiagramOccurrence> wanted, string? agent, bool heedLock,
        CancellationToken ct = default)
    {
        var results = new ExtractionResult[wanted.Count];
        var sectionIds = wanted.Select(w => w.SectionId).Distinct().ToList();

        // The Sections' text is read and searched before the lock is taken, so that a long one holds up no other change, and
        // read again under it, so that what is kept is what is there.
        Dictionary<int, StoredSection> scanned;
        await using (var reading = scopes.CreateAsyncScope())
        {
            scanned = await StoredSectionsAsync(reading.ServiceProvider.GetRequiredService<LapillosDb>(), journeyId, sectionIds, ct);
        }

        var fences = scanned.ToDictionary(s => s.Key, s => MermaidFences.Find(s.Value.Text, ct).ToDictionary(f => f.At));
        var found = new List<FoundOccurrence>(wanted.Count);
        foreach (var (w, i) in wanted.Select((w, i) => (w, i)))
        {
            if (!fences.TryGetValue(w.SectionId, out var inSection))
            {
                results[i] = new(ExtractionChange.SectionNotFound);
            }
            else if (!inSection.TryGetValue(w.At, out var fence) || !string.Equals(fence.Text, w.Text, StringComparison.Ordinal))
            {
                results[i] = new(ExtractionChange.Stale);
            }
            else if (!Keepable(fence.Text))
            {
                results[i] = new(ExtractionChange.NotSupported);
            }
            else
            {
                byte[] bytes = System.Text.Encoding.UTF8.GetBytes(fence.Text);
                found.Add(new(i, w, fence, bytes.Length, AssetStore.Hash(bytes)));
            }
        }

        if (found.Count == 0)
        {
            return results;
        }

        await changing.WaitAsync(ct);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var sections = await StoredSectionsAsync(db, journeyId, sectionIds, ct);
            var still = new List<FoundOccurrence>(found.Count);
            foreach (var f in found)
            {
                if (!sections.TryGetValue(f.Wanted.SectionId, out var section))
                {
                    results[f.Index] = new(ExtractionChange.SectionNotFound);
                }
                // Text read as current may have become an earlier Version's since, as when the Concept was written again.
                else if ((f.Wanted.CurrentOnly && !section.Current)
                    || !string.Equals(section.Text, scanned[section.Id].Text, StringComparison.Ordinal))
                {
                    results[f.Index] = new(ExtractionChange.Stale);
                }
                else
                {
                    still.Add(f);
                }
            }

            await KeepAsync(db, new(journeyId, personId, reader, agent, heedLock), still, sections, results, ct);
            return results;
        }
        finally
        {
            changing.Release();
        }
    }

    /// <summary>
    /// Finds the Assets these occurrences were kept as before, and keeps the others in one change, as far as there is room.
    /// Called under the writer's lock, with Sections read under it.
    /// </summary>
    private async Task KeepAsync(
        LapillosDb db, ExtractionFor by, List<FoundOccurrence> found, Dictionary<int, StoredSection> sections,
        ExtractionResult[] results, CancellationToken ct)
    {
        // The same Section carried unchanged into other Versions holds the same occurrence (issue 91).
        var copies = new Dictionary<int, SectionCopies>();
        foreach (int conceptId in found.Select(f => sections[f.Wanted.SectionId].ConceptId).Distinct())
        {
            copies[conceptId] = await SectionCopies.OfConceptAsync(db, conceptId, ct);
        }

        (int Section, int At, string Hash) Occurrence(FoundOccurrence f) =>
            (copies[sections[f.Wanted.SectionId].ConceptId].Of(f.Wanted.SectionId), f.Fence.At, f.Hash);

        var kept = await KeptAsync(db, by.JourneyId, [.. found.Select(f => f.Wanted.SectionId).Distinct()], id => copies[sections[id].ConceptId], ct);
        if (found.Exists(f => !kept.ContainsKey(Occurrence(f))))
        {
            var room = await RoomAsync(db, by.JourneyId, ct);
            // It holds off every other write to the database, so nobody locks the journey between the check and the save.
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var now = clock.GetUtcNow().UtcDateTime;
            bool locked = by.HeedLock && await JourneyLocks.FindAsync(db, by.JourneyId, now, ct) is { } held && held.ById != by.PersonId;
            var conceptIds = copies.Keys.ToList();
            var concepts = locked ? [] : await db.Set<Concept>().Where(c => conceptIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
            int added = 0;
            foreach (var f in found)
            {
                // Kept before, or a moment ago when it is named twice: it is found below.
                if (kept.ContainsKey(Occurrence(f)))
                {
                    continue;
                }

                if (locked || !room.Take(f.Size))
                {
                    results[f.Index] = new(locked ? ExtractionChange.Locked : ExtractionChange.Full);
                    continue;
                }

                var section = sections[f.Wanted.SectionId];
                // Assets are listed by when they were added, so each is a moment after the one before, in the order asked.
                var asset = DiagramAsset(by, f, section, concepts[section.ConceptId], now.AddTicks(added++));
                db.Assets.Add(asset);
                kept[Occurrence(f)] = asset.Id;
                results[f.Index] = new(ExtractionChange.Created, asset);
            }

            if (added > 0)
            {
                (await db.Journeys.SingleAsync(j => j.Id == by.JourneyId, ct)).Changed(now);
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
        }

        var before = found.Where(f => results[f.Index] is null).ToList();
        if (before.Count > 0)
        {
            var ids = before.Select(f => kept[Occurrence(f)]).Distinct().ToList();
            var existing = await db.Assets.Include(a => a.Associations.OrderBy(x => x.Id)).ThenInclude(x => x.Concept)
                .Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
            foreach (var f in before)
            {
                results[f.Index] = new(ExtractionChange.Existing, existing[kept[Occurrence(f)]]);
            }
        }
    }

    /// <summary>
    /// The Diagram Assets kept from these Sections, or from any copy of them, by the Section (as <see cref="SectionCopies"/>
    /// groups its copies), where the fence starts and its text's hash.
    /// </summary>
    private static async Task<Dictionary<(int Section, int At, string Hash), Guid>> KeptAsync(
        LapillosDb db, Guid journeyId, IReadOnlyList<int> sectionIds, Func<int, SectionCopies> copiesOf, CancellationToken ct)
    {
        // Each copy, with the one Section that stands for them all.
        var stands = new Dictionary<int, int>();
        foreach (int id in sectionIds)
        {
            var copies = copiesOf(id);
            foreach (int copy in copies.With(id))
            {
                stands[copy] = copies.Of(id);
            }
        }

        var from = stands.Keys.ToList();
        var kept = await db.Assets.Where(a => a.JourneyId == journeyId && a.Kind == AssetKind.Diagram
                && a.FromSectionId != null && from.Contains(a.FromSectionId.Value))
            // The oldest, should an import have brought two of the same occurrence.
            .OrderBy(a => a.AddedAt).ThenBy(a => a.Id)
            .Select(a => new { a.Id, Section = a.FromSectionId!.Value, a.Derivation!.At, a.Sha256 }).ToListAsync(ct);
        var byOccurrence = new Dictionary<(int, int, string), Guid>();
        foreach (var a in kept)
        {
            byOccurrence.TryAdd((stands[a.Section], a.At, a.Sha256), a.Id);
        }

        return byOccurrence;
    }

    private static JourneyAsset DiagramAsset(ExtractionFor by, FoundOccurrence f, StoredSection section, Concept concept, DateTime at) => new()
    {
        JourneyId = by.JourneyId,
        Kind = AssetKind.Diagram,
        Origin = AssetOrigin.Extraction,
        Title = f.Wanted.Title ?? DiagramTitles.Of(f.Fence.Text, concept.Name),
        MediaType = DiagramTitles.MediaType,
        Size = f.Size,
        Sha256 = f.Hash,
        Text = f.Fence.Text,
        // Copied material isn't published by being copied: it starts personal, as supplied material does.
        Visibility = Visibility.Personal,
        PersonId = by.PersonId,
        Reader = by.Reader,
        AgentName = by.Agent,
        AddedAt = at,
        FromSectionId = section.Id,
        FromConcept = concept,
        Derivation = new(
            concept.Name, f.Fence.At, section.Version, section.Model, section.Provider, section.Agent, section.WrittenAt,
            section.Visibility == Visibility.Personal),
        Associations = [new Association { Concept = concept, CreatedAt = at }],
    };

    /// <summary>
    /// After new writing is saved, keeps each Inline Diagram that can be kept in these Sections as a Diagram Asset, when the
    /// Person who wrote them, or whose agent did, has turned on <see cref="Person.AutomaticDiagramExtraction"/> (issue 58).
    /// It is the same operation as Save as Asset, with no Model Call and no new Version. A Section that other writing has
    /// since carried into an earlier Version is still kept from, as it was new writing when it was written. The writing
    /// stays as it is whatever happens here: a failure, which keeps none of them, or a journey with no room for them all is
    /// logged, and each Diagram can still be kept by hand.
    /// </summary>
    /// <param name="personId">Who wrote the Sections, or whose agent did: their own choice applies, never the owner's.</param>
    /// <param name="agent">The agent's token that wrote them, when one did.</param>
    internal async Task KeepWrittenDiagramsAsync(Guid journeyId, Guid personId, IReadOnlyList<int> sectionIds, string? agent = null)
    {
        if (sectionIds.Count == 0)
        {
            return;
        }

        try
        {
            string? reader;
            Dictionary<int, string> texts;
            await using (var scope = scopes.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
                var person = await db.People.AsNoTracking().Where(p => p.Id == personId)
                    .Select(p => new { p.AutomaticDiagramExtraction, p.Name }).FirstOrDefaultAsync();
                if (person is not { AutomaticDiagramExtraction: true })
                {
                    return;
                }

                reader = Readers.Tidy(person.Name);
                texts = await db.Set<Section>().AsNoTracking().Where(s => sectionIds.Contains(s.Id))
                    .Select(s => new { s.Id, s.Text }).ToDictionaryAsync(s => s.Id, s => s.Text);
            }

            var wanted = sectionIds.Where(texts.ContainsKey)
                .SelectMany(id => MermaidFences.Find(texts[id]).Where(f => Keepable(f.Text)).Select(f => new DiagramOccurrence(id, f.At, f.Text)))
                .ToList();
            var results = await ExtractDiagramsAsync(journeyId, personId, reader, wanted, agent, heedLock: false);
            if (results.Any(r => r.Change == ExtractionChange.Full))
            {
                log.LogInformation("The journey {Journey} keeps as many Assets as it may, so not all new Diagrams were kept automatically", journeyId);
            }
        }
        catch (Exception e)
        {
            // What was written is saved already, and stays.
            log.LogWarning(e, "Diagrams in new writing in the journey {Journey} couldn't be kept automatically", journeyId);
        }
    }

    /// <summary>Who keeps Diagrams, in which journey, and whether another Person's lock stops them.</summary>
    private sealed record ExtractionFor(Guid JourneyId, Guid PersonId, string? Reader, string? Agent, bool HeedLock);

    /// <summary>One occurrence asked for, found in its Section's text and fit to keep.</summary>
    /// <param name="Index">Where it is among those asked for.</param>
    private sealed record FoundOccurrence(int Index, DiagramOccurrence Wanted, MermaidFence Fence, int Size, string Hash);

    /// <summary>What Extraction needs of a stored Section, without its Sources, Passages or media.</summary>
    /// <param name="Current">Whether it is in its Concept's text now, not an earlier Version's.</param>
    /// <param name="Agent">The agent's token that wrote it, when one did.</param>
    private sealed record StoredSection(
        int Id, int ConceptId, bool Current, string Text, int Version, string Model, string? Provider, string? Agent, DateTime WrittenAt,
        Visibility Visibility);

    /// <summary>Those of these Sections that the journey has, current or of an earlier Version, by their ids.</summary>
    private static Task<Dictionary<int, StoredSection>> StoredSectionsAsync(
        LapillosDb db, Guid journeyId, List<int> ids, CancellationToken ct) =>
        (from s in db.Set<Section>()
         join c in db.Set<Concept>()
             on EF.Property<int?>(s, "ConceptId") ?? EF.Property<int?>(s, "EarlierConceptId") equals c.Id
         where ids.Contains(s.Id) && EF.Property<Guid>(c, "JourneyId") == journeyId
         select new StoredSection(
             s.Id, c.Id, EF.Property<int?>(s, "ConceptId") != null, s.Text, s.Version, s.Model, s.Provider, s.AgentName, s.WrittenAt,
             s.Visibility)).ToDictionaryAsync(s => s.Id, ct);
}
