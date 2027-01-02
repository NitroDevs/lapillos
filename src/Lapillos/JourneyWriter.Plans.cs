using System.Collections.Concurrent;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>Changes to the plan a journey is written from, each saved with what it changes on the map.</summary>
public partial class JourneyWriter
{
    /// <summary>
    /// The journeys being looked across, for relationships or for dates, so that no two requests pay for the same look.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, bool> _looking = [];

    public bool IsLooking(Guid journeyId) => _looking.ContainsKey(journeyId);

    /// <returns>Whether nobody else is looking. If so, <see cref="StopLooking"/> must follow.</returns>
    public bool TryStartLooking(Guid journeyId) => _looking.TryAdd(journeyId, true);

    public void StopLooking(Guid journeyId) => _looking.TryRemove(journeyId, out _);

    /// <summary>
    /// The journey with its plan, both as they are now, and which Sections its Concepts have if it has been read for dates.
    /// Nothing unless the Person owns it and it has one.
    /// </summary>
    public async Task<(KnowledgeJourney Journey, JourneyPlan Plan, TextsNow Texts)?> FindPlanAsync(Guid journeyId, Guid ownerId)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        return await db.Plans.AsNoTracking().SingleOrDefaultAsync(p => p.JourneyId == journeyId) is { } plan
            && await LoadAsync(db, journeyId, ownerId, null, JourneyAccess.Owner) is { } journey
            ? (journey, plan, await TextsForDatesAsync(db, journey, plan))
            : null;
    }

    /// <summary>
    /// What tells how far a plan's dates are, beside its Events: the journey's Eras, which are loaded with it, and the Sections
    /// each Concept has now. Neither is read for a plan that never wanted dates.
    /// </summary>
    private static async Task<TextsNow> TextsForDatesAsync(LapillosDb db, KnowledgeJourney journey, JourneyPlan plan)
    {
        if (plan.State.Dating is null)
        {
            return TextsNow.None;
        }

        await db.Entry(journey).Collection(j => j.Eras).LoadAsync();
        return await TextsNow.OfAsync(db, [.. journey.Concepts.Select(c => c.Id)]);
    }

    /// <summary>Changes the plan, and the map with it. It counts as finished once nothing agreed remains.</summary>
    public Task<bool> ChangePlanAsync(Guid journeyId, Guid ownerId, Action<KnowledgeJourney, JourneyPlan> change) =>
        ChangePlanAsync(journeyId, ownerId, (_, journey, plan) =>
        {
            change(journey, plan);
            return Task.CompletedTask;
        });

    /// <param name="forDates">
    /// Gives a journey with no plan one only for its dates, if it then has something to read for them.
    /// </param>
    private async Task<bool> ChangePlanAsync(
        Guid journeyId, Guid ownerId, Func<LapillosDb, KnowledgeJourney, JourneyPlan, Task> change, bool forDates = false)
    {
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var now = clock.GetUtcNow().UtcDateTime;
            var kept = await db.Plans.SingleOrDefaultAsync(p => p.JourneyId == journeyId);
            if ((kept ?? (forDates ? new(journeyId, PlanState.OnlyForDates(now)) { FinishedAt = now } : null)) is not { } plan
                || await LoadAsync(db, journeyId, ownerId, null, JourneyAccess.Owner) is not { } journey)
            {
                return false;
            }

            await using var transaction = await db.Database.BeginTransactionAsync();
            bool wanted = plan.State.Dating is { On: true }, wasDone = plan.IsDone, isPress = forDates || plan.State.Dating is { Run: not null };
            var (stones, linkedAt) = (plan.State.Stones, plan.State.LinkedAt);
            await change(db, journey, plan);
            journey.JoinWaiting(plan, now);
            // Read after the change, which may be the first to want dates.
            var texts = await TextsForDatesAsync(db, journey, plan);
            if (plan.State.Dating is { Run: { } press })
            {
                // Not once it was given more to write or to look for.
                wasDone = press.PlanIsDone && plan.State.Stones == stones && plan.State.LinkedAt == linkedAt;
                plan.State = journey.IsDated(plan.State, texts) ? plan.State.Alone
                    : plan.State with { Dating = plan.State.Dating with { Run = press with { PlanIsDone = wasDone } } };
            }

            // A press leaves a plan that was done as it was, whatever became of its Concepts since. Otherwise what it had dated
            // before stays so whatever text it gained.
            bool isDone = plan.State.Dating is not { Run: not null } && ((isPress && wasDone)
                || (journey.IsFinished(plan.State) && ((wasDone && wanted) || journey.IsDated(plan.State, texts))));
            plan.FinishedAt = isDone ? plan.FinishedAt ?? now : null;
            if (kept is null && !isDone)
            {
                db.Add(plan);
            }

            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return true;
        }
        finally
        {
            changing.Release();
        }
    }

    /// <summary>Adds a Concept the reader accepted, to be written next and joined to its other endpoint after.</summary>
    /// <returns>Whether it could be added: the map may have it by now, or lack a place for it.</returns>
    public async Task<bool> AcceptProposalAsync(Guid journeyId, Guid ownerId, string name)
    {
        Concept? added = null;
        PlanProposal? accepted = null;
        // Its id exists only once it is saved, and the plan names it by that.
        await ChangePlanAsync(journeyId, ownerId, (journey, plan) =>
        {
            accepted = plan.State.Proposals.FirstOrDefault(p => p.Name == name);
            // Checked again, as another accepted since may have taken the last place.
            if (accepted is not null && JourneyRelationships.Fits(journey, plan.State, accepted)
                && journey.FindOnMap(accepted.Parent) is { } parent)
            {
                added = journey.AddPlanned(parent, accepted.Name, accepted.Why, DateTime.UtcNow);
            }

            plan.State = plan.State with { Proposals = [.. plan.State.Proposals.Where(p => p.Name != name)] };
        });
        if (added is null || accepted is null)
        {
            return false;
        }

        return await ChangePlanAsync(journeyId, ownerId, (_, plan) => plan.State = plan.State with
        {
            Stones = [.. plan.State.Stones, new(added.Id, added.Name)],
            Links = [.. plan.State.Links, new(added.Id, accepted.Other, accepted.Label)],
        });
    }

    /// <summary>
    /// Writes the line that says what an explored Concept of a plan is, when its text was written and that then failed. From
    /// public text alone, as the line shows on public links.
    /// </summary>
    /// <returns>Why it couldn't be written, or nothing.</returns>
    public async Task<FailedEvent?> SummarizePlannedAsync(Guid journeyId, Guid personId, int conceptId)
    {
        ConceptRequest? basis = null;
        int shown = 0;
        using var starting = new Starting(_writing);
        await ChangeAsync(journeyId, personId, conceptId, (journey, concept) =>
        {
            if (concept is { Status: ExplorationStatus.Reading, Summary.Length: 0 } && !_writing.ContainsKey(concept.Id))
            {
                starting.Mark(concept.Id, RequestKind.Explore);
                basis = journey.RequestFor(concept, RequestKind.Refresh);
                shown = concept.Sections.Count;
            }
        });
        if (basis is null)
        {
            return null;
        }

        if (await TextOfAsync(journeyId, personId, conceptId) is not { } text)
        {
            return new("It has no public text to summarize.");
        }

        ConcurrentQueue<ModelUsage> used = [];
        try
        {
            using var limit = work.Within(TimeLimit);
            if (await ConceptGenerator.SummaryAsync(model.ForRequest(used.Enqueue), basis, text, limit.Token) is not { } summary)
            {
                return new("Its summary couldn’t be written.");
            }

            await ChangeAsync(journeyId, personId, conceptId, (_, concept) =>
            {
                if (concept.Summary.Length == 0 && concept.Sections.Count >= shown)
                {
                    concept.Summary = summary;
                }
            });
            return null;
        }
        catch (Exception e)
        {
            return Failed(e, RequestKind.Explore);
        }
        finally
        {
            await RecordAsync(personId, journeyId, conceptId, RequestKind.Explore, used);
        }
    }

    /// <summary>Forgets the plan and keeps the map.</summary>
    public async Task<bool> DropPlanAsync(Guid journeyId, Guid ownerId)
    {
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            if (await db.Plans.SingleOrDefaultAsync(p => p.JourneyId == journeyId && db.Journeys.Any(j => j.Id == journeyId && j.OwnerId == ownerId))
                is not { State.IsOnlyForDates: false } plan)
            {
                return false;
            }

            db.Remove(plan);
            await db.SaveChangesAsync();
            return true;
        }
        finally
        {
            changing.Release();
        }
    }
}
