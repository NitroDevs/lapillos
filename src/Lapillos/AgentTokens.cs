using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>What an <see cref="AgentToken"/> may do through the MCP server.</summary>
public enum AgentAccess
{
    /// <summary>The read tools only.</summary>
    Read,
    /// <summary>The read tools, and the tools that write while <c>Mcp:Write</c> is on.</summary>
    Write,
}

/// <summary>
/// What an agent signs in to the MCP server with, as the Person who made it (ADR 0017). Kept only as a hash: the token
/// itself is shown once, when it is made.
/// </summary>
public class AgentToken
{
    public Guid Id { get; set; }
    public Guid PersonId { get; set; }
    /// <summary>What the Person called it, such as "Claude Code". An agent's Sections are marked with it.</summary>
    public string Name { get; set; } = "";
    public string TokenHash { get; set; } = "";
    public AgentAccess Access { get; set; }
    /// <summary>Whether the agent may search the Person's own Sources, such as their Zotero library, where they may use them.</summary>
    public bool OwnSources { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
}

public static class AgentTokenLimits
{
    /// <summary>The most tokens one Person may have.</summary>
    public const int MostPerPerson = 10;
    /// <summary>The longest name a token may have.</summary>
    public const int MaxName = 100;
    public const int ShortestDays = 1;
    public const int LongestDays = 365;
    public const int DefaultDays = 90;
}

public static class AgentTokenModel
{
    public static void Configure(ModelBuilder model) => model.Entity<AgentToken>(token =>
    {
        token.ToTable("AgentTokens");
        token.Property(t => t.Name).HasMaxLength(AgentTokenLimits.MaxName);
        token.Property(t => t.TokenHash).HasMaxLength(64);
        token.HasIndex(t => t.TokenHash).IsUnique();
        token.Property(t => t.Access).HasConversion<string>().HasMaxLength(10);
        token.HasOne<Person>().WithMany().HasForeignKey(t => t.PersonId).OnDelete(DeleteBehavior.Cascade);
    });
}

/// <summary>Why the token routes or <c>/mcp</c> refused a request, as the api answers it.</summary>
public static class AgentTokenCodes
{
    /// <summary>400: an access that is neither <c>read</c> nor <c>write</c>.</summary>
    public const string AccessInvalid = "accessInvalid";

    /// <summary>409: the Person has as many tokens as they may; 429: a token made too many calls this minute.</summary>
    public const string TokenLimit = "tokenLimit";

    /// <summary>401: <c>/mcp</c> without a token, or with one that is unknown, run out or revoked.</summary>
    public const string TokenInvalid = "tokenInvalid";

    /// <summary>403: <c>/mcp</c> asked from a page at another address than <c>SignIn:PublicUrl</c>.</summary>
    public const string OriginRefused = "originRefused";

    /// <summary>403: <c>/mcp</c> over plain HTTP, which only <c>SignIn:AllowHttp</c> or <c>localhost</c> allow.</summary>
    public const string HttpsNeeded = "httpsNeeded";

    /// <summary>429: as many calls that hold a whole file are under way as may be, and none ended in time.</summary>
    public const string LargeCallLimit = "largeCallLimit";
}

/// <summary>
/// The settings in the section <c>Mcp</c>, every switch off by default while the server is worked on (ADR 0017):
/// <c>Mcp:Enabled</c> turns on <c>/mcp</c>, tokens and the read tools, <c>Mcp:Write</c> the tools that write,
/// <c>Mcp:Sources</c> the tools that search the Sources the app holds (ADR 0019), and <c>Mcp:Asks</c>
/// lets a Person leave Explore and Find dates to their own agent (ADR 0043).
/// </summary>
public sealed class McpSettings
{
    /// <summary>What <c>Mcp:PerToken:PerMinute</c> is unless set.</summary>
    public const int DefaultPerMinute = 120;

    public bool Enabled { get; init; }

    /// <summary>Whether the tools that write are listed. Only while <see cref="Enabled"/> is on.</summary>
    public bool Write { get; init; }

    /// <summary>
    /// Whether the tools that search the Sources the app holds are listed (ADR 0019), with any token. Only while
    /// <see cref="Enabled"/> is on.
    /// </summary>
    public bool Sources { get; init; }

    /// <summary>
    /// Whether a Person can leave Explore and Find dates to their own agent, and agents hear of it (ADR 0043). Only while
    /// <see cref="Write"/> is on, as the agent does the writing.
    /// </summary>
    public bool Asks { get; init; }

    /// <summary>How many calls of any kind each token may make a minute.</summary>
    public int PerMinute { get; init; } = DefaultPerMinute;

