using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>
/// A web page a reader added to a Concept, which the server reads again whenever something is written there. Only its
/// address and title are kept, never its text: what is written from it keeps the Passages it cites, as always.
/// </summary>
public class LinkedPage(string url, string title, DateTime addedAt)
{
    /// <summary>The most a Concept has.</summary>
    public const int Most = 10;

#pragma warning disable S1144 // EF Core sets it.
    public int Id { get; private set; }
#pragma warning restore S1144
    /// <summary>As <see cref="GivenPages.AddressOf"/> gives it.</summary>
    public string Url { get; private set; } = url;
    public string Title { get; private set; } = title;
    /// <summary>Who added it. Empty in a journey imported from a file, which keeps only the name.</summary>
    public Guid? PersonId { get; init; }
    public string? Reader { get; init; }
    public DateTime AddedAt { get; private set; } = addedAt;
}

/// <summary>
/// Reads the web pages readers give: ones they paste in a Chat, and ones they added to a Concept. Readers name any
/// address, so unlike <see cref="TrustedWebsitesSource"/> the guard isn't a list of sites but <see cref="PublicWeb"/>:
/// only the public web, over https. The model that writes has no tool, and gets the words as numbered Passages.
/// It is no Source a journey chooses, so it isn't in <see cref="SourceRegistry"/>.
/// </summary>
/// <param name="pages">What reads a page, or nothing where the server's settings turn this off.</param>
public sealed partial class GivenPages(IWebPages? pages, ILogger<GivenPages> log)
{
    /// <summary>The id its Passages carry.</summary>
    public const string Id = "pages";
    /// <summary>The most pages read for one piece of writing.</summary>
    public const int MaxRead = 4;
    /// <summary>The longest title one keeps.</summary>
    public const int MaxTitle = 200;
    /// <summary>The most Passages from one page, however short its parts are.</summary>
    private const int MaxPassages = 20;
    /// <summary>A part cut shorter than this says too little to cite.</summary>
    private const int LeastExcerpt = 200;

