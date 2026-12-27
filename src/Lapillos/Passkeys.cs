using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Threading.RateLimiting;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>
/// A passkey a Person added, in Links mode: what the browser gave when it was made, kept so that the server can check
/// the passkey's signature when they sign in with it. docs/sign-in-and-sharing.md has the design.
/// </summary>
public class Passkey
{
    public Guid Id { get; set; }
    public Guid PersonId { get; set; }

    /// <summary>The passkey's own id, as the browser gives it. Unique.</summary>
    public byte[] CredentialId { get; set; } = [];

    public byte[] PublicKey { get; set; } = [];

    /// <summary>Made from the device that added it, such as "Safari on iPhone", until the Person renames it.</summary>
    public string Name { get; set; } = "";

    public DateTime CreatedAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
    public uint SignCount { get; set; }
    public string[] Transports { get; set; } = [];
    public bool IsUserVerified { get; set; }
    public bool IsBackupEligible { get; set; }
    public bool IsBackedUp { get; set; }
    public byte[] AttestationObject { get; set; } = [];
    public byte[] ClientDataJson { get; set; } = [];

    /// <summary>The model of authenticator, where it says, such as a password manager's.</summary>
    public byte[]? Aaguid { get; set; }

    public UserPasskeyInfo Info() => new(
        CredentialId, PublicKey, new DateTimeOffset(CreatedAt), SignCount, Transports, IsUserVerified, IsBackupEligible,
        IsBackedUp, AttestationObject, ClientDataJson)
    {
        Name = Name,
        Aaguid = Aaguid,
    };
}

public static class PasskeyCodes
{
    /// <summary>409: passkeys can't be used at this address, such as plain HTTP or an IP address.</summary>
    public const string PasskeysUnavailable = "passkeysUnavailable";

    /// <summary>400: the browser's answer didn't check out, the request has run out, or the passkey isn't one we know.</summary>
    public const string PasskeyRefused = "passkeyRefused";

    /// <summary>403: the session is too old to add a passkey. Signing in again lets them.</summary>
    public const string SignInAgain = "signInAgain";

    /// <summary>409: the Person has as many passkeys as they may.</summary>
    public const string TooManyPasskeys = "tooManyPasskeys";

    /// <summary>429: too many passkey sign-ins from one client.</summary>
    public const string PasskeyLimit = "passkeyLimit";
}

/// <param name="Id">The passkey's id in Lapillos, for renaming or removing it.</param>
/// <param name="BackedUp">Whether the passkey is synced, such as by a password manager, so that it outlives one device.</param>
public record PasskeyView(Guid Id, string Name, DateTime CreatedAt, DateTime? LastUsedAt, bool BackedUp)
{
    public static PasskeyView Of(Passkey p) => new(p.Id, p.Name, p.CreatedAt, p.LastUsedAt, p.IsBackedUp);
}

/// <param name="Ceremony">Posted back once with the browser's answer, within five minutes.</param>
/// <param name="Options">What to pass to the browser's <c>navigator.credentials.create</c> or <c>get</c>, as JSON.</param>
public record PasskeyOptionsView(string Ceremony, JsonElement Options);

/// <param name="Credential">The browser's answer, as <c>PublicKeyCredential.toJSON()</c> gives it.</param>
public record PasskeyRequest(string? Ceremony, JsonElement? Credential);

/// <param name="Deleted">How many passkeys were removed.</param>
public record PasskeysDeleted(int Deleted);

/// <summary>
/// The state of each passkey request between its options and the browser's answer, kept here for five minutes under a
/// random id, and given back once. One server, so memory is enough; a restart only makes someone ask again.
/// </summary>
public sealed class PasskeyCeremonies(TimeProvider time)
{
    public const int Most = 1000;

    private readonly ConcurrentDictionary<string, Ceremony> open = new(StringComparer.Ordinal);

    /// <param name="SessionId">For adding a passkey, the session that asked; empty for signing in.</param>
    private sealed record Ceremony(string State, Guid? SessionId, DateTime ExpiresAt);

    /// <returns>The ceremony's id, or null when too many are open.</returns>
    public string? Start(string state, Guid? sessionId)
    {
        var now = time.GetUtcNow().UtcDateTime;
        if (open.Count >= Most)
        {
            foreach (var (key, ceremony) in open)
            {
                if (ceremony.ExpiresAt <= now)
                {
                    open.TryRemove(key, out _);
                }
            }

            if (open.Count >= Most)
            {
                return null;
            }
        }

        string id = Tokens.New();
        open[id] = new Ceremony(state, sessionId, now + Passkeys.Timeout);
        return id;
    }

