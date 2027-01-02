using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>
/// The agent signed in to <c>/mcp</c> with an <see cref="AgentToken"/>, for this request: who it is, as which Person, and
/// what it may do.
/// </summary>
/// <param name="Name">The token's name, which marks the agent's Sections.</param>
/// <param name="OwnSources">Whether it may search the Person's own Sources, such as their Zotero library, where they may use them.</param>
public sealed record AgentCaller(Guid TokenId, string Name, AgentAccess Access, bool OwnSources, CurrentPerson Person)
{
    private static readonly object Key = new();

    /// <summary>The writer the agent's Sections are marked with.</summary>
    public AgentWriter Writer => new(Name, Person.Id, Person.ReaderName);

    public static AgentCaller? Find(HttpContext? http) =>
        http is not null && http.Items.TryGetValue(Key, out object? found) ? found as AgentCaller : null;

    internal static void Set(HttpContext http, AgentCaller caller) => http.Items[Key] = caller;
}

/// <summary>
/// Lapillos as an MCP server for agents (ADR 0017): <c>/mcp</c>, over Streamable HTTP, stateless, signed in to only with an
/// <see cref="AgentToken"/>. Off, and answering 404, unless <c>Mcp:Enabled</c>; the tools that write are listed only with
/// <c>Mcp:Write</c> and a <c>write</c> token, and those that search the Sources the app holds only with <c>Mcp:Sources</c>
/// (ADR 0019).
/// </summary>
public static class McpServer
{
    public const string Path = "/mcp";

    /// <summary>The tools that change a journey, listed only to a <c>write</c> token while <c>Mcp:Write</c> is on.</summary>
    public static readonly IReadOnlySet<string> WriteTools = new HashSet<string>(
        [
            "import_journey", "start_journey", "add_concept", "add_section", "add_cross_link", "revise_section", "revise_concept", "rename_journey",
            "set_visibility", .. AgentAssetTools.WriteTools, .. AgentTimelineTools.WriteTools,
        ], StringComparer.Ordinal);

