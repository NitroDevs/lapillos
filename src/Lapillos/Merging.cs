namespace Lapillos;

/// <summary>Why one Concept can't be merged into another.</summary>
public enum MergeRefusal
{
    /// <summary>No such Concepts in a journey this Person owns.</summary>
    NotFound,
    /// <summary>A Concept can't be merged into itself.</summary>
    Same,
    /// <summary>Neither is explored, so there is nothing to bring together.</summary>
    NothingWritten,
    /// <summary>The one to keep would become explored, and another explored Concept has its name.</summary>
    NameTaken,
    /// <summary>
    /// The one that would go is a stone of a <see cref="Bridge"/>, or the one to keep is and would have to leave its place
    /// on it, so the Bridge would be cut.
    /// </summary>
    OnBridge,
    /// <summary>A Bridge that isn't cemented yet joins the two, and would lead from a Concept to itself.</summary>
    BridgeBetween,
    /// <summary>
    /// The one to keep would leave its place for the other's, and with it the item of a Source that a Concept between the
    /// two is tied to, which it is written from.
    /// </summary>
    LeavesItem,
    /// <summary>One of them, or a Bridge from or to one of them, is being written.</summary>
    Busy,
    /// <summary>Together they have more Sections than a Concept may.</summary>
    TooManySections,
    /// <summary>The heading that names the one that would go would make its first Section longer than a file may hold.</summary>
    TooLong,
    /// <summary>Together they have more Linked pages than a Concept may.</summary>
    TooManyPages,
    /// <summary>The kept one would have more names of Concepts merged into it than it may remember.</summary>
    TooManyNames,
}

/// <summary>What merging changed on the map.</summary>
/// <param name="Folded">
/// Each Concept that goes, and the one that takes what is kept at it: the merged Concept first, then each Related Topic
/// that would have offered the same place twice.
/// </param>
/// <param name="Joined">The explored Concepts the kept one is joined to now and wasn't before.</param>
public sealed record Merged(IReadOnlyList<(Concept Gone, Concept Into)> Folded, IReadOnlyList<Concept> Joined);

/// <summary>What text written for a Concept that another was merged into keeps in mind.</summary>
/// <param name="Links">How it is joined to the Concepts that merging brought it.</param>
/// <param name="Names">Its other names, the merged Concept's among them.</param>
/// <param name="Told">The public Sections it is given, by id. What is written is public only while they all are.</param>
public sealed record MergeContext(IReadOnlyList<ConceptLink> Links, IReadOnlyList<string> Names, IReadOnlyList<int>? Told = null);

/// <summary>One link of a Concept, which reads as a sentence: from, label, to.</summary>
/// <param name="Other">The Concept at its other end.</param>
/// <param name="About">What that Concept is, in one line, where it has one.</param>
public sealed record ConceptLink(string From, string Label, string To, string Other, string About);

public partial class KnowledgeJourney
{
    private const string AlsoLeadsTo = "also leads to";

    /// <summary>How many links a Section is told of at most, so that a much linked Concept doesn't fill the prompt.</summary>
    private const int MostLinks = 12;

    /// <summary>Why the map can't take this merge, or nothing.</summary>
    public MergeRefusal? WhyNotMerge(Concept kept, Concept merged)
    {
        if (kept == merged)
        {
            return MergeRefusal.Same;
        }

        if (kept.ExploredAt is null && merged.ExploredAt is null)
        {
            return MergeRefusal.NothingWritten;
        }

        if (kept.ExploredAt is null && FindOnMap(kept.Name) is { } taken && taken != kept && taken != merged)
        {
            return MergeRefusal.NameTaken;
        }

        if (MergedNamesOf(kept, merged).Count > MapLimits.MergedNames)
        {
            return MergeRefusal.TooManyNames;
        }

        if (merged.BridgeId is not null || merged.LooseTopicId is not null || (kept.BridgeId is not null && IsAbove(merged, kept)))
        {
            return MergeRefusal.OnBridge;
        }

        // Two Bridges would close between the same two, one each way, which no file can hold.
        if (Bridges.Exists(b => b.To == merged && ClosingLinkOf(b) is { From: var last }
            && Bridges.Exists(other => other.To == last && ClosingLinkOf(other)?.From == kept)))
        {
            return MergeRefusal.OnBridge;
        }

        if (LeavesItem(kept, merged))
        {
            return MergeRefusal.LeavesItem;
        }

        return Bridges.Exists(b => ((b.From == kept && b.To == merged) || (b.From == merged && b.To == kept)) && !IsCemented(b))
            ? MergeRefusal.BridgeBetween
            : null;
    }

