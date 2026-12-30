using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Lapillos;

/// <summary>What Wikipedia gave for a Concept.</summary>
/// <param name="Passages">Numbered from 1, best match first. Empty when nothing suitable was found.</param>
/// <param name="Failure">Why there was no answer: unreachable, too slow or limited. Empty when there was one.</param>
/// <param name="ImageFile">The main image of the best match, the first passage's article, if it has a free one.</param>
public record WikipediaFinding(IReadOnlyList<Passage> Passages, SourceUse? Failure = null, string? ImageFile = null)
{
    public static WikipediaFinding Failed(SourceUse failure) => new([], failure);
}

/// <summary>The seam to Wikipedia.</summary>
public interface IWikipedia
{
    /// <summary>One result per adjacent pair, in either direction. Null when either article is unknown.</summary>
    public Task<bool?[]> LinksAsync(IReadOnlyList<string> names, CancellationToken ct);

    /// <summary>
    /// Finds passages about a Concept. The journey's <paramref name="start"/>, where it is another Concept, tells
    /// meanings of one name apart: Mercury reached from Roman religion is the god. Never throws for Wikipedia's
    /// failures: those come back as the finding's Failure.
    /// </summary>
    /// <param name="question">What the reader asks about the Concept, to choose the passages that may answer it.</param>
    /// <param name="choose">Asked which article is meant when the name leaves that open. Without it, the likeliest is taken.</param>
    public Task<WikipediaFinding> FindAsync(
        string concept, string? start, string? question, CancellationToken ct, ChooseArticle? choose = null);

    /// <summary>Where an article's image is and whom to credit. Nothing if that can't be found out: never throws.</summary>
    public Task<Asset?> ImageAsync(string fileName, string article, CancellationToken ct);

    /// <summary>
    /// Sound, film and PDFs that an article shows, free to use, at most <see cref="Section.MostMedia"/>. Nothing if that
    /// can't be found out: never throws.
    /// </summary>
    public Task<IReadOnlyList<Asset>> MediaAsync(string article, CancellationToken ct) => Task.FromResult<IReadOnlyList<Asset>>([]);
}

/// <summary>
/// Reads English Wikipedia through its Action API. Asks one question at a time, as Wikimedia asks, only of
/// en.wikipedia.org, and never follows a redirect. Every address is built here, never taken from a page.
/// </summary>
public sealed partial class WikipediaClient : IWikipedia, IDisposable
{
    public const string Host = "en.wikipedia.org";

    /// <summary>
    /// Where Wikimedia serves images from, and so the hosts Wikipedia declares in <see cref="MediaHosts"/>: originals
    /// from <c>upload.wikimedia.org</c>, and the sized copies its API hands out as <c>thumburl</c> mostly from
    /// <c>thumb.wikimedia.org</c>.
    /// </summary>
    public static readonly IReadOnlyList<string> ImageHosts = ["upload.wikimedia.org", "thumb.wikimedia.org"];
    public const string Licence = "CC BY-SA 4.0";

    /// <summary>All the passages together stay under this many characters.</summary>
    public const int MaxCharacters = 12_000;
    private const int Candidates = 3;
    /// <summary>With a start, so that both searches have room among them.</summary>
    private const int CandidatesWithStart = 5;
    private const int MaxIntroduction = 1_500;
    private const int PassageLength = 1_000;
    /// <summary>How much of each article is offered to whoever chooses: enough to say what it is about.</summary>
    private const int MaxOpening = 400;
    /// <summary>How long both searches may take together, tries and waiting for their turn included.</summary>
    internal static readonly TimeSpan SearchWait = TimeSpan.FromSeconds(5);
    /// <summary>
    /// How long one search may take once it is sent, before it is sent once more. Most answer in under a second, and one that
    /// doesn't is likelier to have been lost than to be nearly done.
    /// </summary>
    private static readonly TimeSpan SearchTry = TimeSpan.FromSeconds(1.5);
    /// <summary>
    /// How long to wait before asking again when Wikipedia is too busy, which it often says of one search and not the next.
    /// Short, as a Source has only a few seconds in all.
    /// </summary>
    private static readonly TimeSpan[] BusyWaits = [TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(600)];

