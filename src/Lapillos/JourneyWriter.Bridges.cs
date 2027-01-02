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
    /// <summary>Nothing is kept for one more try at this Loose topic: none was offered, or it was used or ran out.</summary>
    NoMoreTry,
    /// <summary>The Concept a Bridge between two Concepts ends on isn't an explored Concept, other than its start, that stays on the map.</summary>
    ToInvalid,
    /// <summary>The reach is set to a single Hop at most, too short for a Bridge between two Concepts, which needs two.</summary>
    ReachTooShort,
}

/// <summary>A Bridge somebody asks for: to a Loose topic, or between two explored Concepts.</summary>
/// <param name="LooseTopicId">Empty for one between two Concepts.</param>
/// <param name="FromId">Where it starts. To a Loose topic it may be left to whoever plans it.</param>
/// <param name="ToId">The Concept it ends on, when it isn't a Loose topic.</param>
/// <param name="Why">Between two Concepts, the reader's steer, already checked to fit <see cref="MapLimits.Why"/>.</param>
/// <param name="ReplacingId">A Bridge between the same ends, to replace.</param>
public record BridgeWish(BridgeReach Reach, Guid? LooseTopicId, int? FromId, int? ToId, string? Why, Guid? ReplacingId);

/// <summary>What a Bridge would join on the map as it is now.</summary>
/// <param name="Refused">Why there can be none, or nothing when there can.</param>
/// <param name="Why">The reader's steer, or that of the Bridge it replaces.</param>
/// <param name="OnMap">For <see cref="BridgeRefusal.AlreadyOnMap"/>, the Concept explored by the Loose topic's name.</param>
public record BridgeEnds(
    BridgeRefusal? Refused, LooseTopic? Loose = null, Concept? From = null, Concept? To = null, string? Why = null, Concept? OnMap = null)
{
    /// <summary>The Concepts that go once it is saved: those of the Bridge it replaces.</summary>
    public IReadOnlySet<Concept> Going { get; init; } = new HashSet<Concept>();
}

/// <summary>What a Bridge may cost, in US dollars, for the estimate beside Bridge it.</summary>
/// <param name="Low">What a Bridge costs at the low end, by the price set for the model writing now, or nothing when none is set.</param>
/// <param name="Cap">What the first try may spend.</param>
/// <param name="MoreCap">What one more try may spend.</param>
public record BridgeCostsView(decimal? Low, decimal Cap, decimal MoreCap);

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
/// <param name="ToId">
/// For a Bridge between two Concepts (ADR 0020), the explored Concept it ends on; its last Hop is the Cross-link from its
/// last stone to it. Empty for a Bridge to a Loose topic, and once that Concept is deleted.
/// </param>
/// <param name="ToLabel">The label of its last Hop, the closing Cross-link, while it has one.</param>
/// <param name="Why">The reader's steer for a Bridge between two Concepts, if they gave one.</param>
/// <param name="RemovesConcepts">
/// While it isn't cemented, how many Concepts removing or replacing it deletes: its stones, what grew from them, and the
/// stones of every other Bridge not yet cemented that ends among them, and so on. Empty once it is cemented.
/// </param>
/// <param name="RemovesBridges">
/// While it isn't cemented, how many other Bridges go with it, for the reader to be warned before removing or replacing
/// it. Empty once it is cemented.
/// </param>
/// <param name="ClosingWikipediaLinked">Whether Wikipedia links the closing Hop’s articles, if checked.</param>
/// <param name="ClosingEvidence">The closing Hop’s assessment, if completed.</param>
public record BridgeView(
    Guid Id, string FromId, Guid? ReaderId, string? Reader,
    [property: System.Text.Json.Serialization.JsonConverter(typeof(CamelCaseEnum<BridgeReach>))] BridgeReach Reach,
    DateTime CreatedAt, bool Cemented, bool Writing, string? ToId = null, string? ToLabel = null, string? Why = null,
    int? RemovesConcepts = null, int? RemovesBridges = null, bool? ClosingWikipediaLinked = null, HopEvidence? ClosingEvidence = null)
{
    /// <param name="index">The map's links, made once for all of its Bridges.</param>
    public static BridgeView Of(KnowledgeJourney journey, Bridge b, RemovalIndex? index = null)
    {
        bool cemented = journey.IsCemented(b);
        var going = !cemented && journey.StonesOf(b) is [var first, ..]
            ? KnowledgeJourney.RemovalOf(first, index ?? new RemovalIndex(journey)).Going
            : null;
        return new(b.Id, View.Id(b.From), b.PersonId, b.Reader, b.Reach, b.CreatedAt, cemented, b.IsWriting,
            b.To is { } to ? View.Id(to) : null, journey.ClosingLinkOf(b)?.Label, b.Why, going?.Count,
            going?.Where(c => c.BridgeId is not null && c.BridgeId != b.Id).Select(c => c.BridgeId).Distinct().Count(), b.To is null ? null : b.ClosingWikipediaLinked,
            b.To is null ? null : b.ClosingEvidence);
    }
}

public partial class JourneyWriter
{
    /// <summary>The Loose topics a Bridge is being made to, with the stone it starts from, or 0 while the model picks.</summary>
    private readonly ConcurrentDictionary<Guid, int> _bridging = [];

