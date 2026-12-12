using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace Lapillos;

/// <summary>
/// How much the model may be asked to write, across the whole app: the requests that cost money, for exploring a
/// Concept, telling more about it and suggesting more Related Topics. Set in the section <c>WritingLimit</c>.
/// A request over the limit is answered 429 and nothing is written.
/// </summary>
public class WritingLimit
{
    /// <summary>The name of the rate-limiting policy that the paid endpoints require.</summary>
    public const string Policy = "writing";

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

        return services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = (context, _) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    context.HttpContext.Response.Headers.RetryAfter =
                        ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                return ValueTask.CompletedTask;
            };
            // One partition, so the limit is the app's, whoever asks.
            o.AddPolicy(WritingLimit.Policy, _ => RateLimitPartition.Get(0, _ => limit.CreateLimiter()));
        });
    }
}
