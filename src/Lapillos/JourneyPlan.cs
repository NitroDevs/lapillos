using System.Text.Json.Serialization;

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
/// <param name="Dating">What was read for the Timeline's dates. Empty when the reader never wanted any, as in a plan kept before.</param>
public sealed record PlanState(
    string Approach, string Grouping, string Reference, string[] Inventory, PlanStone[] Stones,
    int MaxConcepts, int MaxDepth, int MaxWidth, int MaxCrossLinks, bool Detailed, decimal? StopAt,
    PlanFailure[] Failures, PlanLink[] Links, PlanProposal[] Proposals, DateTime? LinkedAt = null,
    DatingRecord? Dating = null)
{
    /// <summary>
    /// For a journey explored topic by topic, which had no plan: nothing to write, and its relationships as looked for
    /// already, so that no Cross-links are drawn.
    /// </summary>
    public static PlanState OnlyForDates(DateTime now) =>
        new("", "", "", [], [], 0, 0, 0, 0, false, null, [], [], [], LinkedAt: now, Dating: DatingRecord.Unwanted);

    /// <summary>Whether nobody ever planned the journey, and only what was read for its dates is kept.</summary>
    [JsonIgnore]
    public bool IsOnlyForDates => Stones.Length == 0;

    /// <summary>The plan without the press of Find dates that may be underway, which isn't part of it.</summary>
    [JsonIgnore]
    public PlanState Alone => Dating is { Run: not null } record ? this with { Dating = record with { Run = null } } : this;
}

/// <summary>
/// The plan a journey is being written from, kept until its owner is done with it, so that writing can go on from any
/// browser after an interruption. Kept in the database only. A journey that had none has one <see cref="PlanState.OnlyForDates"/>
/// once its owner pressed Find dates.
/// </summary>
public sealed class JourneyPlan(Guid journeyId, PlanState state)
{
    public Guid JourneyId { get; private set; } = journeyId;
    /// <summary>Replaced whole on each change.</summary>
    public PlanState State { get; set; } = state;
    /// <summary>
    /// When everything agreed was written and checked, and dated if that was wanted. Empty while something remains, of it or of
    /// a press of Find dates.
    /// </summary>
    public DateTime? FinishedAt { get; set; }

    /// <summary>Whether the plan itself has nothing left to do, also while a press of Find dates keeps it open.</summary>
    public bool IsDone => FinishedAt is not null || State.Dating is { Run.PlanIsDone: true };
}

public enum StoneState { Pending, Writing, Failed, Written, Gone }

/// <param name="Without">The Sources that didn't answer when its text was written, and why. It counts as written all the same.</param>
public sealed record PlanStoneView(string? Id, string Name, StoneState State, string? Problem = null, SectionSource[]? Without = null);

/// <summary>A step of a Sequence that nothing on the map shows, or that is joined the wrong way round.</summary>
public sealed record PlanGap(string From, string To);

/// <summary>A Concept that couldn't be read for dates, and why.</summary>
public sealed record PlanUndated(string Id, string Name, string Problem);

/// <summary>How far finding dates for the Timeline has come.</summary>
/// <param name="On">Whether they are wanted. Turned off, what is left to read doesn't keep the plan open.</param>
/// <param name="Tried">How many of the plan's Concepts have been looked through for dates, or had some already.</param>
/// <param name="Total">How many of them are on the map.</param>
/// <param name="Failed">Those that couldn't be read at the last try, until they are tried again.</param>
/// <param name="WithoutDates">How many were read and have no dates.</param>
/// <param name="ErasProblem">Why Eras couldn't be looked for, until that is tried again.</param>
/// <param name="Events">How many Events the journey has, whoever gave them.</param>
/// <param name="Eras">How many Eras it has, whoever gave them.</param>
/// <param name="More">Whether the plan's next step has something to read for them, without trying again what failed.</param>
/// <param name="Finished">Whether nothing is left to do for them, what failed included.</param>
public sealed record PlanDates(
    bool On, int Tried, int Total, PlanUndated[] Failed, int WithoutDates, string? ErasProblem, int Events, int Eras,
    bool More, bool Finished);

