using System.Collections.Concurrent;
using System.Threading.Channels;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>Why a request about a Loose topic or a Bridge was refused, before anything was asked of the model.</summary>
public enum BridgeRefusal
{
    /// <summary>No such journey, Loose topic or Bridge for this Person.</summary>
    NotFound,
    /// <summary>A Concept of this name is explored on the map already, so it needs no Loose topic or Bridge.</summary>
    AlreadyOnMap,
    /// <summary>The tray holds <see cref="LooseTopic.TrayLimit"/> Loose topics already.</summary>
    TrayFull,
    /// <summary>The Loose topic is on the map, at the end of a Bridge.</summary>
    Joined,
    /// <summary>A Bridge to this Loose topic is being made.</summary>
    Bridging,
    /// <summary>The stone to start from isn't an explored Concept that stays on the map.</summary>
    FromInvalid,
    /// <summary>Only its maker, or the Owner, may do this.</summary>
    NotYours,
    /// <summary>Part of what would go is being written.</summary>
    Busy,
    /// <summary>
    /// The Bridge is cemented: one of its stones is explored, so it is part of the map and can't be replaced or removed
    /// as a Bridge. Deleting a Concept on it takes it away.
    /// </summary>
    Cemented,
    /// <summary>Write the bridge is running for this Bridge.</summary>
    Writing,
}

/// <summary>A Loose topic in the tray, as the journey's view lists it.</summary>
/// <param name="ReaderId">The Person who named it. Empty in a journey imported from a file.</param>
public record LooseTopicView(Guid Id, string Name, string? Why, string? Reader, Guid? ReaderId, DateTime CreatedAt)
{
    public static LooseTopicView Of(LooseTopic l) => new(l.Id, l.Name, l.Why, l.Reader, l.PersonId, l.CreatedAt);
}

/// <summary>A Bridge on the map.</summary>
/// <param name="FromId">The explored Concept it starts from.</param>
/// <param name="ReaderId">The Person who asked for it. Empty in a journey imported from a file.</param>
/// <param name="Reader">The name of the reader who asked for it.</param>
/// <param name="Cemented">
/// Whether one of its stones is no longer Unexplored, so that it is part of the map and can't be replaced or removed.
/// </param>
/// <param name="Writing">Whether Write the bridge is running for it, writing its stones in turn.</param>
public record BridgeView(
    Guid Id, string FromId, Guid? ReaderId, string? Reader,
    [property: System.Text.Json.Serialization.JsonConverter(typeof(CamelCaseEnum<BridgeReach>))] BridgeReach Reach,
    DateTime CreatedAt, bool Cemented, bool Writing)
{
    public static BridgeView Of(KnowledgeJourney journey, Bridge b) =>
        new(b.Id, View.Id(b.From), b.PersonId, b.Reader, b.Reach, b.CreatedAt, journey.IsCemented(b), b.IsWriting);
}

public partial class JourneyWriter
{
    /// <summary>The Loose topics a Bridge is being made to, with the stone it starts from, or 0 while the model picks.</summary>
    private readonly ConcurrentDictionary<Guid, int> _bridging = [];

    /// <summary>The Bridges Write the bridge is running for, with the Person who asked.</summary>
    private readonly ConcurrentDictionary<Guid, Guid> _bridgeWriting = [];

    /// <param name="Refused">Why nothing was done, or nothing when it was.</param>
    /// <param name="Loose">The Loose topic made, or the one in the tray by that name already.</param>
    /// <param name="Made">False when it was in the tray already.</param>
    /// <param name="ConceptId">For <see cref="BridgeRefusal.AlreadyOnMap"/>, the Concept explored by its name.</param>
    public record LooseTopicAdded(BridgeRefusal? Refused, LooseTopicView? Loose = null, bool Made = false, int? ConceptId = null);

