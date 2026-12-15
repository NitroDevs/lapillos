using System.Net.Mail;

using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Tokens;

namespace Lapillos;

/// <summary>
/// Cloudflare Access, checked again by the server. Access lets a request through to the tunnel only after sign-in, and
/// adds a token it signed, naming the Access application and the person. The server checks that token on every request,
/// so that a tunnel left without Access, or any other way in, still lets nobody through. Set in the section
/// <c>Access</c>. On in <c>SignIn:Mode=Access</c>, which the container image sets, and off otherwise.
/// </summary>
public class CloudflareAccess
{
    /// <summary>The header in which Access sends its token to the server.</summary>
    public const string TokenHeader = "Cf-Access-Jwt-Assertion";

    /// <summary>The key, among the services, of what reads Access's signing keys.</summary>
    public const string Certs = "access-certs";

    /// <summary>Whether Access is checked: in Access mode only. Not read from the section, which no longer turns it on.</summary>
    public bool Enabled { get; internal set; }

    /// <summary>The Cloudflare Zero Trust team domain, such as <c>myteam.cloudflareaccess.com</c>.</summary>
    public string? TeamDomain { get; set; }

    /// <summary>The Access application's Audience (AUD) tag.</summary>
    public string? Audience { get; set; }

    /// <summary>If set, only these email addresses, separated by semicolons, are let in, whatever Access allows.</summary>
    public string? AllowedEmails { get; set; }

    /// <summary>The team domain without <c>https://</c> or a closing slash, as it may be copied from the dashboard.</summary>
    public string TeamHost
    {
        get
        {
            string host = (TeamDomain ?? "").Trim();
            if (host.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                host = host["https://".Length..];
            }

            return host.TrimEnd('/').ToLowerInvariant();
        }
    }

    /// <summary>Who signs the tokens: the team's own address.</summary>
    public string Issuer => $"https://{TeamHost}";

    /// <summary>Where Cloudflare publishes the keys it signs the team's tokens with.</summary>
    public string CertsAddress => $"{Issuer}/cdn-cgi/access/certs";

    public IReadOnlySet<string> Emails => (AllowedEmails ?? "")
        .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>What stops the server checking Access, when it is on.</summary>
    public IEnumerable<string> Problems()
    {
        if (!Enabled)
        {
            yield break;
        }

        if (string.IsNullOrWhiteSpace(TeamDomain))
        {
            yield return "Access:TeamDomain is not set. It is the Zero Trust team domain, such as myteam.cloudflareaccess.com.";
        }
        else if (Uri.CheckHostName(TeamHost) != UriHostNameType.Dns || !TeamHost.Contains('.'))
        {
            yield return $"Access:TeamDomain \"{TeamDomain}\" is not a domain, such as myteam.cloudflareaccess.com.";
        }

        if (string.IsNullOrWhiteSpace(Audience))
        {
            yield return "Access:Audience is not set. It is the Access application's Application Audience (AUD) tag.";
        }

        foreach (string email in Emails)
        {
            if (!MailAddress.TryCreate(email, out var address) || address.Address != email)
            {
                yield return $"Access:AllowedEmails has \"{email}\", which is not an email address.";
            }
        }
    }
}

/// <summary>Why a request was refused, the status and code an api request is answered with, and what the reader is told.</summary>
public record AccessRefusal(int Status, string Code, string Reason, string Message)
{
    /// <summary>The token is missing or has run out: signing in again lets the reader go on. Status 401.</summary>
    public const string SignInExpired = "signInExpired";

    /// <summary>The token is not one Access issued for this app, or names someone not let in. Status 403.</summary>
    public const string AccessRefused = "accessRefused";

    /// <summary>The server can't read Access's signing keys, so it can't check anyone. Status 503.</summary>
    public const string AccessUnavailable = "accessUnavailable";
}

/// <summary>What the check found: why the request is refused, or else whose email address the token names.</summary>
public record AccessResult(AccessRefusal? Refusal, string? Email);

/// <summary>Checks Access's token, against the keys Cloudflare publishes for the team.</summary>
public sealed class AccessCheck
{
    private readonly CloudflareAccess access;
    private readonly IReadOnlySet<string> emails;
    private readonly TeamKeys keys;
    private readonly JsonWebTokenHandler tokens = new();
    private readonly ILogger<AccessCheck> log;

