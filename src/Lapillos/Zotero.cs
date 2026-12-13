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
    Task<ZoteroFinding> FindAsync(string concept, string? question, CancellationToken ct);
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
/// <param name="FullText">Also send parts of the items' indexed PDF text, not only their abstracts.</param>
public partial record ZoteroSettings(string Library, string ApiKey, bool FullText)
{
    /// <summary>The settings, or nothing when neither the library nor the key is set.</summary>
    /// <exception cref="SettingsException">Only one of them is set, or the library is in a shape Zotero doesn't know.</exception>
    public static ZoteroSettings? From(IConfiguration configuration)
    {
        var library = configuration["Zotero:Library"]?.Trim() ?? "";
        var key = configuration["Zotero:ApiKey"]?.Trim() ?? "";
        if (library.Length == 0 && key.Length == 0) return null;
        if (key.Length == 0)
            throw new SettingsException("Zotero:Library is set, but Zotero:ApiKey is not. The README explains how to add it.");
        if (library.Length == 0)
            throw new SettingsException(
                "Zotero:ApiKey is set, but Zotero:Library is not. Set it to users/<your user ID>, such as users/1234567.");
        if (!LibraryShape().IsMatch(library))
            throw new SettingsException(
                $"Zotero:Library is \"{library}\". Set it to users/<your user ID> or groups/<group ID>, such as users/1234567.");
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
public partial class ZoteroClient : IZotero, IDisposable
{
    public const string Host = "api.zotero.org";

    /// <summary>All the passages together stay under this many characters.</summary>
    public const int MaxCharacters = 12_000;
    private const int Items = 3;
    private const int MaxAbstract = 1_500;
    /// <summary>Kept short, since papers are rarely openly licensed.</summary>
    private const int PassageLength = 800;
    private const int PassagesPerText = 3;

    /// <summary>Item types that are the reader's own writing or a file, not a reference.</summary>
    private static readonly HashSet<string> NotReferences = ["note", "attachment", "annotation"];

    private readonly HttpClient _http;
    private readonly ZoteroSettings _settings;
    private readonly ILogger<ZoteroClient> _log;
    private readonly SemaphoreSlim _fourAtATime = new(4);
    private readonly TimeProvider _time;
    private DateTimeOffset _quietUntil = DateTimeOffset.MinValue;

    public ZoteroClient(
        ZoteroSettings settings, ILogger<ZoteroClient> log, HttpMessageHandler? handler = null, TimeProvider? time = null)
    {
        _settings = settings;
        _log = log;
        _time = time ?? TimeProvider.System;
        _http = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        })
        {
            BaseAddress = new Uri($"https://{Host}/{settings.Library}/"),
        };
        _http.DefaultRequestHeaders.Add("Zotero-API-Version", "3");
        _http.DefaultRequestHeaders.Add("Zotero-API-Key", settings.ApiKey);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Lapillos/0.1");
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    public async Task<ZoteroFinding> FindAsync(string concept, string? question, CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            var items = await SearchAsync(concept, ct);
            if (items.Count == 0) return new([]);
            var texts = _settings.FullText
                ? await Task.WhenAll(items.Select(i => FullTextAsync(i, ct)))
                : new string?[items.Count];
            return new(Number(items, texts, $"{concept} {question}", DateTime.UtcNow));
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
    /// has no order by relevance and refuses one. Every one matches all the Concept's words. Zotero's quick search, in
    /// the mode that includes full text, also finds attachments and notes: each stands for the reference it belongs to.
    /// </summary>
    private async Task<List<Item>> SearchAsync(string concept, CancellationToken ct)
    {
        var found = ItemsIn(await GetAsync(
            $"items?q={Uri.EscapeDataString(concept.Trim())}&qmode=everything&limit=25&include=data", ct));
        var order = new List<string>();
        var known = new Dictionary<string, Item>();
        foreach (var item in found)
        {
            var key = NotReferences.Contains(item.Type) ? item.Parent : item.Key;
            if (key is null || order.Contains(key)) continue;
            order.Add(key);
            if (!NotReferences.Contains(item.Type)) known[key] = item;
        }
        order = [.. order.Take(Items)];
        var missing = order.Where(k => !known.ContainsKey(k)).ToList();
        if (missing.Count > 0)
        {
            foreach (var item in ItemsIn(await GetAsync($"items?itemKey={string.Join(',', missing)}&include=data", ct)))
                if (!NotReferences.Contains(item.Type)) known[item.Key] = item;
        }
        return [.. order.Where(known.ContainsKey).Select(k => known[k])];
    }

    /// <summary>The indexed text of the item's first PDF, or nothing.</summary>
    private async Task<string?> FullTextAsync(Item item, CancellationToken ct)
    {
        var pdf = ItemsIn(await GetAsync($"items/{item.Key}/children?itemType=attachment&include=data", ct))
            .FirstOrDefault(a => a.ContentType == "application/pdf");
        if (pdf is null) return null;
        var json = await GetAsync($"items/{pdf.Key}/fulltext", ct, missingIsEmpty: true);
        return json.ValueKind == JsonValueKind.Object && json.TryGetProperty("content", out var content)
            ? content.GetString()
            : null;
    }

    /// <summary>
    /// Each reference's abstract, then the parts of its PDF text that share most words with the Concept and the
    /// question, in the order the text has them, under the cap.
    /// </summary>
    private static List<Passage> Number(List<Item> items, string?[] texts, string wanted, DateTime now)
    {
        var passages = new List<Passage>();
        var room = MaxCharacters;
        void Add(Item item, string heading, string text)
        {
            var piece = WikipediaClient.Shorten(text.Trim(), room);
            if (piece.Length == 0) return;
            passages.Add(new(passages.Count + 1, item.Title, heading, piece, item.Version, now)
            {
                Source = Source.Zotero, ItemKey = item.Key, CitationKey = item.CitationKey, Reference = item.Reference,
            });
            room -= piece.Length;
        }
        for (var i = 0; i < items.Count && room > 0; i++)
        {
            if (!string.IsNullOrWhiteSpace(items[i].Abstract))
                Add(items[i], "Abstract", WikipediaClient.Shorten(items[i].Abstract!, MaxAbstract));
            foreach (var piece in Closest(wanted, texts[i]))
            {
                if (room <= 0) break;
                Add(items[i], "Full text", piece);
            }
        }
        return passages;
    }

    /// <summary>A few pieces of a long text, chosen by shared words, rare ones counting for more.</summary>
    private static IEnumerable<string> Closest(string wanted, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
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
    /// PDF text comes with hard line breaks inside sentences. Paragraphs are joined up and cut into pieces of about
    /// <see cref="PassageLength"/> characters, between sentences.
    /// </summary>
    private static IEnumerable<string> Pieces(string text)
    {
        var piece = new StringBuilder();
        foreach (var paragraph in Regex.Split(text, @"\n\s*\n"))
        {
            var rest = Spaces().Replace(paragraph, " ").Trim();
            while (rest.Length > 0)
            {
                var part = WikipediaClient.Shorten(rest, PassageLength);
                rest = rest[part.Length..].TrimStart();
                if (piece.Length > 0 && piece.Length + part.Length + 1 > PassageLength)
                {
                    yield return piece.ToString();
                    piece.Clear();
                }
                if (piece.Length > 0) piece.Append(' ');
                piece.Append(part);
            }
        }
        if (piece.Length > 0) yield return piece.ToString();
    }

    /// <param name="missingIsEmpty">An item with no indexed text answers 404, which is not a failure.</param>
    private async Task<JsonElement> GetAsync(string path, CancellationToken ct, bool missingIsEmpty = false)
    {
        await _fourAtATime.WaitAsync(ct);
        try
        {
            // Zotero said to wait: asking anyway may get the app blocked.
            if (_time.GetUtcNow() < _quietUntil)
                throw new HttpRequestException("Zotero asked the app to wait.", null, HttpStatusCode.TooManyRequests);
            using var response = await _http.GetAsync(path, ct);
            WaitIfAsked(response);
            if (missingIsEmpty && response.StatusCode == HttpStatusCode.NotFound) return default;
            if ((int)response.StatusCode is >= 300 and < 400)
                throw new HttpRequestException($"Zotero redirected to elsewhere ({(int)response.StatusCode}).");
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        }
        finally
        {
            _fourAtATime.Release();
        }
    }

    /// <summary>Zotero's Backoff and Retry-After headers both say how many seconds to leave it alone.</summary>
    private void WaitIfAsked(HttpResponseMessage response)
    {
        var seconds = new[] { "Backoff", "Retry-After" }
            .Select(h => response.Headers.TryGetValues(h, out var values) && int.TryParse(values.FirstOrDefault(), out var s) ? s : 0)
            .Max();
        if (seconds <= 0 && response.StatusCode == HttpStatusCode.TooManyRequests) seconds = 60;
        if (seconds <= 0) return;
        var until = _time.GetUtcNow().AddSeconds(Math.Min(seconds, 3_600));
        if (until > _quietUntil) _quietUntil = until;
    }

    private static List<Item> ItemsIn(JsonElement json) =>
        json.ValueKind == JsonValueKind.Array
            ? [.. json.EnumerateArray().Select(e => e.TryGetProperty("data", out var d) ? d : e).Select(ItemOf).OfType<Item>()]
            : [];

    private static Item? ItemOf(JsonElement data)
    {
        string? Text(string name) =>
            data.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
        if (Text("key") is not { } key || !ItemKey().IsMatch(key)) return null;
        var parent = Text("parentItem");
        return new Item(
            key,
            Text("itemType") ?? "",
            parent is not null && ItemKey().IsMatch(parent) ? parent : null,
            OneLine(Text("title") ?? "Untitled"),
            Text("abstractNote"),
            data.TryGetProperty("version", out var version) && version.TryGetInt64(out var v) ? v : 0,
            CitationKeyOf(Text("citationKey"), Text("extra")),
            ReferenceOf(data, Text("date")),
            Text("contentType"));
    }

    /// <summary>
    /// Since Zotero 8 the key is a field of its own. Before that, Better BibTeX kept a pinned key in Extra, on a line
    /// "Citation Key: smith2024concrete".
    /// </summary>
    private static string? CitationKeyOf(string? field, string? extra)
    {
        var key = field ?? (extra is null ? null : PinnedKey().Match(extra) is { Success: true } m ? m.Groups[1].Value : null);
        return key is not null && key.Length <= 100 && !key.Any(char.IsWhiteSpace) ? key : null;
    }

    /// <summary>Who wrote it and when, as a reader would cite it: "Smith and Jones, 2024" or "Smith et al., 2024".</summary>
    private static string? ReferenceOf(JsonElement data, string? date)
    {
        var names = data.TryGetProperty("creators", out var creators) && creators.ValueKind == JsonValueKind.Array
            ? creators.EnumerateArray()
                .Select(c => c.TryGetProperty("lastName", out var last) ? last.GetString()
                    : c.TryGetProperty("name", out var name) ? name.GetString() : null)
                .OfType<string>().Select(OneLine).Where(n => n.Length > 0).ToList()
            : [];
        var who = names.Count switch
        {
            0 => null,
            1 => names[0],
            2 => $"{names[0]} and {names[1]}",
            _ => $"{names[0]} et al.",
        };
        var year = date is null ? null : Year().Match(date) is { Success: true } y ? y.Value : null;
        return (who, year) switch
        {
            (null, null) => null,
            (null, _) => year,
            (_, null) => who,
            _ => $"{who}, {year}",
        };
    }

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
        _http.Dispose();
        _fourAtATime.Dispose();
    }

    private record Item(
        string Key, string Type, string? Parent, string Title, string? Abstract, long Version, string? CitationKey,
        string? Reference, string? ContentType);

    [GeneratedRegex(@"^[A-Z0-9]{8}$")]
    internal static partial Regex ItemKey();

    [GeneratedRegex(@"^\s*Citation Key:\s*(\S+)\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex PinnedKey();

    [GeneratedRegex(@"\b\d{4}\b")]
    private static partial Regex Year();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