    /// <summary>
    /// Puts a topic in the tray, already checked to fit <see cref="MapLimits"/>. A topic already in the tray by that name
    /// is answered with that one. Asks nothing of the model.
    /// </summary>
    /// <param name="reader">Who named it.</param>
    public async Task<LooseTopicAdded> AddLooseTopicAsync(Guid journeyId, Guid personId, string name, string? why, string? reader)
    {
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            if (await LoadAsync(db, journeyId, personId, null, JourneyAccess.Edit) is not { } journey)
            {
                return new(BridgeRefusal.NotFound);
            }

            if (journey.FindExplored(name) is { } explored)
            {
                return new(BridgeRefusal.AlreadyOnMap, ConceptId: explored.Id);
            }

            var tray = journey.Tray.ToList();
            if (tray.Find(l => l.NameKey == Concept.KeyOf(name)) is { } waiting)
            {
                return new(null, LooseTopicView.Of(waiting));
            }

            if (tray.Count >= LooseTopic.TrayLimit)
            {
                return new(BridgeRefusal.TrayFull);
            }

            var loose = journey.AddLooseTopic(name, why, DateTime.UtcNow, reader, personId);
            await db.SaveChangesAsync();
            return new(null, LooseTopicView.Of(loose), Made: true);
        }
        finally
        {
            changing.Release();
        }
    }

    /// <summary>Takes a Loose topic out of the tray for good. Its maker's, or the Owner's, to do.</summary>
    public async Task<BridgeRefusal?> DeleteLooseTopicAsync(Guid journeyId, Guid personId, Guid looseId)
    {
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            if (await LoadAsync(db, journeyId, personId, null, JourneyAccess.Edit) is not { } journey
                || journey.LooseTopics.Find(l => l.Id == looseId) is not { } loose)
            {
                return BridgeRefusal.NotFound;
            }

            if (loose.PersonId != personId && journey.OwnerId != personId)
            {
                return BridgeRefusal.NotYours;
            }

            if (journey.StoneOf(loose) is not null)
            {
                return BridgeRefusal.Joined;
            }

            if (_bridging.ContainsKey(loose.Id))
            {
                return BridgeRefusal.Bridging;
            }

            journey.LooseTopics.Remove(loose);
            db.Remove(loose);
            await db.SaveChangesAsync();
            return null;
        }
        finally
        {
            changing.Release();
        }
    }

    /// <param name="Refused">Why no Bridge is being made, or nothing when one is.</param>
    /// <param name="ConceptId">For <see cref="BridgeRefusal.AlreadyOnMap"/>, the Concept explored by the Loose topic's name.</param>
    public record BridgeStart(ChannelReader<JourneyEvent>? Events, BridgeRefusal? Refused = null, int? ConceptId = null);

    /// <summary>
    /// Asks the model for a Bridge from an explored Concept to a Loose topic, checks it, and joins it to the map. Writing
    /// carries on, and is saved, after the reader leaves. With <paramref name="replacingId"/>, the Bridge that now ends on
    /// the Loose topic is removed only once the new one is saved, so that finding none loses nothing.
    /// </summary>
    /// <param name="fromId">The stone to start from. The model picks when left out.</param>
    /// <param name="reader">Who asks, named on the Bridge.</param>
    public async Task<BridgeStart> BridgeAsync(
        Guid journeyId, Guid personId, Guid looseId, BridgeReach reach, int? fromId, Guid? replacingId, string? reader)
    {
        string input;
        Concept? from;
        List<Concept> numbered;
        int costAt;
        LooseTopic loose;
        var range = bridgeSettings.RangeOf(reach);
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            if (await LoadAsync(db, journeyId, personId, null, JourneyAccess.Edit) is not { } journey
                || journey.LooseTopics.Find(l => l.Id == looseId) is not { } found)
            {
                return new(null, BridgeRefusal.NotFound);
            }

            loose = found;
            var (going, refused) = Replacing(journey, personId, loose, replacingId);
            if (refused is not null)
            {
                return new(null, refused);
            }

            if (_bridging.ContainsKey(loose.Id))
            {
                return new(null, BridgeRefusal.Bridging);
            }

            if (journey.FindExplored(loose.Name) is { } explored && !going.Contains(explored))
            {
                return new(null, BridgeRefusal.AlreadyOnMap, explored.Id);
            }

            from = fromId is { } id ? journey.Concepts.Find(c => c.Id == id) : null;
            if ((fromId is not null && from is not { ExploredAt: not null }) || (from is not null && going.Contains(from)))
            {
                return new(null, BridgeRefusal.FromInvalid);
            }

            numbered = BridgePlans.Numbered(journey, from, going);
            if (numbered.Count == 0)
            {
                return new(null, BridgeRefusal.FromInvalid);
            }

            input = BridgePlans.Input(journey, numbered, loose, from, range);
            costAt = from?.Id ?? journey.Root.Id;
            _bridging[loose.Id] = from?.Id ?? 0;
        }
        finally
        {
            changing.Release();
        }

        var events = Channel.CreateUnbounded<JourneyEvent>();
        events.Writer.TryWrite(new BridgeStepEvent(from is null
            ? $"Looking for a bridge to {loose.Name} from anywhere on the map"
            : $"Looking for a bridge from {from.Name} to {loose.Name}"));
        _ = Task.Run(() => PlanBridgeAsync(
            journeyId, personId, loose.Id, reach, from?.Id, replacingId, reader, input, numbered, range, costAt, events.Writer));
        return new(events.Reader);
    }

    /// <summary>
    /// What goes when the Bridge that ends on this Loose topic is replaced, or why it can't be. Nothing goes when none is
    /// replaced, and then the Loose topic must be in the tray.
    /// </summary>
    private (HashSet<Concept> Going, BridgeRefusal? Refused) Replacing(
        KnowledgeJourney journey, Guid personId, LooseTopic loose, Guid? replacingId)
    {
        var stone = journey.StoneOf(loose);
        if (replacingId is not { } id)
        {
            return ([], stone is null ? null : BridgeRefusal.Joined);
        }

        if (journey.Bridges.Find(b => b.Id == id) is not { } replaced || stone?.BridgeId != replaced.Id)
        {
            return ([], BridgeRefusal.NotFound);
        }

        if (journey.IsCemented(replaced))
        {
            return ([], BridgeRefusal.Cemented);
        }

        if (journey.OwnerId != personId && !(replaced.PersonId == personId && journey.IsUntouched(replaced)))
        {
            return ([], BridgeRefusal.NotYours);
        }

        var branch = journey.BranchOf(replaced);
        return branch.Exists(c => _writing.ContainsKey(c.Id)) || _bridgeWriting.ContainsKey(replaced.Id)
            ? ([], BridgeRefusal.Busy) : ([.. branch], null);
    }

    private async Task PlanBridgeAsync(
        Guid journeyId, Guid personId, Guid looseId, BridgeReach reach, int? fromId, Guid? replacingId, string? reader,
        string input, List<Concept> numbered, (int Least, int Most) range, int costAt, ChannelWriter<JourneyEvent> events)
    {
        JourneyEvent last = new FinishedEvent();
        var used = new ConcurrentQueue<ModelUsage>();
        try
        {
            using var limit = new CancellationTokenSource(TimeLimit);
            string json = await model.ForRequest(used.Enqueue)
                .GetJsonAsync(BridgePlans.Rules, input, BridgePlans.Schema, bridgeSettings.Thinking, limit.Token);
            var named = await LooseTopicAsync(journeyId, personId, looseId)
                ?? throw new LanguageModelException("The loose topic was taken out of the tray meanwhile.");
            var from = fromId is { } id ? numbered.Find(c => c.Id == id) : null;
            var planned = BridgePlans.Read(json, numbered, named, from, range);
            if (planned.From is { } start)
            {
                costAt = start.Id;
            }

            if (planned.NoBridge is { } reason)
            {
                events.TryWrite(new NoBridgeEvent(reason));
            }
            else
            {
                events.TryWrite(new BridgeStepEvent($"Joining {named.Name} to the map"));
                var (bridged, problem) = await SaveBridgeAsync(
                    journeyId, personId, looseId, reach, planned.From!.Id, planned.Hops, replacingId, reader);
                events.TryWrite(bridged is null ? new FailedEvent(problem!) : bridged);
            }
        }
        catch (Exception e)
        {
            last = Failed(e, RequestKind.Bridge);
        }
        finally
        {
            _bridging.TryRemove(looseId, out _);
        }
        await RecordAsync(personId, journeyId, costAt, RequestKind.Bridge, used);
        events.TryWrite(last);
        events.Complete();
    }

    private async Task<LooseTopic?> LooseTopicAsync(Guid journeyId, Guid personId, Guid looseId)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<LapillosDb>().Journeys
            .Allowing(personId, JourneyAccess.Edit).Where(j => j.Id == journeyId)
            .SelectMany(j => j.LooseTopics).AsNoTracking().SingleOrDefaultAsync(l => l.Id == looseId);
    }

    /// <summary>
    /// Checks the Bridge again against the map as it is now, and saves it, removing the one it replaces in the same
    /// change.
    /// </summary>
    private async Task<(BridgedEvent? Bridged, string? Problem)> SaveBridgeAsync(
        Guid journeyId, Guid personId, Guid looseId, BridgeReach reach, int fromId, IReadOnlyList<Hop> hops, Guid? replacingId,
        string? reader)
    {
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var journey = await LoadAsync(db, journeyId, personId, null, JourneyAccess.Edit);
            if (journey?.LooseTopics.Find(l => l.Id == looseId) is not { } loose
                || journey.Concepts.Find(c => c.Id == fromId) is not { } from)
            {
                return (null, "The bridge's start or its loose topic is gone from the map.");
            }

            var (going, refused) = Replacing(journey, personId, loose, replacingId);
            if (refused is not null)
            {
                return (null, refused == BridgeRefusal.Joined
                    ? $"{loose.Name} was joined to the map meanwhile."
                    : "The bridge being replaced changed meanwhile, so it was kept.");
            }

            if (BridgePlans.Problem(journey, from, hops, loose, going.Select(c => c.Id).ToHashSet()) is { } problem)
            {
                return (null, problem);
            }

            await using var transaction = await db.Database.BeginTransactionAsync();
            if (replacingId is not null)
            {
                await RemoveBranchAsync(db, journeyId, [.. going.Select(c => c.Id)], going.First().Parent!.Id);
                db.ChangeTracker.Clear();
                journey = (await LoadAsync(db, journeyId, personId, null, JourneyAccess.Edit))!;
                loose = journey.LooseTopics.Single(l => l.Id == looseId);
                from = journey.Concepts.Single(c => c.Id == fromId);
            }

            var bridge = new Bridge(reach, DateTime.UtcNow) { From = from, PersonId = personId, Reader = reader };
            var stones = journey.AddBridge(bridge, hops, loose, DateTime.UtcNow);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return (new BridgedEvent(bridge.Id, [.. stones.Select(View.Of)], replacingId), null);
        }
        finally
        {
            changing.Release();
        }
    }

    /// <param name="Refused">Why nothing is being written, or nothing when it is.</param>
    public record BridgeWrite(ChannelReader<JourneyEvent>? Events, BridgeRefusal? Refused = null);

    /// <summary>How many of a Bridge's stones are still Unexplored: what Write the bridge would write.</summary>
    public async Task<int> UnexploredStoneCountAsync(Guid journeyId, Guid personId, Guid bridgeId) =>
        await FindAsync(journeyId, personId) is { } journey && journey.Bridges.Find(b => b.Id == bridgeId) is { } bridge
            ? journey.StonesOf(bridge).Count(c => c.ExploredAt is null && !c.IsWriting)
            : 0;

    /// <summary>
    /// Write the bridge: explores a Bridge's Unexplored stones in order, from the first to its Loose topic, one at a time,
    /// so that each is written with the one before it already written. Each is explored as any Concept is, its costs
    /// counted at it, and its text keeps its neighbours on the Bridge in mind. Writing carries on, and is saved, after the
    /// reader leaves, and a stone written stays written if a later one fails. Stones already explored are skipped.
    /// </summary>
    /// <param name="reader">Who asks, named on the topics the stones' writing makes.</param>
    /// <param name="grant">The Sources and items the one who asks may write from. Everything when left out.</param>
    public async Task<BridgeWrite> WriteBridgeAsync(Guid journeyId, Guid personId, Guid bridgeId, string? reader, SourceGrant? grant = null)
    {
        List<int> stones;
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            if (await LoadAsync(db, journeyId, personId, null, JourneyAccess.Edit) is not { } journey
                || journey.Bridges.Find(b => b.Id == bridgeId) is not { } bridge)
            {
                return new(null, BridgeRefusal.NotFound);
            }

            if (_bridgeWriting.ContainsKey(bridge.Id))
            {
                return new(null, BridgeRefusal.Writing);
            }

            var unexplored = journey.StonesOf(bridge).Where(c => c.ExploredAt is null).ToList();
            if (unexplored.Exists(c => _writing.ContainsKey(c.Id)))
            {
                return new(null, BridgeRefusal.Busy);
            }

            stones = [.. unexplored.Select(c => c.Id)];
            _bridgeWriting[bridge.Id] = personId;
        }
        finally
        {
            changing.Release();
        }

        var events = Channel.CreateUnbounded<JourneyEvent>();
        _ = Task.Run(() => WriteStonesAsync(journeyId, personId, bridgeId, stones, reader, grant, events.Writer));
        return new(events.Reader);
    }

    private async Task WriteStonesAsync(
        Guid journeyId, Guid personId, Guid bridgeId, List<int> stones, string? reader, SourceGrant? grant,
        ChannelWriter<JourneyEvent> events)
    {
        JourneyEvent last = new FinishedEvent();
        try
        {
            foreach (int stone in stones)
            {
                var answer = await AskAsync(journeyId, personId, stone, RequestKind.Explore, reader: reader, grant: grant);
                if (!answer.Found)
                {
                    last = new FailedEvent("The bridge was taken off the map meanwhile.");
                    break;
                }

                if (answer.Events is null)
                {
                    // Someone explored it meanwhile: once its text is written, the next stone can follow on from it.
                    await WhileWritingAsync(stone);
                    continue;
                }

                events.TryWrite(new StoneWritingEvent(View.Id(stone)));
                FailedEvent? failed = null;
                bool written = false;
                // Not cancelled when the reader leaves: what the stone streams is kept and saved as exploring it is.
                await foreach (var e in answer.Events.ReadAllAsync())
                {
                    switch (e)
                    {
                        case FinishedEvent:
                            break;
                        case FailedEvent f:
                            failed = f;
                            break;
                        default:
                            written |= e is WrittenEvent;
                            events.TryWrite(e);
                            break;
                    }
                }

                if (failed is not null)
                {
                    last = failed;
                    break;
                }

                if (written)
                {
                    events.TryWrite(new StoneWrittenEvent(View.Id(stone)));
                }
            }
        }
        catch (Exception e)
        {
            last = Failed(e, RequestKind.Explore);
        }
        finally
        {
            _bridgeWriting.TryRemove(bridgeId, out _);
        }

        events.TryWrite(last);
        events.Complete();
    }

    /// <summary>Waits while a Concept is being written by another request, for as long as one may take.</summary>
    private async Task WhileWritingAsync(int conceptId)
    {
        var until = DateTime.UtcNow + TimeLimit;
        while (_writing.ContainsKey(conceptId) && DateTime.UtcNow < until)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(200));
        }
    }

    /// <param name="Deleted">Every Concept that went, the Bridge's first stone first.</param>
    /// <param name="OpenId">The Concept it started from, where the reader goes next.</param>
    /// <param name="Returned">The Loose topics that went back to the tray.</param>
    public record BridgeRemoval(BridgeRefusal? Refused, IReadOnlyList<int>? Deleted = null, int? OpenId = null, IReadOnlyList<Guid>? Returned = null);

    /// <summary>
    /// Removes a Bridge: its stones, and whatever grew from them, for good, as deleting a Concept does. Every Loose topic
    /// among them goes back to the tray, still its maker's. The Owner's to do, or its asker's while its branch holds only
    /// its own stones, all still Unexplored.
    /// </summary>
    public async Task<BridgeRemoval> RemoveBridgeAsync(Guid journeyId, Guid personId, Guid bridgeId)
    {
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            if (await LoadAsync(db, journeyId, personId, null, JourneyAccess.Edit) is not { } journey
                || journey.Bridges.Find(b => b.Id == bridgeId) is not { } bridge)
            {
                return new(BridgeRefusal.NotFound);
            }

            if (journey.IsCemented(bridge))
            {
                return new(BridgeRefusal.Cemented);
            }

            if (journey.OwnerId != personId && !(bridge.PersonId == personId && journey.IsUntouched(bridge)))
            {
                return new(BridgeRefusal.NotYours);
            }

            var branch = journey.BranchOf(bridge);
            if (branch.Exists(c => _writing.ContainsKey(c.Id)) || _bridgeWriting.ContainsKey(bridge.Id))
            {
                return new(BridgeRefusal.Busy);
            }

            List<int> ids = [.. branch.Select(c => c.Id)];
            List<Guid> returned = [.. branch.Where(c => c.LooseTopicId is not null).Select(c => c.LooseTopicId!.Value)];
            await using var transaction = await db.Database.BeginTransactionAsync();
            await RemoveBranchAsync(db, journeyId, ids, bridge.From.Id);
            await transaction.CommitAsync();
            return new(null, ids, bridge.From.Id, returned);
        }
        finally
        {
            changing.Release();
        }
    }

    /// <summary>
    /// Deletes Concepts for good, in the transaction under way: they leave search, each Person's place among them moves
    /// to <paramref name="parentId"/>, and their Sections, Cross-links, highlights and Visits go with them, by the
    /// database's cascading deletes. A Loose topic among them goes back to the tray, and a Bridge left with no stones goes.
    /// </summary>
    private static async Task RemoveBranchAsync(LapillosDb db, Guid journeyId, List<int> ids, int parentId)
    {
        await db.RemoveFromSearchAsync(ids);
        await db.Set<JourneyReading>()
            .Where(r => EF.Property<Guid>(r, "JourneyId") == journeyId && ids.Contains(r.ConceptId))
            .ExecuteUpdateAsync(r => r.SetProperty(x => x.ConceptId, parentId));
        await db.Journeys.Where(j => j.Id == journeyId).ExecuteUpdateAsync(j => j.SetProperty(x => x.UpdatedAt, DateTime.UtcNow));
        await db.Set<Concept>().Where(c => ids.Contains(c.Id)).ExecuteDeleteAsync();
        await db.Set<Bridge>()
            .Where(b => EF.Property<Guid>(b, "JourneyId") == journeyId && !db.Set<Concept>().Any(c => c.BridgeId == b.Id))
            .ExecuteDeleteAsync();
    }
}
