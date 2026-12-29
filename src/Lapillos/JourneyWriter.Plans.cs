using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>Changes to the plan a journey is written from, each saved with what it changes on the map.</summary>
public partial class JourneyWriter
{
    /// <summary>The journey with its plan, both as they are now. Nothing unless the Person owns it and it has one.</summary>
    public async Task<(KnowledgeJourney Journey, JourneyPlan Plan)?> FindPlanAsync(Guid journeyId, Guid ownerId)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        return await db.Plans.AsNoTracking().SingleOrDefaultAsync(p => p.JourneyId == journeyId) is { } plan
            && await LoadAsync(db, journeyId, ownerId, null, JourneyAccess.Owner) is { } journey
            ? (journey, plan)
            : null;
    }

    /// <summary>Changes the plan, and the map with it. It counts as finished once nothing agreed remains.</summary>
    public async Task<bool> ChangePlanAsync(Guid journeyId, Guid ownerId, Action<KnowledgeJourney, JourneyPlan> change)
    {
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            if (await db.Plans.SingleOrDefaultAsync(p => p.JourneyId == journeyId) is not { } plan
                || await LoadAsync(db, journeyId, ownerId, null, JourneyAccess.Owner) is not { } journey)
            {
                return false;
            }

            await using var transaction = await db.Database.BeginTransactionAsync();
            change(journey, plan);
            plan.FinishedAt = journey.IsFinished(plan.State) ? plan.FinishedAt ?? clock.GetUtcNow().UtcDateTime : null;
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
            if (accepted is not null && journey.FindAnyOnMap(accepted.Name) is null
                && journey.FindOnMap(accepted.Parent) is { } parent && journey.FindOnMap(accepted.Other) is not null)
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

    /// <summary>Forgets the plan and keeps the map.</summary>
    public async Task<bool> DropPlanAsync(Guid journeyId, Guid ownerId)
    {
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            return await db.Plans
                .Where(p => p.JourneyId == journeyId && db.Journeys.Any(j => j.Id == journeyId && j.OwnerId == ownerId))
                .ExecuteDeleteAsync() > 0;
        }
        finally
        {
            changing.Release();
        }
    }
}