    /// <summary>The ceremony's state, once only, if it hasn't run out and is the same session's.</summary>
    public string? Finish(string? id, Guid? sessionId) =>
        id is not null && open.TryRemove(id, out var ceremony)
            && ceremony.ExpiresAt > time.GetUtcNow().UtcDateTime && ceremony.SessionId == sessionId
            ? ceremony.State
            : null;
}

/// <summary>
/// What ASP.NET Core's passkey handler reads through its <see cref="UserManager{TUser}"/>: People and their Passkeys, from
/// Lapillos's own tables. Nothing else of ASP.NET Core Identity is used, and this store writes nothing: the routes do.
/// </summary>
public sealed class PasskeyStore(LapillosDb db) : IUserPasskeyStore<Person>
{
    public void Dispose()
    {
        // The database is the request's, and disposed with it.
    }

    public Task<string> GetUserIdAsync(Person user, CancellationToken cancellationToken) => Task.FromResult(user.Id.ToString());

    public Task<string?> GetUserNameAsync(Person user, CancellationToken cancellationToken) => Task.FromResult(user.Email);

    public Task<string?> GetNormalizedUserNameAsync(Person user, CancellationToken cancellationToken) => Task.FromResult(user.Email);

    public Task SetUserNameAsync(Person user, string? userName, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task SetNormalizedUserNameAsync(Person user, string? normalizedName, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<IdentityResult> CreateAsync(Person user, CancellationToken cancellationToken) => throw Unused();

    public Task<IdentityResult> UpdateAsync(Person user, CancellationToken cancellationToken) => throw Unused();

    public Task<IdentityResult> DeleteAsync(Person user, CancellationToken cancellationToken) => throw Unused();

    public async Task<Person?> FindByIdAsync(string userId, CancellationToken cancellationToken) =>
        Guid.TryParse(userId, out var id)
            ? await db.People.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id && p.RemovedAt == null, cancellationToken)
            : null;

    public Task<Person?> FindByNameAsync(string normalizedUserName, CancellationToken cancellationToken) =>
        Task.FromResult<Person?>(null);

    public Task AddOrUpdatePasskeyAsync(Person user, UserPasskeyInfo passkey, CancellationToken cancellationToken) => throw Unused();

    public Task RemovePasskeyAsync(Person user, byte[] credentialId, CancellationToken cancellationToken) => throw Unused();

    public async Task<IList<UserPasskeyInfo>> GetPasskeysAsync(Person user, CancellationToken cancellationToken) =>
        [.. (await db.Passkeys.AsNoTracking().Where(p => p.PersonId == user.Id).ToListAsync(cancellationToken)).Select(p => p.Info())];

    public async Task<Person?> FindByPasskeyIdAsync(byte[] credentialId, CancellationToken cancellationToken) =>
        await db.Passkeys.Where(k => k.CredentialId == credentialId)
            .Join(db.People.Where(p => p.RemovedAt == null), k => k.PersonId, p => p.Id, (_, p) => p)
            .AsNoTracking().FirstOrDefaultAsync(cancellationToken);

    public async Task<UserPasskeyInfo?> FindPasskeyAsync(Person user, byte[] credentialId, CancellationToken cancellationToken) =>
        (await db.Passkeys.AsNoTracking().FirstOrDefaultAsync(k => k.PersonId == user.Id && k.CredentialId == credentialId, cancellationToken))?.Info();

    private static NotSupportedException Unused() => new("Lapillos keeps People and Passkeys itself.");
}

/// <summary>
/// Passkeys, in Links mode: a Person adds them while signed in, and signs in again with one. ASP.NET Core's own
/// <see cref="PasskeyHandler{TUser}"/> makes the options and checks the browser's answers.
/// </summary>
public static class Passkeys
{
    /// <summary>How long the browser has to answer.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(5);

    /// <summary>How long after signing in a session may add a passkey.</summary>
    public static readonly TimeSpan AddWithin = TimeSpan.FromMinutes(10);

    public const int MostPerPerson = 10;

    /// <summary>How many times a minute one client may ask to sign in with a passkey.</summary>
    public const int SignInsPerMinute = 20;

