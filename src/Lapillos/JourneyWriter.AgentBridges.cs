namespace Lapillos;

/// <summary>What an agent is told of a Bridge it is asked for, as the map is now.</summary>
/// <param name="Way">Between two Concepts, the way the map joins them now, which it must not go through. Each step is a sentence.</param>
/// <param name="Others">Between two Concepts, the stones of other Bridges between them, which it must not use either.</param>
/// <param name="Replaced">The stones of the Bridge it replaces.</param>
public record BridgeToBuild(
    BridgeEnds Ends, (int Least, int Most) Range, IReadOnlyList<string> Way, IReadOnlyList<string> Others, IReadOnlyList<string> Replaced);

/// <summary>Bridges a reader left to their own agent (ADR 0048). Nothing here asks the app's model for anything.</summary>
public partial class JourneyWriter
{
    /// <summary>Why nothing was saved: the ask had ended meanwhile, or was answered already.</summary>
    internal static readonly BridgePlans.Unfit AskEnded = new("The Ask has ended or been answered already.", false);

    /// <summary>What a Bridge would join, or why it can't be asked for now.</summary>
    public async Task<BridgeEnds> MayBridgeAsync(Guid journeyId, Guid personId, BridgeWish wish)
    {
        if (await FindAsync(journeyId, personId) is not { } journey)
        {
            return new(BridgeRefusal.NotFound);
        }

        var ends = EndsOf(journey, personId, wish);
        var key = wish.LooseTopicId ?? PairKey(journeyId, wish.FromId ?? 0, wish.ToId ?? 0);
        return ends.Refused is null && _bridging.ContainsKey(key) ? new(BridgeRefusal.Bridging) : ends;
    }

    /// <summary>What an agent that took an ask for a Bridge has to know to plan it.</summary>
    public BridgeToBuild BridgeFor(KnowledgeJourney journey, Guid personId, Ask ask)
    {
        var wish = WishOf(ask);
        var ends = EndsOf(journey, personId, wish);
        var range = RangeOf(wish);
        if (ends.Refused is not null)
        {
            return new(ends, range, [], [], []);
        }

        var (way, others) = ends is { From: { } from, To: { } to } ? BridgePlans.Taken(journey, from, to, ends.Going) : ([], []);
        var replaced = journey.Bridges.Find(b => b.Id == wish.ReplacingId) is { } bridge
            ? journey.StonesOf(bridge).Where(s => s.LooseTopicId is null).Select(s => s.Name).ToList() : [];
        return new(ends, range, way, others, replaced);
    }

    /// <summary>
    /// Joins the Bridge an agent planned for an ask to the map, whole, after the checks the in-app model's gets, and removes
    /// the one it replaces in the same change. Wikipedia's links are looked up where the journey uses Wikipedia. Hops aren't
    /// checked against Sources, as that asks the app's model.
    /// </summary>
    /// <param name="startId">Where it starts, when the ask leaves that open.</param>
    /// <returns>The Bridge, or why there is none and whether other Hops could mend it.</returns>
    public async Task<(BridgedEvent? Bridged, BridgePlans.Unfit? Unfit)> AddBridgeByAgentAsync(
        Guid personId, string? reader, Ask ask, int? startId, IReadOnlyList<HopPart> parts, CancellationToken ct)
    {
        if (await FindAsync(ask.JourneyId, personId) is not { } journey)
        {
            return (null, new(WhyNot(new(BridgeRefusal.NotFound)), false));
        }

        var wish = WishOf(ask);
        var ends = EndsOf(journey, personId, wish);
        if (ends.Refused is not null)
        {
            return (null, new(WhyNot(ends), false));
        }

        if ((ends.From ?? journey.Concepts.Find(c => c.Id == startId)) is not { ExploredAt: not null } from || ends.Going.Contains(from))
        {
            return (null, new("Give from: the id of the explored Concept the Bridge starts at, and not one on a Bridge being replaced.", true));
        }

        IReadOnlyList<Hop> hops;
        try
        {
            hops = (ends.To is { } end
                ? BridgePlans.FitBetween(from, end, parts, RangeOf(wish))
                : BridgePlans.Fit(from, parts, [], ends.Loose!, RangeOf(wish))).Hops;
        }
        catch (LanguageModelException e)
        {
            return (null, new(e.Message, true));
        }

        // Looked at before Wikipedia is asked, and again as it is saved.
        var going = ends.Going.Select(c => c.Id).ToHashSet();
        if ((ends.To is { } to
            ? BridgePlans.ProblemBetween(journey, from, to, hops, going)
            : BridgePlans.Problem(journey, from, hops, ends.Loose!, going)) is { } unfit)
        {
            return (null, unfit);
        }

        if (journey.UseWikipedia && wikipedia is not null)
        {
            bool?[] links = await wikipedia.LinksAsync([from.Name, .. hops.Select(h => h.Name)], ct);
            hops = [.. hops.Select((h, i) => h with { WikipediaLinked = links[i] })];
        }

        var order = new BridgeOrder(
            journey.Id, personId, wish.LooseTopicId ?? Guid.Empty, wish.Reach, wish.ReplacingId, reader,
            ends.To is { } last ? (from, last) : null, ends.Why, ask);
        return ends.To is null ? await SaveBridgeAsync(order, from, hops) : await SaveBridgeBetweenAsync(order, hops);
    }

    /// <summary>Why an ask's Bridge can't be built any more, for the reader and the agent.</summary>
    public static string WhyNot(BridgeEnds ends) => ends.Refused switch
    {
        BridgeRefusal.AlreadyOnMap => $"{ends.Loose?.Name} is explored on the map now, so it needs no bridge.",
        BridgeRefusal.Joined => $"{ends.Loose?.Name} was joined to the map meanwhile.",
        BridgeRefusal.FromInvalid => "The topic the bridge starts from is gone, or no longer explored.",
        BridgeRefusal.ToInvalid => "The topic the bridge ends on is gone, or no longer explored.",
        BridgeRefusal.Cemented => "The bridge to replace is part of the map now, so it was kept.",
        BridgeRefusal.NotYours or BridgeRefusal.Busy => "The bridge to replace changed meanwhile, so it was kept.",
        BridgeRefusal.ReachTooShort => "This reach is too short for a bridge between two topics.",
        _ => "The topic, or the bridge to replace, is gone from the journey.",
    };

    private (int Least, int Most) RangeOf(BridgeWish wish) =>
        wish.LooseTopicId is null ? BridgePlans.RangeBetween(bridgeSettings.RangeOf(wish.Reach)) : bridgeSettings.RangeOf(wish.Reach);

    /// <summary>The Bridge an ask is for. A Concept merged since is the one it was merged into.</summary>
    private BridgeWish WishOf(Ask ask)
    {
        var ends = ask.ConceptIds.ConvertAll(id => MergedInto(id) ?? id);
        return new(ask.Reach ?? BridgeReach.Middling, ask.LooseTopicId, ends.Count > 0 ? ends[0] : null, ends.Count > 1 ? ends[1] : null,
            ask.Words, ask.ReplacingId);
    }
}