    /// <summary>
    /// For a Bridge being made between two Concepts, keyed as <see cref="_bridging"/> is by <see cref="PairKey"/>, the
    /// Concept it ends on.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, int> _bridgingTo = [];

    /// <summary>
    /// What a Bridge between two Concepts is known by while it is planned and kept for one more try: the journey and the
    /// two, either way round. Never a Loose topic's id.
    /// </summary>
    private static Guid PairKey(Guid journeyId, int a, int b)
    {
        byte[] hash = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes($"bridge-between:{journeyId:N}:{Math.Min(a, b)}:{Math.Max(a, b)}"));
        return new Guid(hash.AsSpan(0, 16));
    }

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
    /// <param name="replyId">The reply it is kept from. One that isn't in a Chat of theirs in this journey isn't recorded.</param>
    public async Task<LooseTopicAdded> AddLooseTopicAsync(
        Guid journeyId, Guid personId, string name, string? why, string? reader, int? replyId = null)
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

            if (journey.FindOnMap(name) is { } onMap)
            {
                return new(BridgeRefusal.AlreadyOnMap, ConceptId: onMap.Id);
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

            // Together, so that the Chat can't be cleared between finding the reply and saving what was kept from it.
            await using var transaction = await db.Database.BeginTransactionAsync();
            var from = replyId is null ? null : await db.Chats.Where(c => c.JourneyId == journeyId && c.PersonId == personId)
                .SelectMany(c => c.Messages, (c, m) => new { c.ConceptId, Reply = m })
                .Where(m => m.Reply.Id == replyId && m.Reply.Speaker == ChatSpeaker.Model).AsNoTracking().SingleOrDefaultAsync();
            var loose = journey.AddLooseTopic(name, why, DateTime.UtcNow, reader, personId, from?.Reply.Id);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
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
            _kept.TryRemove(loose.Id, out _);
            await db.SaveChangesAsync();
            return null;
        }
        finally
        {
            changing.Release();
        }
    }

    /// <summary>What the first try at a Bridge found before it reached its cap, kept for one more try.</summary>
    private sealed record KeptTry(Guid JourneyId, Guid PersonId, IReadOnlyList<BridgeAttempt> Attempts, DateTimeOffset Until);

    /// <summary>The Loose topics whose first try reached its cap, with what it found.</summary>
    private readonly ConcurrentDictionary<Guid, KeptTry> _kept = [];

    /// <summary>How long what a first try found is kept for one more try.</summary>
    public static readonly TimeSpan KeptFor = TimeSpan.FromMinutes(30);

    /// <summary>The most the first try at a Bridge asks the model, within its cap.</summary>
    public const int Asks = 3;

    /// <summary>The most one more try asks the model, within its cap.</summary>
    public const int MoreAsks = 2;

    /// <summary>A Bridge's ask at the low end, in tokens, for the estimate: a small map and a short answer.</summary>
    private static readonly ModelUsage LowEnd = new("", "", InputTokens: 3_000, OutputTokens: 2_000);

    /// <summary>What a Bridge may cost: at the low end, by the price set for the model writing now, and each try's cap.</summary>
    public BridgeCostsView BridgeCosts()
    {
        var writer = model as IProviderModel ?? (model as ModelChoice)?.Current;
        decimal? low = writer is null ? null : spending?.PriceOf(writer.Provider, writer.Name)?.CostOf(LowEnd);
        return new(low is { } l ? Math.Round(l, 4) : null, bridgeSettings.Cap, bridgeSettings.MoreCap);
    }

    /// <param name="Refused">Why no Bridge is being made, or nothing when one is.</param>
    /// <param name="ConceptId">For <see cref="BridgeRefusal.AlreadyOnMap"/>, the Concept explored by the Loose topic's name.</param>
    public record BridgeStart(ChannelReader<JourneyEvent>? Events, BridgeRefusal? Refused = null, int? ConceptId = null);

    /// <summary>
    /// Asks the model for a Bridge from an explored Concept to a Loose topic, checks it, and joins it to the map. Writing
    /// carries on, and is saved, after the reader leaves. With <paramref name="replacingId"/>, the Bridge that now ends on
    /// the Loose topic is removed only once the new one is saved, so that finding none loses nothing. An answer the map
    /// can't take is asked again, with why, until one fits or the try has spent its cap or asked its most. The first
    /// try then keeps what it found for one more try, which <paramref name="more"/> asks for: with more room to think,
    /// under a cap of its own, from where the first got to.
    /// </summary>
    /// <param name="fromId">The stone to start from. The model picks when left out.</param>
    /// <param name="reader">Who asks, named on the Bridge.</param>
    /// <param name="more">One more try, after the first reached its cap. Only the Person who asked the first may.</param>
    public async Task<BridgeStart> BridgeAsync(
        Guid journeyId, Guid personId, Guid looseId, BridgeReach reach, int? fromId, Guid? replacingId, string? reader,
        bool more = false)
    {
        string input;
        Concept? from;
        List<Concept> numbered;
        bool useWikipedia;
        HopChecks.Request? checks;
        Func<Concept, IReadOnlyList<Hop>, bool> fits;
        int costAt;
        LooseTopic loose;
        List<BridgeAttempt> attempts = [];
        var range = bridgeSettings.RangeOf(reach);
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            if (await LoadAsync(db, journeyId, personId, null, JourneyAccess.Edit) is not { } journey)
            {
                return new(null, BridgeRefusal.NotFound);
            }

            var ends = EndsOf(journey, personId, new(reach, looseId, fromId, null, null, replacingId));
            if (ends.Refused is { } refused)
            {
                return new(null, refused, ends.OnMap?.Id);
            }

            if (_bridging.ContainsKey(looseId))
            {
                return new(null, BridgeRefusal.Bridging);
            }

            (loose, from) = (ends.Loose!, ends.From);
            var going = ends.Going;
            useWikipedia = journey.UseWikipedia;
            checks = hopChecks is null ? null : await hopChecks.ForAsync(db, personId, journey);
            fits = (start, hops) => BridgePlans.Problem(journey, start, hops, loose, going.Select(c => c.Id).ToHashSet()) is null;
            numbered = BridgePlans.Numbered(journey, from, going);
            if (numbered.Count == 0)
            {
                return new(null, BridgeRefusal.FromInvalid);
            }

            if (more)
            {
                if (!_kept.TryGetValue(loose.Id, out var kept) || kept.JourneyId != journeyId || kept.PersonId != personId
                    || kept.Until <= clock.GetUtcNow())
                {
                    return new(null, BridgeRefusal.NoMoreTry);
                }

                attempts.AddRange(kept.Attempts);
            }

            // A new first try starts afresh, and one more try is used once. What ran out goes too.
            _kept.TryRemove(loose.Id, out _);
            foreach (var key in _kept.Where(k => k.Value.Until <= clock.GetUtcNow()).Select(k => k.Key).ToList())
            {
                _kept.TryRemove(key, out _);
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
        string looking = from is null
            ? $"Looking for a bridge to {loose.Name} from anywhere on the map"
            : $"Looking for a bridge from {from.Name} to {loose.Name}";
        events.Writer.TryWrite(new BridgeStepEvent(more ? $"{looking}, with more room to think" : looking));
        var plan = new BridgePlan(journeyId, personId, loose.Id, reach, from?.Id, replacingId, reader, input, numbered, range, more, null, null, useWikipedia, checks, fits);
        work.Run(() => PlanBridgeAsync(plan, attempts, costAt, events.Writer));
        return new(events.Reader);
    }

    /// <summary>
    /// Asks the model for a Bridge between two explored Concepts, by another way than the one the map shows (ADR 0020),
    /// checks it, and joins it to the map: its stones hang from <paramref name="fromId"/>, and its last Hop is a Cross-link
    /// to <paramref name="toId"/>. Otherwise as <see cref="BridgeAsync"/>: the same asks, cap, one more try and events.
    /// </summary>
    /// <param name="why">The reader's steer, already checked to fit <see cref="MapLimits.Why"/>.</param>
    /// <param name="replacingId">A Bridge between the same two, from the same start, to replace: Try another or Reach further.</param>
    public async Task<BridgeStart> BridgeBetweenAsync(
        Guid journeyId, Guid personId, int fromId, int toId, BridgeReach reach, string? why, Guid? replacingId, string? reader,
        bool more = false)
    {
        string input;
        Concept from;
        Concept to;
        List<Concept> numbered;
        bool useWikipedia;
        HopChecks.Request? checks;
        Func<Concept, IReadOnlyList<Hop>, bool> fits;
        List<BridgeAttempt> attempts = [];
        var range = BridgePlans.RangeBetween(bridgeSettings.RangeOf(reach));
        var key = PairKey(journeyId, fromId, toId);
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            if (await LoadAsync(db, journeyId, personId, null, JourneyAccess.Edit) is not { } journey)
            {
                return new(null, BridgeRefusal.NotFound);
            }

            var ends = EndsOf(journey, personId, new(reach, null, fromId, toId, why, replacingId));
            if (ends.Refused is { } refused)
            {
                return new(null, refused);
            }

            (from, to, why) = (ends.From!, ends.To!, ends.Why);
            var going = ends.Going;
            if (_bridging.ContainsKey(key))
            {
                return new(null, BridgeRefusal.Bridging);
            }

            if (more)
            {
                if (!_kept.TryGetValue(key, out var kept) || kept.JourneyId != journeyId || kept.PersonId != personId
                    || kept.Until <= clock.GetUtcNow())
                {
                    return new(null, BridgeRefusal.NoMoreTry);
                }

                attempts.AddRange(kept.Attempts);
            }

            _kept.TryRemove(key, out _);
            foreach (var old in _kept.Where(k => k.Value.Until <= clock.GetUtcNow()).Select(k => k.Key).ToList())
            {
                _kept.TryRemove(old, out _);
            }

            useWikipedia = journey.UseWikipedia;
            checks = hopChecks is null ? null : await hopChecks.ForAsync(db, personId, journey);
            fits = (origin, hops) => BridgePlans.ProblemBetween(journey, origin, to, hops, going.Select(c => c.Id).ToHashSet()) is null;
            numbered = BridgePlans.Numbered(journey, from, going, to);
            input = BridgePlans.InputBetween(journey, numbered, from, to, why, range, going);
            _bridging[key] = from.Id;
            _bridgingTo[key] = to.Id;
        }
        finally
        {
            changing.Release();
        }

        var events = Channel.CreateUnbounded<JourneyEvent>();
        string looking = $"Looking for another way from {from.Name} to {to.Name}";
        events.Writer.TryWrite(new BridgeStepEvent(more ? $"{looking}, with more room to think" : looking));
        var plan = new BridgePlan(
            journeyId, personId, key, reach, from.Id, replacingId, reader, input, numbered, range, more, (from, to), why, useWikipedia, checks, fits);
        work.Run(() => PlanBridgeAsync(plan, attempts, from.Id, events.Writer));
        return new(events.Reader);
    }

    /// <summary>What a Bridge would join on the map as it is now, or why there can be none.</summary>
    private BridgeEnds EndsOf(KnowledgeJourney journey, Guid personId, BridgeWish wish) =>
        wish.LooseTopicId is { } looseId ? EndsTo(journey, personId, looseId, wish) : EndsBetween(journey, personId, wish);

    private BridgeEnds EndsTo(KnowledgeJourney journey, Guid personId, Guid looseId, BridgeWish wish)
    {
        if (journey.LooseTopics.Find(l => l.Id == looseId) is not { } loose)
        {
            return new(BridgeRefusal.NotFound);
        }

        var (going, refused) = Replacing(journey, personId, loose, wish.ReplacingId);
        if (refused is not null)
        {
            return new(refused, loose);
        }

        if (journey.FindOnMap(loose.Name) is { } onMap && !going.Contains(onMap))
        {
            return new(BridgeRefusal.AlreadyOnMap, loose, OnMap: onMap);
        }

        var from = wish.FromId is { } id ? journey.Concepts.Find(c => c.Id == id) : null;
        return (wish.FromId is not null && from is not { ExploredAt: not null }) || (from is not null && going.Contains(from))
            ? new(BridgeRefusal.FromInvalid, loose)
            : new(null, loose, from) { Going = going };
    }

    private BridgeEnds EndsBetween(KnowledgeJourney journey, Guid personId, BridgeWish wish)
    {
        if (bridgeSettings.RangeOf(wish.Reach).Most < 2)
        {
            // Set to a single Hop at most, which would be no stone and only a Cross-link: its most is kept, not raised.
            return new(BridgeRefusal.ReachTooShort);
        }

        if (journey.Concepts.Find(c => c.Id == wish.FromId) is not { ExploredAt: not null } from)
        {
            return new(BridgeRefusal.FromInvalid);
        }

        if (journey.Concepts.Find(c => c.Id == wish.ToId) is not { ExploredAt: not null } to || to == from)
        {
            return new(BridgeRefusal.ToInvalid);
        }

        var (going, refused) = ReplacingBetween(journey, personId, from, to, wish.ReplacingId);
        return refused is not null ? new(refused)
            : going.Contains(from) ? new(BridgeRefusal.FromInvalid)
            : going.Contains(to) ? new(BridgeRefusal.ToInvalid)
            // Try another keeps the steer of the Bridge it replaces, unless it is given another.
            : new(null, null, from, to, wish.Why ?? journey.Bridges.Find(b => b.Id == wish.ReplacingId)?.Why) { Going = going };
    }

    /// <summary>
    /// What goes when a Bridge between the same two Concepts, from the same start, is replaced, or why it can't be.
    /// Nothing goes when none is replaced.
    /// </summary>
    private (HashSet<Concept> Going, BridgeRefusal? Refused) ReplacingBetween(
        KnowledgeJourney journey, Guid personId, Concept from, Concept to, Guid? replacingId)
    {
        if (replacingId is not { } id)
        {
            return ([], null);
        }

        if (journey.Bridges.Find(b => b.Id == id) is not { } replaced || replaced.From != from || replaced.To != to)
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

        var (going, busy) = journey.StonesOf(replaced) is [var first, ..] ? RemovalOf(journey, first) : ([], false);
        return busy ? ([], BridgeRefusal.Busy) : ([.. going], null);
    }

    /// <summary>
    /// Checks a Bridge between two Concepts again against the map as it is now, and saves it, removing the one it
    /// replaces in the same change. Says why when it can't, and whether asking the model again could mend it.
    /// </summary>
    private async Task<(BridgedEvent? Bridged, BridgePlans.Unfit? Unfit)> SaveBridgeBetweenAsync(BridgeOrder plan, IReadOnlyList<Hop> hops)
    {
        var (journeyId, personId, replacingId) = (plan.JourneyId, plan.PersonId, plan.ReplacingId);
        var (fromId, toId) = (plan.Ends!.Value.From.Id, plan.Ends.Value.To.Id);
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var journey = await LoadAsync(db, journeyId, personId, null, JourneyAccess.Edit);
            if (journey?.Concepts.Find(c => c.Id == fromId) is not { } from || journey.Concepts.Find(c => c.Id == toId) is not { } to)
            {
                return (null, new("One end of the bridge is gone from the map.", false));
            }

            if (from.Name != plan.Ends.Value.From.Name || to.Name != plan.Ends.Value.To.Name)
            {
                return (null, new("A bridge endpoint was renamed. Try again.", false));
            }

            var (going, refused) = ReplacingBetween(journey, personId, from, to, replacingId);
            if (refused is not null)
            {
                return (null, new("The bridge being replaced changed meanwhile, so it was kept.", false));
            }

            if (BridgePlans.ProblemBetween(journey, from, to, hops, going.Select(c => c.Id).ToHashSet()) is { } unfit)
            {
                return (null, unfit);
            }

            await using var transaction = await db.Database.BeginTransactionAsync();
            if (!await RecordAnswerAsync(db, plan.Ask))
            {
                return (null, AskEnded);
            }

            if (replacingId is not null)
            {
                await db.SaveChangesAsync();
                await RemoveBranchAsync(db, journeyId, going);
                db.ChangeTracker.Clear();
                journey = (await LoadAsync(db, journeyId, personId, null, JourneyAccess.Edit))!;
                from = journey.Concepts.Single(c => c.Id == fromId);
                to = journey.Concepts.Single(c => c.Id == toId);
            }

            var bridge = new Bridge(plan.Reach, DateTime.UtcNow)
            {
                From = from,
                To = to,
                Why = plan.Why,
                PersonId = personId,
                Reader = plan.Reader,
            };
            var (stones, closing) = journey.AddBridgeBetween(bridge, hops, DateTime.UtcNow);
            await KeepBridgeOfAsync(db, plan.Ask, bridge);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return (new BridgedEvent(bridge.Id, [.. stones.Select(View.Of)], replacingId, View.Of(closing))
            {
                ClosingWikipediaLinked = bridge.ClosingWikipediaLinked,
                ClosingEvidence = bridge.ClosingEvidence,
                Deleted = [.. going.Select(View.Id)],
                Returned = [.. going.Where(c => c.LooseTopicId is not null).Select(c => c.LooseTopicId!.Value)],
            }, null);
        }
        finally
        {
            changing.Release();
        }
    }

    /// <summary>A Bridge to save, whoever planned it.</summary>
    /// <param name="Key">The Loose topic's id, or for a Bridge between two Concepts, <see cref="PairKey"/>.</param>
    /// <param name="Ends">For a Bridge between two Concepts, where it starts and ends, as they were when it was planned.</param>
    /// <param name="Why">For a Bridge between two Concepts, the reader's steer.</param>
    /// <param name="Ask">The ask it answers, when an agent planned it.</param>
    private record BridgeOrder(
        Guid JourneyId, Guid PersonId, Guid Key, BridgeReach Reach, Guid? ReplacingId, string? Reader, (Concept From, Concept To)? Ends,
        string? Why, Ask? Ask = null);

    /// <summary>One try at a Bridge by the in-app model, as it was asked for.</summary>
    private sealed record BridgePlan(
        Guid JourneyId, Guid PersonId, Guid Key, BridgeReach Reach, int? FromId, Guid? ReplacingId, string? Reader,
        string Input, List<Concept> Numbered, (int Least, int Most) Range, bool More, (Concept From, Concept To)? Ends,
        string? Why, bool UseWikipedia, HopChecks.Request? Checks, Func<Concept, IReadOnlyList<Hop>, bool> Fits)
        : BridgeOrder(JourneyId, PersonId, Key, Reach, ReplacingId, Reader, Ends, Why);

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

        var (going, busy) = journey.StonesOf(replaced) is [var first, ..] ? RemovalOf(journey, first) : ([], false);
        return busy ? ([], BridgeRefusal.Busy) : ([.. going], null);
    }

    private async Task PlanBridgeAsync(BridgePlan plan, List<BridgeAttempt> attempts, int costAt, ChannelWriter<JourneyEvent> events)
    {
        JourneyEvent last = new FinishedEvent();
        var used = new ConcurrentQueue<ModelUsage>();
        var (cap, most, thinking) = plan.More
            ? (bridgeSettings.MoreCap, MoreAsks, bridgeSettings.MoreThinking)
            : (bridgeSettings.Cap, Asks, bridgeSettings.Thinking);
        try
        {
            using var limit = work.Within(TimeLimit);
            var asking = model.ForRequest(used.Enqueue);

            async Task<bool> MaySpendAsync()
            {
                decimal pending = spending?.CostOf(used) ?? 0;
                return !limit.IsCancellationRequested && pending < cap && (dailyCap is null || await dailyCap.ReachedAsync(plan.PersonId, limit.Token, pending) is null);
            }

            async Task<IReadOnlyList<Hop>?> RepairAsync(Concept origin, IReadOnlyList<Hop> hops, HopChecks.Request checks,
                List<HopRepair.Stretch> stretches, Dictionary<int, string[]> passages)
            {
                string startName = origin.Name;
                events.TryWrite(new BridgeStepEvent("Repairing unsupported Hops", Spent(used)));
                string input = HopRepair.Input(startName, hops, stretches, passages, plan.Range);
                string answer = await asking.GetJsonAsync(HopRepair.Rules, input, HopRepair.Schema, limit.Token);
                if (HopRepair.Read(answer, hops, stretches, plan.Range) is { } repair
                    && plan.Fits(origin, repair.Hops) && await MaySpendAsync())
                {
                    events.TryWrite(new BridgeStepEvent("Checking replacement Hops", Spent(used)));
                    if (plan.UseWikipedia && wikipedia is not null)
                    {
                        foreach (var (start, end) in HopRepair.FindStretches(repair.Hops.Count, repair.Changed.Contains))
                        {
                            string before = start == 0 ? startName : repair.Hops[start - 1].Name;
                            bool?[] links = await wikipedia.LinksAsync([before, .. repair.Hops[start..(end + 1)].Select(h => h.Name)], limit.Token);
                            for (int i = start; i <= end; i++)
                            {
                                repair.Hops[i] = repair.Hops[i] with { WikipediaLinked = links[i - start] };
                            }
                        }
                    }

                    var checkedHops = await hopChecks.AssessAsync(checks, startName, repair.Hops, asking,
                        used.Enqueue, MaySpendAsync, limit.Token, only: repair.Changed);
                    if (repair.Changed.All(i => checkedHops[i].Evidence?.Quote is not null))
                    {
                        return checkedHops;
                    }
                }

                return null;
            }

            bool triedRepair = false;
            int ask = 0;
            while (true)
            {
                ask++;
                var (rules, schema) = plan.Ends is null
                    ? (BridgePlans.Rules, BridgePlans.Schema)
                    : (BridgePlans.RulesBetween, BridgePlans.SchemaBetween);
                string json = await asking.GetJsonAsync(
                    rules, BridgePlans.Again(plan.Input, attempts, plan.More), schema, thinking, limit.Token);
                decimal spent = Spent(used);
                LooseTopic? named = null;
                if (plan.Ends is null)
                {
                    named = await LooseTopicAsync(plan.JourneyId, plan.PersonId, plan.Key)
                        ?? throw new LanguageModelException("The loose topic was taken out of the tray meanwhile.");
                }

                var from = plan.FromId is { } id ? plan.Numbered.Find(c => c.Id == id) : null;
                BridgePlans.Planned? planned = null;
                string? problem = null;
                try
                {
                    planned = plan.Ends is (var start, var end)
                        ? BridgePlans.ReadBetween(json, start, end, plan.Range)
                        : BridgePlans.Read(json, plan.Numbered, named!, from, plan.Range);
                }
                catch (LanguageModelException unread)
                {
                    problem = unread.Message;
                }

                if (planned?.From is { } startedAt)
                {
                    costAt = startedAt.Id;
                }

                if (planned?.NoBridge is { } reason)
                {
                    events.TryWrite(new NoBridgeEvent(reason));
                    break;
                }

                if (planned is not null)
                {
                    var hops = planned.Hops;
                    // Validate against the planning snapshot before spending on evidence. The save
                    // methods still validate against the current map after the external calls.
                    bool fits = plan.Fits(planned.From!, hops);
                    if (fits && plan.UseWikipedia && wikipedia is not null)
                    {
                        bool?[] links = await wikipedia.LinksAsync([planned.From!.Name, .. hops.Select(h => h.Name)], limit.Token);
                        hops = hops.Select((h, i) => h with { WikipediaLinked = links[i] }).ToList();
                    }

                    IReadOnlyList<Hop>? fallback = null;
                    if (fits && plan.Checks is { } checks && hopChecks is not null && await MaySpendAsync())
                    {
                        events.TryWrite(new BridgeStepEvent("Checking Hops against Sources", spent));
                        Dictionary<int, string[]> passages = [];
                        string startName = planned.From!.Name;
                        hops = await hopChecks.AssessAsync(checks, startName, hops, asking, used.Enqueue, MaySpendAsync, limit.Token, passages);
                        var stretches = HopRepair.Failed(hops, passages);
                        if (!triedRepair && stretches.Count > 0)
                        {
                            triedRepair = true;
                            if (await HopRepair.TryAsync(MaySpendAsync,
                                () => RepairAsync(planned.From, hops, checks, stretches, passages)) is { } repaired)
                            {
                                fallback = hops;
                                hops = repaired;
                            }
                        }

                        spent = Spent(used);
                    }

                    events.TryWrite(new BridgeStepEvent(
                        plan.Ends is (_, var to) ? $"Joining the bridge to {to.Name}" : $"Joining {named!.Name} to the map", spent));
                    var (bridged, unfit) = plan.Ends is null
                        ? await SaveBridgeAsync(plan, planned.From!, hops)
                        : await SaveBridgeBetweenAsync(plan, hops);
                    if (fallback is not null && unfit is { AskAgain: true })
                    {
                        (bridged, unfit) = plan.Ends is null
                            ? await SaveBridgeAsync(plan, planned.From!, fallback)
                            : await SaveBridgeBetweenAsync(plan, fallback);
                    }

                    if (bridged is not null || unfit is not { AskAgain: true })
                    {
                        events.TryWrite(bridged is null ? new FailedEvent(unfit!.Why) : bridged);
                        break;
                    }

                    problem = unfit.Why;
                }

                attempts.Add(new BridgeAttempt(BridgePlans.Kept(json), problem!));
                if (dailyCap is not null && await dailyCap.ReachedAsync(plan.PersonId, limit.Token, spending?.CostOf(used) ?? 0) is { } reached)
                {
                    last = new FailedEvent(reached.Message, reached.Code, ResetsAt: reached.ResetsAt);
                    break;
                }

                if (spent >= cap || ask >= most)
                {
                    if (plan.More)
                    {
                        events.TryWrite(new NoBridgeEvent(
                            $"Even with more room to think, the AI found no bridge the map could take. {Plainly(problem!)}"));
                    }
                    else
                    {
                        _kept[plan.Key] = new KeptTry(plan.JourneyId, plan.PersonId, [.. attempts], clock.GetUtcNow() + KeptFor);
                        events.TryWrite(new CapReachedEvent(spent, bridgeSettings.MoreCap));
                    }

                    break;
                }

                events.TryWrite(new BridgeStepEvent($"Asking again: {Plainly(problem!)}", spent));
            }
        }
        catch (Exception e)
        {
            last = Failed(e, RequestKind.Bridge);
        }
        finally
        {
            // Under the lock its registration took, so that a new request for the same two can't register between the two
            // removals and lose its end.
            await changing.WaitAsync();
            try
            {
                _bridging.TryRemove(plan.Key, out _);
                _bridgingTo.TryRemove(plan.Key, out _);
            }
            finally
            {
                changing.Release();
            }
        }
        await RecordAsync(plan.PersonId, plan.JourneyId, costAt, RequestKind.Bridge, used);
        events.TryWrite(last);
        events.Complete();
    }

    /// <summary>What these calls cost so far, by the prices set, to a hundredth of a cent.</summary>
    private decimal Spent(IEnumerable<ModelUsage> used) => spending is null ? 0 : Math.Round(spending.CostOf(used), 4);

    /// <summary>A problem with an answer, without the "Try again." that the reader would be told on its own.</summary>
    private static string Plainly(string problem) =>
        problem.EndsWith(" Try again.", StringComparison.Ordinal) ? problem[..^" Try again.".Length] : problem;

    private async Task<LooseTopic?> LooseTopicAsync(Guid journeyId, Guid personId, Guid looseId)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<LapillosDb>().Journeys
            .Allowing(personId, JourneyAccess.Edit).Where(j => j.Id == journeyId)
            .SelectMany(j => j.LooseTopics).AsNoTracking().SingleOrDefaultAsync(l => l.Id == looseId);
    }

    /// <summary>
    /// Checks the Bridge again against the map as it is now, and saves it, removing the one it replaces in the same
    /// change. Says why when it can't, and whether asking the model again could mend it.
    /// </summary>
    private async Task<(BridgedEvent? Bridged, BridgePlans.Unfit? Unfit)> SaveBridgeAsync(BridgeOrder plan, Concept start, IReadOnlyList<Hop> hops)
    {
        int fromId = start.Id;
        var (journeyId, personId, looseId, replacingId) = (plan.JourneyId, plan.PersonId, plan.Key, plan.ReplacingId);
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var journey = await LoadAsync(db, journeyId, personId, null, JourneyAccess.Edit);
            if (journey?.LooseTopics.Find(l => l.Id == looseId) is not { } loose
                || journey.Concepts.Find(c => c.Id == fromId) is not { } from)
            {
                return (null, new("The bridge's start or its loose topic is gone from the map.", false));
            }

            if (from.Name != start.Name)
            {
                return (null, new("The bridge’s starting Concept was renamed. Try again.", false));
            }

            var (going, refused) = Replacing(journey, personId, loose, replacingId);
            if (refused is not null)
            {
                return (null, new(refused == BridgeRefusal.Joined
                    ? $"{loose.Name} was joined to the map meanwhile."
                    : "The bridge being replaced changed meanwhile, so it was kept.", false));
            }

            if (BridgePlans.Problem(journey, from, hops, loose, going.Select(c => c.Id).ToHashSet()) is { } unfit)
            {
                return (null, unfit);
            }

            await using var transaction = await db.Database.BeginTransactionAsync();
            if (!await RecordAnswerAsync(db, plan.Ask))
            {
                return (null, AskEnded);
            }

            if (replacingId is not null)
            {
                await db.SaveChangesAsync();
                await RemoveBranchAsync(db, journeyId, going);
                db.ChangeTracker.Clear();
                journey = (await LoadAsync(db, journeyId, personId, null, JourneyAccess.Edit))!;
                loose = journey.LooseTopics.Single(l => l.Id == looseId);
                from = journey.Concepts.Single(c => c.Id == fromId);
            }

            var bridge = new Bridge(plan.Reach, DateTime.UtcNow) { From = from, PersonId = personId, Reader = plan.Reader };
            var stones = journey.AddBridge(bridge, hops, loose, DateTime.UtcNow);
            await KeepBridgeOfAsync(db, plan.Ask, bridge);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return (new BridgedEvent(bridge.Id, [.. stones.Select(View.Of)], replacingId)
            {
                Deleted = [.. going.Select(View.Id)],
                // The Loose topic the new Bridge ends on went back to the tray and straight out of it again.
                Returned = [.. going.Where(c => c.LooseTopicId is { } id && id != looseId).Select(c => c.LooseTopicId!.Value)],
            }, null);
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
    /// reader leaves, and a stone written stays written if a later one fails, or a Daily cap stops the rest. Stones
    /// already explored are skipped.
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
        work.Run(() => WriteStonesAsync(journeyId, personId, bridgeId, stones, reader, grant, events.Writer));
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
                // Each stone is a request of its own, so a Daily cap reached by the ones before it stops here.
                if (dailyCap is not null && await dailyCap.ReachedAsync(personId) is { } reached)
                {
                    last = new FailedEvent(reached.Message, reached.Code, ResetsAt: reached.ResetsAt);
                    break;
                }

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
            await work.PauseAsync(TimeSpan.FromMilliseconds(200));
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

            var (branch, busy) = journey.StonesOf(bridge) is [var first, ..] ? RemovalOf(journey, first) : ([], false);
            if (busy)
            {
                return new(BridgeRefusal.Busy);
            }

            List<int> ids = [.. branch.Select(c => c.Id)];
            List<Guid> returned = [.. branch.Where(c => c.LooseTopicId is not null).Select(c => c.LooseTopicId!.Value)];
            await using var transaction = await db.Database.BeginTransactionAsync();
            await RemoveBranchAsync(db, journeyId, branch);
            await transaction.CommitAsync();
            return new(null, ids, bridge.From.Id, returned);
        }
        finally
        {
            changing.Release();
        }
    }

    /// <summary>
    /// What goes when <paramref name="top"/> goes, as <see cref="KnowledgeJourney.RemovalOf"/> finds it, and whether it
    /// is busy: when any of it is being written or a Bridge is being made from or to it, when a Bridge whose stones are in
    /// it is being written, since its next stone may start at any moment, or when a stone of a Bridge that ends on it is
    /// being written: that Bridge is cemented as soon as its first stone is, and needs where it ends to the last.
    /// </summary>
    /// <returns>What goes, <paramref name="top"/> first.</returns>
    private (List<Concept> Going, bool Busy) RemovalOf(KnowledgeJourney journey, Concept top)
    {
        var index = new RemovalIndex(journey);
        var (going, endingIn) = KnowledgeJourney.RemovalOf(top, index);
        bool busy = going.Exists(c => _writing.ContainsKey(c.Id) || _bridging.Values.Contains(c.Id) || _bridgingTo.Values.Contains(c.Id)
                || (c.BridgeId is { } bridgeId && _bridgeWriting.ContainsKey(bridgeId)))
            || endingIn.Exists(b => _bridgeWriting.ContainsKey(b.Id) || index.Stones[b.Id].Any(s => _writing.ContainsKey(s.Id)));
        return (going, busy);
    }

    /// <summary>
    /// Deletes Concepts for good, in the transaction under way: they leave search, each Person's place among them moves
    /// to the nearest Concept above it that stays, by one update for each such Concept that someone is reading below, and their Sections, Cross-links, highlights and Visits go with them, by
    /// the database's cascading deletes. A Loose topic among them goes back to the tray, and a Bridge left with no stones
    /// goes. A Bridge between two Concepts whose closing Cross-link, from its last stone, went no longer ends on a Concept.
    /// </summary>
    private static async Task RemoveBranchAsync(LapillosDb db, Guid journeyId, IReadOnlyCollection<Concept> going)
    {
        var gone = going.ToHashSet();
        List<int> ids = [.. going.Select(c => c.Id)];
        await db.RemoveFromSearchAsync(ids);
        // Only the places someone is reading at move, each group by one update, however many Concepts go.
        var byId = going.ToDictionary(c => c.Id);
        var read = await db.Set<JourneyReading>()
            .Where(r => EF.Property<Guid>(r, "JourneyId") == journeyId && ids.Contains(r.ConceptId))
            .Select(r => r.ConceptId).Distinct().ToListAsync();
        foreach (var place in read.GroupBy(id =>
        {
            var at = byId[id];
            while (gone.Contains(at) && at.Parent is { } up)
            {
                at = up;
            }

            return at.Id;
        }))
        {
            List<int> here = [.. place];
            await db.Set<JourneyReading>()
                .Where(r => EF.Property<Guid>(r, "JourneyId") == journeyId && here.Contains(r.ConceptId))
                .ExecuteUpdateAsync(r => r.SetProperty(x => x.ConceptId, place.Key));
        }

        await db.Journeys.Where(j => j.Id == journeyId).ExecuteUpdateAsync(j => j.SetProperty(x => x.UpdatedAt, DateTime.UtcNow));
        await db.Set<Concept>().Where(c => ids.Contains(c.Id)).ExecuteDeleteAsync();
        await db.Set<Bridge>()
            .Where(b => EF.Property<Guid>(b, "JourneyId") == journeyId && !db.Set<Concept>().Any(c => c.BridgeId == b.Id))
            .ExecuteDeleteAsync();
        await db.Set<Bridge>()
            .Where(b => EF.Property<Guid>(b, "JourneyId") == journeyId && EF.Property<int?>(b, "ToId") != null
                && !db.Set<CrossLink>().Any(l => l.From.BridgeId == b.Id && l.To.Id == EF.Property<int?>(b, "ToId")
                    && !db.Set<Concept>().Any(c => c.Parent!.Id == l.From.Id && c.BridgeId == b.Id)))
            .ExecuteUpdateAsync(b => b.SetProperty(x => EF.Property<int?>(x, "ToId"), (int?)null)
                .SetProperty(x => x.ClosingWikipediaLinked, (bool?)null)
                .SetProperty(x => x.ClosingEvidence, (HopEvidence?)null));
    }
}
