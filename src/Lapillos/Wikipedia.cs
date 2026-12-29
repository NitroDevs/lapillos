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
    /// <summary>
    /// Finds passages about a Concept. The journey's <paramref name="start"/>, where it is another Concept, tells
    /// meanings of one name apart: Mercury reached from Roman religion is the god. Never throws for Wikipedia's
    /// failures: those come back as the finding's Failure.
    /// </summary>
    /// <param name="question">What the reader asks about the Concept, to choose the passages that may answer it.</param>
    public Task<WikipediaFinding> FindAsync(string concept, string? start, string? question, CancellationToken ct);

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
    /// <summary>About where an article has said what else its subject is called.</summary>
    private const int FirstSentence = 300;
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

    /// <param name="contact">A web page or address where Wikimedia can reach whoever runs this app.</param>
    /// <param name="wikimedia">What Wikimedia's sites may be asked in all, shared with Wikidata's client.</param>
    public WikipediaClient(string contact, ILogger<WikipediaClient> log, HttpMessageHandler? handler = null, RequestWindow? wikimedia = null)
    {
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

    public async Task<WikipediaFinding> FindAsync(string concept, string? start, string? question, CancellationToken ct)
    {
        long started = Stopwatch.GetTimestamp();
        var (pages, failed) = await TrySearchAsync(concept, ct);
        List<Page> near = [];
        if (start is not null)
        {
            // Either search will do when the other one fails.
            (near, var alsoFailed) = await TrySearchAsync($"{concept} {start}", ct);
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

        var chosen = start is null ? pages.Take(Candidates).ToList() : Merge(concept, start, pages, near);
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
    /// The best match by <see cref="BestOf"/>, then both searches' others, so that the model gets their introductions to
    /// judge by.
    /// </summary>
    private static List<Page> Merge(string concept, string start, List<Page> byName, List<Page> near) =>
        [.. BestOf(concept, start, byName, near)
            .Concat(byName.Take(1)).Concat(near.Take(2)).Concat(byName.Skip(1).Take(1)).Concat(near.Skip(2)).Concat(byName.Skip(2))
            .DistinctBy(p => p.Id)
            .Take(CandidatesWithStart)];

    /// <summary>
    /// The article to write from. The first one found by the name is it, unless it says less of the journey's start than
    /// another that has the name too: Georgia under Thirteen colonies is the state, not the country. A name that is no
    /// article's, such as "Trade and Communication", finds whatever shares its words, so the start's search decides.
    /// </summary>
    private static IEnumerable<Page> BestOf(string concept, string start, List<Page> byName, List<Page> near)
    {
        if (byName.Count == 0)
        {
            return near.Take(1);
        }

        var name = StemsOf(concept);
        var subject = StemsOf(start).Where(w => w.Length > 2).Except(name).ToHashSet();
        var first = byName[0];
        int told = Told(first);
        // A novel or a film named after the Concept is seldom what is meant, unless that is what the name finds first.
        var others = near.Concat(byName.Skip(1)).Where(p => IsWork(first) || !IsWork(p)).ToList();
        if (others.Where(p => HasName(p) && Told(p) > told).MaxBy(Told) is { } namesake)
        {
            return [namesake];
        }

        bool nameInTitle = name.IsSubsetOf(StemsOf(first.Title));
        if (told == 0 && subject.Count > 0
            && others.FirstOrDefault(p => name.IsSubsetOf(StemsOf(p.Title)) && Told(p) == subject.Count) is { } narrower
            && (!HasName(first) || near.Take(1).Contains(narrower)))
        {
            // Roasting under Coffee is "Coffee roasting".
            return [narrower];
        }

        // An article under another name, such as "Myocardial infarction" for a heart attack, shares no word with it.
        bool isIt = nameInTitle || (!name.Overlaps(StemsOf(first.Title)) && StartsWithName(first));
        return !isIt && near.Count > 0 && Told(near[0]) >= told && (told == 0 || !StartsWithName(first)) ? [near[0]] : [first];

        // How many of the start's words an article's title and introduction have.
        int Told(Page p) => StemsOf($"{p.Title} {p.Extract}").Count(subject.Contains);
        bool HasName(Page p) => StemsOf(Qualifier().Replace(p.Title, "")).SetEquals(name);
        bool StartsWithName(Page p) =>
            p.Extract![..Math.Min(p.Extract!.Length, FirstSentence)].Contains(concept.Trim(), StringComparison.OrdinalIgnoreCase);
        static bool IsWork(Page p) => Work().IsMatch(p.Title);
    }

    /// <summary>Words cut short and without a plural's s, so that "colonies" meets "Colonies" and "Metals" meets "metal".</summary>
    private static HashSet<string> StemsOf(string text) =>
        [.. AnyWord().Matches(text.ToLowerInvariant()).Select(m => m.Value)
            .Select(w => w.Length > 3 && w.EndsWith('s') ? w[..^1] : w).Select(w => w.Length > 6 ? w[..6] : w)];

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

    /// <summary>The articles that could be used, best match first.</summary>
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
        }, ct);
        return [.. PagesIn(json).Where(p => !p.IsDisambiguation && !string.IsNullOrWhiteSpace(p.Extract)).OrderBy(p => p.Index)];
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

    private async Task<JsonElement> GetAsync(Dictionary<string, string> parameters, CancellationToken ct)
    {
        parameters["action"] = "query";
        parameters["format"] = "json";
        parameters["formatversion"] = "2";
        string query = string.Join('&', parameters.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"));
        foreach (var wait in BusyWaits)
        {
            try
            {
                return await AskAsync(query, ct);
            }
            catch (HttpRequestException e) when (e.StatusCode is HttpStatusCode.ServiceUnavailable)
            {
                await Task.Delay(wait, ct);
            }
        }

        return await AskAsync(query, ct);
    }

    private async Task<JsonElement> AskAsync(string query, CancellationToken ct)
    {
        await oneAtATime.WaitAsync(ct);
        try
        {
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

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex AnyWord();

    /// <summary>A title that Wikipedia marks as a work's, such as "Heart Attack (2014 film)".</summary>
    [GeneratedRegex(@"\((?:[^()]* )?(?:novel|film|album|song|band|series|book|play|game|magazine)\)$", RegexOptions.IgnoreCase)]
    private static partial Regex Work();

    [GeneratedRegex(@"^(={2,6})\s*(.*?)\s*=+$")]
    private static partial Regex SectionHeading();

    /// <summary>What Wikipedia adds to a title to tell meanings apart.</summary>
    [GeneratedRegex(@"\s\([^()]*\)$")]
    private static partial Regex Qualifier();
}
