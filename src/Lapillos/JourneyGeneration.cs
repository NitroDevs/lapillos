using System.Collections.Concurrent;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

public record ApprovedJourney(
    PlanRequest Request, ProposedMap Map, string[] Sources, bool FromPicture = false, bool Detailed = false, decimal? StopAt = null);

/// <summary>How a Concept of a plan is written.</summary>
public record PlannedWriting(bool Detailed = false);

/// <param name="Retry">Try again what couldn't be written or joined before.</param>
public record PlanStep(bool Retry = false);

public record PlanSettings(bool Detailed, decimal? StopAt);

public record ProposalAnswer(string Name, bool Accept);

/// <summary>A plan with something left to do, for the start page.</summary>
public record UnfinishedPlan(string Id, string Name, int Written, int Total);

/// <summary>
/// Saves the approved tree once with its plan. Each request after does the plan's next step under the normal writing
/// limits: one Concept, and once all are written, the relationships across the map.
/// </summary>
public static class JourneyGeneration
{
    /// <summary>One Concept failing may be its own trouble. Two in a row are likely the provider's.</summary>
    private const int FailuresInARow = 2;

    public static async Task<IResult> CreateAsync(ApprovedJourney input, CurrentPerson me, SourceRegistry registry,
        SourceAccess access, JourneyWriter writer)
    {
        if (input.Request is null || input.Map is null || input.Sources is null || input.Sources.Any(string.IsNullOrWhiteSpace)
            || input.StopAt is <= 0 || JourneyPlans.Normalize(input.Request) is not { } request
            || JourneyPlans.Check(request, input.Map) is not { Missing.Length: 0, Conflicts.Length: 0 })
        {
            return Results.BadRequest(new { message = "Resolve missing coverage and limit conflicts before writing." });
        }

        var allowed = registry.Usable(input.Sources).Where(access.For(me).MayUse).ToList();
        if (allowed.Count != input.Sources.Length)
        {
            return Results.BadRequest(new { message = "A selected Source is unavailable. Review the Sources and try again." });
        }

        var journey = await writer.StartAsync(request.Concept, me.Id, allowed, me.ReaderName, goal: request.Goal,
            began: new JourneyBeginning(StartWay.Home, input.FromPicture ? HomeStart.Picture : HomeStart.Name),
            planned: (request, input.Map, input.Detailed, input.StopAt));
        return Results.Json(View.Of(journey, me, new OwnerView(me.Id, me.Name)), JourneyEndpoints.Json);
    }

    public static async Task<IResult> UnfinishedAsync(CurrentPerson me, JourneyWriter writer, LapillosDb db, CancellationToken ct)
    {
        var ids = await db.Plans.Where(p => p.FinishedAt == null)
            .Join(db.Journeys.Where(j => j.OwnerId == me.Id && j.ArchivedAt == null), p => p.JourneyId, j => j.Id, (_, j) => j)
            .OrderByDescending(j => j.UpdatedAt).Select(j => j.Id).Take(5).ToListAsync(ct);
        List<UnfinishedPlan> plans = [];
        foreach (var id in ids)
        {
            if (await writer.FindPlanAsync(id, me.Id) is var (journey, plan))
            {
                plans.Add(new(id.ToString(), journey.Root.Name,
                    plan.State.Stones.Count(s => journey.StateOf(plan.State, s) == StoneState.Written), plan.State.Stones.Length));
            }
        }

        return Results.Json(plans, JourneyEndpoints.Json);
    }

    public static async Task<IResult> ProgressAsync(Guid id, CurrentPerson me, JourneyWriter writer, LapillosDb db, CancellationToken ct) =>
        Answer(await ViewAsync(id, me, writer, db, null, ct));