    public static SourceManifest Manifest { get; } = new(
        Id, "Pages you gave", "web pages the reader gave", [], [Presentation.Prose], [], [],
        new(DataKind.Public, ToModel.Text, SourceHosting.Anywhere), null, TimeSpan.FromSeconds(12), Concurrency: 3 * MaxRead)
    {
        CitingNote = "The reader chose the web pages they gave: draw on them, and cite them, for what the reader asks, even where that is not about the Concept.",
        Link = p => p.ItemKey,
        LinksCheckedWhenStored = true,
        PromptLabel = p => $"{p.Byline}: \"{p.Title}\"{(p.Heading is null ? "" : $", section \"{p.Heading}\"")}",
    };

    private readonly SemaphoreSlim fewAtATime = new(Manifest.Concurrency);

    /// <summary>Whether this server reads such pages at all.</summary>
    public bool IsOn => pages is not null;

    /// <summary>Held while a page is added, so that two at once can't pass the most a Concept has, or be the same one.</summary>
    public SemaphoreSlim Adding { get; } = new(1, 1);

    /// <summary>
    /// The address of a page on the public web, tidied, or nothing for any other: https (http is asked for over https), a
    /// host with a public name, no port, user name or password. Its fragment is dropped.
    /// </summary>
    public static string? AddressOf(string? text)
    {
        if (text is null || text.Length > MapLimits.ItemKey || !Uri.TryCreate(text.Trim(), UriKind.Absolute, out var url)
            || (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp) || !url.IsDefaultPort || url.UserInfo.Length > 0
            || url.HostNameType != UriHostNameType.Dns || !PublicWeb.IsPublicName(url.IdnHost))
        {
            return null;
        }

        string address = $"https://{url.IdnHost}{url.PathAndQuery}";
        return address.Length <= Math.Min(MapLimits.Link, MapLimits.ItemKey) ? address : null;
    }

    /// <summary>The addresses of pages in what a reader said, once each, in order.</summary>
    public static IReadOnlyList<string> AddressesIn(string message) =>
        [.. Written(message).Select(AddressOf).OfType<string>().Distinct(StringComparer.Ordinal)];

    /// <summary>The addresses in what a reader said that are never read, as they wrote them: ones that aren't of the public web.</summary>
    public static IReadOnlyList<string> RefusedIn(string message) =>
        [.. Written(message).Where(a => AddressOf(a) is null).Distinct(StringComparer.Ordinal)];

    private static IEnumerable<string> Written(string message) => WebAddress().Matches(message).Select(m => Trimmed(m.Value));

    /// <summary>What a reader said, without the addresses in it: what to look for in the pages.</summary>
    public static string WithoutAddresses(string message) => WebAddress().Replace(message, " ").Trim();

    /// <summary>The page's title, or its host when it has none. Nothing when it can't be read or holds no words.</summary>
    public async Task<string?> TitleAsync(string address, CancellationToken ct) =>
        await ReadAsync(address, ct) is { } page ? page.Title : null;

    /// <summary>
    /// Passages from the pages, within a number of characters shared between them: the whole of a short page, or a long
    /// one's start and the parts that share the most words with what is being written, in the page's order. Never throws
    /// for a page that can't be read, which gives none.
    /// </summary>
    public async Task<SourceFinding> FindAsync(IReadOnlyList<string> addresses, string concept, string? focus, int maxCharacters, CancellationToken ct)
    {
        var asked = addresses.Take(MaxRead).ToList();
        var read = (await Task.WhenAll(asked.Select(a => ReadAsync(a, ct)))).OfType<ReadPage>().ToList();
        if (read.Count == 0)
        {
            return SourceFinding.Failed(SourceUse.Unreachable);
        }

        var wanted = WikipediaClient.WordsOf($"{concept} {focus}");
        var now = DateTime.UtcNow;
        var passages = new List<Passage>();
        foreach (var page in read)
        {
            int room = maxCharacters / read.Count;
            // What the model is given with each Passage counts too, as a page may be all headings.
            int Label(WebPageText.Part p) => page.Title.Length + (p.Heading?.Length ?? 0) + new Uri(page.Address).Host.Length;
            var chosen = new List<(WebPageText.Part Part, int Index)>();
            foreach (var part in page.Parts.Select((p, i) => (Part: p, Index: i))
                .OrderByDescending(p => p.Index == 0)
                .ThenByDescending(p => WikipediaClient.WordsOf($"{p.Part.Heading} {p.Part.Text}").Count(wanted.Contains))
                .ThenBy(p => p.Index))
            {
                int length = part.Part.Text.Length + Label(part.Part);
                if (chosen.Count < MaxPassages && length <= room)
                {
                    chosen.Add(part);
                    room -= length;
                }
            }

            // Every part is longer than there is room for: the start of the page, cut short.
            if (chosen.Count == 0 && room - Label(page.Parts[0]) - 1 is >= LeastExcerpt and var most)
            {
                string start = page.Parts[0].Text[..most];
                chosen.Add((page.Parts[0] with { Text = $"{start[..(start.LastIndexOf(' ') is > 0 and var space ? space : most)]}…" }, 0));
            }

            int before = passages.Count;
            passages.AddRange(chosen.OrderBy(p => p.Index).Select((p, i) => new Passage(
                before + i + 1, page.Title, MapLimits.Line(p.Part.Heading, MaxTitle), p.Part.Text, null, now)
            {
                SourceId = Id,
                ItemKey = page.Address,
                Byline = new Uri(page.Address).Host,
                Presentation = Presentation.Prose,
            }));
        }

        return new(passages);
    }

    private sealed record ReadPage(string Address, string Title, IReadOnlyList<WebPageText.Part> Parts);

    private async Task<ReadPage?> ReadAsync(string address, CancellationToken ct)
    {
        if (pages is null)
        {
            return null;
        }

        // Its own time limit covers the whole page, however slowly it comes.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Manifest.Wait);
        try
        {
            await fewAtATime.WaitAsync(limit.Token);
            try
            {
                // Its host alone is logged: the rest of an address may say what someone is reading.
                if (await pages.GetAsync(new(address), u => AddressOf(u.AbsoluteUri) is not null && u.Scheme == Uri.UriSchemeHttps, limit.Token) is not { } page)
                {
                    log.LogInformation("A page a reader gave on {Host} couldn't be read", new Uri(address).Host);
                    return null;
                }

                var (title, parts) = WebPageText.Read(page.Html);
                return parts.Count == 0 ? null : new(address, MapLimits.Line(title, MaxTitle) ?? new Uri(address).Host, parts);
            }
            finally
            {
                fewAtATime.Release();
            }
        }
        catch (Exception e) when (e is RegexMatchTimeoutException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            log.LogInformation("A page a reader gave on {Host} took too long to read", new Uri(address).Host);
            return null;
        }
    }

    /// <summary>An address in a sentence, without the punctuation after it, or a bracket it doesn't open itself.</summary>
    private static string Trimmed(string address)
    {
        while (address.Length > 0 && (".,;:!?'\"*".Contains(address[^1]) || (address[^1] == ')' && address.Count(c => c == ')') > address.Count(c => c == '('))))
        {
            address = address[..^1];
        }

        return address;
    }

    [GeneratedRegex(@"\bhttps?://[^\s<>\[\]""]+", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex WebAddress();
}

/// <summary>
/// Keeps a request a reader chose the address of on the public web. A name is looked up here and only the public
/// addresses it gives are connected to, so that no name, redirect or change of DNS leads to this computer, its network
/// or a cloud's own services.
/// </summary>
public static class PublicWeb
{
    private static readonly string[] PrivateNames = [".localhost", ".local", ".internal", ".home", ".lan", ".intranet", ".corp", ".arpa", ".onion", ".flycast"];

    // Everything set apart from the public internet: https://www.iana.org/assignments/iana-ipv4-special-registry
    private static readonly IPNetwork[] Special = [.. new[]
    {
        "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12", "192.0.0.0/24", "192.0.2.0/24",
        "192.88.99.0/24", "192.168.0.0/16", "198.18.0.0/15", "198.51.100.0/24", "203.0.113.0/24", "224.0.0.0/3",
        // Within 2000::/3, the only part of IPv6 that is public: Teredo and others, examples, and 6to4, which can hold a private IPv4 address.
        "2001::/23", "2001:db8::/32", "2002::/16", "3fff::/20",
    }.Select(IPNetwork.Parse)];

    private static readonly IPNetwork PublicV6 = IPNetwork.Parse("2000::/3");

    public static bool IsPublicName(string host) =>
        host.Contains('.') && !host.EndsWith('.') && !PrivateNames.Any(n => host.EndsWith(n, StringComparison.OrdinalIgnoreCase));

    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return (address.AddressFamily == AddressFamily.InterNetwork || PublicV6.Contains(address)) && !Special.Any(n => n.Contains(address));
    }

    /// <summary>Connects only to public addresses, with no proxy or cookies, and leaves redirects to the caller to check.</summary>
    public static SocketsHttpHandler Handler() => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        ConnectCallback = ConnectAsync,
    };

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        IPAddress[] found = [.. (await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct)).Where(IsPublic)];
        if (found.Length == 0)
        {
            throw new HttpRequestException("That name has no address on the public web.");
        }

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(found, context.DnsEndPoint.Port, ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}

