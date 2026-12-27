using System.Globalization;
using System.Reflection;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>How people get in: nobody signs in, Cloudflare Access signs them in, or the app's own one-time links do.</summary>
public enum SignInMode
{
    None,
    Access,
    Links,
}

/// <summary>The settings in the section <c>SignIn</c>. docs/sign-in-and-sharing.md says what each does.</summary>
public sealed class SignInSettings
{
    public const string SecureCookie = "__Host-lapillos";
    public const string PlainCookie = "lapillos";

    public SignInMode Mode { get; init; }

    /// <summary>The address people use, without a closing slash, such as <c>https://lapillos.example.com</c>.</summary>
    public string? PublicUrl { get; init; }

    public bool AllowHttp { get; init; }
    public int SessionDays { get; init; } = 30;
    public int InviteDays { get; init; } = 7;

    private readonly List<string> problems = [];

    /// <summary>Whether the session cookie is <c>Secure</c>, with the <c>__Host-</c> prefix: only over HTTPS.</summary>
    public bool CookieIsSecure => PublicUrl?.StartsWith("https://", StringComparison.OrdinalIgnoreCase) == true;

    public string CookieName => CookieIsSecure ? SecureCookie : PlainCookie;

    public TimeSpan SessionLength => TimeSpan.FromDays(SessionDays);

    /// <summary>A link to a page of the web app, with its token after <c>#</c>, which browsers never send.</summary>
    public string Link(string page, string token) => $"{PublicUrl}/{page}#{token}";

    public static SignInSettings Read(IConfiguration config)
    {
        List<string> problems = [];
        var section = config.GetSection("SignIn");

        string? modeText = section["Mode"];
        var mode = SignInMode.None;
        if (!string.IsNullOrWhiteSpace(modeText)
            && (!Enum.TryParse(modeText.Trim(), ignoreCase: true, out mode) || !Enum.IsDefined(mode) || int.TryParse(modeText, out _)))
        {
            problems.Add($"SignIn:Mode is \"{modeText}\". It is None, Access or Links.");
            mode = SignInMode.None;
        }

        // Access:Enabled turned Access on before sign-in had modes. Taking it for None would leave the app open.
        if (config.GetValue<bool?>("Access:Enabled") == true && mode != SignInMode.Access)
        {
            problems.Add("Access:Enabled is replaced by SignIn:Mode. Set SignIn:Mode=Access (SignIn__Mode=Access in the " +
                "container's settings), and take Access:Enabled out.");
        }

        string? publicUrl = null;
        string? urlText = section["PublicUrl"]?.Trim();
        if (!string.IsNullOrEmpty(urlText))
        {
            if (Uri.TryCreate(urlText, UriKind.Absolute, out var url) && url.Scheme is "https" or "http"
                && url.AbsolutePath == "/" && url.Query.Length == 0 && url.Fragment.Length == 0 && url.UserInfo.Length == 0
                && !urlText.Contains('#') && !urlText.Contains('?'))
            {
                publicUrl = url.GetLeftPart(UriPartial.Authority);
            }
            else
            {
                problems.Add($"SignIn:PublicUrl is \"{urlText}\". It is the address people use, such as " +
                    "https://lapillos.example.com, with no path after it.");
            }
        }
        else if (mode != SignInMode.None)
        {
            problems.Add($"SignIn:PublicUrl is not set. In {mode} mode it is the address people use, such as " +
                "https://lapillos.example.com, to build the links the server makes.");
        }

        bool allowHttp = section.GetValue<bool>("AllowHttp");
        if (mode == SignInMode.Links && publicUrl is not null && publicUrl.StartsWith("http://", StringComparison.Ordinal)
            && !allowHttp && !IsLocal(new Uri(publicUrl)))
        {
            problems.Add($"SignIn:PublicUrl is {publicUrl}, over plain HTTP, where anyone on the network could read the " +
                "sign-in cookie. Use an https:// address, such as the tunnel's, or set SignIn:AllowHttp=true to allow it on " +
                "a network you trust.");
        }

        int sessionDays = Days("SessionDays", 30, 365);
        int inviteDays = Days("InviteDays", 7, 30);

        return new SignInSettings
        {
            Mode = mode,
            PublicUrl = publicUrl,
            AllowHttp = allowHttp,
            SessionDays = sessionDays,
            InviteDays = inviteDays,
        }.WithProblems(problems);

        int Days(string key, int fallback, int most)
        {
            string? text = section[key];
            if (string.IsNullOrWhiteSpace(text))
            {
                return fallback;
            }

            if (int.TryParse(text, out int days) && days >= 1 && days <= most)
            {
                return days;
            }

            problems.Add($"SignIn:{key} is \"{text}\". It is a number of days, from 1 to {most}.");
            return fallback;
        }
    }

    /// <summary>What stops the server using these settings.</summary>
    public IEnumerable<string> Problems() => problems;

