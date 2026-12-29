namespace Lapillos;

/// <summary>One Concept the reader approved, by its id on the map and its name, which finds it again once it was merged.</summary>
public sealed record PlanStone(int Id, string Name);

/// <summary>A Concept that couldn't be written, and why, in words for the reader.</summary>
public sealed record PlanFailure(int Id, string Message);

/// <summary>A Cross-link waiting until the Concept it joins from has been written.</summary>
public sealed record PlanLink(int FromId, string To, string Label);

/// <summary>
/// A Concept proposed after the whole map was written, for a relationship that needs an explanation of its own: it would
/// hang from <paramref name="Parent"/> and be joined by a Cross-link to <paramref name="Other"/>.
/// </summary>
public sealed record PlanProposal(string Name, string Parent, string Why, string Other, string Label);

/// <summary>What was agreed when the plan was approved, and what became of it since.</summary>
/// <param name="Inventory">The coverage agreed, in order for a Sequence.</param>
/// <param name="Stones">The Concepts to write, the start first, each after its parent.</param>
/// <param name="StopAt">Writing pauses once the journey has cost its owner this many dollars. Empty for no threshold.</param>
/// <param name="Failures">What couldn't be written at the last try.</param>
/// <param name="Links">Cross-links that wait for a Concept to be written.</param>
/// <param name="Proposals">Concepts the reader may still add.</param>
/// <param name="LinkedAt">When the whole map's relationships were last looked for. Empty until every Concept was tried.</param>
public sealed record PlanState(
    string Approach, string Grouping, string Reference, string[] Inventory, PlanStone[] Stones,
    int MaxConcepts, int MaxDepth, int MaxWidth, int MaxCrossLinks, bool Detailed, decimal? StopAt,
    PlanFailure[] Failures, PlanLink[] Links, PlanProposal[] Proposals, DateTime? LinkedAt = null);

/// <summary>
/// The plan a journey is being written from, kept until its owner is done with it, so that writing can go on from any
/// browser after an interruption. Kept in the database only.
/// </summary>
public sealed class JourneyPlan(Guid journeyId, PlanState state)
{
    public Guid JourneyId { get; private set; } = journeyId;
    /// <summary>Replaced whole on each change.</summary>
    public PlanState State { get; set; } = state;
    /// <summary>When everything agreed was written and checked. Empty while something remains.</summary>
    public DateTime? FinishedAt { get; set; }
}

public enum StoneState { Pending, Writing, Failed, Written, Gone }

/// <param name="Without">The Sources that didn't answer when its text was written, and why. It counts as written all the same.</param>
public sealed record PlanStoneView(string? Id, string Name, StoneState State, string? Problem = null, SectionSource[]? Without = null);

/// <summary>A step of a Sequence that nothing on the map shows, or that is joined the wrong way round.</summary>
public sealed record PlanGap(string From, string To);

/// <param name="Missing">What of the agreed coverage has no finished Section on the map.</param>
/// <param name="Linked">Whether the whole map's relationships have been looked for.</param>
/// <param name="Spent">What the journey has cost its owner in dollars. Empty when a Model Call has no price.</param>
/// <param name="Stopped">Why writing stopped just now, if it did.</param>
public sealed record PlanProgress(
    string JourneyId, string Name, PlanStoneView[] Concepts, string[] Missing, PlanGap[] Gaps, PlanProposal[] Proposals,
    int CrossLinks, int MaxCrossLinks, bool Linked, bool Finished, bool Detailed, decimal? StopAt, decimal? Spent,
    string? Stopped = null, bool Busy = false);

public static class PlanProgressRules
{
    /// <summary>The Concept a planned one is now: itself, or the one it was merged into or led to.</summary>
    public static Concept? Find(this KnowledgeJourney journey, PlanStone stone) =>
        journey.Concepts.Find(c => c.Id == stone.Id) switch
        {
            { ExploredAt: null } waiting => journey.FindOnMap(stone.Name) ?? waiting,
            { } found => found,
            null => journey.FindOnMap(stone.Name),
        };

