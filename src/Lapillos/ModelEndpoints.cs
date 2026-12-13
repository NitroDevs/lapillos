using System.Collections.Concurrent;

namespace Lapillos;

/// <param name="Current">The provider that writes now.</param>
public record ModelsView(string Current, IReadOnlyList<ModelView> Models);

/// <param name="Problem">What went wrong, written for the reader, when it isn't ready.</param>
public record ModelView(string Provider, string Model, ModelState State, string? Problem, DateTime? CheckedAt, bool Current);

public record SwitchModelRequest(string? Provider);

/// <summary>
/// Which providers can write, and, for admins, switching between them for every reader. Keys never leave the server: only the
/// providers' names, models and states are shown.
/// </summary>
public static class ModelEndpoints
{
    /// <summary>How soon one provider can be checked again, so that Retry can't be pressed into a stream of requests.</summary>
    public static readonly TimeSpan RetryEvery = TimeSpan.FromSeconds(10);

    public static void MapModels(this IEndpointRouteBuilder app)
    {
        var models = app.MapGroup("/api/models");
        var lastRetry = new ConcurrentDictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        models.MapGet("", (ModelChoice choice) => Results.Json(View(choice), JourneyEndpoints.Json));

        // Refused unless the provider's key has been accepted; a missing or old check is made again first, at no cost.
        models.MapPut("current", async (SwitchModelRequest request, ModelChoice choice, CancellationToken ct) =>
        {
            if (choice.Find(request.Provider ?? "") is not { } provider)
            {
                return Results.NotFound();
            }

            return await choice.SwitchAsync(provider, ct)
                ? Results.Json(View(choice), JourneyEndpoints.Json)
                : Results.Json(View(choice), JourneyEndpoints.Json, statusCode: StatusCodes.Status409Conflict);
        }).AdminOnly();

        // Retry: checks the key again, at no cost, and for a provider out of quota asks it for a few words, which costs
        // a small fraction of a cent. That request counts against the writing limit, and its cost is recorded.
        models.MapPost("{provider}/test", async (
            string provider, ModelChoice choice, TimeProvider time, HttpResponse response, Spending spending, CurrentPerson me,
            CancellationToken ct) =>
        {
            if (choice.Find(provider) is not { } found)
            {
                return Results.NotFound();
            }

            var now = time.GetUtcNow().UtcDateTime;
            var last = lastRetry.GetOrAdd(found.Provider, DateTime.MinValue);
            if (now - last < RetryEvery || !lastRetry.TryUpdate(found.Provider, now, last))
            {
                response.Headers.RetryAfter = ((int)Math.Ceiling(RetryEvery.TotalSeconds)).ToString();
                return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            }
            List<ModelUsage> used = [];
            await choice.RetryAsync(found, ct, used.Add);
            await spending.RecordAsync(used, me.Id);
            return Results.Json(View(choice), JourneyEndpoints.Json);
        })
            .AdminOnly()
            .LimitWriting(c => Task.FromResult(
                c.GetArgument<ModelChoice>(1).Find(c.GetArgument<string>(0)) is not { } p
                || c.GetArgument<ModelChoice>(1).StatusOf(p).State != ModelState.OutOfQuota));
    }

    private static ModelsView View(ModelChoice choice)
    {
        var current = choice.Current;
        return new(current.Provider, [.. choice.Statuses.Select(s => new ModelView(
            s.Provider, s.Model, s.State, s.Problem, s.CheckedAt, s.Provider == current.Provider))]);
    }
}
