using System.Buffers.Text;
using System.Globalization;
using System.Linq.Expressions;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.RateLimiting;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>The settings in the section <c>PublicLinks</c>.</summary>
public sealed class PublicLinkSettings
{
    /// <summary>How many requests a minute each client may make to <c>/api/public</c>, which is open to anyone.</summary>
    public int PerMinute { get; init; } = 60;

    /// <summary>
    /// How many Assets' files a minute each client may ask for beside them: a page of a Concept asks for one file for each
    /// image it shows, all at once, and a browser that has them asks again to hear that nothing changed.
    /// </summary>
    public int FilesPerMinute => FilesPerRequest * PerMinute;

    /// <summary>The files each request to the rest of the api leaves room for.</summary>
    public const int FilesPerRequest = 10;

    private readonly List<string> problems = [];

    public static PublicLinkSettings Read(IConfiguration config)
    {
        string? text = config["PublicLinks:PerMinute"];
        if (string.IsNullOrWhiteSpace(text))
        {
            return new();
        }

        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int perMinute) && perMinute is >= 1 and <= 10_000)
        {
            return new() { PerMinute = perMinute };
        }

        var settings = new PublicLinkSettings();
        settings.problems.Add($"PublicLinks:PerMinute is \"{text}\". It is how many requests a minute each client may make " +
            "to a public link, from 1 to 10000.");
        return settings;
    }

    /// <summary>What stops the server using these settings.</summary>
    public IEnumerable<string> Problems() => problems;
}

/// <summary>A journey's public link, as it is kept.</summary>
/// <param name="ListedAt">When the journey was put on the Public list. Empty while it isn't on it.</param>
public record PublicLink(string Token, DateTime Since, DateTime? ListedAt)
{
    /// <summary>The journey's, or null while it is off.</summary>
    public static PublicLink? Of(KnowledgeJourney journey) =>
        journey is { PublicToken: { } token, PublicSince: { } since } ? new(token, since, journey.ListedAt) : null;
}

/// <summary>A journey's public link, as its owner sees it.</summary>
/// <param name="Link">
/// The address to give out: <c>{SignIn:PublicUrl}/p/{token}</c>, or <c>/p/{token}</c> with no <c>PublicUrl</c>, for the web
/// app to put after its own address.
/// </param>
/// <param name="Since">When it was turned on.</param>
/// <param name="PersonalText">
/// Whether the journey cites the owner's own Sources, or has Passages or Sections marked personal, whose text the link
/// leaves out, though the AI's text may still say what they said in other words.
/// </param>
/// <param name="AgentText">
/// Whether an agent wrote any of its Sections, whose text may draw on code and notes the link doesn't show.
/// </param>
/// <param name="ListedAt">
/// When the journey was put on the Public list, which anyone who visits sees. Empty while it isn't on it.
/// </param>
public record PublicLinkView(string Link, DateTime Since, bool PersonalText, bool AgentText = false, DateTime? ListedAt = null);

/// <summary>
/// A journey as anyone with its public link sees it: the map of its explored Concepts, with nothing about the People who
/// read it, where they stopped, or who may change it.
/// </summary>
/// <param name="Name">The starting Concept's name.</param>
/// <param name="Sources">The ids of the Sources its Sections are written from, in order.</param>
/// <param name="UpdatedAt">When what it holds last changed.</param>
/// <param name="Goal">What its owner wants it to help them understand, as they typed it. Empty for an organic journey.</param>
public record PublicJourneyView(
    string Name, string RootId, Subject? Subject, IReadOnlyList<string> Sources, DateTime UpdatedAt,
    IReadOnlyList<ConceptView> Concepts, IReadOnlyList<CrossLinkView> CrossLinks, string? Goal = null);

/// <summary>Why a request about a public link was refused, as the api answers it.</summary>
public static class PublicLinkCodes
{
    /// <summary>429: this client has asked for public links too often this minute.</summary>
    public const string PublicLimit = "publicLimit";

    /// <summary>409: a journey with no public link can't be on the Public list.</summary>
    public const string PublicLinkOff = "publicLinkOff";

    /// <summary>409: an archived journey can't be put on the Public list.</summary>
    public const string JourneyArchived = "journeyArchived";
}