    /// <summary>Whether the server warns, each start, that the cookie goes over plain HTTP on purpose.</summary>
    public bool PlainHttpOnPurpose =>
        Mode == SignInMode.Links && PublicUrl is not null && !CookieIsSecure && !IsLocal(new Uri(PublicUrl));

    private SignInSettings WithProblems(IEnumerable<string> found)
    {
        problems.AddRange(found);
        return this;
    }

    private static bool IsLocal(Uri url) => url.IsLoopback || url.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The Person making a request, as the sign-in in front of the api found them. An endpoint takes one as a parameter, and
/// gets it from the request; an endpoint open to everyone may have none, and reads <see cref="Find"/>.
/// </summary>
public sealed record CurrentPerson(Guid Id, string Name, string? Email, bool EmailConfirmed, PersonRole Role, Guid? SessionId)
{
    private static readonly object Key = new();

    /// <summary>The name that goes on the Concepts they make, or null when they have none.</summary>
    public string? ReaderName => Readers.Tidy(Name);

    public bool IsAdmin => Role == PersonRole.Admin;

    public static CurrentPerson Of(Person person, Guid? sessionId = null) =>
        new(person.Id, person.Name, person.Email, person.EmailConfirmed, person.Role, sessionId);

    /// <summary>The Person making the request, or null when nobody has signed in.</summary>
    public static CurrentPerson? Find(HttpContext http) => http.Items.TryGetValue(Key, out object? found) ? (CurrentPerson?)found : null;

    /// <summary>The Person making the request, behind the sign-in, where there always is one.</summary>
    public static CurrentPerson Of(HttpContext http) =>
        Find(http) ?? throw new InvalidOperationException("The request has no signed-in Person: the route isn't behind the sign-in.");

    internal static void Set(HttpContext http, CurrentPerson person) => http.Items[Key] = person;

    /// <summary>Lets an endpoint take the Person as a parameter.</summary>
    public static ValueTask<CurrentPerson?> BindAsync(HttpContext http, ParameterInfo _) => ValueTask.FromResult(Find(http));
}

/// <summary>Marks a route under <c>/api</c> that answers without a signed-in Person, such as the sign-in's own.</summary>
#pragma warning disable S2094 // Markers, put on routes as their metadata.
public sealed class OpenToAll;

/// <summary>Marks a route only an admin may use.</summary>
public sealed class AdminOnly;
#pragma warning restore S2094

/// <summary>Why the sign-in refused a request, as the api answers it.</summary>
public static class SignInCodes
{
    /// <summary>401: no session, or one that has run out or been ended. Signing in again lets them go on.</summary>
    public const string SignedOut = "signedOut";

    /// <summary>403: Access let them in, but no Person has their address.</summary>
    public const string NotInvited = "notInvited";

    /// <summary>409: the Person isn't removed, and the request is only for a removed Person.</summary>
    public const string NotRemoved = "notRemoved";

    /// <summary>403: the route is for admins.</summary>
    public const string AdminOnly = "adminOnly";

    /// <summary>404: no link has that token.</summary>
    public const string LinkUnknown = "linkUnknown";

    /// <summary>410: the link has been used.</summary>
    public const string LinkUsed = "linkUsed";

    /// <summary>410: the link has run out.</summary>
    public const string LinkExpired = "linkExpired";

    /// <summary>410: the link was revoked, or replaced by a newer one.</summary>
    public const string LinkRevoked = "linkRevoked";

    /// <summary>409: another Person has that email address.</summary>
    public const string EmailTaken = "emailTaken";

    /// <summary>400: a name that is empty, or longer than the most kept.</summary>
    public const string NameInvalid = "nameInvalid";

    /// <summary>400: not an email address, or one missing where it is needed.</summary>
    public const string EmailInvalid = "emailInvalid";

    /// <summary>400: a role that is neither <c>admin</c> nor <c>reader</c>.</summary>
    public const string RoleInvalid = "roleInvalid";

    /// <summary>400: an invite's days outside 1 to 30.</summary>
    public const string DaysInvalid = "daysInvalid";

    /// <summary>400: a note longer than the most kept, or on more than one line.</summary>
    public const string NoteInvalid = "noteInvalid";

    /// <summary>409: the change would leave no admin who isn't removed.</summary>
    public const string LastAdmin = "lastAdmin";

    /// <summary>409: what was asked doesn't exist in this sign-in mode, such as invites with no sign-in.</summary>
    public const string NotInThisMode = "notInThisMode";

    /// <summary>403: a change to the api without <c>X-Requested-With: XMLHttpRequest</c>, while sign-in is on.</summary>
    public const string RequestRefused = "requestRefused";

