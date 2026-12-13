using System.Globalization;
using System.Threading.RateLimiting;

namespace Lapillos;

/// <summary>
/// How much the model may be asked to write, across the whole app: the requests that cost money, for exploring a
/// Concept, telling more about it, suggesting more Related Topics, answering a question, making part of an answer
/// a topic of its own and writing a Concept afresh. Set in the section <c>WritingLimit</c>.
/// A request over the limit is answered 429 and nothing is written.
/// </summary>
public class WritingLimit
{
    /// <summary>The key of the app's one writing limiter among the services.</summary>
    public const string Limiter = "writing";

    /// <summary>
    /// Requests in any hour, counted in ten-minute steps. Writing a Concept afresh counts once for each of its Sections.
    /// </summary>
    public int PerHour { get; set; } = 60;

    /// <summary>Requests being answered at the same time.</summary>
    public int AtOnce { get; set; } = 4;

    /// <summary>
    /// One limiter for the whole app. A request waiting on others in progress is turned away before it is counted
    /// against the hour, so it costs nothing of the hour's allowance. Asked for several permits, it takes that many of the
    /// hour's allowance, and one place among the requests in progress.
    /// </summary>
    public RateLimiter CreateLimiter() => new AppLimiter(this);

    private sealed class AppLimiter(WritingLimit limit) : RateLimiter
    {
        private readonly ConcurrencyLimiter _atOnce = new(new() { PermitLimit = limit.AtOnce, QueueLimit = 0 });
        private readonly SlidingWindowRateLimiter _hour = new(new()
        {
            PermitLimit = limit.PerHour,
            Window = TimeSpan.FromHours(1),
            SegmentsPerWindow = 6,
            QueueLimit = 0,
            AutoReplenishment = true,
        });

        public override TimeSpan? IdleDuration =>
            _atOnce.IdleDuration is { } a && _hour.IdleDuration is { } b ? (a < b ? a : b) : null;

        public override RateLimiterStatistics? GetStatistics() => _hour.GetStatistics();

        protected override RateLimitLease AttemptAcquireCore(int permitCount)
        {
            var place = _atOnce.AttemptAcquire(permitCount == 0 ? 0 : 1);
            if (!place.IsAcquired)
            {
                return place;
            }
            // More than the hour ever allows can never be written, so there is no time to say to try again.
            if (permitCount > limit.PerHour)
            {
                place.Dispose();
                return new Refused();
            }
            var allowance = _hour.AttemptAcquire(permitCount);
            if (allowance.IsAcquired)
            {
                return new Both(place, allowance);
            }

            place.Dispose();
            return allowance;
        }

        protected override ValueTask<RateLimitLease> AcquireAsyncCore(int permitCount, CancellationToken cancellationToken) =>
            ValueTask.FromResult(AttemptAcquireCore(permitCount));

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _atOnce.Dispose();
                _hour.Dispose();
            }
            base.Dispose(disposing);
        }

        private sealed class Both(RateLimitLease place, RateLimitLease allowance) : RateLimitLease
        {
            public override bool IsAcquired => true;
            public override IEnumerable<string> MetadataNames => allowance.MetadataNames;
            public override bool TryGetMetadata(string metadataName, out object? metadata) =>
                allowance.TryGetMetadata(metadataName, out metadata);

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    place.Dispose();
                    allowance.Dispose();
                }
                base.Dispose(disposing);
            }
        }

        private sealed class Refused : RateLimitLease
        {
            public override bool IsAcquired => false;
            public override IEnumerable<string> MetadataNames => [];
            public override bool TryGetMetadata(string metadataName, out object? metadata)
            {
                metadata = null;
                return false;
            }
        }
    }
}

public static class WritingLimitServices
{
    public static IServiceCollection AddWritingLimit(this IServiceCollection services, IConfiguration config)
    {
        var limit = config.GetSection("WritingLimit").Get<WritingLimit>() ?? new();
        if (limit.PerHour < 1 || limit.AtOnce < 1)
        {
            throw new InvalidOperationException("WritingLimit:PerHour and WritingLimit:AtOnce must each be at least 1.");
        }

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
    /// <param name="pieces">
    /// How many times the request counts against the hour, for one that writes several Sections. Once when not given.
    /// </param>
    public static RouteHandlerBuilder LimitWriting(
        this RouteHandlerBuilder endpoint, Func<EndpointFilterInvocationContext, Task<bool>>? writesNothing = null,
        Func<EndpointFilterInvocationContext, Task<int>>? pieces = null) =>
        endpoint.AddEndpointFilter(async (context, next) =>
        {
            if (writesNothing is not null && await writesNothing(context))
            {
                return await next(context);
            }

            var http = context.HttpContext;
            int count = pieces is null ? 1 : Math.Max(1, await pieces(context));
            using var lease = http.RequestServices.GetRequiredKeyedService<RateLimiter>(WritingLimit.Limiter).AttemptAcquire(count);
            if (!lease.IsAcquired)
            {
                if (lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    http.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                }

                return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            }
            return await next(context);
        });
}
