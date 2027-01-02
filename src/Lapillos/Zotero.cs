using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Lapillos;

/// <summary>What the reader's Zotero library gave for a Concept.</summary>
/// <param name="Passages">Numbered from 1, best match first. Empty when nothing in the library matched.</param>
/// <param name="Failure">Why there was no answer: unreachable, too slow or limited. Empty when there was one.</param>
public record ZoteroFinding(IReadOnlyList<Passage> Passages, SourceUse? Failure = null)
{
    public static ZoteroFinding Failed(SourceUse failure) => new([], failure);
}

/// <summary>The seam to the reader's Zotero library.</summary>
public interface IZotero
{
    /// <summary>
    /// Finds passages about a Concept in the library. Never throws for Zotero's failures: those come back as the
    /// finding's Failure.
    /// </summary>
    /// <param name="question">What the reader asks about the Concept, to choose the passages that may answer it.</param>
    public Task<ZoteroFinding> FindAsync(string concept, string? question, CancellationToken ct);
}

/// <summary>
/// Which Zotero library to read, and how. Read from the <c>Zotero</c> settings. The source is off unless both the
/// library and a key are set.
/// </summary>
/// <param name="Library">
/// <c>users/&lt;userID&gt;</c> for a personal library, or <c>groups/&lt;groupID&gt;</c> for a group's. The user ID is
/// a number, shown on Zotero's API keys page; it is not the user name.
/// </param>
/// <param name="ApiKey">A key with read access to that library, and nothing more. A secret: never sent to the browser.</param>
/// <param name="FullText">
/// Also send parts of the items' indexed text, from a PDF or else from a saved web page, not only their abstracts.
/// </param>
public partial record ZoteroSettings(string Library, string ApiKey, bool FullText)
{
    /// <summary>The settings, or nothing when neither the library nor the key is set.</summary>
    /// <exception cref="SettingsException">Only one of them is set, or the library is in a shape Zotero doesn't know.</exception>
    public static ZoteroSettings? From(IConfiguration configuration)
    {
        string library = configuration["Zotero:Library"]?.Trim() ?? "";
        string key = configuration["Zotero:ApiKey"]?.Trim() ?? "";
        if (library.Length == 0 && key.Length == 0)
        {
            return null;
        }

        if (key.Length == 0)
        {
            throw new SettingsException("Zotero:Library is set, but Zotero:ApiKey is not. docs/sources.md explains how to add it.");
        }

        if (library.Length == 0)
        {
            throw new SettingsException(
                "Zotero:ApiKey is set, but Zotero:Library is not. Set it to users/<your user ID>, such as users/1234567.");
        }

        if (!LibraryShape().IsMatch(library))
        {
            throw new SettingsException(
                $"Zotero:Library is \"{library}\". Set it to users/<your user ID> or groups/<group ID>, such as users/1234567.");
        }

        return new(library, key, configuration.GetValue<bool>("Zotero:FullText"));
    }

    [GeneratedRegex(@"^(users|groups)/\d{1,12}$")]
    private static partial Regex LibraryShape();
}

/// <summary>
/// Reads one Zotero library through Zotero's Web API, at api.zotero.org only, with a read-only key. Never follows a
/// redirect, asks at most four questions at once and waits when Zotero says to, as Zotero asks. Every address is built
/// here from the library and item keys, never taken from an item. Notes and annotations are never read: the reader's
/// own writing stays in Zotero.
/// </summary>
public sealed partial class ZoteroClient : IZotero, IDisposable
{
    public const string Host = "api.zotero.org";

    /// <summary>All the passages together stay under this many characters.</summary>
    public const int MaxCharacters = 12_000;
    private const int Items = 3;
    private const int MaxAbstract = 1_500;
    private const int MaxWhere = 120;
    /// <summary>Kept short, since papers are rarely openly licensed.</summary>
    private const int PassageLength = 800;
    private const int PassagesPerText = 3;
    /// <summary>
    /// Matches asked for in one search: enough for the best few to be among them. Also the most item keys Zotero takes
    /// in one request.
    /// </summary>
    private const int Candidates = 50;
    /// <summary>When the whole name finds nothing, at most this many of its words are searched for, each on its own.</summary>
    private const int SearchWords = 4;
    /// <summary>
    /// A web page's abstract shorter than this is not a real one, but the page's one-line description. With full text
    /// on, the closest parts of the saved page stand in its place.
    /// </summary>
    private const int ShortAbstract = 300;