/// <summary>Made-up pages, without going online. One whose address ends in <c>/missing</c> can't be read.</summary>
public sealed class ScriptedGivenPages : IWebPages
{
    private readonly ScriptedWebPages pages = new();

    public Task<WebPage?> GetAsync(Uri url, Func<Uri, bool> allowed, CancellationToken ct) =>
        url.AbsolutePath.EndsWith("/missing", StringComparison.Ordinal) ? Task.FromResult<WebPage?>(null) : pages.GetAsync(url, allowed, ct);
}

/// <summary>A page added to a Concept, as the web app shows it.</summary>
public record LinkedPageView(int Id, string Url, string Title, string? Reader, DateTime AddedAt)
{
    public static LinkedPageView Of(LinkedPage p) => new(p.Id, p.Url, p.Title, p.Reader, p.AddedAt);
}

/// <param name="Url">The page's address.</param>
public record LinkedPageRequest(string? Url);

public static class LinkedPageEndpoints
{
    /// <summary>Pages added to a Concept, and taken away again. Neither changes its text or asks an AI anything.</summary>
    public static void MapLinkedPages(this IEndpointRouteBuilder app)
    {
        var pages = app.MapGroup("/api/journeys/{id:guid}/concepts/{conceptId}/pages");

        // Reads the page first, so that one that can't be read is never added. Held to the writing limit, as it goes online.
        pages.MapPost("", async (
            Guid id, string conceptId, LinkedPageRequest request, LapillosDb db, GivenPages given, CurrentPerson me, CancellationToken ct) =>
        {
            if (GivenPages.AddressOf(request.Url) is not { } address)
            {
                return SignIn.Problem(StatusCodes.Status400BadRequest, "pageAddressInvalid", "That isn't the address of a page on the public web.");
            }

            if (await FindAsync(db, id, conceptId, ct) is not { ExploredAt: not null } concept)
            {
                return Results.NotFound();
            }

            if (Settled(concept, address) is { } settled)
            {
                return settled;
            }

            if (!given.IsOn)
            {
                return SignIn.Problem(StatusCodes.Status422UnprocessableEntity, "pagesOff", "This server doesn't read web pages that readers give.");
            }

            if (await given.TitleAsync(address, ct) is not { } title)
            {
                return SignIn.Problem(StatusCodes.Status422UnprocessableEntity, "pageUnreadable",
                    "That page couldn't be read. It may be private, need a sign-in, refuse automated readers, or not be a web page.");
            }

            // Reading took a while: look again at what the Concept has, one addition at a time.
            await given.Adding.WaitAsync(ct);
            try
            {
                db.ChangeTracker.Clear();
                if (await FindAsync(db, id, conceptId, ct) is not { ExploredAt: not null } now)
                {
                    return Results.NotFound();
                }

                if (Settled(now, address) is { } meanwhile)
                {
                    return meanwhile;
                }

                var page = new LinkedPage(address, title, DateTime.UtcNow) { PersonId = me.Id, Reader = me.ReaderName };
                now.Pages.Add(page);
                (await db.Journeys.SingleAsync(j => j.Id == id, ct)).Changed(page.AddedAt);
                await db.SaveChangesAsync(ct);
                return Results.Json(LinkedPageView.Of(page), JourneyEndpoints.Json, statusCode: StatusCodes.Status201Created);
            }
            finally
            {
                given.Adding.Release();
            }
        })
            .RequireJourney(JourneyAccess.Edit).LimitWriting(spends: false);

        pages.MapDelete("/{pageId:int}", async (Guid id, string conceptId, int pageId, LapillosDb db, CancellationToken ct) =>
        {
            if (await FindAsync(db, id, conceptId, ct) is not { } concept || concept.Pages.RemoveAll(p => p.Id == pageId) == 0)
            {
                return Results.NotFound();
            }

            (await db.Journeys.SingleAsync(j => j.Id == id, ct)).Changed(DateTime.UtcNow);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        })
            .RequireJourney(JourneyAccess.Edit);
    }

    /// <summary>The answer when there is nothing to add: the Concept has the page, or has as many as it may.</summary>
    private static IResult? Settled(Concept concept, string address) =>
        concept.Pages.Find(p => p.Url == address) is { } known ? Results.Json(LinkedPageView.Of(known), JourneyEndpoints.Json)
        : concept.Pages.Count < LinkedPage.Most ? null
        : SignIn.Problem(StatusCodes.Status409Conflict, "pagesFull", $"A topic has at most {LinkedPage.Most} pages. Remove one first.");

    private static Task<Concept?> FindAsync(LapillosDb db, Guid journeyId, string conceptId, CancellationToken ct)
    {
        int concept = JourneyEndpoints.IdOf(conceptId);
        return db.Set<Concept>().Include(c => c.Pages)
            .SingleOrDefaultAsync(c => c.Id == concept && EF.Property<Guid>(c, "JourneyId") == journeyId, ct);
    }
}