    /// <exception cref="SettingsException">A switch isn't true or false, or the limit isn't a whole number from 1 to 10,000.</exception>
    public static McpSettings Read(IConfiguration config)
    {
        var problems = new List<string>();
        bool enabled = Switch("Mcp:Enabled");
        bool write = Switch("Mcp:Write");
        bool sources = Switch("Mcp:Sources");
        bool asks = Switch("Mcp:Asks");
        int perMinute = DefaultPerMinute;
        string? text = config["Mcp:PerToken:PerMinute"];
        if (!string.IsNullOrWhiteSpace(text) && !(int.TryParse(text, out perMinute) && perMinute is >= 1 and <= 10_000))
        {
            problems.Add($"Mcp:PerToken:PerMinute is \"{text}\". Set it to a number of calls from 1 to 10,000, or leave it out for {DefaultPerMinute}.");
            perMinute = DefaultPerMinute;
        }

        return problems.Count > 0
            ? throw new SettingsException(problems)
            : new McpSettings
            {
                Enabled = enabled,
                Write = enabled && write,
                Sources = enabled && sources,
                Asks = enabled && write && asks,
                PerMinute = perMinute,
            };

        bool Switch(string key)
        {
            string? value = config[key];
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            if (bool.TryParse(value, out bool on))
            {
                return on;
            }

            problems.Add($"{key} is \"{value}\". Set it to true or false.");
            return false;
        }
    }
}

/// <summary>Whether agents can use the MCP server here, for the web app to show the token screen.</summary>
/// <param name="Sources">Agents can search the Sources the app holds, and a token that may, the Person's own.</param>
/// <param name="Asks">Explore can be left to the Person's own agent.</param>
public record McpStatus(bool Enabled, bool Write, bool Sources = false, bool Asks = false)
{
    public static McpStatus Of(McpSettings settings) => new(settings.Enabled, settings.Write, settings.Sources, settings.Asks);
}

/// <param name="Access"><c>read</c> or <c>write</c>.</param>
/// <param name="OwnSources">Whether the agent may search the Person's own Sources, such as their Zotero library.</param>
public record AgentTokenView(
    Guid Id, string Name, AgentAccess Access, bool OwnSources, DateTime CreatedAt, DateTime ExpiresAt, DateTime? LastUsedAt)
{
    public static AgentTokenView Of(AgentToken t) =>
        new(t.Id, t.Name, t.Access, t.OwnSources, t.CreatedAt, t.ExpiresAt, t.LastUsedAt);
}

/// <param name="Token">The token, shown this once: only its hash is kept. The agent sends it as <c>Authorization: Bearer</c>.</param>
public record MadeAgentToken(
    Guid Id, string Name, AgentAccess Access, bool OwnSources, DateTime CreatedAt, DateTime ExpiresAt, DateTime? LastUsedAt,
    string Token);

/// <param name="Access"><c>read</c> or <c>write</c>.</param>
/// <param name="Days">How many days it works, from 1 to 365; 90 when left out.</param>
public record AgentTokenRequest(string? Name, string? Access, int? Days, bool OwnSources = false)
{
    /// <summary>What else was sent, such as what a page of an earlier release asks for.</summary>
    [JsonExtensionData]
    public IDictionary<string, JsonElement>? Others { get; init; }

    /// <summary>A page of a release before version 48 asks for it, and says that without personal text the agent reads less.</summary>
    internal bool IsFormer => Others?.ContainsKey("includesPersonal") == true;
}

/// <param name="Deleted">How many tokens were revoked.</param>
public record AgentTokensDeleted(int Deleted);

/// <summary>The Person's own Agent tokens, and an admin's revoking of a Person's, while <c>Mcp:Enabled</c> is on.</summary>
public static class AgentTokens
{
    /// <summary>What every token starts with, so that a secret scanner or a person can tell one.</summary>
    public const string Prefix = "lapillos_";

    /// <summary>A new token, to show once, and its hash, to keep.</summary>
    public static (string Token, string Hash) New()
    {
        string token = Prefix + Tokens.New();
        return (token, Tokens.Hash(token));
    }

    /// <summary>Whether text could be a token at all, so that anything else is turned away before a lookup.</summary>
    public static bool LooksLikeOne(string? text) =>
        text is not null && text.StartsWith(Prefix, StringComparison.Ordinal) && Tokens.LooksLikeOne(text[Prefix.Length..]);

    public static IServiceCollection AddMcpSettings(this IServiceCollection services, IConfiguration config) =>
        services.AddSingleton(McpSettings.Read(config));