/// <param name="Missing">What of the agreed coverage has no finished Section on the map.</param>
/// <param name="Linked">Whether the whole map's relationships have been looked for.</param>
/// <param name="Spent">What the journey has cost its owner in dollars. Empty when a Model Call has no price.</param>
/// <param name="Finished">Whether the journey is written. Finding dates may still go on, and adds to it only.</param>
/// <param name="Stopped">Why writing stopped just now, if it did.</param>
/// <param name="Dates">How far finding dates has come. Empty when they were never wanted.</param>
public sealed record PlanProgress(
    string JourneyId, string Name, PlanStoneView[] Concepts, string[] Missing, PlanGap[] Gaps, PlanProposal[] Proposals,
    int CrossLinks, int MaxCrossLinks, bool Linked, bool Finished, bool Detailed, decimal? StopAt, decimal? Spent,
    string? Stopped = null, bool Busy = false, PlanDates? Dates = null);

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

    /// <summary>The plan's Concepts, each once and as it is now, without those that are gone.</summary>
    public static List<Concept> OnMap(this KnowledgeJourney journey, PlanState plan) =>
        [.. plan.Stones.Select(journey.Find).OfType<Concept>().Distinct()];

    /// <summary>
    /// The Concepts still to read for dates, those that couldn't be read at the last try included: the whole journey's while
    /// Find dates is underway, and otherwise the plan's, if it wants dates.
    /// </summary>
    public static List<Concept> Undated(this KnowledgeJourney journey, PlanState plan, TextsNow texts) => plan.Dating switch
    {
        { Run: not null } record => JourneyDating.Left(journey, journey.Concepts, record, texts),
        { On: true } record => JourneyDating.Left(journey, journey.OnMap(plan), record, texts),
        _ => [],
    };

    /// <summary>Whether nothing is left to do for the Timeline, as when no dates are wanted. Find dates leaves what failed to another press.</summary>
    public static bool IsDated(this KnowledgeJourney journey, PlanState plan, TextsNow texts) => plan.Dating switch
    {
        { Run: not null } => !journey.HasMoreToDate(plan, texts),
        { On: true } record => journey.Undated(plan, texts).Count == 0 && !JourneyDating.NeedsEras(journey, record),
        _ => true,
    };

    /// <summary>Whether a step has something to do for the Timeline, without trying again what failed.</summary>
    public static bool HasMoreToDate(this KnowledgeJourney journey, PlanState plan, TextsNow texts) =>
        journey.NextToDate(plan, texts).Count > 0 || journey.IsNextToDivide(plan, texts);

    /// <summary>
    /// What the next step reads for dates: one Concept that is tried again, or as many of those not tried yet as a call may
    /// take. None when only what failed is left.
    /// </summary>
    public static List<Concept> NextToDate(this KnowledgeJourney journey, PlanState plan, TextsNow texts)
    {
        var waiting = journey.WaitingForDates(plan, texts);
        return waiting.Find(c => plan.Dating!.Failures.Any(f => f.Id == c.Id)) is { } again ? [again]
            : [.. waiting.Take(JourneyDating.MostConcepts)];
    }

    /// <summary>The Concepts still to read for dates, without those that failed and aren't to be tried again.</summary>
    public static List<Concept> WaitingForDates(this KnowledgeJourney journey, PlanState plan, TextsNow texts)
    {
        var failed = (plan.Dating?.Failures ?? []).Where(f => !f.Again).Select(f => f.Id).ToHashSet();
        return [.. journey.Undated(plan, texts).Where(c => !failed.Contains(c.Id))];
    }

    /// <summary>Whether the next step looks for Eras, once no Concept is left to read but those that failed.</summary>
    public static bool IsNextToDivide(this KnowledgeJourney journey, PlanState plan, TextsNow texts) =>
        plan.Dating is { ErasProblem: null } record
        && (record.Run is null ? record.On && JourneyDating.NeedsEras(journey, record)
            : !journey.DividesLater(plan) && JourneyDating.HasNewsForEras(journey, record) && JourneyDating.MayDivide(journey, record))
        && journey.NextToDate(plan, texts).Count == 0;

    /// <summary>
    /// Whether a press of Find dates leaves the Eras to the plan, which is still being written and looks for them once, when all
    /// is dated.
    /// </summary>
    public static bool DividesLater(this KnowledgeJourney journey, PlanState plan) =>
        plan.Dating is { On: true, Run.PlanIsDone: false } && !journey.IsFinished(plan);

    /// <summary>How far finding dates has come for the plan, or nothing when they were never wanted. A press of Find dates is told apart.</summary>
    public static PlanDates? DatesOf(this KnowledgeJourney journey, JourneyPlan written, TextsNow texts)
    {
        var plan = written.State.Alone;
        if (plan.Dating is not { } record)
        {
            return null;
        }

        // A plan that is done stays so, even if its Concepts have gained text since.
        bool finished = written.IsDone || journey.IsDated(plan, texts);
        var all = journey.OnMap(plan);
        var unread = texts.Unread(record.Read);
        bool Failed(Concept c) => record.Failures.Any(f => f.Id == c.Id && !f.Again);
        var failed = JourneyDating.Left(journey, all, record, texts).Where(Failed).ToList();
        var read = all.Where(c => c.ExploredAt is not null && c.Events.Count == 0 && unread(c).Count == 0).ToList();
        return new(
            record.On, all.Count(c => c.Events.Count > 0) + read.Count + failed.Count, all.Count,
            [.. failed.Select(c => new PlanUndated(View.Id(c), c.Name, record.Failures.First(f => f.Id == c.Id).Message))],
            read.Count, journey.Eras.Count == 0 ? record.ErasProblem : null, JourneyDating.EventsIn(journey), journey.Eras.Count,
            !finished && journey.HasMoreToDate(plan, texts), finished);
    }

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
