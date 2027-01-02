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
    public static Task<SectionCopies> OfConceptAsync(LapillosDb db, int conceptId, CancellationToken ct = default) =>
        OfConceptsAsync(db, [conceptId], ct);

    /// <summary>The Sections of several Concepts, read together, each grouped among its own Concept's.</summary>
    public static async Task<SectionCopies> OfConceptsAsync(LapillosDb db, IReadOnlyCollection<int> conceptIds, CancellationToken ct = default)
    {
        // Two queries' worth in one, so that each side uses its own index.
        var sections = await db.Set<Section>().AsNoTracking()
            .Where(s => conceptIds.Contains(EF.Property<int?>(s, "ConceptId")!.Value))
            .Select(s => new { s.Id, s.CarriedFromId, ConceptId = EF.Property<int?>(s, "ConceptId") })
            .Concat(db.Set<Section>().Where(s => conceptIds.Contains(EF.Property<int?>(s, "EarlierConceptId")!.Value))
                .Select(s => new { s.Id, s.CarriedFromId, ConceptId = EF.Property<int?>(s, "EarlierConceptId") }))
            .ToListAsync(ct);
        var conceptOf = sections.ToDictionary(s => s.Id, s => s.ConceptId);
        // Only a Section of the same Concept counts as the one it was carried from.
        return Of([.. sections.Select(s => (s.Id,
            s.CarriedFromId is { } from && conceptOf.TryGetValue(from, out int? concept) && concept == s.ConceptId ? s.CarriedFromId : null))]);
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

    public static Task<SectionMarks> OfConceptAsync(LapillosDb db, int conceptId, CancellationToken ct = default) =>
        OfConceptsAsync(db, [conceptId], ct);

    /// <summary>The same, of several Concepts, read together.</summary>
    public static async Task<SectionMarks> OfConceptsAsync(LapillosDb db, IReadOnlyCollection<int> conceptIds, CancellationToken ct = default)
    {
        var sections = await db.Set<Section>().AsNoTracking()
            .Where(s => conceptIds.Contains(EF.Property<int?>(s, "ConceptId")!.Value)
                || conceptIds.Contains(EF.Property<int?>(s, "EarlierConceptId")!.Value))
            .Select(s => new
            {
                ConceptId = EF.Property<int?>(s, "ConceptId") ?? EF.Property<int?>(s, "EarlierConceptId"),
                Marked = new Marked(s.Id, s.CarriedFromId, s.Visibility, EF.Property<int?>(s, "ConceptId") != null,
                    s.Passages.Where(p => p.Visibility == Visibility.Personal).Select(p => p.Number).ToList()),
            }).ToListAsync(ct);
        var conceptOf = sections.ToDictionary(s => s.Marked.Id, s => s.ConceptId);
        // Only a Section of the same Concept counts as the one it was carried from, as in SectionCopies.
        return new([.. sections.Select(s =>
            s.Marked.CarriedFromId is { } from && conceptOf.TryGetValue(from, out int? concept) && concept != s.ConceptId
                ? s.Marked with { CarriedFromId = null } : s.Marked)]);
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
    /// <summary>Another Person locked the journey after the request was let in, so nothing new is kept.</summary>
    Locked,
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

/// <summary>A map to keep with a journey, checked, with what to call it and where it goes.</summary>
/// <param name="Map">What <see cref="MapDefinition.Problem"/> finds nothing wrong with.</param>
/// <param name="Concepts">The Concepts it supports from the start, by id. Each must be in the journey.</param>
/// <param name="Agent">The agent's token that supplies it, when an agent does.</param>
public record NewMap(MapDefinition Map, string Title, IReadOnlyList<int> Concepts, string? Reader, string? Agent = null);

public partial class JourneyWriter
{
    /// <summary>
    /// Keeps an image with the journey, linked with the Concepts given. Its file is written first, and deleted again if its
    /// row can't be saved. The caller checks that the Person may change the journey.
    /// </summary>
    public Task<AssetResult> AddAssetAsync(Guid journeyId, Guid personId, NewAsset added, CancellationToken ct = default) =>
        AddAsync(journeyId, added.Concepts, added.Bytes.Length, now => new JourneyAsset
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
        }, added.Bytes, ct);

    /// <summary>
    /// Keeps a map with the journey, linked with the Concepts given. It is whole in its row, with no file, and starts
    /// personal: a place can be someone's home. The caller checks that the Person may change the journey.
    /// </summary>
    public Task<AssetResult> AddMapAsync(Guid journeyId, Guid personId, NewMap added, CancellationToken ct = default)
    {
        byte[] bytes = added.Map.ToBytes();
        return AddAsync(journeyId, added.Concepts, bytes.Length, now => new JourneyAsset
        {
            JourneyId = journeyId,
            Kind = AssetKind.Map,
            Title = added.Title,
            MediaType = MapDefinition.MediaType,
            Size = bytes.Length,
            Sha256 = AssetStore.Hash(bytes),
            Map = added.Map,
            Visibility = Visibility.Personal,
            PersonId = personId,
            Reader = added.Reader,
            AgentName = added.Agent,
            AddedAt = now,
        }, file: null, ct);
    }

    /// <summary>Keeps one supplied Asset, linked with these Concepts, if there is room for it.</summary>
    /// <param name="make">Makes its row, given when it is added.</param>
    /// <param name="file">Its file, for a kind that has one.</param>
    private async Task<AssetResult> AddAsync(
        Guid journeyId, IReadOnlyList<int> conceptIds, long size, Func<DateTime, JourneyAsset> make, byte[]? file, CancellationToken ct)
    {
        await changing.WaitAsync(ct);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            if (await db.Journeys.SingleOrDefaultAsync(j => j.Id == journeyId, ct) is not { } journey)
            {
                return new(AssetChange.NotFound);
            }

            var concepts = await ConceptsAsync(db, journeyId, conceptIds, ct);
            if (concepts is null)
            {
                return new(AssetChange.ConceptNotFound);
            }

            if (!(await RoomAsync(db, journeyId, ct)).Take(size))
            {
                return new(AssetChange.Full);
            }

            var now = clock.GetUtcNow().UtcDateTime;
            var asset = make(now);
            asset.Associations.AddRange(concepts.Select(c => new Association { Concept = c, CreatedAt = now }));
            if (file is not null)
            {
                var store = assets ?? throw new InvalidOperationException("This server keeps no Assets: it has no AssetStore.");
                await store.SaveAsync(journeyId, asset.Id, file, ct);
            }

            try
            {
                db.Assets.Add(asset);
                journey.Changed(now);
                await db.SaveChangesAsync(ct);
            }
            catch
            {
                if (file is not null)
                {
                    assets!.Delete(journeyId, asset.Id);
                }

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
    /// Whether an Inline Diagram can be kept as an Asset: the app draws it, and it is within the limit as it stands, before its
    /// line endings are read, as an import checks it.
    /// </summary>
    public static bool Keepable(string text) =>
        text.Length <= AssetLimits.MaxDiagramText && Diagrams.Supported(text.ReplaceLineEndings("\n"));

    /// <summary>What room the journey, and the server, have for more Assets.</summary>
    private async Task<AssetRoom> RoomAsync(LapillosDb db, Guid journeyId, CancellationToken ct)
    {
        var kept = await db.Assets.Where(a => a.JourneyId == journeyId).GroupBy(_ => 1)
            .Select(g => new { Count = g.Count(), Bytes = g.Sum(a => a.Size) }).SingleOrDefaultAsync(ct);
        long all = await KeptAssetBytesAsync(db, assets, ct);
        return new(
            AssetLimits.MaxPerJourney - (kept?.Count ?? 0), AssetLimits.MaxJourneyBytes - (kept?.Bytes ?? 0),
            (assets?.TotalBytes ?? (AssetSettings.DefaultTotalMegabytes * 1024L * 1024)) - all);
    }

    /// <summary>
    /// The room left for Assets, worked out once and shared by every Asset of one change. It is good only under the
    /// writer's lock it was worked out under, as another change may use the same room.
    /// </summary>
    private sealed class AssetRoom(int count, long journeyBytes, long serverBytes)
    {
        /// <summary>Takes room for another Asset of this many bytes, or nothing when there isn't enough.</summary>
        public bool Take(long bytes)
        {
            if (count < 1 || bytes > journeyBytes || bytes > serverBytes)
            {
                return false;
            }

            count--;
            journeyBytes -= bytes;
            serverBytes -= bytes;
            return true;
        }
    }

    /// <summary>
    /// What every journey's Assets take: the images' files, or what is on the disk if that is more, such as when a deleted
    /// Asset's file couldn't go, and the Diagrams and Maps, which are in the database, not on the disk.
    /// </summary>
    private static async Task<long> KeptAssetBytesAsync(LapillosDb db, AssetStore? store, CancellationToken ct) =>
        Math.Max(await db.Assets.Where(a => !AssetKinds.Defined.Contains(a.Kind)).SumAsync(a => a.Size, ct), store?.UsedBytes() ?? 0)
        + await db.Assets.Where(a => AssetKinds.Defined.Contains(a.Kind)).SumAsync(a => a.Size, ct);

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
    /// Calls the Asset something else. Every quote from a PDF, in the text now and in earlier Versions, then names it so too,
    /// as a quote is known by what it is from.
    /// </summary>
    /// <param name="personId">The journey's owner, or who supplied the Asset. Anyone else may not.</param>
    public Task<AssetResult> RenameAssetAsync(Guid journeyId, Guid assetId, Guid personId, string title) =>
        ChangeAssetAsync(journeyId, assetId, async (db, asset, _) =>
        {
            if (asset.PersonId != personId && !await db.Journeys.AnyAsync(j => j.Id == journeyId && j.OwnerId == personId))
            {
                return AssetChange.NotYours;
            }

            asset.Title = title;
            if (asset.Kind == AssetKind.Document)
            {
                string key = SuppliedDocuments.KeyOf(assetId);
                foreach (var quote in await db.Set<Passage>().Where(p => p.SourceId == SuppliedDocuments.Id && p.ItemKey == key).ToListAsync())
                {
                    quote.Retitle(title);
                }
            }

            return AssetChange.Done;
        });

    /// <summary>
    /// Has each new quote from a PDF say the title the PDF has now: it may have been renamed since it was read, or an agent may
    /// have called it something else.
    /// </summary>
    private static async Task NameDocumentsAsync(LapillosDb db)
    {
        var quotes = db.ChangeTracker.Entries<Passage>().Where(e => e.State == EntityState.Added)
            .Select(e => (Quote: e.Entity, Of: SuppliedDocuments.AssetOf(e.Entity))).Where(q => q.Of is not null).ToLookup(q => q.Of!.Value, q => q.Quote);
        if (quotes.Count == 0)
        {
            return;
        }

        var ids = quotes.Select(q => q.Key).ToList();
        foreach (var pdf in await db.Assets.Where(a => ids.Contains(a.Id)).Select(a => new { a.Id, a.Title }).ToListAsync())
        {
            foreach (var quote in quotes[pdf.Id])
            {
                quote.Retitle(pdf.Title);
            }
        }
    }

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
                if (asset.Kind.HasFile())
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