    /// <summary>
    /// Brings two Concepts together on the map, once <see cref="WhyNotMerge"/> finds nothing against it. The kept one stays
    /// where it is, unless it grew from the other, whose place it then takes, the Start's included. What grew from the
    /// other grows from it, the other's Cross-links and Bridges are its own, and where the other hung from is joined to it
    /// by a Cross-link. A link that would say twice that two Concepts are joined, or join the kept one to itself, goes.
    /// </summary>
    /// <remarks>
    /// The Concepts that go are left in <see cref="Concepts"/> with nothing on the map leading to them, for the caller to
    /// delete once it has moved what the database keeps at them: their text, pages, Assets, Visits and Chats.
    /// </remarks>
    public Merged Merge(Concept kept, Concept merged, DateTime now)
    {
        var before = NeighboursOnMap(kept).ToHashSet();
        List<(Concept Gone, Concept Into)> folded = [(merged, kept)];
        var (keptFrom, mergedFrom) = (kept.Parent, merged.Parent);
        bool takesPlace = IsAbove(merged, kept);
        var scope = ScopeOf(kept);
        var moving = ChildrenOf(merged).Where(c => c != kept).ToList();
        if (takesPlace)
        {
            TakePlaceOf(merged, kept);
        }

        foreach (var child in moving)
        {
            child.Parent = kept;
            child.WikipediaLinked = null;
            child.HopEvidence = null;
        }

        // One branch has one side and one colour. What hangs from the Start is a branch of its own, and stays as it was.
        if (kept.Parent is not null)
        {
            foreach (var c in BranchOf(kept).Where(c => c != merged))
            {
                (c.Side, c.Tone) = (kept.Side, kept.Tone);
            }
        }

        kept.ExploredAt = Earlier(kept.ExploredAt, merged.ExploredAt);
        kept.OpenedAt = Earlier(kept.OpenedAt, merged.OpenedAt);
        kept.Summary = kept.Summary.Length > 0 ? kept.Summary : merged.Summary;
        // Its own Anchor is what it and what grows from it are written from. One that had another's scope keeps that.
        if (kept.Anchor is null && (scope is null || scope == merged.Anchor))
        {
            (kept.AnchorSourceId, kept.AnchorKey) = (merged.AnchorSourceId, merged.AnchorKey);
        }

        TakeNamesOf(merged, kept);
        MoveLinks(merged, kept);
        // Its place on the map is one of the two, so the way to the other is a Cross-link now.
        if ((takesPlace ? keptFrom : mergedFrom) is { } from && from != merged)
        {
            Link(from, AlsoLeadsTo, kept, now);
        }

        MoveBridges(merged, kept);
        folded.AddRange(FoldTopics(kept, merged));
        UpdatedAt = now;

        var gone = folded.Select(f => f.Gone).ToHashSet();
        return new(folded, [.. NeighboursOnMap(kept).Where(c => c.ExploredAt is not null && !before.Contains(c) && !gone.Contains(c))]);
    }

    /// <summary>
    /// How a Concept is joined to these explored Concepts, by a Connection or a Cross-link, in the order given. One it isn't
    /// joined to is left out.
    /// </summary>
    public IReadOnlyList<ConceptLink> LinksTo(Concept concept, IEnumerable<int> ids) =>
        [.. ids.Distinct().Select(id => Concepts.Find(c => c.Id == id)).OfType<Concept>()
            .Where(c => c.ExploredAt is not null).Select(c => LinkTo(concept, c)).OfType<ConceptLink>().Take(MostLinks)];