    /// <summary>429: too many sign-in links asked for, by this address or this client, or the app's emails for the day.</summary>
    public const string TooManyEmails = "tooManyEmails";
}

/// <param name="Mcp">On <c>GET /api/me</c> alone: whether agents can use the MCP server here.</param>
public record PersonView(
    Guid Id, string Name, string? Email, bool EmailConfirmed, PersonRole Role,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] McpStatus? Mcp = null)
{
    public static PersonView Of(CurrentPerson p) => new(p.Id, p.Name, p.Email, p.EmailConfirmed, p.Role);
    public static PersonView Of(Person p) => new(p.Id, p.Name, p.Email, p.EmailConfirmed, p.Role);
}

/// <param name="EmailLinks">Whether the server can send email: sign-in links on request in Links mode, and invites.</param>
/// <param name="AccessEmail">In Access mode, the address Access let in, whether or not a Person has it.</param>
/// <param name="Passkeys">Whether a Person can add passkeys and sign in with them here.</param>
public record SignInStatus(SignInMode Mode, bool EmailLinks, PersonView? Person, string? AccessEmail, bool Passkeys = false);

public record SessionView(Guid Id, string Device, DateTime CreatedAt, DateTime LastSeenAt, bool Current);

/// <param name="Setup">True for the setup link, which makes the first admin.</param>
/// <param name="InvitedBy">The admin who made it, or null for the setup link.</param>
/// <param name="ExpiresAt">When it stops working, or null for the setup link, which works until the next start.</param>
public record InviteLook(bool Setup, PersonRole Role, string? InvitedBy, string? Note, DateTime? ExpiresAt, string? Email);

public record TokenRequest(string? Token);

public record EmailRequest(string? Email);

public record AcceptRequest(string? Token, string? Name, string? Email);

public record NameRequest(string? Name);

