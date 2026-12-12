using System.Net.Mail;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;

namespace Lapillos;

/// <summary>
/// Cloudflare Access, checked again by the server. Access lets a request through to the tunnel only after sign-in, and
/// adds a token it signed, naming the Access application and the person. The server checks that token on every request,
/// so that a tunnel left without Access, or any other way in, still lets nobody through. Set in the section
/// <c>Access</c>. Off unless <c>Access:Enabled</c> is true, which the container image sets.
/// </summary>
public class CloudflareAccess
{
    /// <summary>The header in which Access sends its token to the server.</summary>
    public const string TokenHeader = "Cf-Access-Jwt-Assertion";

    /// <summary>The key, among the services, of what reads Access's signing keys.</summary>
    public const string Certs = "access-certs";

    public bool Enabled { get; set; }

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
            var host = (TeamDomain ?? "").Trim();
            if (host.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) host = host["https://".Length..];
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
        if (!Enabled) yield break;

        if (string.IsNullOrWhiteSpace(TeamDomain))
            yield return "Access:TeamDomain is not set. It is the Zero Trust team domain, such as myteam.cloudflareaccess.com.";
        else if (Uri.CheckHostName(TeamHost) != UriHostNameType.Dns || !TeamHost.Contains('.'))
            yield return $"Access:TeamDomain \"{TeamDomain}\" is not a domain, such as myteam.cloudflareaccess.com.";

        if (string.IsNullOrWhiteSpace(Audience))
            yield return "Access:Audience is not set. It is the Access application's Application Audience (AUD) tag.";

        foreach (var email in Emails)
            if (!MailAddress.TryCreate(email, out var address) || address.Address != email)
                yield return $"Access:AllowedEmails has \"{email}\", which is not an email address.";
    }
}

/// <summary>Why a request was refused, and the status it is answered with.</summary>
public record AccessRefusal(int Status, string Reason);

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

    /// <returns>Why the request with this token is refused, or null when it may go on.</returns>
    public async Task<AccessRefusal?> RefusalAsync(string? token, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(token))
            return new(StatusCodes.Status403Forbidden, "it has no Access token, so it didn't come through Access");

        TokenValidationResult result;
        try
        {
            result = await ValidateAsync(token, unknownKey: false, ct);
            // Cloudflare signs with a new key from time to time, so a token signed with a key not yet read has the
            // keys read again.
            if (result.Exception is SecurityTokenSignatureKeyNotFoundException)
                result = await ValidateAsync(token, unknownKey: true, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "Access's signing keys couldn't be read from {Address}", access.CertsAddress);
            return new(StatusCodes.Status503ServiceUnavailable, "Access's signing keys couldn't be read");
        }

        if (!result.IsValid)
            return new(StatusCodes.Status403Forbidden, $"its Access token was refused: {result.Exception?.Message}");

        if (emails.Count > 0)
        {
            var email = ((JsonWebToken)result.SecurityToken).TryGetPayloadValue<string>("email", out var e) ? e : null;
            if (email is null || !emails.Contains(email))
                return new(StatusCodes.Status403Forbidden, "its Access token is for an email address not in Access:AllowedEmails");
        }
        return null;
    }

    private async Task<TokenValidationResult> ValidateAsync(string token, bool unknownKey, CancellationToken ct) =>
        await tokens.ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = access.Issuer,
            ValidAudience = access.Audience,
            IssuerSigningKeys = await keys.GetAsync(unknownKey, ct),
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            RequireSignedTokens = true,
            RequireExpirationTime = true,
            ValidateLifetime = true,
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
            if (Fresh(unknownKey) is { } current) return current;

            await reading.WaitAsync(ct);
            try
            {
                // Another request may have read them while this one waited.
                if (Fresh(unknownKey) is { } meanwhile) return meanwhile;
                try
                {
                    keys = Read(await certs.GetDocumentAsync(address, ct));
                }
                catch (Exception e) when (keys is not null && e is not OperationCanceledException)
                {
                    log.LogWarning(e, "Access's signing keys couldn't be read again from {Address}, so those read before are kept", address);
                }
                readAt = time.GetUtcNow();
                return keys!;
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
    public static IServiceCollection AddCloudflareAccess(this IServiceCollection services, IConfiguration config)
    {
        var access = config.GetSection("Access").Get<CloudflareAccess>() ?? new();
        if (access.Problems().ToList() is { Count: > 0 } problems)
            throw new SettingsException(problems);

        services.AddSingleton(access);
        services.AddKeyedSingleton<IDocumentRetriever>(CloudflareAccess.Certs, (_, _) => new HttpDocumentRetriever { RequireHttps = true });
        services.TryAddSingleton(TimeProvider.System);
        return services.AddSingleton(s => new AccessCheck(
            access, s.GetRequiredKeyedService<IDocumentRetriever>(CloudflareAccess.Certs), s.GetRequiredService<TimeProvider>(),
            s.GetRequiredService<ILogger<AccessCheck>>()));
    }

    /// <summary>
    /// When Access is on, refuses every request without a valid Access token, before anything else answers it: the
    /// web app's pages and files as well as the api.
    /// </summary>
    public static void UseCloudflareAccess(this WebApplication app)
    {
        if (!app.Services.GetRequiredService<CloudflareAccess>().Enabled) return;

        var check = app.Services.GetRequiredService<AccessCheck>();
        var log = app.Services.GetRequiredService<ILogger<AccessCheck>>();
        app.Use(async (http, next) =>
        {
            if (await check.RefusalAsync(http.Request.Headers[CloudflareAccess.TokenHeader].ToString(), http.RequestAborted)
                is { } refusal)
            {
                log.LogWarning("Refused {Method} {Path}: {Reason}", http.Request.Method, http.Request.Path, refusal.Reason);
                http.Response.StatusCode = refusal.Status;
                return;
            }
            await next(http);
        });
    }
}