    private ConceptLink? LinkTo(Concept concept, Concept other)
    {
        string about = other.Summary.Length > 0 ? other.Summary : other.Why;
        return other.Parent == concept ? new(concept.Name, other.HopLabel ?? "leads to", other.Name, other.Name, about)
            : concept.Parent == other ? new(other.Name, concept.HopLabel ?? "leads to", concept.Name, other.Name, about)
            : CrossLinks.Find(l => (l.From == concept && l.To == other) || (l.From == other && l.To == concept)) is { } link
                ? new(link.From.Name, link.Label, link.To.Name, other.Name, about)
                : null;
    }

    /// <summary>
    /// Whether the kept Concept would no longer be written from the item it is written from now. In the other's place it has
    /// the item the other has, or what is above that, but not one that a Concept between the two is tied to. Tying the kept
    /// one to that item would say it is that item, which it isn't.
    /// </summary>
    private static bool LeavesItem(Concept kept, Concept merged) =>
        kept.Anchor is null && IsAbove(merged, kept) && ScopeOf(kept) is { } scope && scope != merged.Anchor
        && (merged.Parent is null || scope != ScopeOf(merged.Parent));

    private static bool IsAbove(Concept top, Concept concept)
    {
        for (var c = concept.Parent; c is not null; c = c.Parent)
        {
            if (c == top)
            {
                return true;
            }
        }

        return false;
    }

    private IEnumerable<Concept> NeighboursOnMap(Concept concept) =>
        CrossLinks.Where(l => l.From == concept || l.To == concept).Select(l => l.From == concept ? l.To : l.From)
            .Concat(ChildrenOf(concept)).Concat(concept.Parent is { } parent ? [parent] : []).Distinct();

    private static DateTime? Earlier(DateTime? a, DateTime? b) => a is null ? b : b is null || a < b ? a : b;

    private static void TakePlaceOf(Concept merged, Concept kept)
    {
        kept.Parent = merged.Parent;
        kept.WikipediaLinked = null;
        kept.HopEvidence = null;
        if (merged.Parent is null)
        {
            // The journey starts from it now, and was started by whoever started it.
            (kept.Origin, kept.Side, kept.Tone) = (ConceptOrigin.Start, merged.Side, merged.Tone);
            (kept.Reader, kept.ReaderId) = (merged.Reader, merged.ReaderId);
        }
    }

    /// <summary>
    /// The merged Concept's name is another name of the kept one, so that search still finds it by either, and is
    /// remembered as merged, so that a topic by that name leads to the kept one.
    /// </summary>
    private void TakeNamesOf(Concept merged, Concept kept)
    {
        var remembered = MergedNamesOf(kept, merged);
        List<string> others = [.. NamesWithout(kept, [merged.Name, .. kept.OtherNames, .. merged.OtherNames], MapLimits.Name).Take(MapLimits.OtherNames)];
        kept.MergedNames.Clear();
        kept.MergedNames.AddRange(remembered);
        kept.OtherNames.Clear();
        kept.OtherNames.AddRange(others);
    }

    /// <summary>
    /// The names the kept Concept remembers as merged into it once the other is. One that already means a third Concept,
    /// as when a suggestion by an explored Concept's name is merged elsewhere, stays that one's.
    /// </summary>
    private List<string> MergedNamesOf(Concept kept, Concept merged)
    {
        var taken = Concepts.Where(c => c != kept && c != merged && c.HoldsNames).SelectMany(c => c.Keys).ToHashSet();
        // A Start's name may be longer than a topic's.
        return [.. NamesWithout(kept, [merged.Name, .. kept.MergedNames, .. merged.MergedNames], MapLimits.StartName)
            .Where(n => !taken.Contains(Concept.KeyOf(n)))];
    }

    private static IEnumerable<string> NamesWithout(Concept kept, IEnumerable<string> names, int longest) =>
        names.Where(n => MapLimits.Fits(n, longest) && Concept.KeyOf(n) != kept.NameKey).DistinctBy(Concept.KeyOf);