/// <summary>
/// Who is making each request, for every mode, filled in front of the api. docs/sign-in-and-sharing.md is the design.
/// </summary>
public static class SignIn
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static IServiceCollection AddSignIn(this IServiceCollection services, SignInSettings settings)
    {
        services.AddSingleton(settings);
        services.AddSingleton<SignInSetup>();
        services.AddSingleton<HeldDatabaseCode>();
        return services;
    }

    public static RouteHandlerBuilder OpenToAll(this RouteHandlerBuilder route) => route.WithMetadata(new OpenToAll());
    public static RouteGroupBuilder OpenToAll(this RouteGroupBuilder group) => group.WithMetadata(new OpenToAll());
    public static RouteHandlerBuilder AdminOnly(this RouteHandlerBuilder route) => route.WithMetadata(new AdminOnly());
    public static RouteGroupBuilder AdminOnly(this RouteGroupBuilder group) => group.WithMetadata(new AdminOnly());

    /// <summary>
    /// Finds the Person for every request to <c>/api</c>, by the mode, after Access's check, the refusal of other sites'
    /// requests and the database's gate: None mode's owner, the Person with Access's email, or the Person whose session
    /// the cookie holds. A request with nobody is refused, unless its route is <see cref="T:Lapillos.OpenToAll"/>, and a route that
    /// is <see cref="T:Lapillos.AdminOnly"/> is refused to a reader. While the database is held, nobody can be looked up, and the
    /// gate answers everything but <c>/api/database</c>, which checks the held database's code itself.
    /// </summary>
    public static void UseSignIn(this WebApplication app)
    {
        var settings = app.Services.GetRequiredService<SignInSettings>();
        var gate = app.Services.GetRequiredService<DatabaseGate>();
        var time = app.Services.GetRequiredService<TimeProvider>();
        if (settings.PlainHttpOnPurpose)
        {
            app.Services.GetRequiredService<ILogger<SignInSettings>>().LogWarning(
                "Sign-in links and cookies go over plain HTTP to {PublicUrl}, as SignIn:AllowHttp allows: anyone on the " +
                "network can read them", settings.PublicUrl);
        }

        app.Use(async (http, next) =>
        {
            // Public links answer the same for everyone, so nobody is looked up, and no session renewed.
            if (!http.Request.Path.StartsWithSegments("/api") || gate.IsHeld || http.Request.Path.StartsWithSegments(PublicLinks.Api))
            {
                await next(http);
                return;
            }
            var endpoint = http.GetEndpoint();
            bool open = endpoint?.Metadata.GetMetadata<OpenToAll>() is not null;
            var db = http.RequestServices.GetRequiredService<LapillosDb>();
            var now = time.GetUtcNow().UtcDateTime;

            var (person, refusal) = settings.Mode switch
            {
                SignInMode.None => (await OwnerAsync(db, http.RequestAborted), null),
                SignInMode.Access => await ByAccessEmailAsync(db, http),
                _ => await BySessionAsync(db, http, settings, now),
            };
            if (person is not null)
            {
                CurrentPerson.Set(http, person);
            }
            else if (!open)
            {
                await RefuseAsync(http, refusal!.Value.Status, refusal.Value.Code, refusal.Value.Message);
                return;
            }

            if (endpoint?.Metadata.GetMetadata<AdminOnly>() is not null && person?.IsAdmin != true)
            {
                await RefuseAsync(http, StatusCodes.Status403Forbidden, SignInCodes.AdminOnly, "Only an admin can do that.");
                return;
            }
            await next(http);
        });
    }

    /// <summary>None mode's one Person: the first admin, who is the owner made with the database.</summary>
    public static async Task<CurrentPerson> OwnerAsync(LapillosDb db, CancellationToken ct) =>
        CurrentPerson.Of(await db.People.AsNoTracking()
            .Where(p => p.Role == PersonRole.Admin && p.RemovedAt == null)
            .OrderBy(p => p.CreatedAt).ThenBy(p => p.Id)
            .FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("The database has no admin, so None mode has nobody to be."));

    private static async Task<(CurrentPerson?, Refusal?)> ByAccessEmailAsync(LapillosDb db, HttpContext http)
    {
        if (AccessEmail(http) is not { } email)
        {
            return (null, new(StatusCodes.Status401Unauthorized, SignInCodes.SignedOut, "Sign in again to go on."));
        }

        var person = await db.People.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Email == email && p.RemovedAt == null, http.RequestAborted);
        return person is null
            ? (null, new(StatusCodes.Status403Forbidden, SignInCodes.NotInvited,
                $"{email} hasn't been invited to Lapillos. Ask its admin for an invite."))
            : (CurrentPerson.Of(person), null);
    }

    /// <summary>The address Access let in, as its check put it on the request.</summary>
    public static string? AccessEmail(HttpContext http) => Readers.Tidy(http.User.FindFirst(ClaimTypes.Email)?.Value);

    private static async Task<(CurrentPerson?, Refusal?)> BySessionAsync(
        LapillosDb db, HttpContext http, SignInSettings settings, DateTime now)
    {
        var signedOut = new Refusal(StatusCodes.Status401Unauthorized, SignInCodes.SignedOut, "Sign in to go on.");
        string? token = http.Request.Cookies[settings.CookieName];
        if (!Tokens.LooksLikeOne(token))
        {
            return (null, signedOut);
        }

        string hash = Tokens.Hash(token!);
        var found = await db.Sessions
            .Where(s => s.TokenHash == hash && s.ExpiresAt > now)
            .Join(db.People.Where(p => p.RemovedAt == null), s => s.PersonId, p => p.Id, (s, p) => new { Session = s, Person = p })
            .FirstOrDefaultAsync(http.RequestAborted);
        if (found is null)
        {
            Sessions.ClearCookie(http, settings);
            return (null, signedOut);
        }

        var session = found.Session;
        // Renewed while in use, writing the database about once a day per device; seen, at most once an hour.
        if (session.ExpiresAt - now < settings.SessionLength - TimeSpan.FromDays(1))
        {
            session.ExpiresAt = now + settings.SessionLength;
            session.LastSeenAt = now;
            await db.SaveChangesAsync(http.RequestAborted);
            Sessions.SetCookie(http, settings, token!);
        }
        else if (now - session.LastSeenAt > TimeSpan.FromHours(1))
        {
            session.LastSeenAt = now;
            await db.SaveChangesAsync(http.RequestAborted);
        }
        return (CurrentPerson.Of(found.Person, session.Id), null);
    }

    public static Task RefuseAsync(HttpContext http, int status, string code, string message)
    {
        http.Response.StatusCode = status;
        // A scheme other than Basic or Digest keeps the browser from asking for a password itself.
        if (status == StatusCodes.Status401Unauthorized)
        {
            http.Response.Headers.WWWAuthenticate = "Lapillos";
        }

        http.Response.Headers.CacheControl = "no-store";
        return http.Response.WriteAsJsonAsync(new { code, message }, http.RequestAborted);
    }

    private readonly record struct Refusal(int Status, string Code, string Message);

    public static IResult Problem(int status, string code, string message) =>
        Results.Json(new { code, message }, Json, statusCode: status);

    public static void MapSignIn(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/sign-in", (HttpContext http, SignInSettings settings, EmailSettings email) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var person = CurrentPerson.Find(http);
            return Results.Json(new SignInStatus(settings.Mode, email.Enabled && settings.Mode != SignInMode.None,
                person is null ? null : PersonView.Of(person),
                settings.Mode == SignInMode.Access ? AccessEmail(http) : null, Passkeys.Usable(settings)), Json);
        }).OpenToAll();

        app.MapPost("/api/sign-out", async (HttpContext http, SignInSettings settings, LapillosDb db, CurrentPerson me) =>
        {
            if (me.SessionId is { } id)
            {
                await db.Sessions.Where(s => s.Id == id).ExecuteDeleteAsync(http.RequestAborted);
            }

            if (settings.Mode == SignInMode.Links)
            {
                Sessions.ClearCookie(http, settings);
            }

            return Results.NoContent();
        });

        app.MapPost("/api/sign-in/link", UseLinkAsync).OpenToAll();
        app.MapPost("/api/sign-in/email", AskForLink).OpenToAll();

        var me = app.MapGroup("/api/me");
        me.MapGet("", (CurrentPerson me, McpSettings mcp) => Results.Json(PersonView.Of(me) with { Mcp = McpStatus.Of(mcp) }, Json));

        me.MapPut("", async (NameRequest request, CurrentPerson me, LapillosDb db, CancellationToken ct) =>
        {
            if (Name(request.Name) is not { } name)
            {
                return NameProblem();
            }

            var person = await db.People.SingleAsync(p => p.Id == me.Id, ct);
            person.Name = name;
            await db.SaveChangesAsync(ct);
            return Results.Json(PersonView.Of(person), Json);
        });

        // What their own requests have cost, in every journey they asked at, and whether a Daily cap stops them writing.
        me.MapGet("costs", async (CurrentPerson me, LapillosDb db, DailyCap cap, TimeProvider time, CancellationToken ct) =>
            Results.Json(
                await Spending.ForPersonAsync(db, me.Id, time.GetUtcNow().UtcDateTime, cap.TimeZone, ct) with
                {
                    DailyCap = await cap.ViewAsync(db, me.Id, ct),
                },
                JourneyEndpoints.Json));

        // One page about their own journeys, worked out from what is kept: a row for each, their spending and reading
        // over time, and totals (ADR 0022). Days and months are counted in timeZone, by its IANA name, or UTC.
        me.MapGet("overview", async (CurrentPerson me, LapillosDb db, TimeProvider time, CancellationToken ct, string? timeZone = null) =>
            JourneyOverview.ZoneOf(timeZone) is not { } zone
                ? Problem(StatusCodes.Status400BadRequest, JourneyAccessCodes.TimeZoneInvalid,
                    "Name the time zone by its IANA name, such as America/New_York, or leave it out for UTC.")
                : Results.Json(await PersonOverview.FindAsync(db, me.Id, zone, time.GetUtcNow().UtcDateTime, ct), JourneyEndpoints.Json));

        me.MapGet("sessions", async (CurrentPerson me, LapillosDb db, CancellationToken ct) =>
            Results.Json((await db.Sessions.AsNoTracking()
                .Where(s => s.PersonId == me.Id)
                .OrderByDescending(s => s.LastSeenAt)
                .ToListAsync(ct))
                .Select(s => new SessionView(s.Id, s.Device, s.CreatedAt, s.LastSeenAt, s.Id == me.SessionId)), Json));

        me.MapDelete("sessions/{id:guid}", async (Guid id, CurrentPerson me, LapillosDb db, HttpContext http, SignInSettings settings) =>
        {
            if (await db.Sessions.Where(s => s.Id == id && s.PersonId == me.Id).ExecuteDeleteAsync(http.RequestAborted) == 0)
            {
                return Results.NotFound();
            }

            if (id == me.SessionId)
            {
                Sessions.ClearCookie(http, settings);
            }

            return Results.NoContent();
        });

        me.MapPost("sessions/end-others", async (CurrentPerson me, LapillosDb db, CancellationToken ct) =>
        {
            await db.Sessions.Where(s => s.PersonId == me.Id && s.Id != me.SessionId).ExecuteDeleteAsync(ct);
            return Results.NoContent();
        });

        var invites = app.MapGroup("/api/invites").OpenToAll();
        invites.MapPost("look", async (TokenRequest request, LapillosDb db, SignInSettings settings, TimeProvider time, CancellationToken ct) =>
        {
            var (invite, problem) = await FindInviteAsync(db, settings, request.Token, time.GetUtcNow().UtcDateTime, ct);
            if (invite is null)
            {
                return problem!;
            }

            string? invitedBy = invite.CreatedById is { } by
                ? await db.People.Where(p => p.Id == by).Select(p => p.Name).FirstOrDefaultAsync(ct)
                : null;
            return Results.Json(new InviteLook(invite.IsSetup, invite.Role, invitedBy, invite.Note,
                invite.IsSetup ? null : invite.ExpiresAt, invite.Email), Json);
        });

        invites.MapPost("accept", AcceptAsync);
    }

    /// <summary>
    /// Uses an invite: makes its Person, or, for the setup link, names the owner and gives them an email. In Links mode
    /// it also signs them in. The token is used once, even when two requests arrive together.
    /// </summary>
    private static async Task<IResult> AcceptAsync(
        AcceptRequest request, HttpContext http, LapillosDb db, SignInSettings settings, TimeProvider time, CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var (invite, problem) = await FindInviteAsync(db, settings, request.Token, now, ct);
        if (invite is null)
        {
            return problem!;
        }

        if (Name(request.Name) is not { } name)
        {
            return NameProblem();
        }

        string? email;
        if (settings.Mode == SignInMode.Access)
        {
            email = AccessEmail(http);
            if (email is null)
            {
                return Problem(StatusCodes.Status401Unauthorized, SignInCodes.SignedOut, "Sign in with Access to accept the invite.");
            }

            if (invite.Email is { } meant && !string.Equals(meant, email, StringComparison.OrdinalIgnoreCase))
            {
                return Problem(StatusCodes.Status403Forbidden, SignInCodes.NotInvited,
                    $"This invite is for another address, not {email}. Sign in to Access with the address it was sent to.");
            }
        }
        else
        {
            email = string.IsNullOrWhiteSpace(request.Email) ? null : People.Email(request.Email);
            if (email is null && (!string.IsNullOrWhiteSpace(request.Email) || invite.IsSetup))
            {
                return Problem(StatusCodes.Status400BadRequest, SignInCodes.EmailInvalid,
                    invite.IsSetup ? "Give your email address: the first admin needs one." : "That isn't an email address.");
            }

            email ??= invite.Email;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // The setup link names the owner made with the database, while they have no email, so that what they made with no
        // sign-in stays theirs. Otherwise it, or an invite, makes a new Person.
        var person = invite.IsSetup
            ? await db.People.Where(p => p.Role == PersonRole.Admin && p.RemovedAt == null && p.Email == null)
                .OrderBy(p => p.CreatedAt).ThenBy(p => p.Id).FirstOrDefaultAsync(ct)
            : null;
        var personId = person?.Id ?? Guid.CreateVersion7();
        if (email is not null && await db.People.AnyAsync(p => p.Email == email && p.RemovedAt == null && p.Id != personId, ct))
        {
            return Problem(StatusCodes.Status409Conflict, SignInCodes.EmailTaken, $"Someone in Lapillos already has {email}.");
        }

        if (person is null)
        {
            person = new Person
            {
                Id = personId,
                Role = invite.Role,
                CreatedAt = now,
                InvitedById = invite.CreatedById,
            };
            db.People.Add(person);
        }
        person.Name = name;
        person.Email = email;
        person.EmailConfirmed = settings.Mode == SignInMode.Access;

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The unique email, taken by another request since the check.
            await transaction.RollbackAsync(ct);
            return Problem(StatusCodes.Status409Conflict, SignInCodes.EmailTaken, $"Someone in Lapillos already has {email}.");
        }

        int claimed = await db.Invites
            .Where(i => i.Id == invite.Id && i.UsedAt == null && i.RevokedAt == null && i.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.UsedAt, now).SetProperty(i => i.UsedById, (Guid?)personId), ct);
        if (claimed == 0)
        {
            // Another request used it first, or it changed since it was found: nothing it made is kept.
            await transaction.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            return (await FindInviteAsync(db, settings, request.Token, now, ct)).Problem
                ?? Problem(StatusCodes.Status410Gone, SignInCodes.LinkUsed, "This link has been used.");
        }

        Guid? sessionId = null;
        if (settings.Mode == SignInMode.Links)
        {
            sessionId = await Sessions.StartAsync(db, http, settings, person.Id, invite.IsSetup ? HowSignedIn.Setup : HowSignedIn.Invite, now, ct);
        }

        await transaction.CommitAsync(ct);

        var current = CurrentPerson.Of(person, sessionId);
        CurrentPerson.Set(http, current);
        return Results.Json(PersonView.Of(current), Json);
    }

    /// <summary>
    /// Uses a sign-in link, in Links mode: makes a session for its Person and sets the cookie. The token is used once, even
    /// when two requests arrive together. A link emailed to the Person confirms their address.
    /// </summary>
    private static async Task<IResult> UseLinkAsync(
        TokenRequest request, HttpContext http, LapillosDb db, SignInSettings settings, TimeProvider time, CancellationToken ct)
    {
        if (settings.Mode != SignInMode.Links || !Tokens.LooksLikeOne(request.Token))
        {
            return LinkUnknown();
        }

        var now = time.GetUtcNow().UtcDateTime;
        string hash = Tokens.Hash(request.Token!);
        var found = await db.SignInLinks.AsNoTracking()
            .Join(db.People.Where(p => p.RemovedAt == null), l => l.PersonId, p => p.Id, (l, p) => new { Link = l, Person = p })
            .FirstOrDefaultAsync(f => f.Link.TokenHash == hash, ct);
        if (found is null)
        {
            return LinkUnknown();
        }

        if (found.Link.UsedAt is not null)
        {
            return Problem(StatusCodes.Status410Gone, SignInCodes.LinkUsed, "This link has been used.");
        }

        if (found.Link.ExpiresAt <= now)
        {
            return Problem(StatusCodes.Status410Gone, SignInCodes.LinkExpired, "This link has run out. Ask for a new one.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        int claimed = await db.SignInLinks
            .Where(l => l.Id == found.Link.Id && l.UsedAt == null && l.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.UsedAt, now), ct);
        if (claimed == 0)
        {
            return Problem(StatusCodes.Status410Gone, SignInCodes.LinkUsed, "This link has been used.");
        }

        var person = found.Person;
        bool emailed = found.Link.Kind == SignInLinkKind.Emailed;
        if (emailed && !person.EmailConfirmed)
        {
            await db.People.Where(p => p.Id == person.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.EmailConfirmed, true), ct);
            person.EmailConfirmed = true;
        }
        var sessionId = await Sessions.StartAsync(
            db, http, settings, person.Id, emailed ? HowSignedIn.EmailLink : HowSignedIn.CopiedLink, now, ct);
        await transaction.CommitAsync(ct);

        var current = CurrentPerson.Of(person, sessionId);
        CurrentPerson.Set(http, current);
        return Results.Json(PersonView.Of(current), Json);
    }

    /// <summary>
    /// Asks for a sign-in link by email, in Links mode. The answer is always 202, whether or not the address is a
    /// Person's, and the link is looked up and sent in the background, so that the answer says nothing about who has an
    /// account. Limited per address, per client and per day for the whole app.
    /// </summary>
    private static IResult AskForLink(
        EmailRequest request, HttpContext http, SignInSettings settings, EmailSettings email, EmailLimits limits, EmailOutbox outbox,
        ClientAddresses clients)
    {
        if (settings.Mode != SignInMode.Links)
        {
            return Problem(StatusCodes.Status409Conflict, SignInCodes.NotInThisMode, settings.Mode == SignInMode.Access
                ? "With Cloudflare Access, Access signs people in: there are no sign-in links."
                : "With no sign-in, there are no sign-in links: everyone is the owner.");
        }

        if (!email.Enabled)
        {
            return Problem(StatusCodes.Status409Conflict, SignInCodes.NotInThisMode,
                "This Lapillos can't send email. Ask its admin for a sign-in link.");
        }

        if (People.Email(request.Email) is not { } address)
        {
            return Problem(StatusCodes.Status400BadRequest, SignInCodes.EmailInvalid, "That isn't an email address.");
        }

        var (reached, retryAfter) = limits.Ask(address, clients.Of(http));
        if (reached != EmailLimitReached.None)
        {
            http.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
            return Problem(StatusCodes.Status429TooManyRequests, SignInCodes.TooManyEmails, reached switch
            {
                EmailLimitReached.Address => "Several links have been asked for this address. Use the newest, or try again later.",
                EmailLimitReached.Client => "Too many sign-in links have been asked for from here. Try again later.",
                _ => "Lapillos has sent all the emails it may today. Try again later, or ask its admin for a sign-in link.",
            });
        }
        outbox.AskForSignInLink(address);
        return Results.Accepted();
    }

    /// <summary>An invite that can still be used, or why not, as the api answers it.</summary>
    private static async Task<(Invite? Invite, IResult? Problem)> FindInviteAsync(
        LapillosDb db, SignInSettings settings, string? token, DateTime now, CancellationToken ct)
    {
        var unknown = LinkUnknown();
        // There are no invites with no sign-in: everyone is the owner.
        if (settings.Mode == SignInMode.None || !Tokens.LooksLikeOne(token))
        {
            return (null, unknown);
        }

        string hash = Tokens.Hash(token!);
        var invite = await db.Invites.AsNoTracking().FirstOrDefaultAsync(i => i.TokenHash == hash, ct);
        if (invite is null)
        {
            return (null, unknown);
        }

        if (invite.RevokedAt is not null)
        {
            return (null, Problem(StatusCodes.Status410Gone, SignInCodes.LinkRevoked,
                invite.IsSetup ? "This setup link has been replaced. The server's log has the newest." : "This link has been revoked."));
        }

        if (invite.UsedAt is not null)
        {
            return (null, Problem(StatusCodes.Status410Gone, SignInCodes.LinkUsed, "This link has been used."));
        }

        if (invite.ExpiresAt <= now)
        {
            return (null, Problem(StatusCodes.Status410Gone, SignInCodes.LinkExpired, "This link has run out."));
        }

        return (invite, null);
    }

    /// <summary>404 for a token no link has: never made, or replaced by a newer one, whose old token isn't kept.</summary>
    public static IResult LinkUnknown() => Problem(StatusCodes.Status404NotFound, SignInCodes.LinkUnknown,
        "This link isn't one Lapillos made, or a newer link has replaced it.");

    public static string? Name(string? text) => Readers.Tidy(text) is { Length: <= Readers.MaxName } name ? name : null;

    public static IResult NameProblem() => Problem(StatusCodes.Status400BadRequest, SignInCodes.NameInvalid,
        $"Give a name, of {Readers.MaxName} characters at most.");
}

