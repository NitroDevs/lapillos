using System.Collections.Concurrent;
using System.Globalization;
using System.Threading.RateLimiting;

namespace Lapillos;

/// <summary>
/// How much the model may be asked to write: the requests that cost money, for exploring a Concept, telling more about
/// it, suggesting more Related Topics, answering a question, making part of an answer a topic of its own and writing a
/// Concept afresh. Set in the section <c>WritingLimit</c>, for the whole app, and in <c>WritingLimit:PerPerson</c>, for
/// each Person, which is checked first. A request over either limit is answered 429 and nothing is written.
/// </summary>
public class WritingLimit
{
    /// <summary>
    /// Requests in any hour, counted in ten-minute steps. Writing a Concept afresh counts once for each of its Sections.
    /// </summary>
    public int PerHour { get; set; } = 300;

    /// <summary>Requests being answered at the same time.</summary>
    public int AtOnce { get; set; } = 6;

    /// <summary>Each Person's own limit, under the app's. Only the app's applies with no sign-in, where everyone is the
    /// owner.</summary>
    public PersonWritingLimit PerPerson { get; set; } = new();

    /// <summary>
    /// One limiter for the whole app. A request waiting on others in progress is turned away before it is counted
    /// against the hour, so it costs nothing of the hour's allowance. Asked for several permits, it takes that many of the
    /// hour's allowance, and one place among the requests in progress.
    /// </summary>
    public RateLimiter CreateLimiter() => new AppLimiter(PerHour, AtOnce);

    internal sealed class AppLimiter(int perHour, int atOnce) : RateLimiter
    {
        private readonly ConcurrencyLimiter _atOnce = new(new() { PermitLimit = atOnce, QueueLimit = 0 });
        private readonly SlidingWindowRateLimiter _hour = new(new()
        {
            PermitLimit = perHour,
            Window = TimeSpan.FromHours(1),
            SegmentsPerWindow = 6,
            QueueLimit = 0,
            AutoReplenishment = true,
        });

        public override TimeSpan? IdleDuration =>
            _atOnce.IdleDuration is { } a && _hour.IdleDuration is { } b ? (a < b ? a : b) : null;

        public override RateLimiterStatistics? GetStatistics() => _hour.GetStatistics();

        /// <summary>Whether a request for this many permits would be let through now. Nothing is taken.</summary>
        public bool CanTake(int permitCount) =>
            permitCount <= perHour
            && (permitCount == 0 || _atOnce.GetStatistics()?.CurrentAvailablePermits >= 1)
            && _hour.GetStatistics()?.CurrentAvailablePermits >= permitCount;