    public AccessCheck(CloudflareAccess access, IDocumentRetriever certs, TimeProvider time, ILogger<AccessCheck> log)
    {
        this.access = access;
        this.log = log;
        emails = access.Emails;
        keys = new(access.CertsAddress, certs, time, log);
    }

    /// <returns>Why the request with this token is refused, or the email address it names when it may go on.</returns>
    public async Task<AccessResult> CheckAsync(string? token, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(token))
        {
            return SignInAgain("it has no Access token, so it didn't come through Access");
        }

        TokenValidationResult result;
        try
        {
            result = await ValidateAsync(token, unknownKey: false, lifetime: true, ct);
            // Cloudflare signs with a new key from time to time, so a token signed with a key not yet read has the
            // keys read again.
            if (result.Exception is SecurityTokenSignatureKeyNotFoundException)
            {
                result = await ValidateAsync(token, unknownKey: true, lifetime: true, ct);
            }
            // A token that has run out is told apart from one Access didn't issue only when it is Access's own for this
            // app in every other way, so that a made-up token never reads as an expired sign-in.
            if (result.Exception is SecurityTokenExpiredException
                && (await ValidateAsync(token, unknownKey: false, lifetime: false, ct)).IsValid)
            {
                return SignInAgain("its Access token has run out");
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "Access's signing keys couldn't be read from {Address}", access.CertsAddress);
            return Refused(StatusCodes.Status503ServiceUnavailable, AccessRefusal.AccessUnavailable,
                "Access's signing keys couldn't be read", "Lapillos can't check your sign-in just now. Try again in a minute.");
        }

        if (!result.IsValid)
        {
            return NotLetIn($"its Access token was refused: {result.Exception?.Message}");
        }

        string? email = ((JsonWebToken)result.SecurityToken).TryGetPayloadValue<string>("email", out string? named) ? named : null;
        if (emails.Count > 0 && (email is null || !emails.Contains(email)))
        {
            return NotLetIn("its Access token is for an email address not in Access:AllowedEmails");
        }

        return new(null, email);

        static AccessResult SignInAgain(string reason) => Refused(StatusCodes.Status401Unauthorized, AccessRefusal.SignInExpired,
            reason, "Your sign-in has run out. Sign in again to go on.");
        static AccessResult NotLetIn(string reason) => Refused(StatusCodes.Status403Forbidden, AccessRefusal.AccessRefused,
            reason, "This sign-in isn't let in to Lapillos.");
        static AccessResult Refused(int status, string code, string reason, string message) =>
            new(new(status, code, reason, message), null);
    }

    private async Task<TokenValidationResult> ValidateAsync(string token, bool unknownKey, bool lifetime, CancellationToken ct) =>
        await tokens.ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = access.Issuer,
            ValidAudience = access.Audience,
            IssuerSigningKeys = await keys.GetAsync(unknownKey, ct),
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            RequireSignedTokens = true,
            RequireExpirationTime = true,
            ValidateLifetime = lifetime,
            ClockSkew = TimeSpan.FromMinutes(1),
        });

    /// <summary>
    /// The team's signing keys, read from Cloudflare when first needed, then again each hour. Cloudflare publishes them
    /// as a JSON Web Key Set, with the same keys again as certificates, which are not needed.
    /// </summary>
    private sealed class TeamKeys(string address, IDocumentRetriever certs, TimeProvider time, ILogger log)
    {
        private static readonly TimeSpan KeepFor = TimeSpan.FromHours(1);

        /// <summary>
        /// A token signed with a key not among those read has them read again, but no more often than this, so that
        /// made-up tokens can't have Cloudflare asked again and again.
        /// </summary>
        public static readonly TimeSpan ReadAgainAfter = TimeSpan.FromSeconds(30);

        private readonly SemaphoreSlim reading = new(1, 1);
        private IReadOnlyList<SecurityKey>? keys;
        private DateTimeOffset readAt;

        public async Task<IReadOnlyList<SecurityKey>> GetAsync(bool unknownKey, CancellationToken ct)
        {
            if (Fresh(unknownKey) is { } current)
            {
                return current;
            }

            await reading.WaitAsync(ct);
            try
            {
                // Another request may have read them while this one waited.
                if (Fresh(unknownKey) is { } meanwhile)
                {
                    return meanwhile;
                }

                try
                {
                    keys = Read(await certs.GetDocumentAsync(address, ct));
                }
                catch (Exception e) when (keys is not null && e is not OperationCanceledException)
                {
                    log.LogWarning(e, "Access's signing keys couldn't be read again from {Address}, so those read before are kept", address);
                }
                readAt = time.GetUtcNow();
                return keys;
            }
            finally
            {
                reading.Release();
            }
        }

        private IReadOnlyList<SecurityKey>? Fresh(bool unknownKey) =>
            keys is not null && time.GetUtcNow() - readAt < (unknownKey ? ReadAgainAfter : KeepFor) ? keys : null;

        private IReadOnlyList<SecurityKey> Read(string json)
        {
            var signing = new JsonWebKeySet(json).GetSigningKeys();
            return signing.Count > 0 ? [.. signing] : throw new InvalidOperationException($"{address} has no signing keys.");
        }
    }
}