/// <summary>Links mode's sessions and their cookie.</summary>
public static class Sessions
{
    /// <returns>The new session's id.</returns>
    public static async Task<Guid> StartAsync(
        LapillosDb db, HttpContext http, SignInSettings settings, Guid personId, HowSignedIn how, DateTime now, CancellationToken ct)
    {
        string token = Tokens.New();
        var session = new Session
        {
            Id = Guid.CreateVersion7(),
            PersonId = personId,
            TokenHash = Tokens.Hash(token),
            Device = People.Device(http.Request.Headers.UserAgent.ToString()),
            CreatedAt = now,
            LastSeenAt = now,
            ExpiresAt = now + settings.SessionLength,
            HowSignedIn = how,
        };
        db.Sessions.Add(session);
        await db.SaveChangesAsync(ct);
        SetCookie(http, settings, token);
        return session.Id;
    }

    public static void SetCookie(HttpContext http, SignInSettings settings, string token) =>
        http.Response.Cookies.Append(settings.CookieName, token, Options(settings, settings.SessionLength));

    public static void ClearCookie(HttpContext http, SignInSettings settings)
    {
        if (http.Request.Cookies.ContainsKey(settings.CookieName))
        {
            http.Response.Cookies.Append(settings.CookieName, "", Options(settings, TimeSpan.Zero));
        }
    }

