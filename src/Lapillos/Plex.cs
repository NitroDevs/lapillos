using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Lapillos;

/// <summary>
/// The settings of the Plex Source. Off unless <c>Sources:Plex:Url</c> and <c>Sources:Plex:Token</c> are both set, or
/// <c>Sources:Plex:Scripted</c> is true.
/// </summary>
/// <param name="Url">The Plex server's own address, such as <c>http://192.168.1.20:32400/</c>, always ending in a slash.</param>
/// <param name="Token">The server's token. A secret: sent only to the server, in a header, never shown, logged or exported.</param>
/// <param name="ServerId">
/// The server's machine identifier, used to build links only when Plex can't be reached to ask for it. Empty when not set.
/// </param>
/// <param name="Libraries">The names of the libraries to read. Empty for every film, show and music library.</param>
/// <param name="Scripted">Read a small made-up library, without going online, for trying the app and tests.</param>
public sealed partial record PlexSettings(Uri Url, string Token, string? ServerId, IReadOnlyList<string> Libraries, bool Scripted)
{
    public const int MaxLibraries = 30;

    /// <summary>The address the scripted library stands at. Nothing is ever asked there.</summary>
    private static readonly Uri ScriptedUrl = new("https://plex.invalid/");

    /// <summary>What the server's address ends in, so that Plex's paths are read under it.</summary>
    private const char PathEnd = '/';

