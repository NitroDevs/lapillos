using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>What became of a change to a journey's Assets.</summary>
public enum AssetChange
{
    Done,
    /// <summary>No such Asset in the journey.</summary>
    NotFound,
    /// <summary>No such Concept in the journey.</summary>
    ConceptNotFound,
    /// <summary>The journey, or the server, keeps as many Assets as it may.</summary>
    Full,
    /// <summary>The Asset supports Concepts the delete didn't expect.</summary>
    InUse,
    /// <summary>Only the journey's owner, or whoever supplied the Asset, may delete it.</summary>
    NotYours,
    /// <summary>The Asset was copied from a personal Section, which is still personal or has gone, so it stays personal.</summary>
    PersonalSource,
}

/// <summary>
/// Which of a Concept's Sections are the same Section, carried unchanged from one Version into the next (issue 91): what
/// was kept from one of them, such as a Diagram, is found from each.
/// </summary>
public sealed class SectionCopies
{
    private readonly Dictionary<int, int> root;

    private SectionCopies(Dictionary<int, int> root) => this.root = root;

    /// <summary>The Concept's Sections, current and of earlier Versions, grouped by the Section each was carried from.</summary>
    public static async Task<SectionCopies> OfConceptAsync(LapillosDb db, int conceptId, CancellationToken ct = default)
    {
        var sections = await db.Set<Section>().AsNoTracking()
            .Where(s => EF.Property<int?>(s, "ConceptId") == conceptId || EF.Property<int?>(s, "EarlierConceptId") == conceptId)
            .Select(s => new { s.Id, s.CarriedFromId }).ToListAsync(ct);
        return Of([.. sections.Select(s => (s.Id, s.CarriedFromId))]);
    }

    /// <summary>These Sections, each by its id and the one it was carried from, grouped.</summary>
    public static SectionCopies Of(IReadOnlyCollection<(int Id, int? CarriedFromId)> sections)
    {
        var parent = sections.ToDictionary(s => s.Id, s => s.Id);
        int Find(int id)
        {
            while (parent[id] != id)
            {
                parent[id] = parent[parent[id]];
                id = parent[id];
            }

            return id;
        }

        foreach (var (id, carriedFromId) in sections)
        {
            // One carried from a Section the Concept no longer has stands alone.
            if (carriedFromId is { } from && parent.ContainsKey(from))
            {
                parent[Find(id)] = Find(from);
            }
        }

        return new(sections.ToDictionary(s => s.Id, s => Find(s.Id)));
    }

    /// <summary>The same Section for every copy of it: a Section the Concept doesn't have is its own.</summary>
    public int Of(int sectionId) => root.TryGetValue(sectionId, out int found) ? found : sectionId;

    /// <summary>The Section and every copy of it.</summary>
    public List<int> With(int sectionId)
    {
        int of = Of(sectionId);
        return [.. root.Where(r => r.Value == of).Select(r => r.Key).Append(sectionId).Distinct()];
    }
}

/// <summary>
/// What of a Concept's text counts as personal, in whichever Version it is read. Copies of one Section are marked
/// together, but may have been marked apart in a database from before that: the copy in the current text then says it for
/// all of them or, where only earlier Versions have the Section, a mark on any copy counts.
/// </summary>
public sealed class SectionMarks
{
    private readonly SectionCopies copies;
    private readonly ILookup<int, Marked> asked;

    /// <param name="Now">Whether it is in the Concept's current text.</param>
    /// <param name="Passages">The numbers of its Passages marked personal.</param>
    private sealed record Marked(int Id, int? CarriedFromId, Visibility Visibility, bool Now, List<int> Passages);

    private SectionMarks(IReadOnlyCollection<Marked> sections)
    {
        copies = SectionCopies.Of([.. sections.Select(s => (s.Id, s.CarriedFromId))]);
        asked = sections.GroupBy(s => copies.Of(s.Id))
            .SelectMany(g => g.Any(s => s.Now) ? g.Where(s => s.Now) : g)
            .ToLookup(s => copies.Of(s.Id));
    }

    public static async Task<SectionMarks> OfConceptAsync(LapillosDb db, int conceptId, CancellationToken ct = default)
    {
        var sections = await db.Set<Section>().AsNoTracking()
            .Where(s => EF.Property<int?>(s, "ConceptId") == conceptId || EF.Property<int?>(s, "EarlierConceptId") == conceptId)
            .Select(s => new Marked(s.Id, s.CarriedFromId, s.Visibility, EF.Property<int?>(s, "ConceptId") != null,
                s.Passages.Where(p => p.Visibility == Visibility.Personal).Select(p => p.Number).ToList())).ToListAsync(ct);
        return new(sections);
    }