    public static StoneState StateOf(this KnowledgeJourney journey, PlanState plan, PlanStone stone) =>
        journey.Find(stone) switch
        {
            null => StoneState.Gone,
            { IsWriting: true } => StoneState.Writing,
            // Its line on the map is part of what was agreed, and is written after its text.
            { ExploredAt: not null, Summary.Length: > 0 } => StoneState.Written,
            _ => plan.Failures.Any(f => f.Id == stone.Id) ? StoneState.Failed : StoneState.Pending,
        };

    /// <summary>The Sources a Concept's text should have been written from, but that didn't answer.</summary>
    public static SectionSource[] Without(this Concept concept) =>
        [.. concept.Sections.SelectMany(s => s.Sources)
            .Where(s => s.Use is SourceUse.Unreachable or SourceUse.TooSlow or SourceUse.Limited).DistinctBy(s => s.SourceId)];

    /// <summary>What was agreed and has no finished text, by the map as it is, not by what was meant to be written.</summary>
    public static string[] Missing(this KnowledgeJourney journey, PlanState plan) =>
        [.. plan.Inventory.Where(name => journey.Agreed(plan, name) is not { ExploredAt: not null })];

    /// <summary>The Concept an agreed name stands for now, even if it was renamed since.</summary>
    public static Concept? Agreed(this KnowledgeJourney journey, PlanState plan, string name) =>
        plan.Stones.FirstOrDefault(s => Concept.KeyOf(s.Name) == Concept.KeyOf(name)) is { } stone
            ? journey.Find(stone) : journey.FindOnMap(name);

    /// <summary>
    /// The steps of a Sequence the map doesn't show: each needs a Cross-link from the earlier to the later, or a Connection
    /// between them, whichever grew from the other, as two joined by one can't have a Cross-link too. None for another
    /// approach.
    /// </summary>
    public static PlanGap[] Gaps(this KnowledgeJourney journey, PlanState plan) =>
        plan.Approach != "Sequence" ? [] : [.. plan.Inventory.Zip(plan.Inventory.Skip(1), (from, to) => new PlanGap(from, to))
            .Where(step => journey.Agreed(plan, step.From) is not { ExploredAt: not null } from
                || journey.Agreed(plan, step.To) is not { ExploredAt: not null } to
                || (to.Parent != from && from.Parent != to && !journey.CrossLinks.Exists(l => l.From == from && l.To == to)))];

    public static bool IsFinished(this KnowledgeJourney journey, PlanState plan) =>
        plan is { LinkedAt: not null, Links.Length: 0 } && journey.Missing(plan).Length == 0 && journey.Gaps(plan).Length == 0
        // One taken off the map since is missing if it was agreed coverage, and only a grouping otherwise.
        && plan.Stones.All(s => journey.StateOf(plan, s) is StoneState.Written or StoneState.Gone);

    /// <summary>Whether a Cross-link that waited for its Concept can be settled: that was explored, or is gone.</summary>
    public static bool HasSettled(this KnowledgeJourney journey, PlanState plan, PlanLink link) =>
        plan.Stones.FirstOrDefault(s => s.Id == link.FromId) is not { } stone || journey.Find(stone) is not { ExploredAt: null };

    /// <summary>
    /// Draws the Cross-links that waited for a Concept, however that came to be explored. Its place within the limit was
    /// checked when the reader accepted it, so it is drawn even if others were added by hand since.
    /// </summary>
    public static void JoinWaiting(this KnowledgeJourney journey, JourneyPlan plan, DateTime now)
    {
        foreach (var link in plan.State.Links.Where(l => journey.HasSettled(plan.State, l)))
        {
            var stone = plan.State.Stones.FirstOrDefault(s => s.Id == link.FromId);
            journey.LinkPlanned(stone is null ? null : journey.Find(stone)?.Name, link.Label, link.To, now);
            plan.State = plan.State with { Links = [.. plan.State.Links.Where(l => l != link)] };
        }
    }
}