    /// <summary>Sections that list other things rather than explain the subject.</summary>
    private static readonly HashSet<string> SkippedSections =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "See also", "References", "Notes", "Footnotes", "Citations", "Sources", "Bibliography", "Further reading",
        "External links", "Notes and references", "Works cited", "Gallery",
    ];

    /// <summary>One of the widths Wikimedia keeps ready, sharp on a card at twice its size.</summary>
    private const int ImageWidth = 960;
    private const int LongestAuthor = 80;
    private static readonly TimeSpan ImageWait = TimeSpan.FromSeconds(2);
    /// <summary>Looked up while the text is written, so it may take longer than the image, which comes first.</summary>
    private static readonly TimeSpan MediaWait = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The kinds of file a browser plays or opens itself, by the type Wikimedia gives them. Anything else, such as MIDI,
    /// is left out.
    /// </summary>
    private static readonly Dictionary<string, AssetKind> MediaTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["audio/ogg"] = AssetKind.Audio,
        ["audio/webm"] = AssetKind.Audio,
        ["audio/mpeg"] = AssetKind.Audio,
        ["audio/wav"] = AssetKind.Audio,
        ["audio/x-wav"] = AssetKind.Audio,
        ["audio/flac"] = AssetKind.Audio,
        ["audio/x-flac"] = AssetKind.Audio,
        ["video/ogg"] = AssetKind.Video,
        ["video/webm"] = AssetKind.Video,
        ["video/mp4"] = AssetKind.Video,
        ["application/pdf"] = AssetKind.Document,
    };

    private static readonly Uri Api = new($"https://{Host}/w/api.php");
    private readonly HttpClient http;
    private readonly ILogger<WikipediaClient> _log;
    private readonly SemaphoreSlim oneAtATime = new(1);
    private readonly RequestWindow? wikimedia;
    private readonly TimeSpan _searchTry;

    /// <param name="contact">A web page or address where Wikimedia can reach whoever runs this app.</param>
    /// <param name="wikimedia">What Wikimedia's sites may be asked in all, shared with Wikidata's client.</param>
    /// <param name="searchTry">How long one search may take before it is sent once more: for tests.</param>
    public WikipediaClient(
        string contact, ILogger<WikipediaClient> log, HttpMessageHandler? handler = null, RequestWindow? wikimedia = null,
        TimeSpan? searchTry = null)
    {
        _searchTry = searchTry ?? SearchTry;
        this.wikimedia = wikimedia;
        _log = log;
        http = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        });
        // Wikimedia's User-Agent policy: name the client and say how to reach whoever runs it.
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"Lapillos/0.1 (+{contact})");
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    public static string ArticleUrl(string title) =>
        $"https://{Host}/wiki/{Uri.EscapeDataString(title.Replace(' ', '_'))}";

    public static string RevisionUrl(long revisionId) => $"https://{Host}/w/index.php?oldid={revisionId}";

    public async Task<WikipediaFinding> FindAsync(
        string concept, string? start, string? question, CancellationToken ct, ChooseArticle? choose = null)
    {
        long started = Stopwatch.GetTimestamp();
        using var searching = CancellationTokenSource.CreateLinkedTokenSource(ct);
        searching.CancelAfter(SearchWait);
        var (byName, failed) = await TrySearchAsync(concept, searching.Token);
        List<Page> near = [];
        if (start is not null)
        {
            // Either search will do when the other one fails.
            (near, var alsoFailed) = await TrySearchAsync($"{concept} {start}", searching.Token);
            failed = failed is null || alsoFailed is null ? null : failed;
        }

        if (failed is not null)
        {
            var failure = FailureOf(failed);
            _log.LogWarning(
                "Wrote without Wikipedia ({Failure}) after {Elapsed:0} ms: {Reason}",
                failure, Stopwatch.GetElapsedTime(started).TotalMilliseconds, failed.Message);
            return WikipediaFinding.Failed(failure);
        }

        // Wikipedia keeps a page that only lists meanings for a name that has several.
        bool severalMeanings = byName.Concat(near).Any(p => p.IsDisambiguation && HasName(p, concept));
        byName.RemoveAll(p => p.IsDisambiguation);
        near.RemoveAll(p => p.IsDisambiguation);
        var found = InOrder(concept, byName, near);
        // A name with Wikipedia's own words in brackets, such as "Dune (1984 film)", says which article is meant.
        var meant = Qualifier().IsMatch(concept.Trim())
            ? found.Find(p => string.Equals(p.Title, concept.Trim(), StringComparison.OrdinalIgnoreCase))
            : null;
        if (meant is not null)
        {
            found = [meant, .. found.Where(p => p != meant)];
        }
        else if (choose is not null && found.Count > 0 && IsOpen(concept, found, near.FirstOrDefault(), severalMeanings))
        {
            int? choice = await choose([.. found.Select(p => new ArticleCandidate(p.Title, Shorten(p.Extract!.Trim(), MaxOpening)))], ct);
            if (choice == 0)
            {
                _log.LogInformation("None of the {Count} articles Wikipedia found is about {Concept}", found.Count, concept);
                return new([]);
            }

            if (choice is { } n)
            {
                found = [found[n - 1], .. found.Where((_, i) => i != n - 1)];
            }
            else
            {
                _log.LogWarning("Took the likeliest article for {Concept}, as the model didn't choose one", concept);
            }
        }

        var chosen = found.Take(start is null ? Candidates : CandidatesWithStart).ToList();
        if (chosen.Count == 0)
        {
            return new([]);
        }

        var best = chosen[0];
        try
        {
            best = await ArticleAsync(best, ct);
        }
        catch (Exception e) when (IsWikipediasFault(e))
        {
            // Its introduction will do.
            _log.LogWarning(
                "Used only an introduction from Wikipedia ({Failure}) after {Elapsed:0} ms: {Reason}",
                FailureOf(e), Stopwatch.GetElapsedTime(started).TotalMilliseconds, e.Message);
        }
        return new(Number(best, chosen.Skip(1), $"{question}", DateTime.UtcNow), ImageFile: best.ImageFile);
    }

    public async Task<Asset?> ImageAsync(string fileName, string article, CancellationToken ct)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
        wait.CancelAfter(ImageWait);
        try
        {
            var json = await GetAsync(new()
            {
                ["titles"] = $"File:{fileName}",
                ["prop"] = "imageinfo",
                ["iiprop"] = "url|extmetadata",
                ["iiurlwidth"] = ImageWidth.ToString(),
                ["iiextmetadatafilter"] = "Artist|LicenseShortName",
                ["iiextmetadatalanguage"] = "en",
            }, wait.Token);
            var info = json.GetProperty("query").GetProperty("pages")[0].GetProperty("imageinfo")[0];
            var url = new Uri(info.GetProperty("thumburl").GetString()!);
            var about = info.GetProperty("extmetadata");
            // Without a licence, nobody has said that it may be shown.
            if (!MediaHosts.Serves(WikipediaSource.Id, url) || ValueOf("LicenseShortName") is not { } licence)
            {
                return null;
            }

            return new(
                // The query only tells Wikimedia which app asked.
                article, fileName, url.GetLeftPart(UriPartial.Path),
                info.GetProperty("thumbwidth").GetInt32(), info.GetProperty("thumbheight").GetInt32(), ValueOf("Artist"), licence);

            string? ValueOf(string name) =>
                about.TryGetProperty(name, out var field) ? FirstLine(field.GetProperty("value").ToString()) : null;
        }
        catch (Exception e) when (IsWikipediasFault(e) || e is IndexOutOfRangeException or UriFormatException)
        {
            _log.LogWarning("Wrote without the image of {Article} ({Failure}): {Reason}", article, FailureOf(e), e.Message);
            return null;
        }
    }

    public async Task<IReadOnlyList<Asset>> MediaAsync(string article, CancellationToken ct)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
        wait.CancelAfter(MediaWait);
        try
        {
            var json = await GetAsync(new()
            {
                ["generator"] = "images",
                ["titles"] = article,
                ["gimlimit"] = "50",
                ["prop"] = "imageinfo",
                ["iiprop"] = "url|mime|size|extmetadata",
                ["iiextmetadatafilter"] = "Artist|LicenseShortName",
                ["iiextmetadatalanguage"] = "en",
            }, wait.Token);
            if (!json.TryGetProperty("query", out var query) || !query.TryGetProperty("pages", out var pages))
            {
                return [];
            }

            var found = new List<Asset>();
            foreach (var page in pages.EnumerateArray())
            {
                if (found.Count == Section.MostMedia)
                {
                    break;
                }
                // Only Wikimedia Commons, which keeps nothing that isn't free to use; English Wikipedia's own files may not be.
                if ((page.TryGetProperty("imagerepository", out var repository) && repository.GetString() != "shared")
                    || !page.TryGetProperty("imageinfo", out var infos) || infos.GetArrayLength() == 0)
                {
                    continue;
                }

                var info = infos[0];
                string? mime = info.TryGetProperty("mime", out var m) ? m.GetString() : null;
                string? title = page.GetProperty("title").GetString();
                if (mime is null || !MediaTypes.TryGetValue(mime, out var kind) || title is null || !title.StartsWith("File:", StringComparison.Ordinal)
                    || !Uri.TryCreate(info.GetProperty("url").GetString(), UriKind.Absolute, out var url) || !MediaHosts.Serves(WikipediaSource.Id, url)
                    || !info.TryGetProperty("extmetadata", out var about))
                {
                    continue;
                }

                string? ValueOf(string name) =>
                    about.TryGetProperty(name, out var field) ? FirstLine(field.GetProperty("value").ToString()) : null;
                // Without a licence, nobody has said that it may be used.
                if (ValueOf("LicenseShortName") is not { } licence)
                {
                    continue;
                }

                found.Add(new(
                    article, title["File:".Length..], url.GetLeftPart(UriPartial.Path), SizeOf(info, "width"), SizeOf(info, "height"),
                    ValueOf("Artist"), licence)
                { Kind = kind, MediaType = mime.ToLowerInvariant() });
            }
            return found;
        }
        catch (Exception e) when (IsWikipediasFault(e) || e is InvalidOperationException or KeyNotFoundException or UriFormatException)
        {
            _log.LogWarning("Wrote without the sound, film or documents of {Article} ({Failure}): {Reason}", article, FailureOf(e), e.Message);
            return [];
        }

        static int SizeOf(JsonElement info, string name) =>
            info.TryGetProperty(name, out var size) && size.TryGetInt32(out int value) && value is > 0 and <= 100_000 ? value : 0;
    }

    /// <summary>The first line with any text in it of a piece of HTML, such as a credit. Anyone may have written it.</summary>
    private static string? FirstLine(string html)
    {
        string? line = LineEnd().Split(html)
            .Select(l => WebUtility.HtmlDecode(Tag().Replace(l, "")).Trim())
            .FirstOrDefault(l => l.Length > 0);
        return line?.Length > LongestAuthor ? $"{line[..LongestAuthor].TrimEnd()}…" : line;
    }

    /// <summary>
    /// The articles both searches found, the likeliest first: one of the Concept's own name found near the journey's start,
    /// then the first by the name alone, then the others of both.
    /// </summary>
    private static List<Page> InOrder(string concept, List<Page> byName, List<Page> near) =>
        [.. near.Where(p => HasName(p, concept)).Take(1)
            .Concat(byName.Take(1)).Concat(near.Take(2)).Concat(byName.Skip(1).Take(1)).Concat(near.Skip(2)).Concat(byName.Skip(2))
            .DistinctBy(p => p.Id)];

    /// <summary>
    /// Whether the name alone leaves open which article is meant. It doesn't when just one has exactly that name, and the
    /// search with the journey's start finds nothing narrower first, such as "Coffee roasting" for Roasting under Coffee.
    /// </summary>
    private static bool IsOpen(string concept, List<Page> found, Page? nearest, bool severalMeanings) =>
        severalMeanings
        || found.Where(p => HasName(p, concept)).ToList() is not [var only]
        || !string.Equals(only.Title, concept.Trim(), StringComparison.OrdinalIgnoreCase)
        || (nearest is not null && nearest.Id != only.Id && nearest.Title.Contains(concept.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether an article's title is the name, but for what Wikipedia adds to tell meanings apart.</summary>
    private static bool HasName(Page page, string name) =>
        string.Equals(Qualifier().Replace(page.Title, ""), name.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>The best match's article in passages, then the other candidates' introductions, under the cap.</summary>
    private static List<Passage> Number(Page best, IEnumerable<Page> others, string question, DateTime now)
    {
        var introductions = others
            .Select(p => (Page: p, Text: Shorten(p.Extract!.Trim(), MaxIntroduction)))
            .ToList();
        int room = MaxCharacters - introductions.Sum(i => i.Text.Length);
        var passages = new List<Passage>();
        foreach (var (heading, text) in Closest(question, [.. Pieces(best.Extract!)], room))
        {
            if (room <= 0)
            {
                break;
            }

            string piece = Shorten(text, room);
            if (piece.Length == 0)
            {
                break;
            }

            passages.Add(new(passages.Count + 1, best.Title, heading, piece, best.RevisionId.ToString(), now) { SourceId = WikipediaSource.Id });
            room -= piece.Length;
        }
        foreach (var (page, text) in introductions)
        {
            passages.Add(new(passages.Count + 1, page.Title, null, text, page.RevisionId.ToString(), now) { SourceId = WikipediaSource.Id });
        }

        return passages;
    }

    /// <summary>
    /// An article can be many times longer than what the model is given. For a question, that is the opening and
    /// the pieces sharing most of its words, rare ones counting for more, in the order the article has them.
    /// </summary>
    private static IEnumerable<(string? Heading, string Text)> Closest(
        string question, List<(string? Heading, string Text)> pieces, int room)
    {
        var wanted = WordsOf(question);
        if (wanted.Count == 0)
        {
            return pieces;
        }

        var words = pieces.Select(p => WordsOf($"{p.Heading} {p.Text}")).ToList();
        var weights = wanted.ToDictionary(w => w, w => 1.0 / Math.Max(1, words.Count(found => found.Contains(w))));
        var chosen = new SortedSet<int>();
        foreach (int i in Enumerable.Range(0, pieces.Count)
            .OrderByDescending(i => i == 0 ? double.MaxValue : words[i].Where(weights.ContainsKey).Sum(w => weights[w])))
        {
            // Never cut one short: it may be the very piece that answers.
            if (i > 0 && pieces[i].Text.Length > room)
            {
                break;
            }

            chosen.Add(i);
            room -= pieces[i].Text.Length;
        }
        return chosen.Select(i => pieces[i]);
    }

    /// <summary>Words that carry meaning, cut short so that "temple" meets "temples".</summary>
    internal static HashSet<string> WordsOf(string text) =>
        [.. Word().Matches(text.ToLowerInvariant()).Select(m => m.Value.Length > 6 ? m.Value[..6] : m.Value)];

    /// <summary>
    /// Splits an article into pieces of about <see cref="PassageLength"/> characters, each within one section, so
    /// that a citation points at something short enough to check.
    /// </summary>
    private static IEnumerable<(string? Heading, string Text)> Pieces(string article)
    {
        string? heading = null;
        var piece = new StringBuilder();
        bool skipping = false;
        foreach (string line in article.Split('\n'))
        {
            string text = line.Trim();
            if (SectionHeading().Match(text) is { Success: true } m)
            {
                if (piece.Length > 0)
                {
                    yield return (heading, piece.ToString());
                }

                piece.Clear();
                // A subsection of a skipped section is skipped too.
                int level = m.Groups[1].Length;
                if (level == 2)
                {
                    skipping = SkippedSections.Contains(m.Groups[2].Value);
                }

                heading = m.Groups[2].Value;
                continue;
            }
            if (skipping || text.Length == 0)
            {
                continue;
            }

            foreach (string part in Sentences(text, PassageLength))
            {
                if (piece.Length > 0 && piece.Length + part.Length > PassageLength)
                {
                    yield return (heading, piece.ToString());
                    piece.Clear();
                }
                if (piece.Length > 0)
                {
                    piece.Append("\n\n");
                }

                piece.Append(part);
            }
        }
        if (piece.Length > 0)
        {
            yield return (heading, piece.ToString());
        }
    }

    /// <summary>A paragraph, or pieces of it no longer than <paramref name="max"/> that end between sentences.</summary>
    private static IEnumerable<string> Sentences(string paragraph, int max)
    {
        while (paragraph.Length > max)
        {
            string cut = Shorten(paragraph, max);
            yield return cut;
            paragraph = paragraph[cut.Length..].TrimStart();
        }
        if (paragraph.Length > 0)
        {
            yield return paragraph;
        }
    }

    /// <summary>Cuts text to at most <paramref name="max"/> characters, at the end of a sentence where there is one.</summary>
    internal static string Shorten(string text, int max)
    {
        if (text.Length <= max)
        {
            return text;
        }

        int end = text.LastIndexOfAny(['.', '!', '?'], max - 1);
        if (end < max / 3)
        {
            end = text.LastIndexOf(' ', max - 1) - 1;
        }

        return end < 0 ? text[..max] : text[..(end + 1)].TrimEnd();
    }

    /// <summary>What a search found, or why it couldn't.</summary>
    private async Task<(List<Page> Pages, Exception? Failed)> TrySearchAsync(string words, CancellationToken ct)
    {
        try
        {
            return (await SearchAsync(words, ct), null);
        }
        catch (Exception e) when (IsWikipediasFault(e))
        {
            return ([], e);
        }
    }

    /// <summary>The articles found, best match first, with any pages that only list the meanings of a name.</summary>
    private async Task<List<Page>> SearchAsync(string words, CancellationToken ct)
    {
        var json = await GetAsync(new()
        {
            ["generator"] = "search",
            ["gsrsearch"] = words,
            ["gsrnamespace"] = "0",
            ["gsrlimit"] = "6",
            ["prop"] = "extracts|pageprops|info",
            ["exintro"] = "1",
            ["explaintext"] = "1",
            ["exlimit"] = "6",
            ["ppprop"] = "disambiguation",
            ["redirects"] = "1",
        }, ct, _searchTry);
        return [.. PagesIn(json).Where(p => !string.IsNullOrWhiteSpace(p.Extract)).OrderBy(p => p.Index)];
    }

    private async Task<Page> ArticleAsync(Page page, CancellationToken ct)
    {
        var json = await GetAsync(new()
        {
            ["pageids"] = page.Id.ToString(),
            ["prop"] = "extracts|info|pageimages",
            ["explaintext"] = "1",
            ["exsectionformat"] = "wiki",
            ["piprop"] = "name",
            ["pilicense"] = "free",
        }, ct);
        return PagesIn(json).SingleOrDefault(p => p.Id == page.Id && !string.IsNullOrWhiteSpace(p.Extract)) is { } found
            ? page with { Extract = found.Extract, RevisionId = found.RevisionId, ImageFile = found.ImageFile }
            : page;
    }

    /// <param name="each">How long one try may take, after which it is made once more. Without it, only the token limits it.</param>
    private async Task<JsonElement> GetAsync(Dictionary<string, string> parameters, CancellationToken ct, TimeSpan? each = null)
    {
        parameters["action"] = "query";
        parameters["format"] = "json";
        parameters["formatversion"] = "2";
        string query = string.Join('&', parameters.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"));
        foreach (var wait in BusyWaits)
        {
            try
            {
                return await AskAsync(query, each, ct);
            }
            catch (HttpRequestException e) when (e.StatusCode is HttpStatusCode.ServiceUnavailable)
            {
                await Task.Delay(wait, ct);
            }
            catch (OperationCanceledException) when (each is not null && !ct.IsCancellationRequested)
            {
                break;
            }
        }

        return await AskAsync(query, each, ct);
    }

    private async Task<JsonElement> AskAsync(string query, TimeSpan? limit, CancellationToken asked)
    {
        await oneAtATime.WaitAsync(asked);
        try
        {
            // Counted from here, so that waiting for another request to finish doesn't use it up.
            using var trying = CancellationTokenSource.CreateLinkedTokenSource(asked);
            if (limit is { } most)
            {
                trying.CancelAfter(most);
            }

            var ct = trying.Token;
            if (wikimedia?.TryTake() == false)
            {
                throw new HttpRequestException(
                    "Wikipedia and Wikidata were asked as often as Lapillos allows itself.", null, HttpStatusCode.TooManyRequests);
            }

            using var response = await http.GetAsync(new Uri(Api, $"?{query}"), ct);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            if (json.TryGetProperty("error", out var error))
            {
                string code = error.TryGetProperty("code", out var c) ? c.ToString() : "";
                throw new HttpRequestException(
                    $"Wikipedia answered with the error '{code}'.", null,
                    code == "ratelimited" ? HttpStatusCode.TooManyRequests
                    : code.EndsWith("too-busy-error", StringComparison.Ordinal) ? HttpStatusCode.ServiceUnavailable : null);
            }
            return json;
        }
        finally
        {
            oneAtATime.Release();
        }
    }

    private static List<Page> PagesIn(JsonElement json) =>
        json.TryGetProperty("query", out var query) && query.TryGetProperty("pages", out var pages)
            ? [.. pages.EnumerateArray().Where(p => !p.TryGetProperty("missing", out _)).Select(p => new Page(
                p.GetProperty("pageid").GetInt32(),
                p.GetProperty("title").GetString()!,
                p.TryGetProperty("index", out var index) ? index.GetInt32() : 0,
                p.TryGetProperty("extract", out var extract) ? extract.GetString() : null,
                p.TryGetProperty("lastrevid", out var revision) ? revision.GetInt64() : 0,
                p.TryGetProperty("pageprops", out var props) && props.TryGetProperty("disambiguation", out _),
                p.TryGetProperty("pageimage", out var image) ? image.GetString() : null))]
            : [];

    /// <summary>
    /// Wikipedia was slow, unreachable or answered with something unexpected. The caller's token carries its time
    /// limit, so being cancelled counts as slow; the caller tells that apart from its own reader leaving.
    /// </summary>
    private static bool IsWikipediasFault(Exception e) =>
        e is OperationCanceledException or HttpRequestException or JsonException or InvalidOperationException or KeyNotFoundException;

    private static SourceUse FailureOf(Exception e) => e switch
    {
        OperationCanceledException => SourceUse.TooSlow,
        HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } => SourceUse.Limited,
        _ => SourceUse.Unreachable,
    };

    public void Dispose()
    {
        http.Dispose();
        oneAtATime.Dispose();
    }

    private sealed record Page(int Id, string Title, int Index, string? Extract, long RevisionId, bool IsDisambiguation, string? ImageFile);

    [GeneratedRegex(@"<(?:br|/p|/li|/div)\b[^>]*>|\n", RegexOptions.IgnoreCase)]
    private static partial Regex LineEnd();

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"[\p{L}\p{N}]{4,}")]
    private static partial Regex Word();

    [GeneratedRegex(@"^(={2,6})\s*(.*?)\s*=+$")]
    private static partial Regex SectionHeading();

    /// <summary>What Wikipedia adds to a title to tell meanings apart.</summary>
    [GeneratedRegex(@"\s\([^()]*\)$")]
    private static partial Regex Qualifier();
}