    // Secure whenever PublicUrl is https: only SignIn:AllowHttp, for this computer, makes one without.
#pragma warning disable S2092
    private static CookieOptions Options(SignInSettings settings, TimeSpan maxAge) => new()
    {
        Path = "/",
        HttpOnly = true,
        SameSite = SameSiteMode.Strict,
        Secure = settings.CookieIsSecure,
        MaxAge = maxAge,
        IsEssential = true,
    };
#pragma warning restore S2092
}

/// <summary>
/// Gets each new or opened database ready for sign-in: names None mode's owner from <c>Reader:Name</c> until they name
/// themselves, and, while no admin can sign in, makes the setup link and prints it in the log.
/// </summary>
public sealed class SignInSetup(
    IServiceScopeFactory scopes, SignInSettings settings, IConfiguration config, TimeProvider time, ILogger<SignInSetup> log)
{
    /// <returns>The setup link, when one was made.</returns>
    public async Task<string?> PrepareAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        var now = time.GetUtcNow().UtcDateTime;

        if (Readers.Tidy(config["Reader:Name"]) is { } readerName)
        {
            await db.People.Where(p => p.Id == People.Owner && p.Name == "")
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Name, readerName), ct);
        }

        // Each start ends the setup link before, so that only the newest in the log works.
        await db.Invites.Where(i => i.CreatedById == null && i.UsedAt == null && i.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.RevokedAt, now), ct);

        // In None mode everyone is the owner. Elsewhere, an admin with an email can sign in, and invite others.
        if (settings.Mode == SignInMode.None
            || await db.People.AnyAsync(p => p.Role == PersonRole.Admin && p.RemovedAt == null && p.Email != null, ct))
        {
            return null;
        }

        string token = Tokens.New();
        db.Invites.Add(new Invite
        {
            Id = Guid.CreateVersion7(),
            TokenHash = Tokens.Hash(token),
            Role = PersonRole.Admin,
            CreatedAt = now,
            // Until it is used, or the next start replaces it.
            ExpiresAt = now.AddYears(100),
        });
        await db.SaveChangesAsync(ct);
        string link = settings.Link("setup", token);
        log.LogWarning("Open {SetupLink} to become the first admin. It works once.", link);
        return link;
    }
}

/// <summary>
/// While the database is held, the server can't tell who is an admin, so with sign-in on, the held database's choices
/// need a code that the server prints in its log when it holds it.
/// </summary>
public sealed class HeldDatabaseCode(SignInSettings settings, ILogger<HeldDatabaseCode> log)
{
    /// <summary>The code a choice on the held database is refused with when it doesn't bring the code.</summary>
    public const string Required = "codeRequired";

    // No letters or digits that look alike.
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    private string? code;

    public bool Needed => settings.Mode != SignInMode.None;

    /// <summary>Makes the code and prints it, when sign-in is on.</summary>
    /// <returns>The code, or null with no sign-in.</returns>
    public string? Make()
    {
        if (!Needed)
        {
            return null;
        }

        code = RandomNumberGenerator.GetString(Alphabet, 12);
        log.LogWarning("To download, delete or rename the held database from the web app, give the code {HeldDatabaseCode}.", code);
        return code;
    }

    public bool Accepts(string? given)
    {
        if (!Needed)
        {
            return true;
        }

        if (code is null || given is null)
        {
            return false;
        }

        string tidy = given.Trim().Replace("-", "").Replace(" ", "").ToUpperInvariant();
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(tidy), Encoding.ASCII.GetBytes(code));
    }
}
