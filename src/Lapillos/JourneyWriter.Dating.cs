using System.Collections.Concurrent;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>Finds the dates of a journey with the app's own model (ADR 0047, ADR 0049), a call at a time.</summary>
public partial class JourneyWriter
{
    /// <summary>One call failing may be its own trouble. Two in a row are likely the provider's.</summary>
    private const int DatingFailuresInARow = 2;

    /// <summary>
    /// The journey as it is, with what was read of it for dates and its text now, whether or not it was ever planned. Nothing
    /// unless the Person may edit it.
    /// </summary>
    /// <returns>A journey with no plan has one <see cref="PlanState.OnlyForDates"/>, which isn't saved.</returns>
    public async Task<(KnowledgeJourney Journey, JourneyPlan Plan, TextsNow Texts)?> FindForDatesAsync(Guid journeyId, Guid personId)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        if (await LoadAsync(db, journeyId, personId, null, JourneyAccess.Edit) is not { } journey)
        {
            return null;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var plan = await db.Plans.AsNoTracking().SingleOrDefaultAsync(p => p.JourneyId == journeyId)
            ?? new(journeyId, PlanState.OnlyForDates(now)) { FinishedAt = now };
        plan.State = plan.State with { Dating = plan.State.Dating ?? DatingRecord.Unwanted };
        return (journey, plan, await TextsForDatesAsync(db, journey, plan));
    }

    /// <summary>
    /// Presses Find dates: what is left to read of the whole journey is read from now on, a step at a time
    /// (<see cref="DateNextAsync"/>). Changes nothing where there is nothing to read.
    /// </summary>
    /// <param name="revisesEras">Whether the Eras that an agent or a file gave may be revised too. As it was for a press underway, when null.</param>
    public Task StartDatesAsync(Guid journeyId, Guid ownerId, bool? revisesEras = null) => ChangePlanAsync(journeyId, ownerId, async (db, journey, plan) =>
    {
        bool isDone = plan.IsDone;
        // An agent may have read what an earlier press had left, which ended that one.
        var state = plan.State.Dating is { Run: not null } && journey.IsDated(plan.State, await TextsForDatesAsync(db, journey, plan))
            ? plan.State.Alone : plan.State;
        await db.Entry(journey).Collection(j => j.Eras).LoadAsync();
        int[]? revised = revisesEras switch { true => [.. JourneyDating.ErasOfOthers(journey).Select(e => e.Id)], false => [], null => null };
        plan.State = state with { Dating = (state.Dating ?? DatingRecord.Unwanted).Pressed(isDone, revised) };
    }, forDates: true);

    /// <summary>Ends a press of Find dates that has nothing left, as an agent read what it had.</summary>
    public Task SettleDatesAsync(Guid journeyId, Guid ownerId) => ChangePlanAsync(journeyId, ownerId, (_, _) => { });

    /// <summary>Gives up a press of Find dates that is underway. What was read and found stays.</summary>
    public Task<bool> StopDatesAsync(Guid journeyId, Guid ownerId) => ChangePlanAsync(journeyId, ownerId, (_, plan) =>
        plan.State = plan.State.Alone);

    /// <summary>
    /// Reads the plan's next Concepts for dates, or the next of a press of Find dates, or looks for Eras once all were read. It goes on, and saves what it found,
    /// if whoever asked leaves. Does nothing while another request looks across the same journey.
    /// </summary>
    /// <param name="pressed">
    /// For the press of Find dates that is underway, and nothing when none is. Otherwise for the plan alone, which wants dates
    /// or doesn't whatever was pressed.
    /// </param>
    /// <returns>Why finding dates should stop for now, or nothing.</returns>
    public Task<string?> DateNextAsync(Guid journeyId, Guid ownerId, bool pressed = false)
    {
        if (!TryStartLooking(journeyId))
        {
            return Task.FromResult<string?>(null);
        }

        var ended = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            work.Run(async () =>
            {
                string? stopped = null;
                try
                {
                    stopped = await DateAsync(journeyId, ownerId, pressed);
                }
                catch (Exception e)
                {
                    log.LogError(e, "What was found for the Timeline couldn't be saved");
                    stopped = "Something went wrong while finding dates.";
                }
                finally
                {
                    StopLooking(journeyId);
                    ended.SetResult(stopped);
                }
            });
        }
        catch (OperationCanceledException)
        {
            StopLooking(journeyId);
            throw;
        }

