using System.Collections.Concurrent;
using System.Text;
using System.Threading.Channels;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>
/// Makes every change to saved Knowledge Journeys. Writing carries on, and is saved, after the reader leaves.
/// Relies on being the only running instance.
/// </summary>
/// <param name="spending">Records what each request cost. Nothing is recorded without it.</param>
/// <param name="bridges">
/// How far Bridges reach, how hard the model thinks about them and what they may spend. The defaults when left out.
/// </param>
/// <param name="time">The clock that a try at a Bridge, kept for one more, runs out by.</param>
/// <param name="assets">Where journeys' Assets are kept. Without it, a journey can't be given one.</param>
/// <param name="documents">Reads the PDFs among them again, for text written afresh. None are read without it.</param>
/// <param name="dailyCap">
/// What stops Write the bridge between stones, and a check of citations, once the day's money is spent. No cap without it.
/// </param>
/// <param name="citationCheck">Whether what is written has its citations checked. They aren't without it.</param>
public partial class JourneyWriter(
    IServiceScopeFactory scopes, ConceptGenerator generator, ILanguageModel model, ILogger<JourneyWriter> log,
    Spending? spending = null, BridgeSettings? bridges = null, TimeProvider? time = null, AssetStore? assets = null,
    DocumentTexts? documents = null, DailyCap? dailyCap = null, BackgroundWork? background = null,
    CitationCheckSettings? citationCheck = null, IWikipedia? wikipedia = null, HopChecks? hopChecks = null)
{
    private readonly BackgroundWork work = background ?? new();
    private readonly BridgeSettings bridgeSettings = bridges ?? new();
    private readonly TimeProvider clock = time ?? TimeProvider.System;

    private static readonly TimeSpan TimeLimit = TimeSpan.FromMinutes(3);

    /// <summary>Changes take milliseconds, so one at a time keeps parallel writing from colliding.</summary>
    private readonly SemaphoreSlim changing = new(1);
    private readonly ConcurrentDictionary<int, RequestKind> _writing = [];

    /// <param name="Found">False when there is no such Concept that this Person may change.</param>
    /// <param name="Events">Empty when the Concept is busy, or the request makes no sense for its status.</param>
    /// <param name="FromDocuments">
    /// Whether it was refused, as it would name a topic for everyone from a Section written from the journey's PDFs, which
    /// only its owner may do before making that public.
    /// </param>
    public record Answer(bool Found, ChannelReader<JourneyEvent>? Events, bool FromDocuments = false);

    /// <param name="reader">Who starts it, by the name of the Person who starts it.</param>
    /// <param name="began">How it began: from a typed name on the home screen, unless said.</param>
    public async Task<KnowledgeJourney> StartAsync(
        string startingConcept, Guid ownerId, IEnumerable<string>? sources = null, string? reader = null, ConceptAnchor? anchor = null,
        string? goal = null, JourneyBeginning? began = null,
        (PlanRequest Request, ProposedMap Map, bool Detailed, decimal? StopAt)? planned = null)
    {
        var journey = KnowledgeJourney.Start(startingConcept, ownerId, DateTime.UtcNow, sources, reader, anchor, goal, began);
        if (planned is { } approved)
        {
            journey.AddPlannedConcepts(approved.Map.Concepts, DateTime.UtcNow);
        }
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        db.Add(journey);
        await db.SaveChangesAsync();
        if (planned is var (request, map, detailed, stopAt))
        {
            // The plan names its Concepts by the ids they were just given.
            db.Add(new JourneyPlan(journey.Id, JourneyPlans.StateOf(journey, request, map, detailed, stopAt)));
            await db.SaveChangesAsync();
        }

        await transaction.CommitAsync();
        return journey;
    }

    /// <summary>Saves a journey made from another reader's export, ready to search.</summary>
    /// <param name="lastRead">Where that reader's reading last stopped, if it did: the importing owner's place now.</param>
    public async Task ImportAsync(KnowledgeJourney journey, Concept? lastRead)
    {
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            // Ids set the order of Concepts on the map, so each is saved in its turn: saved together, with Sections that lead
            // to later ones, they could be given ids in another order.
            var concepts = journey.Concepts.ToList();
            var sections = concepts.ToDictionary(c => c, c => c.Sections.ToList());
            var links = journey.CrossLinks.ToList();
            var visits = journey.Visits.ToList();
            var eras = journey.Eras.ToList();
            var keptAssets = journey.Assets.ToList();
            if (keptAssets.Count > 0 && assets is { } store
                && await KeptAssetBytesAsync(db, store, default) + keptAssets.Sum(a => a.Size) > store.TotalBytes)
            {
                throw new ImportException("This server has no more room for the journey's Assets, so nothing was imported.", "$.assets");
            }

            var saving = journey.Bridges.ToDictionary(b => b.Id);
            // A Bridge between two Concepts may end on one saved after it, so where it ends is set once all are saved.
            var ends = saving.Values.Where(b => b.To is not null).ToDictionary(b => b, b => b.To!);
            foreach (var bridge in ends.Keys)
            {
                bridge.To = null;
            }

            journey.Concepts.Clear();
            journey.CrossLinks.Clear();
            journey.Visits.Clear();
            journey.Bridges.Clear();
            journey.Assets.Clear();
            journey.Eras.Clear();
            foreach (var concept in concepts)
            {
                concept.Sections.Clear();
            }

            db.Add(journey);
            await db.SaveChangesAsync();
            // Every save would otherwise look through everything saved so far for changes, with everyone else's changes
            // waiting: only what each step adds is looked for, until all the Concepts and Sections are in.
            db.ChangeTracker.AutoDetectChangesEnabled = false;
            foreach (var concept in concepts)
            {
                // A Bridge comes after the Concept it starts from, and before its first stone.
                if (concept.BridgeId is { } bridgeId && saving.Remove(bridgeId, out var bridge))
                {
                    journey.Bridges.Add(bridge);
                    db.Entry(journey).DetectChanges();
                    await db.SaveChangesAsync();
                }

                journey.Concepts.Add(concept);
                db.Entry(journey).DetectChanges();
                await db.SaveChangesAsync();
            }
            // A Section can lead to any Concept, so they all come after the Concepts.
            foreach (var concept in concepts)
            {
                concept.Sections.AddRange(sections[concept]);
                db.Entry(concept).DetectChanges();
                await db.SaveChangesAsync();
            }

            db.ChangeTracker.AutoDetectChangesEnabled = true;
            foreach (var (bridge, to) in ends)
            {
                bridge.To = to;
            }

            // Neither leads to another of its kind, so each kind is saved in the order it was added.
            journey.CrossLinks.AddRange(links);
            journey.Visits.AddRange(visits);
            journey.Eras.AddRange(eras);
            await db.SaveChangesAsync();
            // Assets link Concepts, so they come after them, with their files written first, and deleted again unless
            // everything is committed.
            bool committed = false;
            try
            {
                if (keptAssets.Count > 0)
                {
                    await SaveImportedAssetFilesAsync(journey.Id, keptAssets);
                    journey.Assets.AddRange(keptAssets);
                    await db.SaveChangesAsync();
                }

                if (lastRead is not null)
                {
                    journey.PickUpAt(journey.OwnerId, lastRead);
                    await db.SaveChangesAsync();
                }
                foreach (var concept in concepts)
                {
                    await db.IndexAsync(concept);
                }

                await transaction.CommitAsync();
                committed = true;
            }
            finally
            {
                if (!committed && keptAssets.Count > 0)
                {
                    DeleteAssetFiles([journey.Id]);
                }
            }
        }
        finally
        {
            changing.Release();
        }
    }

    /// <summary>The map of a journey the Person may read, or nothing.</summary>
    public async Task<KnowledgeJourney?> FindAsync(Guid journeyId, Guid personId)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await LoadAsync(scope.ServiceProvider.GetRequiredService<LapillosDb>(), journeyId, personId, null, JourneyAccess.Read);
    }

    /// <summary>
    /// Deletes a Knowledge Journey with everything in it, for good. Writing still under way for it finds nothing
    /// to save, and ends.
    /// </summary>
    /// <returns>False when there is no such journey for this Owner.</returns>
    public async Task<bool> DeleteAsync(Guid journeyId, Guid ownerId) =>
        await DeleteWhereAsync(j => j.Id == journeyId && j.OwnerId == ownerId) > 0;

    /// <summary>
    /// Deletes a removed Person's private journeys, unread, for good. Their shared journeys stay, for others to read.
    /// </summary>
    /// <returns>How many were deleted.</returns>
    public Task<int> DeletePrivateAsync(Guid ownerId) =>
        DeleteWhereAsync(j => j.OwnerId == ownerId && j.Sharing == Sharing.Private);

    private async Task<int> DeleteWhereAsync(System.Linq.Expressions.Expression<Func<KnowledgeJourney, bool>> which)
    {
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var journeys = db.Journeys.Where(which);
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.RemoveFromSearchAsync(await journeys.SelectMany(j => j.Concepts).Select(c => c.Id).ToListAsync());
            var ids = await journeys.Select(j => j.Id).ToListAsync();
            // Their Concepts, Sections, Cross-links, Visits, readings and Assets go with them, by the database's cascading
            // deletes, and the Assets' files once they have gone.
            int deleted = await journeys.ExecuteDeleteAsync();
            await transaction.CommitAsync();
            DeleteAssetFiles(ids);
            return deleted;
        }
        finally
        {
            changing.Release();
        }
    }

    /// <summary>
    /// Shares a journey more widely, with every Person. Only its owner can, and it never narrows.
    /// </summary>
    /// <returns>Null when there is no such journey for this Owner, false when it would share it less than it is now.</returns>
    public async Task<bool?> ShareAsync(Guid journeyId, Guid ownerId, Sharing to)
    {
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            if (await db.Journeys.Allowing(ownerId, JourneyAccess.Owner).SingleOrDefaultAsync(j => j.Id == journeyId) is not { } journey)
            {
                return null;
            }

            bool shared = journey.Share(to, DateTime.UtcNow);
            await db.SaveChangesAsync();
            return shared;
        }
        finally
        {
            changing.Release();
        }
    }

    /// <summary>Archives the journey, or brings it back to the library's main list. Only its owner can.</summary>
    /// <returns>False when the Person doesn't own such a journey.</returns>
    /// <summary>Sets or clears the goal of one of the owner's journeys. False when they have no such journey.</summary>
    public async Task<bool> SetGoalAsync(Guid journeyId, Guid ownerId, string? goal)
    {
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            if (await db.Journeys.Allowing(ownerId, JourneyAccess.Owner).SingleOrDefaultAsync(j => j.Id == journeyId) is not { } journey)
            {
                return false;
            }

            journey.SetGoal(goal, DateTime.UtcNow);
            await db.SaveChangesAsync();
            return true;
        }
        finally
        {
            changing.Release();
        }
    }

    public async Task<bool> ArchiveAsync(Guid journeyId, Guid ownerId, bool archived)
    {
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            if (await db.Journeys.Allowing(ownerId, JourneyAccess.Owner).SingleOrDefaultAsync(j => j.Id == journeyId) is not { } journey)
            {
                return false;
            }

            if (archived)
            {
                journey.Archive(DateTime.UtcNow);
            }
            else
            {
                journey.Unarchive();
            }

            await db.SaveChangesAsync();
            return true;
        }
        finally
        {
            changing.Release();
        }
    }

    public enum ConceptDeleted { NotFound, Root, Busy, Done }

    /// <param name="Deleted">Every Concept that went, the one asked for first.</param>
    /// <param name="ParentId">The Concept it grew from, where the reader goes next.</param>
    /// <param name="Returned">The Loose topics in the branch, which went back to the tray.</param>
    public record ConceptDeletion(
        ConceptDeleted Result, IReadOnlyList<int> Deleted, int? ParentId = null, IReadOnlyList<Guid>? Returned = null);

    /// <summary>
    /// Deletes one Concept for good, with its whole branch: every Concept that grows from it, explored or not, their
    /// text, Cross-links, highlights, Visits and their earlier versions. A Section elsewhere that was made into a topic
    /// in the branch stays, no longer a topic. Each Person's place in the branch moves to the Concept it grew from. What
    /// the AI cost stays recorded. A Loose topic in the branch goes back to the tray. Only the owner can, and not the
    /// starting Concept, nor while any of the branch is being written or a Bridge is being made from it.
    /// </summary>
    public async Task<ConceptDeletion> DeleteConceptAsync(Guid journeyId, Guid ownerId, int conceptId)
    {
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var journey = await LoadAsync(db, journeyId, ownerId, null, JourneyAccess.Owner);
            if (journey?.Concepts.Find(c => c.Id == conceptId) is not { } concept)
            {
                return new(ConceptDeleted.NotFound, []);
            }

            if (concept.Parent is not { } parent)
            {
                return new(ConceptDeleted.Root, []);
            }

            var (going, busy) = RemovalOf(journey, concept);
            if (busy)
            {
                return new(ConceptDeleted.Busy, []);
            }

            List<int> ids = [.. going.Select(c => c.Id)];
            List<Guid> returned = [.. going.Where(c => c.LooseTopicId is not null).Select(c => c.LooseTopicId!.Value)];
            await using var transaction = await db.Database.BeginTransactionAsync();
            await RemoveBranchAsync(db, journeyId, going);
            await transaction.CommitAsync();
            return new(ConceptDeleted.Done, ids, parent.Id, returned);
        }
        finally
        {
            changing.Release();
        }
    }

    /// <summary>Turns the journey's public link on, or keeps the one it has.</summary>
    /// <returns>The link as it now is, or null when the Person doesn't own such a journey.</returns>
    public async Task<PublicLink?> TurnPublicLinkOnAsync(Guid journeyId, Guid ownerId)
    {
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            if (await db.Journeys.Allowing(ownerId, JourneyAccess.Owner).SingleOrDefaultAsync(j => j.Id == journeyId) is not { } journey)
            {
                return null;
            }

            if (journey.TurnPublicLinkOn(Tokens.New(), DateTime.UtcNow))
            {
                await db.SaveChangesAsync();
            }
            return PublicLink.Of(journey);
        }
        finally
        {
            changing.Release();
        }
    }

    /// <summary>Turns the journey's public link off, if it is on.</summary>
    /// <returns>False when the Person doesn't own such a journey.</returns>
    public async Task<bool> TurnPublicLinkOffAsync(Guid journeyId, Guid ownerId)
    {
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            if (await db.Journeys.Allowing(ownerId, JourneyAccess.Owner).SingleOrDefaultAsync(j => j.Id == journeyId) is not { } journey)
            {
                return false;
            }

            journey.TurnPublicLinkOff();
            await db.SaveChangesAsync();
            return true;
        }
        finally
        {
            changing.Release();
        }
    }

    public enum Listing { NotFound, NoPublicLink, Archived, Done }

    /// <summary>Puts the journey on the Public list, if it has a public link and isn't archived, or keeps it there.</summary>
    /// <returns>How it went, and the public link with when it was listed, once it is.</returns>
    public async Task<(Listing Result, PublicLink? Link)> PutOnPublicListAsync(Guid journeyId, Guid ownerId)
    {
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            if (await db.Journeys.Allowing(ownerId, JourneyAccess.Owner).SingleOrDefaultAsync(j => j.Id == journeyId) is not { } journey)
            {
                return (Listing.NotFound, null);
            }

            if (journey.PublicToken is null)
            {
                return (Listing.NoPublicLink, null);
            }

            if (journey.ArchivedAt is not null)
            {
                return (Listing.Archived, null);
            }

            journey.PutOnPublicList(Tokens.New(), DateTime.UtcNow);
            await db.SaveChangesAsync();
            return (Listing.Done, PublicLink.Of(journey));
        }
        finally
        {
            changing.Release();
        }
    }

    /// <summary>Takes the journey off the Public list, if it is on it.</summary>
    /// <returns>False when the Person doesn't own such a journey.</returns>
    public async Task<bool> TakeOffPublicListAsync(Guid journeyId, Guid ownerId)
    {
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            if (await db.Journeys.Allowing(ownerId, JourneyAccess.Owner).SingleOrDefaultAsync(j => j.Id == journeyId) is not { } journey)
            {
                return false;
            }

            journey.TakeOffPublicList();
            await db.SaveChangesAsync();
            return true;
        }
        finally
        {
            changing.Release();
        }
    }

    /// <summary>A Person opens a Concept of a journey they may read: their own Visit, and their own place to pick up.</summary>
    public Task<bool> OpenAsync(Guid journeyId, Guid personId, int conceptId) =>
        ChangeAsync(journeyId, personId, conceptId, (journey, concept) => journey.Open(concept, personId, DateTime.UtcNow), need: JourneyAccess.Read);

    /// <summary>Whether the Section at this position has already been made into a topic of its own.</summary>
    public async Task<bool> HasTopicAsync(Guid journeyId, Guid personId, int conceptId, int section)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<LapillosDb>().Journeys
            .Allowing(personId, JourneyAccess.Edit).Where(j => j.Id == journeyId)
            .SelectMany(j => j.Concepts).Where(c => c.Id == conceptId)
            .SelectMany(c => c.Sections)
            .AnyAsync(s => s.Position == section && s.Topic != null);
    }

    /// <summary>
    /// True when these words were highlighted in this Concept before, so they already lead to a topic and the model
    /// won't be asked to name one.
    /// </summary>
    public async Task<bool> HasHighlightTopicAsync(Guid journeyId, Guid personId, int conceptId, string words)
    {
        await using var scope = scopes.CreateAsyncScope();
        var highlighted = await scope.ServiceProvider.GetRequiredService<LapillosDb>().Journeys
            .Allowing(personId, JourneyAccess.Edit).Where(j => j.Id == journeyId)
            .SelectMany(j => j.Concepts).Where(c => c.Id == conceptId)
            .SelectMany(c => c.Sections).SelectMany(s => s.Highlights)
            .Select(h => h.Words)
            .ToListAsync();
        // Compared as KnowledgeJourney.FindHighlighted compares them.
        return highlighted.Any(h => Concept.KeyOf(h) == Concept.KeyOf(words));
    }

    /// <summary>
    /// Puts a topic the reader found in their Chat on the map, under the explored Concept it fits best, or leads there to
    /// the Concept the map has by that name. Null when that Concept is gone, or not explored.
    /// </summary>
    /// <param name="reader">Who chatted, named on the topic if it is new.</param>
    public async Task<ConceptView?> AddChatTopicAsync(Guid journeyId, Guid personId, int underId, RelatedTopic named, string? reader)
    {
        Concept? topic = null;
        await ChangeAsync(journeyId, personId, underId, (journey, under) =>
        {
            if (under.Status != ExplorationStatus.Unexplored)
            {
                topic = journey.MakeTopic(under, named, DateTime.UtcNow, reader, personId);
            }
        });
        return topic is null ? null : View.Of(topic);
    }

    /// <summary>
    /// Puts a topic from the Person's Chat about the whole journey on the map, under an explored Concept, or leads to the one
    /// the map has by that name, waiting ones included, and then changes nothing. Null when that Concept is gone, or not
    /// explored.
    /// </summary>
    /// <param name="reader">Who chatted, named on the topic if it is new.</param>
    public async Task<ChatTopicView?> AddSuggestedTopicAsync(
        Guid journeyId, Guid personId, int underId, RelatedTopic named, string? reader)
    {
        ChatTopicView? made = null;
        Concept? topic = null;
        KnowledgeJourney? map = null;
        await ChangeAsync(journeyId, personId, underId, (journey, under) =>
        {
            if (journey.FindAnyOnMap(named.Name) is { } there)
            {
                made = ChatTopicView.Of(there, journey, isNew: false);
            }
            else if (under.Status != ExplorationStatus.Unexplored)
            {
                (map, topic) = (journey, journey.MakeTopic(under, named, DateTime.UtcNow, reader, personId));
            }
        });
        // A new one has its id only once it is saved.
        return topic is null ? made : ChatTopicView.Of(topic, map!, isNew: true);
    }

    /// <param name="question">What the reader asks, for <see cref="RequestKind.Question"/>.</param>
    /// <param name="section">
    /// The position of the Section to name, for <see cref="RequestKind.OwnTopic"/>, or that holds the highlight.
    /// </param>
    /// <param name="highlight">What the reader highlighted, for <see cref="RequestKind.Highlight"/>.</param>
    /// <param name="start">Where in the Section it starts, as <see cref="Highlight.Start"/> counts.</param>
    /// <param name="reader">Who asks, named on a topic they make.</param>
    /// <param name="grant">The Sources and items the one who asks may write from. Everything when left out.</param>
    /// <param name="from">
    /// For exploring the Start of a journey started from a topic in another, the topic its text keeps in mind.
    /// </param>
    /// <param name="chosen">
    /// The PDFs kept with the journey to answer a Question from, read already. The answer then starts personal.
    /// </param>
    /// <param name="joined">
    /// For <see cref="RequestKind.TieTogether"/>, the Concepts that merging joined it to. Those it isn't joined to are left
    /// out, and nothing is written when none is left, or the text has as many Sections as it may.
    /// </param>
    public async Task<Answer> AskAsync(
        Guid journeyId, Guid personId, int conceptId, RequestKind kind,
        string? question = null, int? section = null, string? highlight = null, int start = 0, string? reader = null,
        SourceGrant? grant = null, CameFrom? from = null, IReadOnlyList<DocumentText>? chosen = null,
        IReadOnlyList<int>? joined = null, PlannedWriting? plan = null)
    {
        ConceptRequest? request = null;
        Concept? existing = null;
        Concept? topic = null;
        CrossLink? link = null;
        int? before = null;
        int? far = null;
        bool stays = false;
        bool fromDocuments = false;
        using var starting = new Starting(_writing);
        bool found = await ChangeAsync(journeyId, personId, conceptId, (journey, concept) =>
        {
            var expected = kind == RequestKind.Explore ? ExplorationStatus.Unexplored : ExplorationStatus.Reading;
            if (concept.Status != expected || _writing.ContainsKey(concept.Id))
            {
                return;
            }

            var part = section is null ? null : concept.Sections.Find(s => s.Position == section);
            if (kind is RequestKind.OwnTopic or RequestKind.Highlight)
            {
                if (part is null)
                {
                    return;
                }
                // Named before, so it is never named again.
                topic = highlight is null ? part.Topic : KnowledgeJourney.FindHighlighted(concept, highlight);
                if (topic is not null)
                {
                    if (highlight is not null)
                    {
                        journey.MakeTopic(concept, part, highlight, start, new(topic.Name, ""), DateTime.UtcNow, readerId: personId);
                    }

                    return;
                }

                // The map, and a public link, show a topic's name and reason, which the model would take from this text. Its
                // owner may choose that, as they may make the text itself public.
                if (part.IsPersonalFromDocuments && journey.OwnerId != personId)
                {
                    fromDocuments = true;
                    return;
                }
            }

            if (kind == RequestKind.Explore)
            {
                var linksBefore = journey.CrossLinks.ToHashSet();
                var shown = journey.Resolve(concept, DateTime.UtcNow);
                if (shown != concept)
                {
                    existing = shown;
                    stays = journey.Concepts.Contains(concept);
                    link = journey.CrossLinks.Find(l => !linksBefore.Contains(l));
                    return;
                }
            }

            var merge = joined is null ? null : new MergeContext(
                journey.LinksTo(concept, joined), [.. concept.OtherNames],
                [.. concept.Sections.Where(s => s.Visibility == Visibility.Public).Select(s => s.Id)]);
            if (kind == RequestKind.TieTogether && (merge is not { Links.Count: > 0 } || concept.Sections.Count >= MostSections))
            {
                return;
            }

            starting.Mark(concept.Id, kind);
            request = journey.RequestFor(concept, kind, question, part, highlight, chosen) with
            {
                Merge = merge,
                Plan = plan,
                PlannedQuestion = plan is null ? null : concept.Why
            };
            before = BeforeOf(concept, request);
            far = FarOf(journey, concept, request);
        },
        // What the database keeps at a topic that goes, such as an Asset or a journey started from it, goes with it otherwise.
        db => existing is null || stays ? Task.CompletedTask : MoveKeptAsync(db, conceptId, existing.Id));

        if (request is not null && grant is not null)
        {
            request = request with { Grant = grant };
        }

        if (request is { Kind: RequestKind.Explore } && from is not null)
        {
            request = request with { From = from };
        }

        if (request is not null && before is { } beforeId)
        {
            request = await WithBeforeTextAsync(journeyId, personId, beforeId, request);
        }

        if (request is not null && far is { } farId)
        {
            request = await WithFarTextAsync(journeyId, personId, farId, request);
        }

        var events = Channel.CreateUnbounded<JourneyEvent>();
        if (existing is not null)
        {
            events.Writer.TryWrite(new AlreadyOnMapEvent(View.Id(existing), link is null ? null : View.Of(link), stays));
            events.Writer.TryWrite(new FinishedEvent());
            events.Writer.Complete();
        }
        else if (topic is not null)
        {
            events.Writer.TryWrite(new ConnectedEvent("", [View.Of(topic)], []));
            events.Writer.TryWrite(new FinishedEvent());
            events.Writer.Complete();
        }
        else if (request is not null)
        {
            work.Run(() => WriteAsync(journeyId, personId, conceptId, request, section, start, reader, events.Writer));
            starting.Started();
        }
        else
        {
            return new(found, null, fromDocuments);
        }
        return new(true, events.Reader);
    }

    private async Task WriteAsync(
        Guid journeyId, Guid personId, int conceptId, ConceptRequest request, int? section, int start, string? reader,
        ChannelWriter<JourneyEvent> events)
    {
        JourneyEvent last = new FinishedEvent();
        // Told from inside the model's calls, so recorded between events, and once more at the end.
        var used = new ConcurrentQueue<ModelUsage>();
        try
        {
            using var limit = work.Within(TimeLimit);
            // One model writes it all and checks its citations, even if the reader switches to another meanwhile.
            var writer = model.ForRequest(used.Enqueue);
            var text = new StringBuilder();
            var about = new SummaryEvent("", null);
            IReadOnlyList<SuggestedCrossLink> links = [];
            await foreach (var e in generator.StreamAsync(request, limit.Token, writer, used.Enqueue))
            {
                await RecordAsync(personId, journeyId, conceptId, request.Kind, used);
                switch (e)
                {
                    case TextEvent chunk:
                        text.Append(chunk.Chunk);
                        events.TryWrite(new WritingEvent(chunk.Chunk));
                        break;
                    case AssetEvent found:
                        events.TryWrite(new PicturedEvent(View.Of(found.Asset)));
                        break;
                    case TextCompleteEvent complete:
                        var writtenAt = DateTime.UtcNow;
                        Section? added = null;
                        // What a PDF says may be private however the text puts it, so only the owner makes it public.
                        var visibility = request.DrawsOnDocuments ? Visibility.Personal : Visibility.Public;
                        if (await ChangeAsync(journeyId, personId, conceptId, (journey, concept) =>
                        {
                            // One of them may have been marked personal while this was written, which could repeat it.
                            if (request is { Kind: RequestKind.TieTogether, Merge.Told: { } told }
                                && concept.Sections.Exists(s => s.Visibility == Visibility.Personal && told.Contains(s.Id)))
                            {
                                visibility = Visibility.Personal;
                            }

                            journey.AddSection(
                                concept, text.ToString(), complete.Model ?? model.Name, writtenAt, complete.Sources, complete.Cited,
                                complete.Asset, complete.Provider, complete.Media, visibility: visibility);
                            added = concept.Sections[^1];
                        }) && added is { } saved)
                        {
                            // Kept before the reader hears it is written, so that its Diagrams are there when its text is.
                            await KeepWrittenDiagramsAsync(journeyId, personId, [saved.Id]);
                        }

                        events.TryWrite(new WrittenEvent(
                            writtenAt, complete.Wikipedia, [.. complete.Cited.Select(View.Of)],
                            complete.Asset is null ? null : View.Of(complete.Asset), complete.Zotero, complete.Model ?? model.Name,
                            complete.Provider, complete.Sources, View.Of(complete.Media), visibility));
                        if (added is not null && complete.Cited.Count > 0)
                        {
                            CheckCitationsLater(journeyId, personId, conceptId, request.Kind, writer, [added.Id]);
                        }

                        break;
                    case SummaryEvent s:
                        about = s;
                        break;
                    case CrossLinksEvent l:
                        links = l.Links;
                        break;
                    case RelatedTopicsEvent named when section is { } position:
                        events.TryWrite(await MakeTopicAsync(
                            journeyId, personId, conceptId, position, request.Highlight, start, named.Topics.Single(), reader));
                        break;
                    case RelatedTopicsEvent topics:
                        events.TryWrite(await ConnectAsync(journeyId, personId, conceptId, about, links, topics.Topics, request.Plan));
                        break;
                    default:
                        break;
                }
            }
        }
        catch (Exception e)
        {
            last = Failed(e, request.Kind);
        }
        await RecordAsync(personId, journeyId, conceptId, request.Kind, used);
        // Free the Concept first, so that the reader can ask again as soon as they hear.
        _writing.TryRemove(conceptId, out _);
        events.TryWrite(last);
        events.Complete();
    }

    /// <summary>
    /// The explored stone before a Bridge stone being written, whose text the request still lacks: it is read from the
    /// database, with its Passages, so that personal text stays out. Nothing for a Concept on no Bridge.
    /// </summary>
    private static int? BeforeOf(Concept concept, ConceptRequest request) =>
        request.Bridge is { BeforeText: null } && concept.Parent is { ExploredAt: not null } parent ? parent.Id : null;

    /// <summary>
    /// The explored Concept a Bridge between two Concepts ends on, for its last stone being written, whose text the request
    /// still lacks for the same reason. Nothing for any other Concept.
    /// </summary>
    private static int? FarOf(KnowledgeJourney journey, Concept concept, ConceptRequest request) =>
        request.Bridge is { EndsOnMap: true, NextText: null } && concept.BridgeId is { } bridgeId
            && journey.Bridges.Find(b => b.Id == bridgeId) is { To: { ExploredAt: not null } to } bridge
            && journey.StonesOf(bridge) is [.., var last] && last == concept
            ? to.Id
            : null;

    /// <summary>Gives a Bridge stone's request what the reader read of the stone before it, trimmed.</summary>
    private async Task<ConceptRequest> WithBeforeTextAsync(Guid journeyId, Guid personId, int beforeId, ConceptRequest request) =>
        await TextOfAsync(journeyId, personId, beforeId) is { } text
            ? request with { Bridge = request.Bridge! with { BeforeText = text } }
            : request;

    /// <summary>Gives the last stone of a Bridge between two Concepts the text of the Concept it leads on to, trimmed.</summary>
    private async Task<ConceptRequest> WithFarTextAsync(Guid journeyId, Guid personId, int farId, ConceptRequest request) =>
        await TextOfAsync(journeyId, personId, farId) is { } text
            ? request with { Bridge = request.Bridge! with { NextText = text } }
            : request;

    /// <summary>
    /// The start of a Concept's text, trimmed for a stone beside it on a Bridge, or nothing when it has none. A personal
    /// Section, or one citing a Passage whose text is kept back, is left out: the stone's own text is public, and could
    /// repeat it.
    /// </summary>
    private async Task<string?> TextOfAsync(Guid journeyId, Guid personId, int conceptId)
    {
        await using var scope = scopes.CreateAsyncScope();
        var sections = await scope.ServiceProvider.GetRequiredService<LapillosDb>().Journeys
            .Allowing(personId, JourneyAccess.Edit).Where(j => j.Id == journeyId)
            .SelectMany(j => j.Concepts).Where(c => c.Id == conceptId)
            .SelectMany(c => c.Sections)
            .Where(s => s.Visibility != Visibility.Personal)
            .Include(s => s.Passages)
            .OrderBy(s => s.Position)
            .ToListAsync();
        // A Passage is personal by its Source as well as by its own field, as on a public link.
        List<string> shared = [.. sections.Where(s => !s.Passages.Any(p => p.KeptBack())).Select(s => s.Text)];
        return shared.Count == 0 ? null : KnowledgeJourney.Trimmed(string.Join("\n\n", shared), KnowledgeJourney.NeighbourText);
    }

    /// <param name="personId">Who asked: the owner, or anyone the journey is shared with to edit.</param>
    private async Task RecordAsync(Guid personId, Guid journeyId, int conceptId, RequestKind kind, ConcurrentQueue<ModelUsage> used)
    {
        List<ModelUsage> calls = [];
        while (used.TryDequeue(out var call))
        {
            calls.Add(call);
        }

        if (spending is null || calls.Count == 0)
        {
            return;
        }

        try
        {
            await spending.RecordAsync(calls, personId, journeyId, conceptId, kind);
        }
        catch (Exception e)
        {
            // What it cost is worth knowing, but not worth losing what was written.
            log.LogError(e, "What writing cost couldn't be recorded ({Kind})", kind);
        }
    }

    private FailedEvent Failed(Exception e, RequestKind kind)
    {
        log.LogError(e, "Generation failed ({Kind})", kind);
        return e switch
        {
            LanguageModelException { Problem: ModelProblem.OutOfQuota } quota =>
                new FailedEvent(quota.Message, FailedEvent.OutOfQuota, quota.Provider),
            LanguageModelException => new FailedEvent(e.Message),
            OperationCanceledException => new FailedEvent("This took too long to write."),
            _ => new FailedEvent("Something went wrong while writing this."),
        };
    }

    /// <summary>How many Sections a Concept's text has now: what a refresh would write afresh.</summary>
    public async Task<int> SectionCountAsync(Guid journeyId, Guid personId, int conceptId)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<LapillosDb>().Journeys
            .Allowing(personId, JourneyAccess.Edit).Where(j => j.Id == journeyId)
            .SelectMany(j => j.Concepts).Where(c => c.Id == conceptId)
            .SelectMany(c => c.Sections)
            .CountAsync();
    }

    /// <summary>
    /// Writes an explored Concept's text afresh, Section by Section, with the model chosen now and the Sources the
    /// journey uses. The new text replaces the old only once all of it is written, and the old is kept as an earlier
    /// Version. If anything fails, nothing changes.
    /// </summary>
    /// <param name="grant">The Sources and items the one who asks may write from. Everything when left out.</param>
    /// <param name="joined">
    /// After another Concept was merged into this one, the Concepts that joined it to, for the text to keep in mind while its
    /// parts are made one. Empty when it joined it to none, and left out for any other refresh.
    /// </param>
    public async Task<Answer> RefreshAsync(
        Guid journeyId, Guid personId, int conceptId, SourceGrant? grant = null, IReadOnlyList<int>? joined = null)
    {
        ConceptRequest? basis = null;
        int? before = null;
        int? far = null;
        List<EarlierSection> earlier = [];
        (string Name, string Summary) was = default;
        using var starting = new Starting(_writing);
        bool found = await ChangeAsync(journeyId, personId, conceptId, async (db, journey, concept) =>
        {
            if (concept.Status != ExplorationStatus.Reading || _writing.ContainsKey(concept.Id))
            {
                return;
            }

            starting.Mark(concept.Id, RequestKind.Refresh);
            basis = journey.RequestFor(concept, RequestKind.Refresh) with
            {
                Merge = joined is null ? null : new(journey.LinksTo(concept, joined), [.. concept.OtherNames]),
            };
            before = BeforeOf(concept, basis);
            far = FarOf(journey, concept, basis);
            var drawing = concept.Sections.Where(s => s.DrawsOnDocuments).ToList();
            if (drawing.Count > 0)
            {
                await LoadPassagesAsync(db, drawing);
            }

            earlier = [.. concept.Sections.OrderBy(s => s.Position).Select(s => new EarlierSection(
                s.Text, s.Visibility, KnowledgeJourney.PagesFor(concept, s.Position), s.DrawsOnDocuments,
                [.. s.Passages.OrderBy(p => p.Number).Select(SuppliedDocuments.AssetOf).OfType<Guid>().Distinct().Take(SuppliedDocuments.MostChosen)]))];
            was = (concept.Name, concept.Summary);
        });
        if (basis is null)
        {
            return new(found, null);
        }

        if (before is { } beforeId)
        {
            basis = await WithBeforeTextAsync(journeyId, personId, beforeId, basis);
        }

        if (far is { } farId)
        {
            basis = await WithFarTextAsync(journeyId, personId, farId, basis);
        }

        if (grant is not null)
        {
            basis = basis with { Grant = grant };
        }

        var events = Channel.CreateUnbounded<JourneyEvent>();
        work.Run(() => RewriteAsync(journeyId, personId, conceptId, basis, earlier, was, events.Writer));
        starting.Started();
        return new(true, events.Reader);
    }

    /// <summary>
    /// Marks a Concept as being written while its writing is prepared, and frees it again if that fails before the writing
    /// starts, as when the disk is full. Otherwise nothing could be asked of it until the server started again.
    /// </summary>
    private sealed class Starting(ConcurrentDictionary<int, RequestKind> writing) : IDisposable
    {
        private int? _marked;

        public void Mark(int conceptId, RequestKind kind)
        {
            writing[conceptId] = kind;
            _marked = conceptId;
        }

        /// <summary>Once the writing runs, it frees the Concept itself.</summary>
        public void Started() => _marked = null;

        public void Dispose()
        {
            if (_marked is { } conceptId)
            {
                writing.TryRemove(conceptId, out _);
            }
        }
    }

    /// <summary>A Section as it was when writing it afresh began.</summary>
    /// <param name="Pages">The pages it is written from, as <see cref="KnowledgeJourney.PagesFor"/> gives them.</param>
    /// <param name="FromDocuments">Whether it was written from PDFs. What is written from it again is too, even once they have gone.</param>
    /// <param name="Documents">The PDFs it cites, by their Assets.</param>
    private sealed record EarlierSection(
        string Text, Visibility Visibility, IReadOnlyList<string>? Pages, bool FromDocuments, IReadOnlyList<Guid> Documents);

    /// <summary>The text of PDFs kept with the journey, without any that has gone or can't be read now.</summary>
    private async Task<List<DocumentText>> DocumentsAsync(Guid journeyId, IReadOnlyList<Guid> assetIds, CancellationToken ct)
    {
        List<DocumentText> read = [];
        foreach (var id in documents is null ? [] : assetIds)
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            if (await db.Assets.AsNoTracking().SingleOrDefaultAsync(
                    a => a.Id == id && a.JourneyId == journeyId && a.Kind == AssetKind.Document, ct) is { } asset
                && (await documents!.ReadAsync(asset, ct)).Text is { } text)
            {
                read.Add(text);
            }
        }

        return read;
    }

    private async Task RewriteAsync(
        Guid journeyId, Guid personId, int conceptId, ConceptRequest basis, List<EarlierSection> earlier,
        (string Name, string Summary) was, ChannelWriter<JourneyEvent> events)
    {
        JourneyEvent last;
        // What each Section's calls used, recorded as it goes, as for any other writing.
        var used = new ConcurrentQueue<ModelUsage>();
        try
        {
            // One model writes it all, even if the reader switches to another meanwhile.
            var writer = model.ForRequest(used.Enqueue);
            List<RewrittenSection> rewritten = [];
            foreach (var (old, position) in earlier.Select((t, i) => (t, i)))
            {
                using var limit = work.Within(TimeLimit);
                var request = basis with
                {
                    // No public Section is told what a personal one says, nor any other what one from a PDF says.
                    Text = string.Join("\n\n", rewritten.Where((_, i) => old.FromDocuments
                        || (!earlier[i].FromDocuments && (old.Visibility == Visibility.Personal || earlier[i].Visibility == Visibility.Public)))
                        .Select(r => r.Text)),
                    Earlier = old.Text,
                    Pages = old.Pages,
                    Documents = await DocumentsAsync(journeyId, old.Documents, limit.Token),
                };
                var text = new StringBuilder();
                events.TryWrite(new RewritingEvent(position));
                await foreach (var e in generator.StreamAsync(request, limit.Token, writer, used.Enqueue))
                {
                    switch (e)
                    {
                        case TextEvent chunk:
                            text.Append(chunk.Chunk);
                            events.TryWrite(new WritingEvent(chunk.Chunk));
                            break;
                        case AssetEvent found:
                            events.TryWrite(new PicturedEvent(View.Of(found.Asset)));
                            break;
                        case TextCompleteEvent complete:
                            rewritten.Add(new(
                                text.ToString(), complete.Model ?? writer.Name, complete.Provider, DateTime.UtcNow,
                                // Its earlier text, which it goes by, was from a PDF, even one that can't be read any more.
                                !old.FromDocuments || request.DrawsOnDocuments ? complete.Sources
                                    : [new(SuppliedDocuments.Id, SourceUse.Unreachable), .. complete.Sources],
                                complete.Cited, complete.Asset, complete.Media,
                                // Its owner has yet to read the new text, so one they had made public is personal again. One that
                                // was personal was told what others that are say, so it stays so even if made public meanwhile.
                                Visibility: old.FromDocuments || old.Visibility == Visibility.Personal ? Visibility.Personal : null));
                            events.TryWrite(new RewrittenEvent(
                                position, complete.Wikipedia, [.. complete.Cited.Select(View.Of)],
                                complete.Asset is null ? null : View.Of(complete.Asset), complete.Zotero, complete.Sources,
                                View.Of(complete.Media)));
                            break;
                        default:
                            break;
                    }
                }
                await RecordAsync(personId, journeyId, conceptId, RequestKind.Refresh, used);
            }

            int version = 0;
            // The summary shows on public links, so it is written only from the Sections that do. A Passage cited once more
            // stays personal if it was.
            await ChangeAsync(journeyId, personId, conceptId, async (db, _, concept) =>
            {
                await LoadPassagesAsync(db, concept.Sections);
                KnowledgeJourney.KeepPersonal(concept.Sections, rewritten.SelectMany(r => r.Cited));
            });
            var shown = rewritten.Index().Where(r => earlier[r.Index] is { Visibility: Visibility.Public, FromDocuments: false } && !r.Item.Cited.Any(p => p.KeptBack())).ToList();
            string? summary = await SummarizeAsync(basis, shown.Select(r => r.Item), writer);
            var refreshedAt = DateTime.UtcNow;
            List<Section> fresh = [];
            if (await ChangeAsync(journeyId, personId, conceptId, async (db, journey, concept) =>
            {
                await LoadPassagesAsync(db, concept.Sections);
                // Each Section was told what those before it say. One marked personal meanwhile keeps those after it personal.
                var now = concept.Sections.OrderBy(s => s.Position).ToList();
                int hidden = now.FindIndex(s => s.Visibility == Visibility.Personal && s.Position < earlier.Count
                    && earlier[s.Position].Visibility == Visibility.Public);
                for (int i = hidden + 1; hidden >= 0 && i < rewritten.Count; i++)
                {
                    rewritten[i] = rewritten[i] with { Visibility = Visibility.Personal };
                }

                version = journey.Refresh(concept, rewritten, refreshedAt);
                fresh = version > 0 ? [.. concept.Sections.OrderBy(s => s.Position)] : [];
                // While the text was written, one of them may have been marked personal, or an agent may have given the Concept
                // another name or summary.
                if (summary is null || version == 0 || was != (concept.Name, concept.Summary)
                    || shown.Any(r => fresh[r.Index].Visibility == Visibility.Personal || fresh[r.Index].Passages.Any(p => p.KeptBack())))
                {
                    summary = null;
                    return;
                }

                concept.Summary = summary;
            }))
            {
                await KeepWrittenDiagramsAsync(journeyId, personId, [.. fresh.Select(s => s.Id)]);
                CheckCitationsLater(
                    journeyId, personId, conceptId, RequestKind.Refresh, writer, [.. fresh.Where(s => s.Passages.Count > 0).Select(s => s.Id)]);
            }
            last = version > 0
                ? new RefreshedEvent(version, refreshedAt, summary)
                : new FailedEvent("This Concept changed while it was being written afresh, so the new text wasn't kept.");
        }
        catch (Exception e)
        {
            last = Failed(e, RequestKind.Refresh);
        }
        // Paid for even when the new text isn't kept.
        await RecordAsync(personId, journeyId, conceptId, RequestKind.Refresh, used);
        _writing.TryRemove(conceptId, out _);
        events.TryWrite(last);
        if (last is RefreshedEvent)
        {
            events.TryWrite(new FinishedEvent());
        }

        events.Complete();
    }

    /// <summary>
    /// Says again in one line what a Concept is, from the text just written afresh, as the line it had may no longer be
    /// true, such as after a page was added that the text now draws on.
    /// </summary>
    /// <returns>The new line, or null for it to stay as it was, as when writing it fails: the text is worth more.</returns>
    private async Task<string?> SummarizeAsync(ConceptRequest basis, IEnumerable<RewrittenSection> shown, ILanguageModel writer)
    {
        string text = string.Join("\n\n", shown.Select(s => s.Text));
        if (text.Length == 0)
        {
            return null;
        }

        try
        {
            using var limit = work.Within(TimeLimit);
            return await ConceptGenerator.SummaryAsync(writer, basis, text, limit.Token);
        }
        catch (Exception e)
        {
            log.LogError(e, "A Concept's summary couldn't be written again with its text");
            return null;
        }
    }

    public enum Restored { NotFound, Busy, Done }

    /// <summary>Brings back an earlier Version of a Concept's text, keeping the text it has now as another.</summary>
    public async Task<Restored> RestoreAsync(Guid journeyId, Guid personId, int conceptId, int version)
    {
        var result = Restored.NotFound;
        await ChangeAsync(journeyId, personId, conceptId, async (db, journey, concept) =>
        {
            await LoadPassagesAsync(db, [.. concept.Sections, .. concept.EarlierSections]);
            if (_writing.ContainsKey(concept.Id))
            {
                result = Restored.Busy;
            }
            else if (journey.Restore(concept, version, DateTime.UtcNow))
            {
                result = Restored.Done;
            }
        });
        return result;
    }

    private async Task<JourneyEvent> ConnectAsync(
        Guid journeyId, Guid personId, int conceptId, SummaryEvent about,
        IReadOnlyList<SuggestedCrossLink> links, IReadOnlyList<RelatedTopic> topics, PlannedWriting? plan)
    {
        List<Concept> newConcepts = [];
        List<CrossLink> newLinks = [];
        await ChangeAsync(journeyId, personId, conceptId, (journey, concept) =>
        {
            var (concepts, crossLinks) = (journey.Concepts.Count, journey.CrossLinks.Count);
            if (plan is not null)
            {
                // The whole map's relationships are weighed together once it is written, within the limit agreed.
                topics = [];
                links = [];
            }
            journey.Connect(concept, about.Text, links, topics, DateTime.UtcNow, about.Subject, about.OtherNames);
            newConcepts = [.. journey.Concepts.Skip(concepts)];
            newLinks = [.. journey.CrossLinks.Skip(crossLinks)];
        });
        // Their ids exist only now that they are saved.
        return new ConnectedEvent(about.Text, [.. newConcepts.Select(View.Of)], [.. newLinks.Select(View.Of)]);
    }

    private async Task<JourneyEvent> MakeTopicAsync(
        Guid journeyId, Guid personId, int conceptId, int position, string? highlight, int start, RelatedTopic named,
        string? reader)
    {
        List<Concept> topics = [];
        List<CrossLink> newLinks = [];
        await ChangeAsync(journeyId, personId, conceptId, (journey, concept) =>
        {
            int crossLinks = journey.CrossLinks.Count;
            var section = concept.Sections.Single(s => s.Position == position);
            topics = [highlight is null
                ? journey.MakeTopic(concept, section, named, DateTime.UtcNow, reader, personId)
                : journey.MakeTopic(concept, section, highlight, start, named, DateTime.UtcNow, reader, personId)];
            newLinks = [.. journey.CrossLinks.Skip(crossLinks)];
        });
        return new ConnectedEvent("", [.. topics.Select(View.Of)], [.. newLinks.Select(View.Of)]);
    }

    /// <param name="need">What the Person must be allowed to do with the journey: to change it, unless said otherwise.</param>
    private async Task<bool> ChangeAsync(
        Guid journeyId, Guid personId, int conceptId, Action<KnowledgeJourney, Concept> change,
        Func<LapillosDb, Task>? beforeSaving = null, JourneyAccess need = JourneyAccess.Edit)
    {
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var journey = await LoadAsync(db, journeyId, personId, conceptId, need);
            if (journey?.Concepts.Find(c => c.Id == conceptId) is not { } concept)
            {
                return false;
            }

            await using var transaction = await db.Database.BeginTransactionAsync();
            change(journey, concept);
            if (beforeSaving is not null)
            {
                await beforeSaving(db);
            }

            await NameDocumentsAsync(db);
            await db.SaveChangesAsync();
            await db.IndexAsync(concept);
            await transaction.CommitAsync();
            return true;
        }
        finally
        {
            changing.Release();
        }
    }

    private async Task<KnowledgeJourney?> LoadAsync(LapillosDb db, Guid journeyId, Guid personId, int? withTextOf, JourneyAccess need)
    {
        var journey = await db.FindJourneyAsync(journeyId, personId, withTextOf, need);
        foreach (var concept in journey?.Concepts ?? [])
        {
            concept.IsWriting = _writing.ContainsKey(concept.Id);
        }

        foreach (var bridge in journey?.Bridges ?? [])
        {
            bridge.IsWriting = _bridgeWriting.ContainsKey(bridge.Id);
        }

        return journey;
    }
}
