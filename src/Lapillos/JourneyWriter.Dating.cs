using System.Collections.Concurrent;

namespace Lapillos;

/// <summary>Finds the dates of a planned journey with the app's own model (ADR 0047), a call at a time.</summary>
public partial class JourneyWriter
{
    /// <summary>One call failing may be its own trouble. Two in a row are likely the provider's.</summary>
    private const int DatingFailuresInARow = 2;

    /// <summary>
    /// Reads the plan's next Concepts for dates, or looks for Eras once all were read. It goes on, and saves what it found,
    /// if whoever asked leaves. Does nothing while another request looks across the same journey.
    /// </summary>
    /// <returns>Why finding dates should stop for now, or nothing.</returns>
    public Task<string?> DateNextAsync(Guid journeyId, Guid ownerId)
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
                    stopped = await DateAsync(journeyId, ownerId);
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

    private async Task<string?> DateAsync(Guid journeyId, Guid ownerId)
    {
        // Read again, as another request may have done this since the last look.
        if (await FindPlanAsync(journeyId, ownerId) is not var (journey, plan, texts) || plan.FinishedAt is not null)
        {
            return null;
        }

        return journey.NextToDate(plan.State, texts) is { Count: > 0 } next ? await DateConceptsAsync(journey, ownerId, next)
            : journey.IsNextToDivide(plan.State, texts) ? await FindErasAsync(journey, ownerId)
            : null;
    }

    private async Task<string?> DateConceptsAsync(KnowledgeJourney journey, Guid ownerId, List<Concept> next)
    {
        List<JourneyDating.Reading> group;
        await using (var scope = scopes.CreateAsyncScope())
        {
            group = JourneyDating.Group(await JourneyDating.ReadAsync(scope.ServiceProvider.GetRequiredService<LapillosDb>(), next));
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
                        Read = [.. record.Read.Union(done.SelectMany(d => d.Sections.Select(s => s.Id)))],
                        // One passed over, as its text changed meanwhile, is read again with the others.
                        Failures = [.. record.Failures.Where(f => !group.Exists(g => g.Id == f.Id))],
                        FailedInARow = 0,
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
                };
            });
    }

    private Task<string?> FindErasAsync(KnowledgeJourney journey, Guid ownerId) => LookForDatesAsync(journey.Id, ownerId,
        (writer, ct) => JourneyDating.FindErasAsync(writer, journey, ct),
        async (found, model, db, now, plan, record) =>
        {
            var at = clock.GetUtcNow().UtcDateTime;
            await db.Entry(now).Collection(j => j.Eras).LoadAsync();
            JourneyDating.Divide(now, found, model, at);
            plan.State = plan.State with { Dating = record with { ErasAt = at, FailedInARow = 0 } };
        },
        (record, why, _) => record with { ErasProblem = why });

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