        return ended.Task;
    }

    private async Task<string?> DateAsync(Guid journeyId, Guid ownerId, bool pressed)
    {
        // Read again, as another request may have done this since the last look.
        if (await FindPlanAsync(journeyId, ownerId) is not var (journey, plan, texts)
            || (pressed ? plan.State.Dating is not { Run: not null } : plan.IsDone))
        {
            return null;
        }

        var state = pressed ? plan.State : plan.State.Alone;
        return journey.NextToDate(state, texts) is { Count: > 0 } next ? await DateConceptsAsync(journey, ownerId, next, texts, state.Dating!)
            : journey.IsNextToDivide(state, texts) ? await FindErasAsync(journey, ownerId)
            : null;
    }

    /// <summary>Reads the Sections of these Concepts that weren't read before.</summary>
    /// <param name="before">The text they have before the call.</param>
    private async Task<string?> DateConceptsAsync(
        KnowledgeJourney journey, Guid ownerId, List<Concept> next, TextsNow before, DatingRecord known)
    {
        List<JourneyDating.Reading> group;
        await using (var scope = scopes.CreateAsyncScope())
        {
            group = JourneyDating.Group(await JourneyDating.ReadAsync(scope.ServiceProvider.GetRequiredService<LapillosDb>(), next, before.Unread(known.Read)));
        }

        if (group.Count == 0)
        {
            return null;
        }

        return await LookForDatesAsync(journey.Id, ownerId,
            (writer, ct) => JourneyDating.FindAsync(writer, journey, group, ct),
            async (found, model, db, now, plan, record) =>
            {
                var concepts = now.Concepts.Where(c => group.Exists(g => g.Id == c.Id)).ToList();
                var texts = await TextsNow.OfAsync(db, [.. concepts.Select(c => c.Id)]);
                var done = JourneyDating.Keep(now, group, await JourneyDating.ReadAsync(db, concepts), texts, found, model, clock.GetUtcNow().UtcDateTime);
                plan.State = plan.State with
                {
                    Dating = record with
                    {
                        // With those that counted as read, as an agent dated them, which a record now says.
                        Read = [.. record.Read.Union(done.SelectMany(d => before.Of(d.Id)))],
                        // One passed over, as its text changed meanwhile, is read again with the others.
                        Failures = [.. record.Failures.Where(f => !group.Exists(g => g.Id == f.Id))],
                        FailedInARow = 0,
                        Run = record.Run is { } run ? run with { Tried = run.Tried + done.Count } : null,
                    },
                };
            },
            (record, why, isProviders) =>
            {
                // Those tried again go alone and past one that is refused again. Only the provider's own trouble stops them.
                bool again = record.Failures.Any(f => f.Again && group.Exists(g => g.Id == f.Id));
                return record with
                {
                    Failures = [.. record.Failures.Where(f => !group.Exists(g => g.Id == f.Id)), .. group.Select(g => new DatingFailure(g.Id, why))],
                    FailedInARow = again && !isProviders ? 0 : record.FailedInARow + 1,
                    Run = record.Run is { } run ? run with { Tried = run.Tried + group.Count } : null,
                };
            });
    }

    private Task<string?> FindErasAsync(KnowledgeJourney journey, Guid ownerId)
    {
        // An Event added during the call is news for the next look. One given later than now, by a clock that was ahead, counts as looked at.
        var at = clock.GetUtcNow().UtcDateTime;
        var looked = journey.Concepts.SelectMany(c => c.Events).Select(e => e.WrittenAt).Append(at).Max();
        var before = journey.Eras.Select(e => e.Id).ToHashSet();
        return LookForDatesAsync(journey.Id, ownerId,
            (writer, ct) => JourneyDating.FindErasAsync(writer, journey, ct),
            async (found, model, db, now, plan, record) =>
            {
                await db.Entry(now).Collection(j => j.Eras).LoadAsync();
                if (before.Count == 0)
                {
                    JourneyDating.Divide(now, found, model, at);
                }
                else if (before.SetEquals(now.Eras.Select(e => e.Id)))
                {
                    // Not where an agent gave others meanwhile.
                    JourneyDating.Revise(now, found, model, at);
                }

                plan.State = plan.State with { Dating = record with { ErasAt = looked, FailedInARow = 0 } };
            },
            (record, why, _) => record with { ErasProblem = why });
    }

    /// <summary>One call to the model for dates, with what it cost recorded, and what became of it saved with the plan.</summary>
    /// <param name="keep">Puts what was found, by the model named, on the journey and in the plan as they are now.</param>
    /// <param name="failed">What the record says once the call failed for a reason, and whether the provider didn't answer at all.</param>
    /// <returns>Why finding dates should stop for now, or nothing.</returns>
    private async Task<string?> LookForDatesAsync<T>(
        Guid journeyId, Guid ownerId, Func<ILanguageModel, CancellationToken, Task<T>> look,
        Func<T, string, LapillosDb, KnowledgeJourney, JourneyPlan, DatingRecord, Task> keep, Func<DatingRecord, string, bool, DatingRecord> failed)
    {
        ConcurrentQueue<ModelUsage> used = [];
        var writer = model.ForRequest(used.Enqueue);
        T found;
        try
        {
            using var limit = work.Within(TimeLimit);
            found = await look(writer, limit.Token);
        }
        catch (Exception e)
        {
            log.LogError(e, "Finding dates failed");
            string why = e switch
            {
                LanguageModelException => e.Message,
                OperationCanceledException => "The AI took too long to answer.",
                _ => "Something went wrong while finding dates.",
            };
            // The Concepts aren't to blame for an account that has run out, a key refused or a server about to start again.
            if (work.IsStopping || e is LanguageModelException { Problem: ModelProblem.OutOfQuota or ModelProblem.NotAccepted })
            {
                return why;
            }

            bool isProviders = e is LanguageModelException { Problem: ModelProblem.Unavailable } or OperationCanceledException;
            bool stops = false;
            await ChangePlanAsync(journeyId, ownerId, (_, plan) =>
            {
                var before = plan.State.Dating ?? DatingRecord.Empty;
                var after = failed(before, why, isProviders);
                stops = after.FailedInARow > before.FailedInARow && after.FailedInARow >= DatingFailuresInARow;
                plan.State = plan.State with { Dating = after };
            });
            return stops ? why : null;
        }
        finally
        {
            await RecordAsync(ownerId, journeyId, null, RequestKind.Dates, used);
        }

        await ChangePlanAsync(journeyId, ownerId, (db, journey, plan) =>
            keep(found, writer.Name, db, journey, plan, plan.State.Dating ?? DatingRecord.Empty));
        return null;
    }
}