    public static void MapAgentTokens(this IEndpointRouteBuilder app)
    {
        var mine = app.MapGroup("/api/me/agent-tokens").AddEndpointFilter(RefuseWhileOff);

        mine.MapGet("", async (CurrentPerson me, LapillosDb db, CancellationToken ct) =>
            Results.Json((await db.AgentTokens.AsNoTracking().Where(t => t.PersonId == me.Id).OrderBy(t => t.CreatedAt).ToListAsync(ct))
                .Select(AgentTokenView.Of), SignIn.Json));

        mine.MapPost("", MakeAsync);

        mine.MapDelete("{id:guid}", async (Guid id, CurrentPerson me, LapillosDb db, CancellationToken ct) =>
            await db.AgentTokens.Where(t => t.Id == id && t.PersonId == me.Id).ExecuteDeleteAsync(ct) > 0
                ? Results.NoContent()
                : Results.NotFound());

        app.MapGroup("/api/admin").AdminOnly().AddEndpointFilter(RefuseWhileOff)
            .MapDelete("people/{id:guid}/agent-tokens", async (Guid id, LapillosDb db, CancellationToken ct) =>
                await db.People.AnyAsync(p => p.Id == id, ct)
                    ? Results.Json(new AgentTokensDeleted(await RevokeAllAsync(db, id, ct)), SignIn.Json)
                    : Results.NotFound());
    }

    /// <summary>Revokes all of a Person's tokens, as when they are removed.</summary>
    public static Task<int> RevokeAllAsync(LapillosDb db, Guid personId, CancellationToken ct) =>
        db.AgentTokens.Where(t => t.PersonId == personId).ExecuteDeleteAsync(ct);

    private static async Task<IResult> MakeAsync(
        AgentTokenRequest request, CurrentPerson me, LapillosDb db, SignInSettings settings, TimeProvider time, CancellationToken ct)
    {
        if (request.IsFormer)
        {
            return SignIn.Problem(StatusCodes.Status400BadRequest, AgentTokenCodes.AccessInvalid,
                "An agent reads all of every journey you can open now. Reload the page, then make the token again.");
        }

        string? name = Readers.Tidy(request.Name);
        if (name is null or { Length: > AgentTokenLimits.MaxName })
        {
            return SignIn.Problem(StatusCodes.Status400BadRequest, SignInCodes.NameInvalid,
                $"Give the token a name, such as the agent's, of {AgentTokenLimits.MaxName} characters at most.");
        }

        AgentAccess? access = request.Access?.Trim().ToLowerInvariant() switch
        {
            "read" => AgentAccess.Read,
            "write" => AgentAccess.Write,
            _ => null,
        };
        if (access is null)
        {
            return SignIn.Problem(StatusCodes.Status400BadRequest, AgentTokenCodes.AccessInvalid,
                "A token's access is read or write.");
        }

        int days = request.Days ?? AgentTokenLimits.DefaultDays;
        if (days is < AgentTokenLimits.ShortestDays or > AgentTokenLimits.LongestDays)
        {
            return SignIn.Problem(StatusCodes.Status400BadRequest, SignInCodes.DaysInvalid,
                $"A token works for {AgentTokenLimits.ShortestDays} to {AgentTokenLimits.LongestDays} days.");
        }

        var now = time.GetUtcNow().UtcDateTime;
        // As for a passkey: a session left open on someone else's computer can't make one. Only Links mode has sessions.
        if (settings.Mode == SignInMode.Links)
        {
            var signedInAt = await db.Sessions.Where(s => s.Id == me.SessionId).Select(s => (DateTime?)s.CreatedAt).FirstOrDefaultAsync(ct);
            if (signedInAt is null || signedInAt.Value + Passkeys.AddWithin < now)
            {
                return SignIn.Problem(StatusCodes.Status403Forbidden, PasskeyCodes.SignInAgain,
                    "To make a token, sign in again first, then make it within 10 minutes.");
            }
        }

        if (await db.AgentTokens.CountAsync(t => t.PersonId == me.Id, ct) >= AgentTokenLimits.MostPerPerson)
        {
            return SignIn.Problem(StatusCodes.Status409Conflict, AgentTokenCodes.TokenLimit,
                $"You have {AgentTokenLimits.MostPerPerson} agent tokens, the most you can have. Revoke one to make another.");
        }

        var (token, hash) = New();
        var made = new AgentToken
        {
            Id = Guid.CreateVersion7(),
            PersonId = me.Id,
            Name = name,
            TokenHash = hash,
            Access = access.Value,
            OwnSources = request.OwnSources,
            CreatedAt = now,
            ExpiresAt = now.AddDays(days),
        };
        db.AgentTokens.Add(made);
        await db.SaveChangesAsync(ct);
        var view = AgentTokenView.Of(made);
        return Results.Json(
            new MadeAgentToken(view.Id, view.Name, view.Access, view.OwnSources, view.CreatedAt, view.ExpiresAt, view.LastUsedAt, token),
            SignIn.Json, statusCode: StatusCodes.Status201Created);
    }

    private static ValueTask<object?> RefuseWhileOff(EndpointFilterInvocationContext context, EndpointFilterDelegate next) =>
        context.HttpContext.RequestServices.GetRequiredService<McpSettings>().Enabled
            ? next(context)
            : ValueTask.FromResult<object?>(Results.NotFound());
}