    /// <summary>
    /// How tools read their arguments and write their answers: the api's names, with the named values spelt as the journey
    /// file spells them.
    /// </summary>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>The server and its tools, behind <see cref="McpSettings"/>, which must be registered too.</summary>
    public static IServiceCollection AddLapillosMcp(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddSingleton(provider => new AgentSourceLimits(
            provider.GetRequiredService<IConfiguration>(), provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton(provider => new AgentPassageRefs(provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<LargeCalls>();
        services.AddSingleton<AgentAsks>();
        services.AddSingleton(provider => PartitionedRateLimiter.Create<Guid, Guid>(token =>
            RateLimitPartition.GetSlidingWindowLimiter(token, _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = provider.GetRequiredService<McpSettings>().PerMinute,
                Window = TimeSpan.FromMinutes(1),
                SegmentsPerWindow = 6,
                QueueLimit = 0,
            })));
        services.AddMcpServer(options =>
            {
                options.ServerInfo = new() { Name = "lapillos", Version = DataVersion.Current.ToString(System.Globalization.CultureInfo.InvariantCulture) };
                options.ServerInstructions =
                    "Lapillos keeps Knowledge Journeys: maps of Concepts, each with text in Sections that cite Passages. " +
                    "Journeys are the signed-in Person's own and those shared with everyone. Ask get_schema for the shapes. " +
                    "Ids of Concepts look like c12. Everyone who can open a journey sees all of it, and anyone with its link when " +
                    "get_journey says public, so add what comes from the Person's own sources or files there only if they want it seen. The app checks a journey's shape, not whether what it says is true.";
            })
            .WithHttpTransport(options => options.Stateless = true)
            .WithTools([typeof(AgentTools), typeof(AgentAssetTools), typeof(AgentSourceTools), typeof(AgentTimelineTools), typeof(AgentAskTools)], Json)
            .WithRequestFilters(filters =>
            {
                filters.AddListToolsFilter(next => async (context, ct) =>
                {
                    var result = await next(context, ct);
                    if (!MayWrite(context.Services))
                    {
                        result.Tools = [.. result.Tools.Where(t => !WriteTools.Contains(t.Name))];
                    }

                    if (!MaySearch(context.Services))
                    {
                        result.Tools = [.. result.Tools.Where(t => !AgentSourceTools.Names.Contains(t.Name))];
                    }

                    if (!MayAnswerAsks(context.Services))
                    {
                        result.Tools = [.. result.Tools.Where(t => !AgentAskTools.Names.Contains(t.Name))];
                    }

                    return result;
                });
                filters.AddCallToolFilter(next => async (context, ct) =>
                    WriteTools.Contains(context.Params?.Name ?? "") && !MayWrite(context.Services)
                        ? AgentTools.Refused(StatusCodes.Status403Forbidden, "writeRefused",
                            "This token may only read, or the server doesn't let agents write yet (Mcp:Write).")
                        : AgentSourceTools.Names.Contains(context.Params?.Name ?? "") && !MaySearch(context.Services)
                        ? AgentTools.Refused(StatusCodes.Status403Forbidden, "sourcesRefused",
                            "The server doesn't let agents search its Sources yet (Mcp:Sources).")
                        : AgentAskTools.Names.Contains(context.Params?.Name ?? "") && !MayAnswerAsks(context.Services)
                        ? AgentTools.Refused(StatusCodes.Status403Forbidden, "asksRefused",
                            "This token may only read, or the server doesn't leave anything to agents (Mcp:Asks).")
                        : LargeCalls.Tools.Contains(context.Params?.Name ?? "") && !await TurnAsync(context.Services, ct)
                        ? AgentTools.Refused(StatusCodes.Status429TooManyRequests, AgentTokenCodes.LargeCallLimit, LargeCallLimit, retryAfter: 10)
                        : await next(context, ct));
            });
        // After the options above, which it adds to.
        services.AddOptions<ModelContextProtocol.Server.McpServerOptions>().Configure<McpSettings>((options, settings) =>
        {
            if (settings.Asks)
            {
                AgentEvents.Add(options);
            }
        });
        return services;
    }

    private const string LargeCallLimit = "Other calls with whole files are under way. Try again in a few seconds, one file at a time.";

    private static async Task<bool> TurnAsync(IServiceProvider? services, CancellationToken ct) =>
        services?.GetService<LargeCalls>() is not { } large
        || services.GetService<IHttpContextAccessor>()?.HttpContext is not { } http
        || await large.EnterAsync(http, ct);

    private static bool MaySearch(IServiceProvider? services) => services?.GetService<McpSettings>()?.Sources == true;

    /// <summary>Whether the token may answer what its Person asks for in the app: it may write, and <c>Mcp:Asks</c> is on.</summary>
    private static bool MayAnswerAsks(IServiceProvider? services) => services?.GetService<McpSettings>()?.Asks == true && MayWrite(services);

    internal static bool MayWrite(IServiceProvider? services)
    {
        var settings = services?.GetService<McpSettings>();
        var http = services?.GetService<IHttpContextAccessor>()?.HttpContext;
        return settings?.Write == true && AgentCaller.Find(http)?.Access == AgentAccess.Write;
    }

    /// <summary>
    /// Whether Cloudflare Access's check lets a request through to <c>/mcp</c>, as it does public links: only while the
    /// server is on, and only with what looks like a token, which <see cref="UseMcpServer"/> then checks.
    /// </summary>
    public static bool PassesAccess(HttpContext http, McpSettings settings) =>
        settings.Enabled && http.Request.Path.StartsWithSegments(Path) && AgentTokens.LooksLikeOne(BearerOf(http));

    private static string? BearerOf(HttpContext http) =>
        http.Request.Headers.Authorization.ToString() is { } header && header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? header["Bearer ".Length..].Trim()
            : null;

    /// <summary>
    /// In front of <c>/mcp</c>: 404 while it is off, 409 while the database is held, 403 <c>httpsNeeded</c> over plain HTTP
    /// that the settings don't allow, 403 <c>originRefused</c> from a page at another address, 401 <c>tokenInvalid</c>
    /// without a working token, 429 <c>tokenLimit</c> past a token's calls a minute, and 429 <c>largeCallLimit</c> when a
    /// large request has waited too long for its turn (<see cref="LargeCalls"/>). Otherwise the request is the token's
    /// Person's.
    /// </summary>
    public static void UseMcpServer(this WebApplication app)
    {
        var settings = app.Services.GetRequiredService<McpSettings>();
        var signIn = app.Services.GetRequiredService<SignInSettings>();
        var gate = app.Services.GetRequiredService<DatabaseGate>();
        var time = app.Services.GetRequiredService<TimeProvider>();
        var limiter = app.Services.GetRequiredService<PartitionedRateLimiter<Guid>>();
        var large = app.Services.GetRequiredService<LargeCalls>();
        app.Use(async (http, next) =>
        {
            if (!http.Request.Path.StartsWithSegments(Path))
            {
                await next(http);
                return;
            }

            http.Response.Headers.CacheControl = "no-store";
            if (!settings.Enabled)
            {
                http.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            if (gate.IsHeld)
            {
                await RefuseAsync(http, StatusCodes.Status409Conflict, DatabaseEndpoints.Unsupported,
                    "Lapillos is waiting for its admin to choose what to do with its database.");
                return;
            }

            if (!SecureEnough(http, signIn))
            {
                await RefuseAsync(http, StatusCodes.Status403Forbidden, AgentTokenCodes.HttpsNeeded,
                    "Agents reach Lapillos over HTTPS, unless SignIn:AllowHttp allows plain HTTP or it is on this computer.");
                return;
            }

            if (http.Request.Headers.Origin.ToString() is { Length: > 0 } origin && !SameOrigin(origin, http, signIn))
            {
                await RefuseAsync(http, StatusCodes.Status403Forbidden, AgentTokenCodes.OriginRefused,
                    "Requests from a page at another address are refused.");
                return;
            }

            var now = time.GetUtcNow().UtcDateTime;
            var db = http.RequestServices.GetRequiredService<LapillosDb>();
            string? token = BearerOf(http);
            var found = AgentTokens.LooksLikeOne(token)
                ? await (
                    from t in db.AgentTokens
                    join p in db.People on t.PersonId equals p.Id
                    where t.TokenHash == Tokens.Hash(token!) && t.ExpiresAt > now && p.RemovedAt == null
                    select new { Token = t, Person = p }).AsNoTracking().FirstOrDefaultAsync(http.RequestAborted)
                : null;
            if (found is null)
            {
                http.Response.Headers.WWWAuthenticate = "Bearer";
                await RefuseAsync(http, StatusCodes.Status401Unauthorized, AgentTokenCodes.TokenInvalid,
                    "Send a Lapillos agent token as Authorization: Bearer. This one is unknown, has run out or was revoked.");
                return;
            }

            using var lease = limiter.AttemptAcquire(found.Token.Id);
            if (!lease.IsAcquired)
            {
                http.Response.Headers.RetryAfter = "60";
                await RefuseAsync(http, StatusCodes.Status429TooManyRequests, AgentTokenCodes.TokenLimit,
                    $"This token has made {settings.PerMinute} calls in the last minute, as many as one may. Try again in a minute.");
                return;
            }

            if (HttpMethods.IsPost(http.Request.Method) && await large.IsLargeAsync(http.Request, http.RequestAborted)
                && !await large.EnterAsync(http, http.RequestAborted))
            {
                http.Response.Headers.RetryAfter = "10";
                await RefuseAsync(http, StatusCodes.Status429TooManyRequests, AgentTokenCodes.LargeCallLimit, LargeCallLimit);
                return;
            }

            // When it was last used, to the minute, so that most calls write nothing.
            if (found.Token.LastUsedAt is not { } last || now - last >= TimeSpan.FromMinutes(1))
            {
                await db.AgentTokens.Where(t => t.Id == found.Token.Id)
                    .ExecuteUpdateAsync(set => set.SetProperty(t => t.LastUsedAt, now), http.RequestAborted);
            }

            var person = CurrentPerson.Of(found.Person);
            CurrentPerson.Set(http, person);
            AgentCaller.Set(http, new(found.Token.Id, found.Token.Name, found.Token.Access, found.Token.OwnSources, person));
            AnswerFile.Use(http);
            await next(http);
        });
    }

    public static void MapLapillosMcp(this IEndpointRouteBuilder app) => app.MapMcp(Path);

    /// <summary>
    /// Like Links mode, plain HTTP only where <c>SignIn:AllowHttp</c> allows it or on this computer. Without a public
    /// address, the request's own is judged.
    /// </summary>
    private static bool SecureEnough(HttpContext http, SignInSettings signIn)
    {
        if (signIn.AllowHttp)
        {
            return true;
        }

        if (signIn.PublicUrl is { } publicUrl && Uri.TryCreate(publicUrl, UriKind.Absolute, out var url))
        {
            return url.Scheme == Uri.UriSchemeHttps || IsLocal(url.Host);
        }

        return http.Request.IsHttps || IsLocal(http.Request.Host.Host);
    }

    private static bool IsLocal(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || (System.Net.IPAddress.TryParse(host.Trim('[', ']'), out var address) && System.Net.IPAddress.IsLoopback(address));

    /// <summary>The page's address against <c>SignIn:PublicUrl</c>'s, or the request's own without one.</summary>
    private static bool SameOrigin(string origin, HttpContext http, SignInSettings signIn)
    {
        string expected = signIn.PublicUrl is { } publicUrl && Uri.TryCreate(publicUrl, UriKind.Absolute, out var url)
            ? url.GetLeftPart(UriPartial.Authority)
            : $"{http.Request.Scheme}://{http.Request.Host}";
        return Uri.TryCreate(origin, UriKind.Absolute, out var given)
            && string.Equals(given.GetLeftPart(UriPartial.Authority), expected, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task RefuseAsync(HttpContext http, int status, string code, string message)
    {
        http.Response.StatusCode = status;
        await http.Response.WriteAsJsonAsync(new { code, message }, http.RequestAborted);
    }
}