    /// <summary>The settings, or nothing when the Source is off.</summary>
    /// <exception cref="SettingsException">Only one of the address and the token is set, or a setting is wrong.</exception>
    public static PlexSettings? From(IConfiguration configuration)
    {
        var section = configuration.GetSection("Sources:Plex");
        string url = section["Url"]?.Trim() ?? "";
        string token = section["Token"]?.Trim() ?? "";
        string? scriptedText = section["Scripted"]?.Trim();
        bool scripted = !string.IsNullOrEmpty(scriptedText)
            && (bool.TryParse(scriptedText, out bool flag) ? flag : throw new SettingsException($"Sources:Plex:Scripted is \"{scriptedText}\". Set it to true or false."));
        if (url.Length == 0 && token.Length == 0 && !scripted)
        {
            return null;
        }

        var problems = new List<string>();
        Uri? address = null;
        if (scripted && url.Length == 0)
        {
            address = ScriptedUrl;
        }
        else if (url.Length == 0)
        {
            problems.Add("Sources:Plex:Token is set, but Sources:Plex:Url is not. Set it to your Plex server's address, such as http://192.168.1.20:32400.");
        }
        else if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed) || parsed.Scheme is not ("http" or "https")
            || parsed.UserInfo.Length > 0 || parsed.Query.Length > 0 || parsed.Fragment.Length > 0)
        {
            problems.Add($"Sources:Plex:Url is \"{url}\". Set it to your Plex server's address, such as http://192.168.1.20:32400, with no name, password or query in it.");
        }
        else
        {
            string left = parsed.GetLeftPart(UriPartial.Path);
            // Ending in a slash, so that Plex's paths are read under it, as behind a proxy that serves Plex in a folder.
            address = new Uri(left.EndsWith(PathEnd) ? left : left + PathEnd);
        }

        if (token.Length == 0 && !scripted)
        {
            problems.Add("Sources:Plex:Url is set, but Sources:Plex:Token is not. docs/sources.md explains where to find it.");
        }
        else if (token.Length > 200 || token.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)))
        {
            problems.Add("Sources:Plex:Token isn't a token Plex would give: it has spaces in it, or is too long.");
        }

        string? serverId = section["ServerId"]?.Trim().ToLowerInvariant() is { Length: > 0 } id ? id : null;
        if (serverId is not null && !IsServerId(serverId))
        {
            problems.Add($"Sources:Plex:ServerId is \"{serverId}\". It is the machineIdentifier your Plex server gives at /identity: letters a to f and digits.");
        }

        var libraries = section.GetSection("Libraries").GetChildren().Select(c => c.Value).OfType<string>()
            .Concat(section["Libraries"] is { } joined ? [joined] : [])
            .SelectMany(v => v.Split([',', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (libraries.Count > MaxLibraries)
        {
            problems.Add($"Sources:Plex:Libraries names {libraries.Count} libraries. Lapillos reads {MaxLibraries} at most.");
        }

        if (libraries.Any(l => l.Length > 200 || l.Any(char.IsControl)))
        {
            problems.Add("Sources:Plex:Libraries has a name that isn't one. Write each library's name as Plex shows it, separated by commas.");
        }

        if (problems.Count > 0)
        {
            throw new SettingsException(problems);
        }

        return new(address!, token, serverId, libraries, scripted);
    }

    /// <summary>Whether text is in the shape of a Plex server's machine identifier.</summary>
    public static bool IsServerId(string? text) => text is not null && ServerIdShape().IsMatch(text);

    /// <summary>Never the token, so that the settings can be logged.</summary>
    public override string ToString() => $"Plex at {Url}";

    [GeneratedRegex("^[0-9a-f]{16,64}$")]
    private static partial Regex ServerIdShape();
}

/// <summary>One library on a Plex server, as Plex lists it.</summary>
/// <param name="Key">Plex's key for it, digits.</param>
/// <param name="Type">Plex's own word for what it holds: <c>movie</c>, <c>show</c>, <c>artist</c> or <c>photo</c>.</param>
public record PlexSection(string Key, string Title, string Type);

/// <summary>
/// One item of a Plex library, with what Lapillos reads of it: what it is, never whether or when anyone watched it, how
/// they rated it or how far they got. Plex's other fields are never read.
/// </summary>
/// <param name="RatingKey">Plex's key for it, digits.</param>
/// <param name="Type">Plex's word for it, such as <c>movie</c>, <c>show</c>, <c>season</c>, <c>episode</c>, <c>artist</c>, <c>album</c> or <c>track</c>.</param>
/// <param name="ParentTitle">The season's show, the album's artist, the episode's season or the track's album.</param>
/// <param name="GrandparentTitle">The episode's show or the track's artist.</param>
/// <param name="SectionKey">The library it is in.</param>
public record PlexItem(
    string RatingKey, string Type, string Title, int? Year, string? Summary, string? ParentTitle, string? GrandparentTitle,
    string? SectionKey, string? Studio, IReadOnlyList<string> Genres, IReadOnlyList<string> Directors, IReadOnlyList<string> Writers,
    IReadOnlyList<string> Cast, IReadOnlyList<string> Collections, IReadOnlyList<string> Countries, IReadOnlyList<string> Styles,
    IReadOnlyList<string> Similar, int? Index = null)
{
    /// <summary>Whether Plex lists items under it: a show's seasons, a season's episodes, an artist's albums, an album's tracks.</summary>
    public bool HasChildren => Type is "show" or "season" or "artist" or "album";
}

/// <summary>The seam to the reader's Plex server. Every method throws for Plex's failures, and the caller decides.</summary>
public interface IPlex
{
    /// <summary>The server's machine identifier, from <c>/identity</c>.</summary>
    public Task<string> IdentityAsync(CancellationToken ct);

    public Task<IReadOnlyList<PlexSection>> SectionsAsync(CancellationToken ct);

    /// <summary>One page of a library's items, and how many it holds in all.</summary>
    public Task<(IReadOnlyList<PlexItem> Items, int Total)> SectionItemsAsync(string sectionKey, int start, int size, CancellationToken ct);

    /// <summary>Plex's own search, across every library, best first.</summary>
    public Task<IReadOnlyList<PlexItem>> SearchAsync(string query, int limit, CancellationToken ct);

    /// <summary>One item with all Plex says of it, or nothing when there is no such item.</summary>
    public Task<PlexItem?> ItemAsync(string ratingKey, CancellationToken ct);

    /// <summary>The items under one, in Plex's order.</summary>
    public Task<IReadOnlyList<PlexItem>> ChildrenAsync(string ratingKey, CancellationToken ct);
}

/// <summary>
/// Reads one Plex server through its own api, at the address in the settings only. The token goes in a header, never in
/// an address, so that no log or error shows it. No redirect is followed, every answer is held to a size, and only the
/// fields <see cref="PlexItem"/> names are read: never watch history, ratings, play counts or how far anyone got.
/// </summary>
public sealed partial class PlexClient : IPlex, IDisposable
{
    /// <summary>The most bytes one answer may hold. A page of a library's items is the largest.</summary>
    public const int MaxAnswer = 8 * 1024 * 1024;
    private const int MaxTags = 12;
    private const int MaxText = 4_000;
    private const int MaxTitle = 300;

    private readonly HttpClient http;
    private readonly SemaphoreSlim fourAtATime = new(4);

    public PlexClient(PlexSettings settings, HttpMessageHandler? handler = null)
    {
        http = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        })
        {
            BaseAddress = settings.Url,
            Timeout = TimeSpan.FromSeconds(30),
        };
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        http.DefaultRequestHeaders.Add("X-Plex-Token", settings.Token);
        http.DefaultRequestHeaders.Add("X-Plex-Product", "Lapillos");
        http.DefaultRequestHeaders.Add("X-Plex-Client-Identifier", "lapillos");
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Lapillos/0.1");
    }

    public async Task<string> IdentityAsync(CancellationToken ct)
    {
        using var answer = await GetAsync("identity", ct);
        string? id = Str(Container(answer), "machineIdentifier")?.ToLowerInvariant();
        return PlexSettings.IsServerId(id) ? id! : throw new HttpRequestException("Plex's /identity gave no machine identifier Lapillos can use.");
    }

    public async Task<IReadOnlyList<PlexSection>> SectionsAsync(CancellationToken ct)
    {
        using var answer = await GetAsync("library/sections", ct);
        return [.. List(Container(answer), "Directory")
            .Select(d => (Key: Key(d, "key"), Title: Line(Str(d, "title"), MaxTitle), Type: Str(d, "type")))
            .Where(d => d is { Key: not null, Title: not null, Type: not null })
            .Select(d => new PlexSection(d.Key!, d.Title!, d.Type!))];
    }

    public async Task<(IReadOnlyList<PlexItem> Items, int Total)> SectionItemsAsync(string sectionKey, int start, int size, CancellationToken ct)
    {
        RequireDigits(sectionKey);
        using var answer = await GetAsync(
            $"library/sections/{sectionKey}/all?X-Plex-Container-Start={start}&X-Plex-Container-Size={size}", ct);
        var container = Container(answer);
        var items = Items(container, sectionKey);
        int total = container.TryGetProperty("totalSize", out var t) && t.TryGetInt32(out int n) ? n : start + items.Count;
        return (items, total);
    }

    public async Task<IReadOnlyList<PlexItem>> SearchAsync(string query, int limit, CancellationToken ct)
    {
        using var answer = await GetAsync($"hubs/search?query={Uri.EscapeDataString(query)}&limit={limit}", ct);
        // Each hub is one kind of item. Hubs of genres, people and the like hold Directories, not items, and are passed over.
        return [.. List(Container(answer), "Hub").SelectMany(h => Items(h, null))];
    }

    public async Task<PlexItem?> ItemAsync(string ratingKey, CancellationToken ct)
    {
        RequireDigits(ratingKey);
        try
        {
            using var answer = await GetAsync($"library/metadata/{ratingKey}", ct);
            return Items(Container(answer), null).FirstOrDefault();
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<PlexItem>> ChildrenAsync(string ratingKey, CancellationToken ct)
    {
        RequireDigits(ratingKey);
        using var answer = await GetAsync($"library/metadata/{ratingKey}/children", ct);
        return Items(Container(answer), null);
    }

    public void Dispose()
    {
        http.Dispose();
        fourAtATime.Dispose();
    }

    private async Task<JsonDocument> GetAsync(string path, CancellationToken ct)
    {
        await fourAtATime.WaitAsync(ct);
        try
        {
            using var response = await http.GetAsync(path, HttpCompletionOption.ResponseHeadersRead, ct);
            if ((int)response.StatusCode is >= 300 and < 400)
            {
                throw new HttpRequestException("Plex answered with a redirect, which Lapillos doesn't follow.", null, response.StatusCode);
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"Plex answered {(int)response.StatusCode}.", null, response.StatusCode);
            }

            if (response.Content.Headers.ContentLength > MaxAnswer)
            {
                throw new HttpRequestException("Plex's answer was too large to read.");
            }

            await using var body = await response.Content.ReadAsStreamAsync(ct);
            using var held = new MemoryStream();
            byte[] buffer = new byte[81_920];
            int read;
            while ((read = await body.ReadAsync(buffer, ct)) > 0)
            {
                if (held.Length + read > MaxAnswer)
                {
                    throw new HttpRequestException("Plex's answer was too large to read.");
                }

                await held.WriteAsync(buffer.AsMemory(0, read), ct);
            }

            held.Position = 0;
            try
            {
                return await JsonDocument.ParseAsync(held, cancellationToken: ct);
            }
            catch (JsonException)
            {
                throw new HttpRequestException("Plex's answer wasn't JSON.");
            }
        }
        finally
        {
            fourAtATime.Release();
        }
    }

    private static JsonElement Container(JsonDocument answer) =>
        answer.RootElement.ValueKind == JsonValueKind.Object && answer.RootElement.TryGetProperty("MediaContainer", out var c)
            && c.ValueKind == JsonValueKind.Object
            ? c
            : throw new HttpRequestException("Plex's answer had no MediaContainer.");

    /// <summary>The items in a list of Metadata, each read as <see cref="PlexItem"/> says, with only the fields it names.</summary>
    internal static List<PlexItem> Items(JsonElement container, string? sectionKey) =>
        [.. List(container, "Metadata").Select(m => Read(m, sectionKey)).OfType<PlexItem>()];

    private static PlexItem? Read(JsonElement m, string? sectionKey)
    {
        if (Key(m, "ratingKey") is not { } ratingKey || Str(m, "type") is not { Length: <= 20 } type || Line(Str(m, "title"), MaxTitle) is not { } title)
        {
            return null;
        }

        return new PlexItem(
            ratingKey, type, title, Int(m, "year"), Text(Str(m, "summary")), Line(Str(m, "parentTitle"), MaxTitle),
            Line(Str(m, "grandparentTitle"), MaxTitle), Key(m, "librarySectionID") ?? sectionKey, Line(Str(m, "studio"), MaxTitle),
            Tags(m, "Genre"), Tags(m, "Director"), Tags(m, "Writer"), Tags(m, "Role"), Tags(m, "Collection"), Tags(m, "Country"),
            Tags(m, "Style"), Tags(m, "Similar"), Int(m, "index"));
    }

    private static IEnumerable<JsonElement> List(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray() : [];

    private static List<string> Tags(JsonElement m, string name) =>
        [.. List(m, name).Select(t => t.ValueKind == JsonValueKind.Object ? Line(Str(t, "tag"), 100) : null).OfType<string>().Distinct().Take(MaxTags)];

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int? Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) && n is >= 0 and <= 100_000 ? n : null;

    /// <summary>A key Plex gives as digits, as a string or a number.</summary>
    private static string? Key(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v))
        {
            return null;
        }

        string? text = v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number when v.TryGetInt64(out long n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => null,
        };
        return text is not null && IsDigits(text) ? text : null;
    }

    /// <summary>Whether text is one of Plex's keys: digits, and not too many.</summary>
    public static bool IsDigits(string? text) => text is not null && Digits().IsMatch(text);

    private static void RequireDigits(string key)
    {
        if (!IsDigits(key))
        {
            throw new ArgumentException("Plex's keys are digits.", nameof(key));
        }
    }

    internal static string? Line(string? words, int max) => KenticoDocsSource.Line(words, max);

    private static string? Text(string? text)
    {
        string tidy = KenticoDocsSource.Tidy(text);
        return tidy.Length == 0 ? null : tidy.Length <= MaxText ? tidy : tidy[..MaxText];
    }

    [GeneratedRegex("^[0-9]{1,12}$")]
    private static partial Regex Digits();
}