    /// <summary>
    /// Whether passkeys can be used: in Links mode, at an address with a host name, over HTTPS or at <c>localhost</c>,
    /// as browsers make and use passkeys only there.
    /// </summary>
    public static bool Usable(SignInSettings settings) =>
        settings.Mode == SignInMode.Links
        && Uri.TryCreate(settings.PublicUrl, UriKind.Absolute, out var url)
        && url.HostNameType == UriHostNameType.Dns
        && (url.Scheme == Uri.UriSchemeHttps || url.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether a passkey was made at this address's host, as it works at no other. A backup may be from another.</summary>
    public static bool IsFor(SignInSettings settings, Passkey passkey)
    {
        try
        {
            using var made = JsonDocument.Parse(passkey.ClientDataJson);
            return made.RootElement.TryGetProperty("origin", out var origin)
                && Uri.TryCreate(origin.GetString(), UriKind.Absolute, out var from)
                && Uri.TryCreate(settings.PublicUrl, UriKind.Absolute, out var here)
                && from.Host.Equals(here.Host, StringComparison.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static IServiceCollection AddPasskeys(this IServiceCollection services, SignInSettings settings)
    {
        services.AddIdentityCore<Person>();
        services.AddScoped<IUserStore<Person>, PasskeyStore>();
        services.AddScoped<IPasskeyHandler<Person>, PasskeyHandler<Person>>();
        services.AddSingleton<PasskeyCeremonies>();
        services.AddKeyedSingleton(nameof(Passkeys), (s, _) => PartitionedRateLimiter.Create<HttpContext, string>(http =>
            RateLimitPartition.GetSlidingWindowLimiter(s.GetRequiredService<ClientAddresses>().Of(http), _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = SignInsPerMinute,
                Window = TimeSpan.FromMinutes(1),
                SegmentsPerWindow = 6,
                QueueLimit = 0,
                AutoReplenishment = true,
            })));

        string? origin = Uri.TryCreate(settings.PublicUrl, UriKind.Absolute, out var url) ? url.GetLeftPart(UriPartial.Authority) : null;
        return services.Configure<IdentityPasskeyOptions>(options =>
        {
            options.ServerDomain = url?.Host;
            options.AuthenticatorTimeout = Timeout;
            options.ResidentKeyRequirement = "required";
            options.UserVerificationRequirement = "required";

            // Only the address people use, from a page of its own, not inside another site's.
            options.ValidateOrigin = context => ValueTask.FromResult(
                origin is not null && !context.CrossOrigin && string.Equals(context.Origin, origin, StringComparison.Ordinal));
        });
    }

    public static void MapPasskeys(this IEndpointRouteBuilder app)
    {
        var mine = app.MapGroup("/api/me/passkeys").AddEndpointFilter(RefuseOutsideLinksMode);

        mine.MapGet("", async (CurrentPerson me, LapillosDb db, CancellationToken ct) =>
            Results.Json((await db.Passkeys.AsNoTracking().Where(p => p.PersonId == me.Id).OrderBy(p => p.CreatedAt).ToListAsync(ct))
                .Select(PasskeyView.Of), SignIn.Json));

        mine.MapPost("options", AddOptionsAsync);
        mine.MapPost("", AddAsync);

        mine.MapPut("{id:guid}", async (Guid id, NameRequest request, CurrentPerson me, LapillosDb db, CancellationToken ct) =>
        {
            if (Name(request.Name) is not { } name)
            {
                return SignIn.Problem(StatusCodes.Status400BadRequest, SignInCodes.NameInvalid,
                    $"Give the passkey a name, of {People.MaxDevice} characters at most.");
            }

            var passkey = await db.Passkeys.FirstOrDefaultAsync(p => p.Id == id && p.PersonId == me.Id, ct);
            if (passkey is null)
            {
                return Results.NotFound();
            }

            passkey.Name = name;
            await db.SaveChangesAsync(ct);
            return Results.Json(PasskeyView.Of(passkey), SignIn.Json);
        });

        mine.MapDelete("{id:guid}", async (Guid id, CurrentPerson me, LapillosDb db, CancellationToken ct) =>
            await db.Passkeys.Where(p => p.Id == id && p.PersonId == me.Id).ExecuteDeleteAsync(ct) > 0
                ? Results.NoContent()
                : Results.NotFound());

        var signIn = app.MapGroup("/api/sign-in/passkey").OpenToAll()
            .AddEndpointFilter(RefuseOutsideLinksMode)
            .AddEndpointFilter(LimitSignIns);
        signIn.MapPost("options", SignInOptionsAsync);
        signIn.MapPost("", SignInAsync);

        app.MapGroup("/api/admin").AdminOnly().MapDelete("people/{id:guid}/passkeys", async (Guid id, LapillosDb db, CancellationToken ct) =>
            await db.People.AnyAsync(p => p.Id == id, ct)
                ? Results.Json(new PasskeysDeleted(await db.Passkeys.Where(p => p.PersonId == id).ExecuteDeleteAsync(ct)), SignIn.Json)
                : Results.NotFound());
    }

    private static async Task<IResult> AddOptionsAsync(
        HttpContext http, CurrentPerson me, LapillosDb db, IPasskeyHandler<Person> handler, PasskeyCeremonies ceremonies,
        TimeProvider time, CancellationToken ct)
    {
        if (await RefuseToAddAsync(me, db, time, ct) is { } refused)
        {
            return refused;
        }

        var options = await handler.MakeCreationOptionsAsync(
            new PasskeyUserEntity { Id = me.Id.ToString(), Name = me.Email ?? me.Name, DisplayName = me.Name }, http);
        return Options(ceremonies.Start(options.AttestationState ?? "", me.SessionId), options.CreationOptionsJson);
    }

    private static async Task<IResult> AddAsync(
        PasskeyRequest request, HttpContext http, CurrentPerson me, LapillosDb db, IPasskeyHandler<Person> handler,
        PasskeyCeremonies ceremonies, TimeProvider time, CancellationToken ct)
    {
        if (await RefuseToAddAsync(me, db, time, ct) is { } refused)
        {
            return refused;
        }

        if (ceremonies.Finish(request.Ceremony, me.SessionId) is not { } state || request.Credential is not { } credential)
        {
            return Refused("Adding the passkey took too long, or was already done. Try again.");
        }

        var result = await handler.PerformAttestationAsync(new PasskeyAttestationContext
        {
            HttpContext = http,
            CredentialJson = credential.GetRawText(),
            AttestationState = state,
        });
        if (!result.Succeeded || result.UserEntity.Id != me.Id.ToString())
        {
            return Refused("Your device's passkey couldn't be checked. Try again.");
        }

        var info = result.Passkey;
        var passkey = new Passkey
        {
            Id = Guid.CreateVersion7(),
            PersonId = me.Id,
            CredentialId = info.CredentialId,
            PublicKey = info.PublicKey,
            Name = People.Device(http.Request.Headers.UserAgent.ToString()),
            CreatedAt = time.GetUtcNow().UtcDateTime,
            SignCount = info.SignCount,
            Transports = info.Transports ?? [],
            IsUserVerified = info.IsUserVerified,
            IsBackupEligible = info.IsBackupEligible,
            IsBackedUp = info.IsBackedUp,
            AttestationObject = info.AttestationObject,
            ClientDataJson = info.ClientDataJson,
            Aaguid = info.Aaguid,
        };
        db.Passkeys.Add(passkey);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The handler leaves out passkeys the Person already has; one of anybody else's can't be added either.
            return Refused("That passkey is already added.");
        }

        return Results.Json(PasskeyView.Of(passkey), SignIn.Json, statusCode: StatusCodes.Status201Created);
    }

    /// <summary>Options for any passkey of this site, so that the browser offers them all and nobody's address is needed.</summary>
    private static async Task<IResult> SignInOptionsAsync(HttpContext http, IPasskeyHandler<Person> handler, PasskeyCeremonies ceremonies)
    {
        var options = await handler.MakeRequestOptionsAsync(null, http);
        return Options(ceremonies.Start(options.AssertionState ?? "", null), options.RequestOptionsJson);
    }

    /// <summary>
    /// Checks the browser's answer and makes a session, as a sign-in link does. A removed Person's passkey, one nobody
    /// has, and one that doesn't check out all get the same answer.
    /// </summary>
    private static async Task<IResult> SignInAsync(
        PasskeyRequest request, HttpContext http, LapillosDb db, SignInSettings settings, IPasskeyHandler<Person> handler,
        PasskeyCeremonies ceremonies, TimeProvider time, CancellationToken ct)
    {
        if (ceremonies.Finish(request.Ceremony, null) is not { } state || request.Credential is not { } credential)
        {
            return Refused("Signing in took too long, or was already done. Try again.");
        }

        var result = await handler.PerformAssertionAsync(new PasskeyAssertionContext
        {
            HttpContext = http,
            CredentialJson = credential.GetRawText(),
            AssertionState = state,
        });
        if (!result.Succeeded)
        {
            return Refused("That passkey didn't sign you in. Try another, or ask for a sign-in link.");
        }

        var now = time.GetUtcNow().UtcDateTime;
        var used = result.Passkey;
        var person = result.User;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // Its counter only goes up, so that a copied passkey shows itself: the handler checked it against the stored one.
        int updated = await db.Passkeys
            .Where(p => p.PersonId == person.Id && p.CredentialId == used.CredentialId && p.SignCount <= used.SignCount
                && db.People.Any(q => q.Id == person.Id && q.RemovedAt == null))
            .ExecuteUpdateAsync(s => s
                .SetProperty(p => p.SignCount, used.SignCount)
                .SetProperty(p => p.IsBackedUp, used.IsBackedUp)
                .SetProperty(p => p.LastUsedAt, now), ct);
        if (updated == 0)
        {
            return Refused("That passkey didn't sign you in. Try another, or ask for a sign-in link.");
        }

        var sessionId = await Sessions.StartAsync(db, http, settings, person.Id, HowSignedIn.Passkey, now, ct);
        await transaction.CommitAsync(ct);

        var current = CurrentPerson.Of(person, sessionId);
        CurrentPerson.Set(http, current);
        return Results.Json(PersonView.Of(current), SignIn.Json);
    }

    /// <summary>A session may add a passkey only soon after signing in, and a Person only so many.</summary>
    private static async Task<IResult?> RefuseToAddAsync(CurrentPerson me, LapillosDb db, TimeProvider time, CancellationToken ct)
    {
        var signedInAt = await db.Sessions.Where(s => s.Id == me.SessionId).Select(s => (DateTime?)s.CreatedAt).FirstOrDefaultAsync(ct);
        if (signedInAt is null || signedInAt.Value + AddWithin < time.GetUtcNow().UtcDateTime)
        {
            return SignIn.Problem(StatusCodes.Status403Forbidden, PasskeyCodes.SignInAgain,
                "To add a passkey, sign in again first, then add it within 10 minutes.");
        }

        if (await db.Passkeys.CountAsync(p => p.PersonId == me.Id, ct) >= MostPerPerson)
        {
            return SignIn.Problem(StatusCodes.Status409Conflict, PasskeyCodes.TooManyPasskeys,
                $"You have {MostPerPerson} passkeys, the most you can have. Remove one to add another.");
        }

        return null;
    }

    private static IResult Options(string? ceremony, string json) => ceremony is null
        ? SignIn.Problem(StatusCodes.Status429TooManyRequests, PasskeyCodes.PasskeyLimit,
            "Too many people are signing in with passkeys just now. Try again in a minute.")
        : Results.Json(new PasskeyOptionsView(ceremony, JsonDocument.Parse(json).RootElement.Clone()), SignIn.Json);

    private static IResult Refused(string message) =>
        SignIn.Problem(StatusCodes.Status400BadRequest, PasskeyCodes.PasskeyRefused, message);

    private static string? Name(string? name)
    {
        string? tidy = name?.Trim();
        return string.IsNullOrEmpty(tidy) || tidy.Length > People.MaxDevice || tidy.Any(char.IsControl) ? null : tidy;
    }

    private static ValueTask<object?> RefuseOutsideLinksMode(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var settings = context.HttpContext.RequestServices.GetRequiredService<SignInSettings>();
        if (settings.Mode != SignInMode.Links)
        {
            return ValueTask.FromResult<object?>(SignIn.Problem(StatusCodes.Status409Conflict, SignInCodes.NotInThisMode,
                settings.Mode == SignInMode.Access
                    ? "With Cloudflare Access, Access signs people in: there are no passkeys."
                    : "With no sign-in, there are no passkeys: everyone is the owner."));
        }

        if (!Usable(settings))
        {
            return ValueTask.FromResult<object?>(SignIn.Problem(StatusCodes.Status409Conflict, PasskeyCodes.PasskeysUnavailable,
                "Passkeys work only at an https:// address with a name, which this Lapillos doesn't have."));
        }

        return next(context);
    }

    private static async ValueTask<object?> LimitSignIns(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var limiter = http.RequestServices.GetRequiredKeyedService<PartitionedRateLimiter<HttpContext>>(nameof(Passkeys));
        using var lease = limiter.AttemptAcquire(http);
        if (!lease.IsAcquired)
        {
            var wait = lease.TryGetMetadata(MetadataName.RetryAfter, out var after) ? after : TimeSpan.FromMinutes(1);
            http.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
            return SignIn.Problem(StatusCodes.Status429TooManyRequests, PasskeyCodes.PasskeyLimit,
                "Too many passkey sign-ins from here. Try again in a minute.");
        }

        return await next(context);
    }
}