    /// <summary>The same, of a Concept loaded with its earlier Sections and all the Passages.</summary>
    public static SectionMarks Of(Concept concept) => new([
        .. concept.Sections.Select(s => (Section: s, Now: true)).Concat(concept.EarlierSections.Select(s => (Section: s, Now: false)))
            .Select(x => new Marked(x.Section.Id, x.Section.CarriedFromId, x.Section.Visibility, x.Now,
                [.. x.Section.Passages.Where(p => p.Visibility == Visibility.Personal).Select(p => p.Number)])),
    ]);

    /// <summary>Whether the Section counts as personal. One the Concept doesn't have does.</summary>
    public bool IsPersonal(int sectionId) =>
        asked[copies.Of(sectionId)] is var kept && (!kept.Any() || kept.Any(s => s.Visibility == Visibility.Personal));

    /// <summary>Whether the Section is in the Concept's current text, and public there.</summary>
    public bool IsPublicNow(int sectionId) => !IsPersonal(sectionId) && asked[copies.Of(sectionId)].Any(s => s.Now);

    /// <summary>Whether the Section's Passage of that number is marked personal.</summary>
    public bool IsPersonal(int sectionId, int passage) => asked[copies.Of(sectionId)].Any(s => s.Passages.Contains(passage));
}

/// <summary>What became of a request to keep an Inline Diagram as an Asset.</summary>
public enum ExtractionChange
{
    /// <summary>A new Asset was kept.</summary>
    Created,
    /// <summary>This occurrence was kept before: the Asset found is the one it became.</summary>
    Existing,
    /// <summary>No such Section in the journey, current or of an earlier Version.</summary>
    SectionNotFound,
    /// <summary>
    /// The Section has no completed Mermaid fence starting there, or that fence's text isn't the text the reader saw: the
    /// Section changed, or the request points somewhere else.
    /// </summary>
    Stale,
    /// <summary>The Diagram isn't one the server's preview draws.</summary>
    NotSupported,
    /// <summary>The journey, or the server, keeps as many Assets as it may.</summary>
    Full,
}

/// <param name="Asset">The Asset kept, new or found, with the Concepts it supports.</param>
public record ExtractionResult(ExtractionChange Change, JourneyAsset? Asset = null);

/// <summary>Which Inline Diagram to keep: one occurrence in one stored Section.</summary>
/// <param name="SectionId">The Section's id, as the journey's view gives it.</param>
/// <param name="At">Where its opening fence starts in the Section's text (<see cref="MermaidFence.At"/>).</param>
/// <param name="Text">The Diagram's text as the reader or agent saw it, to be sure it is still the one there.</param>
/// <param name="Title">What to call it. When left out, it is named for its kind and its Concept.</param>
/// <param name="CurrentOnly">Whether the Section must still be one of its Concept's current Sections, not an earlier Version's.</param>
public record DiagramOccurrence(int SectionId, int At, string Text, string? Title = null, bool CurrentOnly = false);

/// <param name="Asset">The Asset as it is now, with the Concepts it supports, or as it was before it was deleted.</param>
/// <param name="Uses">For <see cref="AssetChange.InUse"/>: the Concepts it supports.</param>
public record AssetResult(AssetChange Change, JourneyAsset? Asset = null, IReadOnlyList<AssetUseView>? Uses = null);

/// <summary>An image to keep with a journey, checked, with what to call it and where it goes.</summary>
/// <param name="Concepts">The Concepts it supports from the start, by id. Each must be in the journey.</param>
/// <param name="Agent">The agent's token that supplies it, when an agent does.</param>
public record NewAsset(
    byte[] Bytes, AssetFile File, string Title, IReadOnlyList<int> Concepts, Visibility Visibility, string? Reader, string? Agent = null);