/// <summary>
/// A small made-up Plex server, a library of films and one of music, answered without going online. Chosen with
/// <c>Sources:Plex:Scripted</c> set to true.
/// </summary>
public sealed class ScriptedPlex : IPlex
{
    public const string ServerId = "5c41b7e0a1b2c3d4e5f60718293a4b5c6d7e8f90";

    private static readonly PlexSection[] Sections = [new("1", "Films", "movie"), new("2", "Music", "artist"), new("3", "Home videos", "movie")];

    private static readonly PlexItem[] Library =
    [
        Film("101", "Chinatown", 1974, "A private detective hired to expose an adulterer finds himself caught up in a web of deceit.",
            ["Crime", "Drama", "Film-Noir"], ["Roman Polanski"], ["Jack Nicholson", "Faye Dunaway"], ["Neo-noir"]),
        Film("102", "The Maltese Falcon", 1941, "A private detective takes on a case involving three eccentric criminals and a statuette.",
            ["Crime", "Film-Noir", "Mystery"], ["John Huston"], ["Humphrey Bogart", "Mary Astor"], ["Classic noir"]),
        Film("103", "Paddington", 2014, "A young bear from Peru travels to London in search of a home.",
            ["Comedy", "Family"], ["Paul King"], ["Hugh Bonneville", "Sally Hawkins"], []),
        new("201", "artist", "Simon & Garfunkel", null, "An American folk rock duo of singer-songwriter Paul Simon and singer Art Garfunkel.",
            null, null, "2", null, ["Folk", "Rock"], [], [], [], [], ["United States"], ["Folk Rock"], ["The Mamas & the Papas"]),
        new("202", "artist", "The Mamas & the Papas", null, "An American folk rock vocal group of the 1960s.",
            null, null, "2", null, ["Folk", "Pop"], [], [], [], [], ["United States"], ["Folk Rock", "Sunshine Pop"], ["Simon & Garfunkel"]),
        Film("301", "Birthday party", 2023, "Made-up home video, in a library the settings leave out.", ["Family"], [], [], []),
    ];

