using System.Globalization;
using System.Threading.RateLimiting;

namespace Lapillos;

/// <summary>
/// How much the model may be asked to write, across the whole app: the requests that cost money, for exploring a
/// Concept, telling more about it, suggesting more Related Topics, answering a question and making part of an answer
/// a topic of its own. Set in the section <c>WritingLimit</c>.
/// A request over the limit is answered 429 and nothing is written.
/// </summary>
public class WritingLimit
{
    /// <summary>The key of the app's one writing limiter among the services.</summary>
    public const string Limiter = "writing";

    /// <summary>Requests in any hour, counted in ten-minute steps.</summary>
    public int PerHour { get; set; } = 60;

    /// <summary>Requests being answered at the same time.</summary>
    public int AtOnce { get; set; } = 4;

    /// <summary>
    /// One limiter for the whole app. A request waiting on others in progress is turned away before it is counted
    /// against the hour, so it costs nothing of the hour's allowance.
    /// </summary>
    public RateLimiter CreateLimiter() => RateLimiter.CreateChained(
        new ConcurrencyLimiter(new() { PermitLimit = AtOnce, QueueLimit = 0 }),
        new SlidingWindowRateLimiter(new()
        {
            PermitLimit = PerHour,
            Window = TimeSpan.FromHours(1),
            SegmentsPerWindow = 6,
            QueueLimit = 0,
            AutoReplenishment = true,
        }));
}

public static class WritingLimitServices
{
    public static IServiceCollection AddWritingLimit(this IServiceCollection services, IConfiguration config)
    {
        var limit = config.GetSection("WritingLimit").Get<WritingLimit>() ?? new();
        if (limit.PerHour < 1 || limit.AtOnce < 1)
            throw new InvalidOperationException("WritingLimit:PerHour and WritingLimit:AtOnce must each be at least 1.");

        // One limiter, so the limit is the app's, whoever asks.
        return services.AddKeyedSingleton(WritingLimit.Limiter, (_, _) => limit.CreateLimiter());
    }

    /// <summary>
    /// Counts each request against the writing limit before it is answered, and keeps its place among those in
    /// progress until the answer has been sent. A request over the limit is answered 429, with Retry-After when the
    /// hour's allowance is spent.
    /// </summary>
    /// <param name="writesNothing">
    /// Says, before anything is counted, that this request will be answered without asking the model, so it is not
    /// counted at all.
    /// </param>
    public static RouteHandlerBuilder LimitWriting(
        this RouteHandlerBuilder endpoint, Func<EndpointFilterInvocationContext, Task<bool>>? writesNothing = null) =>
        endpoint.AddEndpointFilter(async (context, next) =>
        {
            if (writesNothing is not null && await writesNothing(context)) return await next(context);

            var http = context.HttpContext;
            using var lease = http.RequestServices.GetRequiredKeyedService<RateLimiter>(WritingLimit.Limiter).AttemptAcquire();
            if (!lease.IsAcquired)
            {
                if (lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    http.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            }
            return await next(context);
        });
}
