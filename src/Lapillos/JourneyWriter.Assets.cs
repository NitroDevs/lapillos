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
}

/// <param name="Asset">The Asset as it is now, with the Concepts it supports, or as it was before it was deleted.</param>
/// <param name="Uses">For <see cref="AssetChange.InUse"/>: the Concepts it supports.</param>
public record AssetResult(AssetChange Change, JourneyAsset? Asset = null, IReadOnlyList<AssetUseView>? Uses = null);

/// <summary>An image to keep with a journey, checked, with what to call it and where it goes.</summary>
/// <param name="Concepts">The Concepts it supports from the start, by id. Each must be in the journey.</param>
/// <param name="Agent">The agent's token that supplies it, when an agent does.</param>
public record NewAsset(
    byte[] Bytes, CheckedImage Image, string Title, IReadOnlyList<int> Concepts, Visibility Visibility, string? Reader, string? Agent = null);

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

            var kept = await db.Assets.Where(a => a.JourneyId == journeyId).GroupBy(_ => 1)
                .Select(g => new { Count = g.Count(), Bytes = g.Sum(a => a.Size) }).SingleOrDefaultAsync(ct);
            // What the files take on the disk, if more than the rows say, such as when a deleted Asset's file couldn't go.
            long all = Math.Max(await db.Assets.SumAsync(a => a.Size, ct), store.UsedBytes());
            if ((kept?.Count ?? 0) >= AssetLimits.MaxPerJourney || (kept?.Bytes ?? 0) + added.Bytes.Length > AssetLimits.MaxJourneyBytes
                || all + added.Bytes.Length > store.TotalBytes)
            {
                return new(AssetChange.Full);
            }

            var now = clock.GetUtcNow().UtcDateTime;
            var asset = new JourneyAsset
            {
                JourneyId = journeyId,
                Title = added.Title,
                MediaType = added.Image.MediaType,
                Width = added.Image.Width,
                Height = added.Image.Height,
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
    public Task<AssetResult> SetAssetVisibilityAsync(Guid journeyId, Guid assetId, Visibility visibility) =>
        ChangeAssetAsync(journeyId, assetId, (_, asset, _) =>
        {
            asset.Visibility = visibility;
            return Task.FromResult(AssetChange.Done);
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
                assets?.Delete(journeyId, assetId);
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