    public static async Task<IResult> ChangeAsync(
        Guid id, PlanSettings settings, CurrentPerson me, JourneyWriter writer, LapillosDb db, CancellationToken ct)
    {
        if (settings.StopAt is <= 0)
        {
            return Results.BadRequest(new { message = "Check the spending threshold." });
        }

        await writer.ChangePlanAsync(id, me.Id, (_, plan) =>
            plan.State = plan.State with { Detailed = settings.Detailed, StopAt = settings.StopAt });
        return Answer(await ViewAsync(id, me, writer, db, null, ct));
    }

    public static async Task<IResult> DropAsync(Guid id, CurrentPerson me, JourneyWriter writer) =>
        await writer.DropPlanAsync(id, me.Id) ? Results.NoContent() : Results.NotFound();

    public static async Task<IResult> ProposalAsync(
        Guid id, ProposalAnswer answer, CurrentPerson me, JourneyWriter writer, LapillosDb db, CancellationToken ct)
    {
        string? problem = null;
        if (answer.Accept)
        {
            problem = await writer.AcceptProposalAsync(id, me.Id, answer.Name) ? null : "The map has changed, so this Concept can’t be added.";
        }
        else
        {
            await writer.ChangePlanAsync(id, me.Id, (_, plan) =>
                plan.State = plan.State with { Proposals = [.. plan.State.Proposals.Where(p => p.Name != answer.Name)] });
        }

        return Answer(await ViewAsync(id, me, writer, db, problem, ct));
    }

    public static async Task<IResult> NextAsync(Guid id, PlanStep step, CurrentPerson me, SourceAccess access, JourneyWriter writer,
        ILanguageModel model, Spending spending, LapillosDb db, CancellationToken ct)
    {
        if (step.Retry)
        {
            await writer.ChangePlanAsync(id, me.Id, (journey, plan) => plan.State = plan.State with
            {
                Failures = [],
                LinkedAt = journey.Gaps(plan.State).Length > 0 ? null : plan.State.LinkedAt,
            });
        }

        if (await writer.FindPlanAsync(id, me.Id) is not var (journey, plan))
        {
            return Results.NotFound();
        }

        // Checked before each step. One already underway can take the journey past the threshold.
        if (plan.State.StopAt is { } limit && await SpentAsync(db, id, me.Id, ct) is var spent && (spent is null || spent >= limit))
        {
            return Answer(await ViewAsync(id, me, writer, db, spent is null
                ? "Paused, as a Model Call has no price and the spending threshold can’t be checked."
                : "Paused at the spending threshold.", ct));
        }

        if (plan.State.Stones.FirstOrDefault(s => journey.StateOf(plan.State, s) == StoneState.Pending) is { } next)
        {
            return Answer(await WriteAsync(id, next, plan.State, me, access, writer, db, ct));
        }

        // Written by an earlier request that was interrupted, and still going.
        if (plan.State.Stones.Any(s => journey.StateOf(plan.State, s) == StoneState.Writing))
        {
            return Answer(await ViewAsync(id, me, writer, db, null, ct, busy: true));
        }

        string? stopped = plan.State.LinkedAt is null ? await RelateAsync(journey, plan.State, me, writer, model, spending, ct) : null;
        return Answer(await ViewAsync(id, me, writer, db, stopped, ct));
    }