        protected override RateLimitLease AttemptAcquireCore(int permitCount)
        {
            var place = _atOnce.AttemptAcquire(permitCount == 0 ? 0 : 1);
            if (!place.IsAcquired)
            {
                return place;
            }
            // More than the hour ever allows can never be written, so there is no time to say to try again.
            if (permitCount > perHour)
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

/// <summary>Each Person's own writing limit, in the section <c>WritingLimit:PerPerson</c>.</summary>
public class PersonWritingLimit
{
    /// <summary>Requests in any hour, as for the app's.</summary>
    public int PerHour { get; set; } = 120;

    /// <summary>Requests being answered at the same time.</summary>
    public int AtOnce { get; set; } = 3;
}

/// <summary>Which writing limit turned a request away, as the api's <c>code</c>.</summary>
public static class WritingLimitCodes
{
    /// <summary>429: the Person's own limit.</summary>
    public const string PersonLimit = "personLimit";

    /// <summary>429: the app's limit, for everyone.</summary>
    public const string AppLimit = "appLimit";

    /// <summary>429: the Person has spent what they may today.</summary>
    public const string PersonDailyCap = "personDailyCap";

    /// <summary>429: everyone together has spent what the app may today.</summary>
    public const string AppDailyCap = "appDailyCap";
}

/// <summary>
/// The app's writing limit, and each Person's beneath it. A request is checked against the Person's limit first, then
/// the app's, and is counted against both only when both let it through, so a request one turns away costs nothing of
/// the other's.
/// </summary>
public sealed class WritingLimiter : IDisposable
{
    private readonly WritingLimit limit;
    private readonly WritingLimit.AppLimiter app;
    private readonly ConcurrentDictionary<Guid, WritingLimit.AppLimiter> people = new();
    private readonly Lock gate = new();

    public WritingLimiter(WritingLimit limit)
    {
        this.limit = limit;
        app = new(limit.PerHour, limit.AtOnce);
    }

    /// <summary>
    /// Takes a place among the requests in progress, and this many of the hour's allowance, for the Person asking.
    /// </summary>
    /// <param name="person">The Person asking, or null to check the app's limit alone, as with no sign-in.</param>
    /// <returns>A lease to hold until the answer has been sent, and, when it isn't acquired, which limit refused it.</returns>
    public (RateLimitLease Lease, string? Refusal) Take(Guid? person, int permitCount)
    {
        var own = person is { } id
            ? people.GetOrAdd(id, _ => new(limit.PerPerson.PerHour, limit.PerPerson.AtOnce))
            : null;
        lock (gate)
        {
            // Only this method takes from these limiters, so what can be taken now is taken below.
            if (own is not null && !own.CanTake(permitCount))
            {
                return (own.AttemptAcquire(permitCount), WritingLimitCodes.PersonLimit);
            }

            if (!app.CanTake(permitCount))
            {
                return (app.AttemptAcquire(permitCount), WritingLimitCodes.AppLimit);
            }

            var mine = own?.AttemptAcquire(permitCount);
            var everyone = app.AttemptAcquire(permitCount);
            return (new Both(mine, everyone), null);
        }
    }

    public void Dispose()
    {
        app.Dispose();
        foreach (var limiter in people.Values)
        {
            limiter.Dispose();
        }
    }

    private sealed class Both(RateLimitLease? mine, RateLimitLease everyone) : RateLimitLease
    {
        public override bool IsAcquired => (mine?.IsAcquired ?? true) && everyone.IsAcquired;
        public override IEnumerable<string> MetadataNames => [];

        public override bool TryGetMetadata(string metadataName, out object? metadata)
        {
            metadata = null;
            return false;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                mine?.Dispose();
                everyone.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

public static class WritingLimitServices
{
    public static IServiceCollection AddWritingLimit(this IServiceCollection services, IConfiguration config)
    {
        var limit = config.GetSection("WritingLimit").Get<WritingLimit>() ?? new();
        if (limit.PerHour < 1 || limit.AtOnce < 1 || limit.PerPerson.PerHour < 1 || limit.PerPerson.AtOnce < 1)
        {
            throw new InvalidOperationException(
                "WritingLimit:PerHour, WritingLimit:AtOnce, WritingLimit:PerPerson:PerHour and WritingLimit:PerPerson:AtOnce must each be at least 1.");
        }

        // One limiter, so the app's limit is shared by everyone, and each Person's by all their requests.
        return services.AddSingleton(new WritingLimiter(limit))
            .AddSingleton(DailyCapSettings.Read(config))
            .AddSingleton<DailyCap>();
    }

    /// <summary>
    /// Counts each request against the writing limits, the Person's and the app's, before it is answered, and keeps its
    /// place among those in progress until the answer has been sent. A request over a limit is answered 429, with the
    /// limit as its <c>code</c>, and Retry-After when the hour's allowance is spent. With no sign-in, where everyone is
    /// the one owner, only the app's limit applies. Once a Daily cap is reached, a request is refused before it is counted
    /// against either limit, also 429 with a <c>code</c> of its own, and Retry-After until the day ends.
    /// </summary>
    /// <param name="writesNothing">
    /// Says, before anything is counted, that this request will be answered without asking the model, so it is not
    /// counted at all.
    /// </param>
    /// <param name="pieces">
    /// How many times the request counts against the hour, for one that writes several Sections. Once when not given.
    /// </param>
    /// <param name="spends">
    /// False for a request that is limited but never asks the model, such as reading a page to add: a Daily cap doesn't
    /// stop it.
    /// </param>
    public static RouteHandlerBuilder LimitWriting(
        this RouteHandlerBuilder endpoint, Func<EndpointFilterInvocationContext, Task<bool>>? writesNothing = null,
        Func<EndpointFilterInvocationContext, Task<int>>? pieces = null, bool spends = true) =>
        endpoint.AddEndpointFilter(async (context, next) =>
        {
            if (writesNothing is not null && await writesNothing(context))
            {
                return await next(context);
            }

            var http = context.HttpContext;
            if (spends && await http.RequestServices.GetRequiredService<DailyCap>()
                    .ReachedAsync(CurrentPerson.Of(http).Id, http.RequestAborted) is { } reached)
            {
                RetryAfter(http, reached.ResetsAt - http.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime);
                return SignIn.Problem(StatusCodes.Status429TooManyRequests, reached.Code, reached.Message);
            }

            int count = pieces is null ? 1 : Math.Max(1, await pieces(context));
            var person = http.RequestServices.GetRequiredService<SignInSettings>().Mode == SignInMode.None
                ? null
                : CurrentPerson.Find(http)?.Id;
            var (lease, refusal) = http.RequestServices.GetRequiredService<WritingLimiter>().Take(person, count);
            using var _ = lease;
            if (!lease.IsAcquired)
            {
                if (lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    RetryAfter(http, retryAfter);
                }

                return refusal == WritingLimitCodes.PersonLimit
                    ? SignIn.Problem(StatusCodes.Status429TooManyRequests, refusal,
                        "You have reached your own limit on writing for now. Try again soon.")
                    : SignIn.Problem(StatusCodes.Status429TooManyRequests, WritingLimitCodes.AppLimit,
                        "Lapillos is writing as much as it may for now, for everyone. Try again soon.");
            }
            return await next(context);
        });

    /// <summary>Says when to try again, in whole seconds, and at least one, as the wait may have ended meanwhile.</summary>
    private static void RetryAfter(HttpContext http, TimeSpan wait) =>
        http.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
}