public static class CloudflareAccessServices
{
    public static CloudflareAccess AccessSettings(this IConfiguration config, SignInMode mode)
    {
        var access = config.GetSection("Access").Get<CloudflareAccess>() ?? new();
        access.Enabled = mode == SignInMode.Access;
        return access;
    }

    public static IServiceCollection AddCloudflareAccess(this IServiceCollection services, CloudflareAccess access)
    {
        services.AddSingleton(access);
        // The keys are read from the team's own address, built from the settings, and never from where it redirects.
        services.AddKeyedSingleton<IDocumentRetriever>(CloudflareAccess.Certs, (_, _) => new HttpDocumentRetriever(
            new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }))
        { RequireHttps = true });
        services.TryAddSingleton(TimeProvider.System);
        return services.AddSingleton(s => new AccessCheck(
            access, s.GetRequiredKeyedService<IDocumentRetriever>(CloudflareAccess.Certs), s.GetRequiredService<TimeProvider>(),
            s.GetRequiredService<ILogger<AccessCheck>>()));
    }

    /// <summary>
    /// When Access is on, refuses every request without a valid Access token, before anything else answers it: the
    /// web app's pages and files as well as the api. An api request is told why, as JSON with a <c>code</c> and a
    /// <c>message</c>: 401 <c>signInExpired</c> when the token is missing or has run out, so that the web app can ask the
    /// reader to sign in again, 403 <c>accessRefused</c>, or 503 <c>accessUnavailable</c>. A page or file is answered
    /// with the status alone, and 403 rather than 401. The paths a public link needs are let through, as
    /// <see cref="PublicLinks.IsOpenToAll"/> says.
    /// </summary>
    public static void UseCloudflareAccess(this WebApplication app)
    {
        if (!app.Services.GetRequiredService<CloudflareAccess>().Enabled)
        {
            return;
        }

        var check = app.Services.GetRequiredService<AccessCheck>();
        var log = app.Services.GetRequiredService<ILogger<AccessCheck>>();
        var mcp = app.Services.GetRequiredService<McpSettings>();
        app.Use(async (http, next) =>
        {
            // What a public link needs, which Access is set to let through to anyone, and an agent with its token, which
            // the MCP server checks itself. See docs/deploying.md.
            if (PublicLinks.IsOpenToAll(http.Request.Path) || McpServer.PassesAccess(http, mcp))
            {
                await next(http);
                return;
            }

            var result = await check.CheckAsync(http.Request.Headers[CloudflareAccess.TokenHeader].ToString(), http.RequestAborted);
            if (result.Refusal is { } refusal)
            {
                log.LogWarning("Refused {Method} {Path}: {Reason}", http.Request.Method, http.Request.Path, refusal.Reason);
                if (!http.Request.Path.StartsWithSegments("/api"))
                {
                    http.Response.StatusCode = refusal.Status == StatusCodes.Status401Unauthorized ? StatusCodes.Status403Forbidden : refusal.Status;
                    return;
                }
                http.Response.StatusCode = refusal.Status;
                // 401 names how to authenticate. A scheme other than Basic or Digest keeps the browser from asking for a
                // password itself.
                if (refusal.Status == StatusCodes.Status401Unauthorized)
                {
                    http.Response.Headers.WWWAuthenticate = "CloudflareAccess";
                }

                http.Response.Headers.CacheControl = "no-store";
                await http.Response.WriteAsJsonAsync(new { code = refusal.Code, message = refusal.Message }, http.RequestAborted);
                return;
            }
            // Whom Access let in, for the sign-in to find their Person.
            if (result.Email is { Length: > 0 } email)
            {
                http.User = Readers.SignedIn(email, "CloudflareAccess");
            }

            await next(http);
        });
    }
}