public partial class JourneyWriter
{
    /// <summary>
    /// Keeps an image with the journey, linked with the Concepts given. Its file is written first, and deleted again if its
    /// row can't be saved. The caller checks that the Person may change the journey.
    /// </summary>
    public async Task<AssetResult> AddAssetAsync(Guid journeyId, Guid personId, NewAsset added, CancellationToken ct = default)
    {
        var store = assets ?? throw new InvalidOperationException("This server keeps no Assets: it has no AssetStore.");
        await changing.WaitAsync(ct);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            if (await db.Journeys.SingleOrDefaultAsync(j => j.Id == journeyId, ct) is not { } journey)
            {
                return new(AssetChange.NotFound);
            }

            var concepts = await ConceptsAsync(db, journeyId, added.Concepts, ct);
            if (concepts is null)
            {
                return new(AssetChange.ConceptNotFound);
            }

            if (!await RoomForAsync(db, journeyId, added.Bytes.Length, ct))
            {
                return new(AssetChange.Full);
            }

            var now = clock.GetUtcNow().UtcDateTime;
            var asset = new JourneyAsset
            {
                JourneyId = journeyId,
                Kind = added.File.Kind,
                Title = added.Title,
                MediaType = added.File.MediaType,
                Width = added.File.Width,
                Height = added.File.Height,
                Size = added.Bytes.Length,
                Sha256 = AssetStore.Hash(added.Bytes),
                Visibility = added.Visibility,
                PersonId = personId,
                Reader = added.Reader,
                AgentName = added.Agent,
                AddedAt = now,
                Associations = [.. concepts.Select(c => new Association { Concept = c, CreatedAt = now })],
            };

            await store.SaveAsync(journeyId, asset.Id, added.Bytes, ct);
            try
            {
                db.Assets.Add(asset);
                journey.Changed(now);
                await db.SaveChangesAsync(ct);
            }
            catch
            {
                store.Delete(journeyId, asset.Id);
                throw;
            }

            return new(AssetChange.Done, asset);
        }
        finally
        {
            changing.Release();
        }
    }

    /// <summary>
    /// Keeps an Inline Diagram from a stored Section as a Diagram Asset of the journey, linked with the Section's Concept
    /// (ADR 0024). The Section is read here, not taken from the request, and stays as it was: no Version is made and no model
    /// is asked. Keeping the same occurrence again finds the Asset it became, while that Asset is kept and the Section is too;
    /// an identical fence elsewhere is another occurrence. The caller checks that the Person may change the journey.
    /// </summary>
    public async Task<ExtractionResult> ExtractDiagramAsync(
        Guid journeyId, Guid personId, string? reader, DiagramOccurrence wanted, string? agent = null, CancellationToken ct = default)
    {
        // The Section's text is read and searched before the lock is taken, so that a long one holds up no other change, and
        // read again under it, so that what is kept is what is there.
        string scanned;
        MermaidFence? fence;
        await using (var reading = scopes.CreateAsyncScope())
        {
            if (await SectionTextAsync(reading.ServiceProvider.GetRequiredService<LapillosDb>(), journeyId, wanted.SectionId, ct) is not { } text)
            {
                return new(ExtractionChange.SectionNotFound);
            }

            scanned = text;
            fence = MermaidFences.Find(text, ct).FirstOrDefault(f => f.At == wanted.At);
        }

        if (fence is null || !string.Equals(fence.Text, wanted.Text, StringComparison.Ordinal))
        {
            return new(ExtractionChange.Stale);
        }

        if (!Keepable(fence.Text))
        {
            return new(ExtractionChange.NotSupported);
        }

        await changing.WaitAsync(ct);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            if (await db.Journeys.SingleOrDefaultAsync(j => j.Id == journeyId, ct) is not { } journey)
            {
                return new(ExtractionChange.SectionNotFound);
            }

            var concept = await db.Journeys.Where(j => j.Id == journeyId).SelectMany(j => j.Concepts)
                .Where(c => c.Sections.Any(s => s.Id == wanted.SectionId) || c.EarlierSections.Any(s => s.Id == wanted.SectionId))
                .SingleOrDefaultAsync(ct);
            if (concept is null)
            {
                return new(ExtractionChange.SectionNotFound);
            }

            // Text read as current may have become an earlier Version's since, as when the Concept was written again.
            if (wanted.CurrentOnly && !await db.Set<Concept>().Where(c => c.Id == concept.Id).SelectMany(c => c.Sections).AnyAsync(s => s.Id == wanted.SectionId, ct))
            {
                return new(ExtractionChange.Stale);
            }

            var section = await db.Set<Section>().SingleAsync(s => s.Id == wanted.SectionId, ct);
            if (!string.Equals(section.Text, scanned, StringComparison.Ordinal))
            {
                return new(ExtractionChange.Stale);
            }

            string hash = AssetStore.Hash(System.Text.Encoding.UTF8.GetBytes(fence.Text));
            // The same Section carried unchanged into other Versions holds the same occurrence (issue 91).
            var copies = (await SectionCopies.OfConceptAsync(db, concept.Id, ct)).With(section.Id);
            var kept = await db.Assets.Where(a => a.JourneyId == journeyId && a.Kind == AssetKind.Diagram
                    && a.FromSectionId != null && copies.Contains(a.FromSectionId.Value) && a.Derivation!.At == fence.At && a.Sha256 == hash)
                .OrderBy(a => a.AddedAt).ThenBy(a => a.Id).Select(a => a.Id).FirstOrDefaultAsync(ct);
            if (kept != Guid.Empty)
            {
                return new(ExtractionChange.Existing, await FindAssetAsync(db, journeyId, kept));
            }

            var now = clock.GetUtcNow().UtcDateTime;
            int size = System.Text.Encoding.UTF8.GetByteCount(fence.Text);
            if (!await RoomForAsync(db, journeyId, size, ct))
            {
                return new(ExtractionChange.Full);
            }

            var asset = new JourneyAsset
            {
                JourneyId = journeyId,
                Kind = AssetKind.Diagram,
                Origin = AssetOrigin.Extraction,
                Title = wanted.Title ?? DiagramTitles.Of(fence.Text, concept.Name),
                MediaType = DiagramTitles.MediaType,
                Size = size,
                Sha256 = hash,
                Text = fence.Text,
                // Copied material isn't published by being copied: it starts personal, as supplied material does.
                Visibility = Visibility.Personal,
                PersonId = personId,
                Reader = reader,
                AgentName = agent,
                AddedAt = now,
                FromSection = section,
                FromConcept = concept,
                Derivation = new(
                    concept.Name, fence.At, section.Version, section.Model, section.Provider, section.Agent?.Name, section.WrittenAt,
                    section.Visibility == Visibility.Personal),
                Associations = [new Association { Concept = concept, CreatedAt = now }],
            };
            db.Assets.Add(asset);
            journey.Changed(now);
            await db.SaveChangesAsync(ct);
            return new(ExtractionChange.Created, asset);
        }
        finally
        {
            changing.Release();
        }
    }

    /// <summary>
    /// Whether an Inline Diagram can be kept as an Asset: the app draws it, and it is within the limit as it stands, before its
    /// line endings are read, as an import checks it.
    /// </summary>
    public static bool Keepable(string text) =>
        text.Length <= AssetLimits.MaxDiagramText && Diagrams.Supported(text.ReplaceLineEndings("\n"));

    /// <summary>
    /// After new writing is saved, keeps each Inline Diagram that can be kept in these Sections as a Diagram Asset, when the
    /// Person who wrote them, or whose agent did, has turned on <see cref="Person.AutomaticDiagramExtraction"/> (issue 58).
    /// It is the same operation as Save as Asset, with no Model Call and no new Version. A Section that other writing has
    /// since carried into an earlier Version is still kept from, as it was new writing when it was written. The writing stays as it is whatever happens here: a failure, or a journey that keeps as many
    /// Assets as it may, is logged and stops it, and each Diagram can still be kept by hand.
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
                    .ToDictionaryAsync(s => s.Id, s => s.Text);
            }

            foreach (int sectionId in sectionIds)
            {
                if (!texts.TryGetValue(sectionId, out string? text))
                {
                    continue;
                }

                foreach (var fence in MermaidFences.Find(text).Where(f => Keepable(f.Text)))
                {
                    var result = await ExtractDiagramAsync(journeyId, personId, reader, new(sectionId, fence.At, fence.Text), agent);
                    if (result.Change == ExtractionChange.Full)
                    {
                        log.LogInformation("The journey {Journey} keeps as many Assets as it may, so new Diagrams weren't kept automatically", journeyId);
                        return;
                    }
                }
            }
        }
        catch (Exception e)
        {
            // What was written is saved already, and stays.
            log.LogWarning(e, "Diagrams in new writing in the journey {Journey} couldn't be kept automatically", journeyId);
        }
    }

    /// <summary>The text of a Section of the journey, current or of an earlier Version, or nothing when it has no such Section.</summary>
    private static async Task<string?> SectionTextAsync(LapillosDb db, Guid journeyId, int sectionId, CancellationToken ct)
    {
        var concepts = db.Journeys.Where(j => j.Id == journeyId).SelectMany(j => j.Concepts);
        return await concepts.SelectMany(c => c.Sections).Where(s => s.Id == sectionId).Select(s => s.Text).FirstOrDefaultAsync(ct)
            ?? await concepts.SelectMany(c => c.EarlierSections).Where(s => s.Id == sectionId).Select(s => s.Text).FirstOrDefaultAsync(ct);
    }

    /// <summary>Whether the journey, and the server, have room for another Asset of this many bytes.</summary>
    private async Task<bool> RoomForAsync(LapillosDb db, Guid journeyId, long bytes, CancellationToken ct)
    {
        var kept = await db.Assets.Where(a => a.JourneyId == journeyId).GroupBy(_ => 1)
            .Select(g => new { Count = g.Count(), Bytes = g.Sum(a => a.Size) }).SingleOrDefaultAsync(ct);
        long all = await KeptAssetBytesAsync(db, assets, ct);
        return (kept?.Count ?? 0) < AssetLimits.MaxPerJourney && (kept?.Bytes ?? 0) + bytes <= AssetLimits.MaxJourneyBytes
            && all + bytes <= (assets?.TotalBytes ?? (AssetSettings.DefaultTotalMegabytes * 1024L * 1024));
    }

    /// <summary>
    /// What every journey's Assets take: the images' files, or what is on the disk if that is more, such as when a deleted
    /// Asset's file couldn't go, and the Diagrams' text, which is in the database, not on the disk.
    /// </summary>
    private static async Task<long> KeptAssetBytesAsync(LapillosDb db, AssetStore? store, CancellationToken ct) =>
        Math.Max(await db.Assets.Where(a => a.Text == null).SumAsync(a => a.Size, ct), store?.UsedBytes() ?? 0)
        + await db.Assets.Where(a => a.Text != null).SumAsync(a => a.Size, ct);

    /// <summary>Links the Asset with a Concept of its journey. Linking it again changes nothing.</summary>
    public Task<AssetResult> LinkAssetAsync(Guid journeyId, Guid assetId, int conceptId) =>
        ChangeAssetAsync(journeyId, assetId, async (db, asset, now) =>
        {
            if (asset.Associations.Any(a => a.Concept.Id == conceptId))
            {
                return AssetChange.Done;
            }

            if (await ConceptsAsync(db, journeyId, [conceptId], default) is not [var concept])
            {
                return AssetChange.ConceptNotFound;
            }

            asset.Associations.Add(new Association { Concept = concept, CreatedAt = now });
            return AssetChange.Done;
        });

    /// <summary>
    /// Unlinks the Asset from a Concept of its journey. The Asset stays with the journey. Unlinking it again changes nothing.
    /// </summary>
    public Task<AssetResult> UnlinkAssetAsync(Guid journeyId, Guid assetId, int conceptId) =>
        ChangeAssetAsync(journeyId, assetId, async (db, asset, _) =>
        {
            if (asset.Associations.RemoveAll(a => a.Concept.Id == conceptId) == 0
                && await ConceptsAsync(db, journeyId, [conceptId], default) is not [_])
            {
                return AssetChange.ConceptNotFound;
            }

            return AssetChange.Done;
        });

    /// <summary>Marks the Asset public, so that a public link may show it, or personal again. The caller checks it is the owner.</summary>
    /// <remarks>
    /// One copied from a personal Section is made public only while that Section is in its Concept's current text and public:
    /// copying it published nothing, and a Section that has gone can't be asked. <see cref="SectionMarks"/> says it for the copies of the Section
    /// carried between Versions.
    /// </remarks>
    public Task<AssetResult> SetAssetVisibilityAsync(Guid journeyId, Guid assetId, Visibility visibility) =>
        ChangeAssetAsync(journeyId, assetId, async (db, asset, _) =>
        {
            if (visibility == Visibility.Public && asset.Derivation is { Personal: true }
                && (asset is not { FromSectionId: { } sectionId, FromConceptId: { } conceptId }
                    || !(await SectionMarks.OfConceptAsync(db, conceptId)).IsPublicNow(sectionId)))
            {
                return AssetChange.PersonalSource;
            }

            asset.Visibility = visibility;
            return AssetChange.Done;
        });

    /// <summary>
    /// Deletes the Asset, its Associations and its file, for good. One that supports Concepts is deleted only when the caller
    /// says how many it expects, so that the reader is told which first; refused otherwise, with them.
    /// </summary>
    /// <param name="mayDeleteAny">Whether the Person owns the journey. Otherwise they may delete only what they supplied.</param>
    /// <param name="expectedUses">How many Concepts the reader was told it supports.</param>
    public async Task<AssetResult> DeleteAssetAsync(Guid journeyId, Guid assetId, Guid personId, bool mayDeleteAny, int? expectedUses)
    {
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            if (await FindAssetAsync(db, journeyId, assetId) is not { } asset
                || await db.Journeys.SingleOrDefaultAsync(j => j.Id == journeyId) is not { } journey)
            {
                return new(AssetChange.NotFound);
            }

            if (!mayDeleteAny && asset.PersonId != personId)
            {
                return new(AssetChange.NotYours, asset);
            }

            if (asset.Associations.Count > 0 && expectedUses != asset.Associations.Count)
            {
                return new(AssetChange.InUse, asset, UsesOf(asset));
            }

            db.Assets.Remove(asset);
            journey.Changed(clock.GetUtcNow().UtcDateTime);
            await db.SaveChangesAsync();
            try
            {
                // A Diagram is its text, in its row: it has no file.
                if (asset.Text is null)
                {
                    assets?.Delete(journeyId, assetId);
                }
            }
            catch (IOException e)
            {
                log.LogWarning(e, "The file of the deleted Asset {Asset} couldn't be deleted", assetId);
            }

            return new(AssetChange.Done, asset);
        }
        finally
        {
            changing.Release();
        }
    }

    /// <summary>The Asset with the Concepts it supports, or nothing when the journey has no such Asset.</summary>
    internal static Task<JourneyAsset?> FindAssetAsync(LapillosDb db, Guid journeyId, Guid assetId) =>
        db.Assets.Include(a => a.Associations.OrderBy(x => x.Id)).ThenInclude(x => x.Concept)
            .SingleOrDefaultAsync(a => a.Id == assetId && a.JourneyId == journeyId);

    internal static IReadOnlyList<AssetUseView> UsesOf(JourneyAsset asset) =>
        [.. asset.Associations.OrderBy(a => a.Id).Select(a => new AssetUseView(View.Id(a.Concept), a.Concept.Name))];

    /// <summary>The journey's Concepts with these ids, or nothing when one isn't in it.</summary>
    private static async Task<List<Concept>?> ConceptsAsync(LapillosDb db, Guid journeyId, IReadOnlyList<int> ids, CancellationToken ct)
    {
        var wanted = ids.Distinct().ToList();
        var found = await db.Journeys.Where(j => j.Id == journeyId).SelectMany(j => j.Concepts)
            .Where(c => wanted.Contains(c.Id)).ToListAsync(ct);
        return found.Count == wanted.Count ? [.. wanted.Select(id => found.Single(c => c.Id == id))] : null;
    }

    private async Task<AssetResult> ChangeAssetAsync(
        Guid journeyId, Guid assetId, Func<LapillosDb, JourneyAsset, DateTime, Task<AssetChange>> change)
    {
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            if (await FindAssetAsync(db, journeyId, assetId) is not { } asset
                || await db.Journeys.SingleOrDefaultAsync(j => j.Id == journeyId) is not { } journey)
            {
                return new(AssetChange.NotFound);
            }

            var now = clock.GetUtcNow().UtcDateTime;
            var result = await change(db, asset, now);
            if (result == AssetChange.Done && db.ChangeTracker.HasChanges())
            {
                journey.Changed(now);
                await db.SaveChangesAsync();
            }

            return new(result, asset);
        }
        finally
        {
            changing.Release();
        }
    }

    /// <summary>Deletes the files of journeys that have gone from the database. A file left behind is only wasted space.</summary>
    private void DeleteAssetFiles(IReadOnlyCollection<Guid> journeyIds)
    {
        try
        {
            assets?.DeleteJourneys(journeyIds);
        }
        catch (IOException e)
        {
            log.LogWarning(e, "The Assets' files of deleted journeys couldn't all be deleted");
        }
    }

    /// <summary>Writes the files of an imported journey's Assets, to be saved with it. Undone by <see cref="DeleteAssetFiles"/>.</summary>
    private async Task SaveImportedAssetFilesAsync(Guid journeyId, IEnumerable<JourneyAsset> imported)
    {
        foreach (var asset in imported)
        {
            if (asset.Content is { } bytes)
            {
                var store = assets ?? throw new InvalidOperationException("This server keeps no Assets: it has no AssetStore.");
                await store.SaveAsync(journeyId, asset.Id, bytes, default);
                asset.Content = null;
            }
        }
    }
}