    private void MoveLinks(Concept gone, Concept into)
    {
        // The last Hop of a Bridge is worth more than another link between the same two, and is kept beside one, as the Bridge
        // would have no end without it.
        var closing = Bridges.Select(ClosingLinkOf).OfType<CrossLink>().ToHashSet();
        foreach (var link in CrossLinks.Where(l => l.From == gone || l.To == gone).ToList())
        {
            var other = link.From == gone ? link.To : link.From;
            bool Joins(CrossLink l) => (l.From == into && l.To == other) || (l.From == other && l.To == into);
            if (closing.Contains(link))
            {
                CrossLinks.RemoveAll(l => Joins(l) && !closing.Contains(l));
            }

            if (other == into || (!closing.Contains(link) && CrossLinks.Exists(Joins)))
            {
                CrossLinks.Remove(link);
            }
            else if (link.From == gone)
            {
                link.From = into;
            }
            else
            {
                link.To = into;
            }
        }

        // A Connection says already that two are joined.
        CrossLinks.RemoveAll(l => !closing.Contains(l) && (l.From == into || l.To == into) && IsConnection(l));
    }

    private static bool IsConnection(CrossLink link) => link.From.Parent == link.To || link.To.Parent == link.From;

    private void MoveBridges(Concept merged, Concept kept)
    {
        foreach (var bridge in Bridges)
        {
            bridge.From = bridge.From == merged ? kept : bridge.From;
            if (bridge.To == merged)
            {
                bridge.To = kept;
                bridge.ClosingWikipediaLinked = null;
                bridge.ClosingEvidence = null;
            }
        }

        // One that would end where it starts, on one of its own stones, or by no Cross-link any more, has no end now.
        foreach (var bridge in Bridges.Where(b => b.To is not null))
        {
            var closing = ClosingLinkOf(bridge);
            if (closing is null || (bridge.To == kept && (bridge.From == kept || kept.BridgeId == bridge.Id)))
            {
                bridge.To = null;
                bridge.ClosingWikipediaLinked = null;
                bridge.ClosingEvidence = null;
                if (closing is { From.ExploredAt: null } || (closing is not null && IsConnection(closing)))
                {
                    CrossLinks.Remove(closing);
                }
            }
        }
    }

    /// <summary>
    /// Folds Related Topics nothing has grown from: one named for either of the merged Concepts into the kept one, and one
    /// that both offered into the first of the two.
    /// </summary>
    private List<(Concept Gone, Concept Into)> FoldTopics(Concept kept, Concept merged)
    {
        List<(Concept, Concept)> folded = [];
        var offered = ChildrenOf(kept).Where(c => c != merged).OrderBy(c => c.ExploredAt is null).ToList();
        var first = new Dictionary<string, Concept>(StringComparer.Ordinal) { [kept.NameKey] = kept };
        // The other's name may be a third Concept's, which a topic by it then leads to.
        if (!Concepts.Exists(c => c != kept && c != merged && c.HoldsNames && c.Keys.Contains(merged.NameKey)))
        {
            first[merged.NameKey] = kept;
        }

        foreach (var topic in offered)
        {
            if (first.TryAdd(topic.NameKey, topic))
            {
                continue;
            }

            if (topic.Status == ExplorationStatus.Unexplored && topic.BridgeId is null && topic.LooseTopicId is null
                && topic.MergedNames.Count == 0
                && !ChildrenOf(topic).Any())
            {
                var into = first[topic.NameKey];
                MoveLinks(topic, into);
                folded.Add((topic, into));
            }
        }

        return folded;
    }

    /// <summary>
    /// Concepts with each after the one it grew from, and otherwise in the order given. They are added in that order, but
    /// merging can hang a Concept from one added after it.
    /// </summary>
    public static List<Concept> ParentsFirst(IReadOnlyCollection<Concept> concepts)
    {
        var given = concepts.ToHashSet();
        var placed = new HashSet<Concept>();
        List<Concept> ordered = [];
        var above = new Stack<Concept>();
        foreach (var concept in concepts)
        {
            for (var c = concept; c is not null && given.Contains(c) && !placed.Contains(c); c = c.Parent)
            {
                above.Push(c);
            }

            while (above.TryPop(out var next))
            {
                placed.Add(next);
                ordered.Add(next);
            }
        }

        return ordered;
    }
}