/// <summary>
/// Public links: an address that shows a journey's public text to anyone, read-only. The owner turns one on or off. Its
/// routes only read, never reach the AI, and answer the same whoever asks, signed in or not. docs/sign-in-and-sharing.md
/// is the design.
/// </summary>
public static class PublicLinks
{
    /// <summary>The web app's page for a public link: <c>/p/{token}</c>.</summary>
    public const string Page = "/p";

    /// <summary>The api's public routes.</summary>
    public const string Api = "/api/public";

    /// <summary>
    /// The paths a public link needs, which Cloudflare Access must let through without sign-in, and the server's own check
    /// of Access skips: the page, its api, and the web app's files, which are built from the public repository. Its icons
    /// and manifest are among them, as a phone may ask for those without the reader's cookies.
    /// </summary>
    public static bool IsOpenToAll(PathString path) =>
        path.StartsWithSegments(Page) || path.StartsWithSegments(Api) || path.StartsWithSegments("/assets")
        || path.StartsWithSegments("/icons") || path.Equals("/favicon.svg", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/manifest.webmanifest", StringComparison.OrdinalIgnoreCase);

    /// <summary>The Sections a public link shows, of an explored Concept its map shows.</summary>
    internal static readonly Expression<Func<Section, bool>> ShowsSection = s => s.Visibility == Visibility.Public;

    /// <summary>A public link's address.</summary>
    public static string Link(SignInSettings settings, string token) => $"{settings.PublicUrl}{Page}/{token}";

    public static IServiceCollection AddPublicLinks(this IServiceCollection services, PublicLinkSettings settings)
    {
        services.AddSingleton(settings);
        services.AddSingleton<PublicMapCounts>();
        return services.AddSingleton(s => PartitionedRateLimiter.Create<HttpContext, string>(http =>
        {
            bool file = IsFile(http.Request.Path);
            return RateLimitPartition.GetSlidingWindowLimiter((file ? "file " : "") + s.GetRequiredService<ClientAddresses>().Of(http), _ => new()
            {
                PermitLimit = file ? settings.FilesPerMinute : settings.PerMinute,
                Window = TimeSpan.FromMinutes(1),
                SegmentsPerWindow = 6,
                QueueLimit = 0,
                AutoReplenishment = true,
            });
        }));
    }

    /// <summary>Whether this is the address of an Asset's file, <c>/api/public/{token}/assets/{id}/file</c>, which routing also takes with a slash after it.</summary>
    private static bool IsFile(PathString path) =>
        path.StartsWithSegments(Api, out var rest) && rest.Value!.TrimEnd('/').Split('/') is ["", _, var assets, _, var file]
        && assets.Equals("assets", StringComparison.OrdinalIgnoreCase) && file.Equals("file", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The public page and api carry headers of their own: <c>Referrer-Policy: no-referrer</c>, so that neither a click nor
    /// an image passes the link on, <c>X-Robots-Tag: noindex</c>, and <c>Cache-Control: private, no-cache</c> on an answer
    /// that worked, so that a browser asks again each time, with the answer's <c>ETag</c>, and a link turned off stops
    /// working at once; Cloudflare and other shared caches keep nothing. Any other answer is <c>no-store</c>. Each client
    /// may ask the public api
    /// <see cref="PublicLinkSettings.PerMinute"/> times a minute, and for <see cref="PublicLinkSettings.FilesPerMinute"/>
    /// files beside that, and is then answered 429 <c>publicLimit</c>.
    /// </summary>
    public static void UsePublicLinks(this WebApplication app)
    {
        var limiter = app.Services.GetRequiredService<PartitionedRateLimiter<HttpContext>>();
        app.Use(async (http, next) =>
        {
            var path = http.Request.Path;
            bool api = path.StartsWithSegments(Api);
            if (!api && !path.StartsWithSegments(Page))
            {
                await next(http);
                return;
            }

            // Set last, over what the web app's files or the app-wide headers set.
            http.Response.OnStarting(() =>
            {
                var headers = http.Response.Headers;
                headers.CacheControl = http.Response.StatusCode is StatusCodes.Status200OK or StatusCodes.Status304NotModified
                    ? "private, no-cache"
                    : "no-store";
                headers["Referrer-Policy"] = "no-referrer";
                headers["X-Robots-Tag"] = "noindex";
                return Task.CompletedTask;
            });
            if (!api)
            {
                await next(http);
                return;
            }

            using var lease = limiter.AttemptAcquire(http);
            if (!lease.IsAcquired)
            {
                var wait = lease.TryGetMetadata(MetadataName.RetryAfter, out var after) ? after : TimeSpan.FromMinutes(1);
                http.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                await SignIn.RefuseAsync(http, StatusCodes.Status429TooManyRequests, PublicLinkCodes.PublicLimit,
                    "Too many requests for public links from here. Try again in a minute.");
                return;
            }
            await next(http);
        });
    }

    public static void MapPublicLinks(this IEndpointRouteBuilder app)
    {
        var journeys = app.MapGroup("/api/journeys");

        // Turns the journey's public link on, or gives the one it has.
        journeys.MapPut("{id:guid}/public", async (
            Guid id, JourneyWriter writer, LapillosDb db, CurrentPerson me, SignInSettings settings, CancellationToken ct) =>
            await writer.TurnPublicLinkOnAsync(id, me.Id) is { } on
                ? Results.Json(await ViewAsync(db, id, on, settings, ct), JourneyEndpoints.Json)
                : Results.NotFound())
            .RequireJourney(JourneyAccess.Owner);

        // Turns it off: the address answers as one never made, and turning it on again makes a new one.
        journeys.MapDelete("{id:guid}/public", async (Guid id, JourneyWriter writer, CurrentPerson me) =>
            await writer.TurnPublicLinkOffAsync(id, me.Id) ? Results.NoContent() : Results.NotFound())
            .RequireJourney(JourneyAccess.Owner);

        // Open to anyone with the token, and the same for everyone: nobody is looked up.
        var open = app.MapGroup(Api).OpenToAll();

        open.MapGet("{token}", async (string token, HttpContext http, LapillosDb db, CancellationToken ct) =>
            await MapAsync(db, token, ct) is { } map ? Tagged(http, map) : Unknown());

        open.MapGet("{token}/concepts/{conceptId}/sections", async (
            string token, string conceptId, HttpContext http, LapillosDb db, CancellationToken ct) =>
        {
            if (await MapAsync(db, token, ct) is not { } map)
            {
                return Unknown();
            }

            // Only a Concept the public map shows has its text read out, so that nothing it leaves out, such as what an
            // agent wrote beneath a Bridge not yet cemented, can be read by its id.
            if (!map.Concepts.Any(c => c.Id == conceptId))
            {
                return Tagged(http, new List<SectionView>());
            }

            int id = JourneyEndpoints.IdOf(conceptId);
            var sections = await Find(db, token)
                .SelectMany(j => j.Concepts).Where(c => c.Id == id && c.ExploredAt != null)
                .SelectMany(c => c.Sections).Where(ShowsSection).OrderBy(s => s.Position)
                .Include(s => s.Passages)
                .Include(s => s.Topic)
                .Include(s => s.Highlights).ThenInclude(h => h.Topic)
                .AsSplitQuery()
                .AsNoTracking()
                .ToListAsync(ct);
            return Tagged(http, sections.Select(PublicSection).ToList());
        });
    }

    /// <summary>
    /// The answer, with an <c>ETag</c> made from its own bytes, or 304 with no body when the browser already has it. Made
    /// from the answer itself, it changes with anything the answer shows, however the journey changed, and needs nothing
    /// kept: the journey is read each time, so that a link turned off answers 404 at once.
    /// </summary>
    internal static IResult Tagged<T>(HttpContext http, T value)
    {
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(value, JourneyEndpoints.Json);
        string tag = $"\"{Base64Url.EncodeToString(SHA256.HashData(body).AsSpan(0, 16))}\"";
        http.Response.Headers.ETag = tag;
        bool known = http.Request.Headers.IfNoneMatch.Any(header => header is not null && header.Split(',')
            .Select(t => t.Trim()).Any(t => t == "*" || t == tag || t == $"W/{tag}"));
        return known ? Results.StatusCode(StatusCodes.Status304NotModified) : Results.Bytes(body, "application/json; charset=utf-8");
    }

    /// <summary>The owner's view of the link, with whether the journey cites their own Sources.</summary>
    public static async Task<PublicLinkView> ViewAsync(
        LapillosDb db, Guid journeyId, PublicLink link, SignInSettings settings, CancellationToken ct)
    {
        var cited = await db.Journeys.Where(j => j.Id == journeyId)
            .SelectMany(j => j.Concepts).SelectMany(c => c.Sections).SelectMany(s => s.Passages)
            .Select(p => new { p.SourceId, p.ItemKey }).Distinct().ToListAsync(ct);
        var anchors = await db.Journeys.Where(j => j.Id == journeyId)
            .SelectMany(j => j.Concepts).Where(c => c.AnchorSourceId != null)
            .Select(c => new { SourceId = c.AnchorSourceId, ItemKey = c.AnchorKey }).Distinct().ToListAsync(ct);
        var sections = db.Journeys.Where(j => j.Id == journeyId).SelectMany(j => j.Concepts).SelectMany(c => c.Sections);
        bool marked = await sections.AnyAsync(s => s.Visibility == Visibility.Personal
            || s.Passages.Any(p => p.Visibility == Visibility.Personal), ct);
        bool agent = await sections.AnyAsync(s => s.AgentName != null, ct);
        bool personal = marked || cited.Any(p => SourceCatalog.IsPersonal(p.SourceId, p.ItemKey))
            || anchors.Any(a => SourceCatalog.IsPersonal(a.SourceId, a.ItemKey));
        return new(Link(settings, link.Token), link.Since, personal, agent, link.ListedAt);
    }

    /// <summary>
    /// The journey with this public link, or at this address on the Public list, while its owner hasn't been removed. Both
    /// show the same.
    /// </summary>
    internal static IQueryable<KnowledgeJourney> Find(LapillosDb db, string token) =>
        Shown(db).Where(j => j.PublicToken == token || j.ListedToken == token);

    /// <summary>Every journey whose owner hasn't been removed: one removed has no journey shown to anyone.</summary>
    internal static IQueryable<KnowledgeJourney> Shown(LapillosDb db) =>
        db.Journeys.Where(j => db.People.Any(p => p.Id == j.OwnerId && p.RemovedAt == null));

    /// <summary>
    /// The journeys on the Public list: what a visitor is shown, and what tells those who sign in that a journey is on it.
    /// </summary>
    internal static IQueryable<KnowledgeJourney> Listed(LapillosDb db) => Shown(db).Where(j => j.ListedToken != null);

    /// <summary>
    /// The map of the journey's explored Concepts, and the starting one, each reached from it through explored Concepts
    /// (or a Bridge's stones on the way to one, or on a Bridge between two Concepts once one of its stones is explored),
    /// and the Cross-links between them. The tray of Loose topics is never shown. Readers' names and an anchor on one of the owner's own items are left out.
    /// </summary>
    internal static async Task<PublicJourneyView?> MapAsync(LapillosDb db, string token, CancellationToken ct) =>
        Tokens.LooksLikeOne(token) ? await MapAsync(db, Find(db, token), ct) : null;

    /// <param name="one">Finds the journey, or none.</param>
    internal static async Task<PublicJourneyView?> MapAsync(LapillosDb db, IQueryable<KnowledgeJourney> one, CancellationToken ct)
    {
        // Tracked, so that each Concept's parent, and each Cross-link's ends, are filled in from those loaded.
        var journey = await one
            .Include(j => j.Concepts.Where(c => c.ExploredAt != null || c.BridgeId != null || EF.Property<int?>(c, "ParentId") == null).OrderBy(c => c.Id))
            .Include(j => j.CrossLinks.OrderBy(l => l.Id))
            .Include(j => j.Bridges)
            .AsSplitQuery()
            .SingleOrDefaultAsync(ct);
        if (journey is null)
        {
            return null;
        }

        // Parents come before their children, so one pass keeps only those reached from the start.
        HashSet<Concept> shown = [];
        // One whose parent isn't loaded, as it isn't explored, has none here either, so the start is told by its row.
        var root = journey.Concepts.Single(c => db.Entry(c).Property<int?>("ParentId").CurrentValue is null);
        var concepts = KnowledgeJourney.ParentsFirst(journey.Concepts);
        foreach (var concept in concepts.Where(c => c == root || (c.Parent is { } parent && shown.Contains(parent))))
        {
            shown.Add(concept);
        }

        // A Bridge's stones that are not explored yet show only where something explored lies beyond them.
        HashSet<Concept> leading = [];
        foreach (var concept in concepts.AsEnumerable().Reverse())
        {
            if (shown.Contains(concept) && concept.Parent is { } parent && (concept.ExploredAt is not null || leading.Contains(concept)))
            {
                leading.Add(parent);
            }
        }
        // A Bridge between two Concepts leads on to where it ends by its closing Cross-link: once any of its stones is
        // explored, all of them show, and so does that Cross-link. Until then it shows not at all, nor anything an agent
        // wrote beneath its stones, as it may still be removed (ADR 0020).
        var index = new RemovalIndex(journey);
        foreach (var bridge in journey.Bridges.Where(b => b.To is not null))
        {
            var stones = index.Stones[bridge.Id].ToList();
            if (journey.IsCemented(bridge))
            {
                leading.UnionWith(stones);
            }
            else if (stones.Find(s => s.Parent == bridge.From) is { } first)
            {
                shown.ExceptWith(Below(first, index));
            }
        }

        shown.RemoveWhere(c => c != root && c.ExploredAt is null && !leading.Contains(c));

        return new(root.Name, View.Id(root), journey.Subject, journey.Sources, journey.UpdatedAt,
            [.. shown.Select(PublicConcept)],
            [.. journey.CrossLinks.Where(l => l.From is not null && l.To is not null && shown.Contains(l.From) && shown.Contains(l.To))
                .Select(View.Of)],
            journey.Goal);
    }

    /// <summary>A Concept and everything that grew from it.</summary>
    private static IEnumerable<Concept> Below(Concept top, RemovalIndex index)
    {
        var queue = new Queue<Concept>([top]);
        while (queue.TryDequeue(out var c))
        {
            yield return c;
            foreach (var child in index.Children[c])
            {
                queue.Enqueue(child);
            }
        }
    }

    private static ConceptView PublicConcept(Concept c) => View.Of(c) with
    {
        HopEvidence = c.HopEvidence?.Visible(false),
        Status = c.ExploredAt is null ? ExplorationStatus.Unexplored : ExplorationStatus.Reading,
        Opened = false,
        Writing = false,
        Reader = null,
        ReaderId = null,
        LooseTopicId = null,
        Anchor = c.Anchor is { } anchor && !SourceCatalog.IsPersonal(anchor.SourceId, anchor.ItemKey) ? anchor : null,
    };

    /// <summary>
    /// A Section as anyone may see it: a Passage from the owner's own Sources, or marked personal, keeps its title but not
    /// its text, a picture, sound, film or document from them is left out, and a topic leads somewhere only once it has
    /// been explored. An agent's Section says which agent wrote it, but not for whom. A Section marked personal is never
    /// asked for here.
    /// </summary>
    private static SectionView PublicSection(Section s)
    {
        var view = View.Of(s);
        return view with
        {
            Passages = [.. s.Passages.OrderBy(p => p.Number).Select(p => p.KeptBack()
                ? View.KeptBack(p)
                : View.Of(p))],
            Agent = s.Agent is { } agent ? agent with { ReaderId = null, Reader = null } : null,
            Asset = s.Asset is { } asset && ShowsMedia(asset) ? view.Asset : null,
            Media = View.Of(s.Media.Where(ShowsMedia)),
            Topic = s.Topic?.ExploredAt is null ? null : view.Topic,
            Highlights = [.. s.Highlights.Where(h => h.Topic.ExploredAt is not null).OrderBy(h => h.Id)
                .Select(h => new HighlightView(h.Words, h.Start, new(View.Id(h.Topic), h.Topic.Name)))],
        };
    }

    /// <summary>A Section's picture, sound or film that a public link shows: one that isn't from the owner's own Sources.</summary>
    internal static bool ShowsMedia(Asset media) => !SourceCatalog.IsPersonal(media.SourceId, media.Key);

    internal static IResult Unknown() => SignIn.Problem(StatusCodes.Status404NotFound, SignInCodes.LinkUnknown,
        "This public link isn't one Lapillos made, or its owner has turned it off.");
}