    private static async Task<PlanProgress?> WriteAsync(Guid id, PlanStone stone, PlanState state, CurrentPerson me,
        SourceAccess access, JourneyWriter writer, LapillosDb db, CancellationToken ct)
    {
        var answer = await writer.AskAsync(id, me.Id, stone.Id, RequestKind.Explore, grant: access.For(me), plan: new(state.Detailed));
        if (answer.Events is null)
        {
            // Explored by hand, or begun by another tab, since the plan was read.
            return await ViewAsync(id, me, writer, db, null, ct, busy: true);
        }

        FailedEvent? failed = null;
        await foreach (var item in answer.Events.ReadAllAsync(ct))
        {
            failed = item as FailedEvent ?? failed;
        }

        string? stopped = null;
        await writer.ChangePlanAsync(id, me.Id, (journey, plan) =>
        {
            var now = plan.State;
            if (failed is not null && journey.Find(stone) is not { ExploredAt: not null })
            {
                now = now with { Failures = [.. now.Failures.Where(f => f.Id != stone.Id), new(stone.Id, failed.Message)] };
                int at = Array.FindIndex(now.Stones, s => s.Id == stone.Id);
                bool again = now.Stones.Take(at).TakeLast(FailuresInARow - 1)
                    .Count(s => journey.StateOf(now, s) == StoneState.Failed) == FailuresInARow - 1;
                stopped = failed.Code is not null || again ? failed.Message : null;
            }

            // What waited for this one can be joined now.
            foreach (var link in now.Links.Where(l => l.FromId == stone.Id && journey.Concepts.Find(c => c.Id == l.FromId) is { ExploredAt: not null }))
            {
                if (journey.CrossLinks.Count < now.MaxCrossLinks)
                {
                    journey.LinkPlanned(stone.Name, link.Label, link.To, DateTime.UtcNow);
                }

                now = now with { Links = [.. now.Links.Where(l => l != link)] };
            }

            plan.State = now;
        });
        return await ViewAsync(id, me, writer, db, stopped, ct);
    }

    /// <returns>Why the relationships couldn't be looked for, or nothing.</returns>
    private static async Task<string?> RelateAsync(KnowledgeJourney journey, PlanState state, CurrentPerson me, JourneyWriter writer,
        ILanguageModel model, Spending spending, CancellationToken ct)
    {
        ConcurrentQueue<ModelUsage> calls = [];
        try
        {
            var asked = journey.Gaps(state);
            // Nothing to join, or no room for it.
            var found = journey.CrossLinks.Count >= state.MaxCrossLinks || journey.Concepts.Count(c => c.ExploredAt is not null) < 3
                ? new JourneyRelationships.Found([], [], [])
                : await JourneyRelationships.FindAsync(model.ForRequest(calls.Enqueue), journey, state, ct);
            await writer.ChangePlanAsync(journey.Id, me.Id, (now, plan) =>
                JourneyRelationships.Apply(now, plan, found, asked, DateTime.UtcNow));
            return null;
        }
        catch (LanguageModelException e)
        {
            return e.Message;
        }
        finally
        {
            await spending.RecordAsync(calls, me.Id, journey.Id, kind: RequestKind.Relationships);
        }
    }

    private static async Task<decimal?> SpentAsync(LapillosDb db, Guid id, Guid personId, CancellationToken ct)
    {
        var costs = await db.ModelCalls.Where(c => c.JourneyId == id && c.PersonId == personId).Select(c => c.Cost).ToListAsync(ct);
        return costs.Contains(null) ? null : costs.Sum();
    }

    private static IResult Answer(PlanProgress? progress) =>
        progress is null ? Results.NotFound() : Results.Json(progress, JourneyEndpoints.Json);

    private static async Task<PlanProgress?> ViewAsync(
        Guid id, CurrentPerson me, JourneyWriter writer, LapillosDb db, string? stopped, CancellationToken ct, bool busy = false)
    {
        if (await writer.FindPlanAsync(id, me.Id) is not var (journey, plan))
        {
            return null;
        }

        var state = plan.State;
        return new(
            id.ToString(), journey.Root.Name,
            [.. state.Stones.Select(s => new PlanStoneView(
                journey.Find(s) is { } c ? View.Id(c) : null, s.Name, journey.StateOf(state, s),
                journey.StateOf(state, s) == StoneState.Failed ? state.Failures.First(f => f.Id == s.Id).Message : null))],
            journey.Missing(state), journey.Gaps(state), state.Proposals, journey.CrossLinks.Count, state.MaxCrossLinks,
            state.LinkedAt is not null, journey.IsFinished(state), state.Detailed, state.StopAt,
            await SpentAsync(db, id, me.Id, ct), stopped, busy);
    }
}