    /// <summary>Common words that say nothing about a subject, left out of searching and ranking.</summary>
    private static readonly HashSet<string> CommonWords =
    [
        "about", "after", "also", "among", "before", "between", "does", "from", "have", "into", "more", "most", "over",
        "than", "that", "their", "them", "then", "they", "this", "under", "using", "what", "when", "where", "which",
        "while", "with", "within", "without", "your",
    ];

    /// <summary>Item types that are the reader's own writing or a file, not a reference.</summary>
    private static readonly HashSet<string> NotReferences = ["note", "attachment", "annotation"];

    private readonly HttpClient http;
    private readonly ZoteroSettings _settings;
    private readonly ILogger<ZoteroClient> _log;
    private readonly SemaphoreSlim fourAtATime = new(4);
    private readonly TimeProvider _time;
    private DateTimeOffset quietUntil = DateTimeOffset.MinValue;

    public ZoteroClient(
        ZoteroSettings settings, ILogger<ZoteroClient> log, HttpMessageHandler? handler = null, TimeProvider? time = null)
    {
        _settings = settings;
        _log = log;
        _time = time ?? TimeProvider.System;
        http = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        })
        {
            BaseAddress = new Uri($"https://{Host}/{settings.Library}/"),
        };
        http.DefaultRequestHeaders.Add("Zotero-API-Version", "3");
        http.DefaultRequestHeaders.Add("Zotero-API-Key", settings.ApiKey);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Lapillos/0.1");
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    public async Task<ZoteroFinding> FindAsync(string concept, string? question, CancellationToken ct)
    {
        long started = Stopwatch.GetTimestamp();
        try
        {
            string wanted = $"{concept} {question}";
            var items = Best(await SearchAsync(concept, ct), wanted);
            if (items.Count == 0)
            {
                return new([]);
            }

            var texts = _settings.FullText
                ? await Task.WhenAll(items.Select(i => FullTextAsync(i, ct)))
                : new IndexedText?[items.Count];
            return new(Number(items, texts, wanted, DateTime.UtcNow));
        }
        catch (Exception e) when (IsZoterosFault(e))
        {
            var failure = FailureOf(e);
            _log.LogWarning(
                "Wrote without Zotero ({Failure}) after {Elapsed:0} ms: {Reason}",
                failure, Stopwatch.GetElapsedTime(started).TotalMilliseconds, e.Message);
            return ZoteroFinding.Failed(failure);
        }
    }

    /// <summary>
    /// The references that could be used, in the order Zotero gives them: the last changed first, as Zotero's Web API
    /// has no order by relevance and refuses one. Zotero's quick search, in the mode that includes full text, also finds
    /// attachments and notes: each stands for the reference it belongs to. When the whole name finds nothing, a few of
    /// its words are searched for each on its own, and a reference that more of them found comes first.
    /// </summary>
    private async Task<List<Item>> SearchAsync(string concept, CancellationToken ct)
    {
        string name = concept.Trim();
        List<List<Item>> found = [await FindAsync(name)];
        if (found[0].Count == 0)
        {
            var words = SearchWordsOf(name);
            if (words.Count > 1 || (words.Count == 1 && !words[0].Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                found = [.. await Task.WhenAll(words.Select(FindAsync))];
            }
        }

        // Each search's matches in turn, then those more searches found first.
        var order = new List<string>();
        var hits = new Dictionary<string, int>();
        var known = new Dictionary<string, Item>();
        var keysOf = found.Select(items => items
            .Select(i => (Item: i, Key: NotReferences.Contains(i.Type) ? i.Parent : i.Key))
            .Where(i => i.Key is not null)
            .ToList()).ToList();
        foreach (var list in keysOf)
        {
            foreach (string? key in list.Select(i => i.Key!).Distinct())
            {
                hits[key] = hits.GetValueOrDefault(key) + 1;
            }
        }

        for (int rank = 0; rank < keysOf.Max(l => l.Count); rank++)
        {
            foreach (var list in keysOf.Where(l => rank < l.Count))
            {
                var (item, key) = list[rank];
                if (!order.Contains(key!))
                {
                    order.Add(key!);
                }

                if (!NotReferences.Contains(item.Type))
                {
                    known[key!] = item;
                }
            }
        }
        order = [.. order.OrderByDescending(k => hits[k]).Take(Candidates)];

        var missing = order.Where(k => !known.ContainsKey(k)).ToList();
        if (missing.Count > 0)
        {
            var fetched = ItemsIn(await GetAsync($"items?itemKey={string.Join(',', missing)}&include=data", ct));
            foreach (var item in fetched.Where(item => !NotReferences.Contains(item.Type)))
            {
                known[item.Key] = item;
            }
        }
        return [.. order.Where(known.ContainsKey).Select(k => known[k])];

        async Task<List<Item>> FindAsync(string words) => ItemsIn(await GetAsync(
            $"items?q={Uri.EscapeDataString(words)}&qmode=everything&limit={Candidates}&include=data", ct));
    }

    /// <summary>
    /// The best few references, by the words of the Concept and the question in each one's title, abstract and tags,
    /// rarer words counting for more. Where they score the same, Zotero's order stands.
    /// </summary>
    private static List<Item> Best(List<Item> candidates, string wanted)
    {
        var words = KeyWordsOf(wanted);
        var found = candidates.Select(c => KeyWordsOf($"{c.Title} {c.Abstract} {string.Join(' ', c.Tags)}")).ToList();
        var weights = words.ToDictionary(w => w, w => 1.0 / Math.Max(1, found.Count(f => f.Contains(w))));
        return [.. Enumerable.Range(0, candidates.Count)
            .OrderByDescending(i => found[i].Where(weights.ContainsKey).Sum(w => weights[w]))
            .ThenBy(i => i)
            .Take(Items)
            .Select(i => candidates[i])];
    }

    /// <summary>
    /// The words that say what a text is about, lower case and cut to their first six letters, so that "modeling" and
    /// "models" meet. Words of four letters or more, and shorter ones written in capitals, such as AI or SEO.
    /// </summary>
    private static HashSet<string> KeyWordsOf(string text) =>
        [.. Words(text).Select(w => w.Length > 6 ? w[..6] : w)];

    /// <summary>The words of a name worth searching for on their own, longest first when there are too many.</summary>
    private static List<string> SearchWordsOf(string name)
    {
        var words = Words(name).Distinct().ToList();
        var kept = words.OrderByDescending(w => w.Length).Take(SearchWords).ToHashSet();
        return [.. words.Where(kept.Contains)];
    }

    private static IEnumerable<string> Words(string text) => WholeWord().Matches(text)
        .Select(m => m.Value)
        .Where(w => w.Length >= 4 || (w.Length >= 2 && w.All(char.IsUpper)))
        .Select(w => w.ToLowerInvariant())
        .Where(w => !CommonWords.Contains(w));

    /// <summary>
    /// The indexed text of the item's first PDF or, when it has none, of the web page saved with it, as the Zotero
    /// Connector saves one. Nothing when neither has been indexed.
    /// </summary>
    private async Task<IndexedText?> FullTextAsync(Item item, CancellationToken ct)
    {
        var attachments = ItemsIn(await GetAsync($"items/{item.Key}/children?itemType=attachment&include=data", ct));
        var file = attachments.FirstOrDefault(a => a.ContentType == "application/pdf")
            ?? attachments.FirstOrDefault(a => a.ContentType == "text/html");
        if (file is null)
        {
            return null;
        }

        var json = await GetAsync($"items/{file.Key}/fulltext", ct, missingIsEmpty: true);
        return json.ValueKind == JsonValueKind.Object && json.TryGetProperty("content", out var content)
            && content.ValueKind == JsonValueKind.String
            ? new(content.GetString()!, file.ContentType == "text/html")
            : null;
    }

    /// <summary>
    /// Each reference's abstract, then the parts of its full text that share most words with the Concept and the
    /// question, in the order the text has them, under the cap. A saved web page with no real abstract gives only those
    /// parts, so that it can still be cited.
    /// </summary>
    private static List<Passage> Number(List<Item> items, IndexedText?[] texts, string wanted, DateTime now)
    {
        var passages = new List<Passage>();
        int room = MaxCharacters;
        void Add(Item item, string heading, string text)
        {
            string piece = WikipediaClient.Shorten(text.Trim(), room);
            if (piece.Length == 0)
            {
                return;
            }

            passages.Add(new(passages.Count + 1, item.Title, heading, piece, item.Version.ToString(), now)
            {
                SourceId = ZoteroSource.Id,
                ItemKey = item.Key,
                Handle = item.CitationKey,
                Byline = item.Reference,
            });
            room -= piece.Length;
        }
        for (int i = 0; i < items.Count && room > 0; i++)
        {
            var pieces = Closest(wanted, texts[i]?.Content).ToList();
            string summary = items[i].Abstract?.Trim() ?? "";
            bool standsIn = texts[i] is { WebPage: true } && pieces.Count > 0 && summary.Length < ShortAbstract;
            if (summary.Length > 0 && !standsIn)
            {
                Add(items[i], "Abstract", WikipediaClient.Shorten(summary, MaxAbstract));
            }

            foreach (string? piece in pieces)
            {
                if (room <= 0)
                {
                    break;
                }

                Add(items[i], texts[i]!.WebPage ? "Web page" : "Full text", piece);
            }
        }
        return passages;
    }

    /// <summary>A few pieces of a long text, chosen by shared words, rare ones counting for more.</summary>
    private static IEnumerable<string> Closest(string wanted, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var pieces = Pieces(text).ToList();
        var words = WikipediaClient.WordsOf(wanted);
        var found = pieces.Select(p => WikipediaClient.WordsOf(p)).ToList();
        var weights = words.ToDictionary(w => w, w => 1.0 / Math.Max(1, found.Count(f => f.Contains(w))));
        return Enumerable.Range(0, pieces.Count)
            .Select(i => (Index: i, Score: found[i].Where(weights.ContainsKey).Sum(w => weights[w])))
            .Where(p => p.Score > 0)
            .OrderByDescending(p => p.Score)
            .Take(PassagesPerText)
            .OrderBy(p => p.Index)
            .Select(p => pieces[p.Index]);
    }

    /// <summary>
    /// PDF text comes with hard line breaks inside sentences, and a web page's with a line for each block. Paragraphs are joined up and cut into pieces of about
    /// <see cref="PassageLength"/> characters, between sentences.
    /// </summary>
    internal static IEnumerable<string> Pieces(string text)
    {
        var piece = new StringBuilder();
        foreach (string paragraph in Regex.Split(text, @"\n\s*\n", RegexOptions.None, TimeSpan.FromSeconds(1)))
        {
            string rest = Spaces().Replace(paragraph, " ").Trim();
            while (rest.Length > 0)
            {
                string part = WikipediaClient.Shorten(rest, PassageLength);
                rest = rest[part.Length..].TrimStart();
                if (piece.Length > 0 && piece.Length + part.Length + 1 > PassageLength)
                {
                    yield return piece.ToString();
                    piece.Clear();
                }
                if (piece.Length > 0)
                {
                    piece.Append(' ');
                }

                piece.Append(part);
            }
        }
        if (piece.Length > 0)
        {
            yield return piece.ToString();
        }
    }

    /// <param name="missingIsEmpty">An item with no indexed text answers 404, which is not a failure.</param>
    private async Task<JsonElement> GetAsync(string path, CancellationToken ct, bool missingIsEmpty = false)
    {
        await fourAtATime.WaitAsync(ct);
        try
        {
            // Zotero said to wait: asking anyway may get the app blocked.
            if (_time.GetUtcNow() < quietUntil)
            {
                throw new HttpRequestException("Zotero asked the app to wait.", null, HttpStatusCode.TooManyRequests);
            }

            using var response = await http.GetAsync(path, ct);
            WaitIfAsked(response);
            if (missingIsEmpty && response.StatusCode == HttpStatusCode.NotFound)
            {
                return default;
            }

            if ((int)response.StatusCode is >= 300 and < 400)
            {
                throw new HttpRequestException($"Zotero redirected to elsewhere ({(int)response.StatusCode}).");
            }

            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        }
        finally
        {
            fourAtATime.Release();
        }
    }

    /// <summary>Zotero's Backoff and Retry-After headers both say how many seconds to leave it alone.</summary>
    private void WaitIfAsked(HttpResponseMessage response)
    {
        int seconds = new[] { "Backoff", "Retry-After" }
            .Select(h => response.Headers.TryGetValues(h, out var values) && int.TryParse(values.FirstOrDefault(), out int s) ? s : 0)
            .Max();
        if (seconds <= 0 && response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            seconds = 60;
        }

        if (seconds <= 0)
        {
            return;
        }

        var until = _time.GetUtcNow().AddSeconds(Math.Min(seconds, 3_600));
        if (until > quietUntil)
        {
            quietUntil = until;
        }
    }

    private static List<Item> ItemsIn(JsonElement json) =>
        json.ValueKind == JsonValueKind.Array
            ? [.. json.EnumerateArray().Select(e => e.TryGetProperty("data", out var d) ? d : e).Select(ItemOf).OfType<Item>()]
            : [];

    private static Item? ItemOf(JsonElement data)
    {
        string? Text(string name) =>
            data.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
        if (Text("key") is not { } key || !ItemKey().IsMatch(key))
        {
            return null;
        }

        string? parent = Text("parentItem");
        return new Item(
            key,
            Text("itemType") ?? "",
            parent is not null && ItemKey().IsMatch(parent) ? parent : null,
            OneLine(Text("title") ?? "Untitled"),
            Text("abstractNote"),
            data.TryGetProperty("version", out var version) && version.TryGetInt64(out long v) ? v : 0,
            CitationKeyOf(Text("citationKey"), Text("extra")),
            ReferenceOf(data, Text("date")),
            Text("contentType"),
            TagsOf(data));
    }

    /// <summary>
    /// Since Zotero 8 the key is a field of its own. Before that, Better BibTeX kept a pinned key in Extra, on a line
    /// "Citation Key: smith2024concrete".
    /// </summary>
    private static string? CitationKeyOf(string? field, string? extra)
    {
        string? key = field ?? (extra is null ? null : PinnedKey().Match(extra) is { Success: true } m ? m.Groups[1].Value : null);
        return key is not null && key.Length <= 100 && !key.Any(char.IsWhiteSpace) ? key : null;
    }

    /// <summary>
    /// Who wrote it, when, and where it was published, as a light citation has it: "Smith and Jones, 2024 · Nature". What
    /// Zotero doesn't know is left out.
    /// </summary>
    private static string? ReferenceOf(JsonElement data, string? date)
    {
        var names = data.TryGetProperty("creators", out var creators) && creators.ValueKind == JsonValueKind.Array
            ? creators.EnumerateArray()
                .Select(c => c.TryGetProperty("lastName", out var last) ? last.GetString()
                    : c.TryGetProperty("name", out var name) ? name.GetString() : null)
                .OfType<string>().Select(OneLine).Where(n => n.Length > 0).ToList()
            : [];
        string? who = names.Count switch
        {
            0 => null,
            1 => names[0],
            2 => $"{names[0]} and {names[1]}",
            _ => $"{names[0]} et al.",
        };
        string? year = date is null ? null : Year().Match(date) is { Success: true } y ? y.Value : null;
        string by = string.Join(", ", new[] { who, year }.OfType<string>());
        string whole = string.Join(WhereAfter, new[] { by, WhereOf(data) ?? "" }.Where(part => part.Length > 0));
        return whole.Length == 0 ? null : whole;
    }

    /// <summary>What stands between who wrote an item and when, and where it was published.</summary>
    public const string WhereAfter = " · ";

    /// <summary>The fields that say what an item was published in or, for one that stands alone, by whom, the first it has.</summary>
    private static readonly string[] Where =
    [
        "publicationTitle", "bookTitle", "proceedingsTitle", "conferenceName", "meetingName", "encyclopediaTitle", "dictionaryTitle",
        "websiteTitle", "blogTitle", "forumTitle", "programTitle",
        "publisher", "university", "institution", "repository",
    ];

    private static string? WhereOf(JsonElement data) =>
        Where.Select(field => data.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.String ? OneLine(value.GetString()!) : "")
            .FirstOrDefault(where => where.Length > 0) is { } found ? WikipediaClient.Shorten(found, MaxWhere) : null;

    private static List<string> TagsOf(JsonElement data) =>
        data.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Array
            ? [.. tags.EnumerateArray()
                .Select(t => t.ValueKind == JsonValueKind.Object && t.TryGetProperty("tag", out var tag)
                    && tag.ValueKind == JsonValueKind.String ? tag.GetString() : null)
                .OfType<string>()]
            : [];

    private static string OneLine(string text) => Spaces().Replace(text, " ").Trim();

    /// <summary>
    /// Zotero was slow, unreachable or answered with something unexpected. The caller's token carries its time limit,
    /// so being cancelled counts as slow; the caller tells that apart from its own reader leaving.
    /// </summary>
    private static bool IsZoterosFault(Exception e) =>
        e is OperationCanceledException or HttpRequestException or JsonException or InvalidOperationException or KeyNotFoundException;

    private static SourceUse FailureOf(Exception e) => e switch
    {
        OperationCanceledException => SourceUse.TooSlow,
        HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable } => SourceUse.Limited,
        _ => SourceUse.Unreachable,
    };

    public void Dispose()
    {
        http.Dispose();
        fourAtATime.Dispose();
    }

    private sealed record Item(
        string Key, string Type, string? Parent, string Title, string? Abstract, long Version, string? CitationKey,
        string? Reference, string? ContentType, List<string> Tags);

    /// <summary>An attachment's indexed text, and whether it is a saved web page rather than a PDF.</summary>
    private sealed record IndexedText(string Content, bool WebPage);

    [GeneratedRegex(@"^[A-Z0-9]{8}$")]
    internal static partial Regex ItemKey();

    [GeneratedRegex(@"^\s*Citation Key:\s*(\S+)\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex PinnedKey();

    [GeneratedRegex(@"\b\d{4}\b")]
    private static partial Regex Year();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex WholeWord();
}