    private static readonly PlexItem[] Albums =
    [
        new("211", "album", "Bookends", 1968, "The duo's fourth studio album.", "Simon & Garfunkel", null, "2", null,
            ["Folk"], [], [], [], [], [], [], [], 1),
        new("212", "album", "If You Can Believe Your Eyes and Ears", 1966, "The group's first album.", "The Mamas & the Papas", null,
            "2", null, ["Pop"], [], [], [], [], [], [], [], 1),
    ];

    private static PlexItem Film(string key, string title, int year, string summary, string[] genres, string[] directors, string[] cast, string[] collections) =>
        new(key, "movie", title, year, summary, null, null, key[0] == '3' ? "3" : "1", "Scripted Studios", genres, directors, [], cast,
            collections, ["United States"], [], []);

    public Task<string> IdentityAsync(CancellationToken ct) => Task.FromResult(ServerId);

    public Task<IReadOnlyList<PlexSection>> SectionsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<PlexSection>>(Sections);

    public Task<(IReadOnlyList<PlexItem> Items, int Total)> SectionItemsAsync(string sectionKey, int start, int size, CancellationToken ct)
    {
        var all = Library.Where(i => i.SectionKey == sectionKey).ToList();
        return Task.FromResult<(IReadOnlyList<PlexItem>, int)>(([.. all.Skip(start).Take(size)], all.Count));
    }

    public Task<IReadOnlyList<PlexItem>> SearchAsync(string query, int limit, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<PlexItem>>([.. Library.Concat(Albums)
            .Where(i => i.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || i.Cast.Concat(i.Directors).Any(p => p.Contains(query, StringComparison.OrdinalIgnoreCase)))
            .Take(limit)]);

    public Task<PlexItem?> ItemAsync(string ratingKey, CancellationToken ct) =>
        Task.FromResult(Library.Concat(Albums).FirstOrDefault(i => i.RatingKey == ratingKey));

    public Task<IReadOnlyList<PlexItem>> ChildrenAsync(string ratingKey, CancellationToken ct)
    {
        string? artist = Library.FirstOrDefault(i => i.RatingKey == ratingKey && i.Type == "artist")?.Title;
        return Task.FromResult<IReadOnlyList<PlexItem>>([.. Albums.Where(a => artist is not null && a.ParentTitle == artist)]);
    }
}

/// <summary>Builds what Plex lists as one line of a Record, such as "Directed by: Roman Polanski".</summary>
internal static class RecordLines
{
    public static void Add(StringBuilder text, string label, IEnumerable<string> values, int most = 6)
    {
        var list = values.Take(most).ToList();
        if (list.Count > 0)
        {
            text.Append(label).Append(": ").AppendJoin(", ", list).Append('\n');
        }
    }

    public static void Add(StringBuilder text, string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            text.Append(label).Append(": ").Append(value).Append('\n');
        }
    }
}
