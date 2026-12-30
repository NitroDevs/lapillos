using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Lapillos;

/// <summary>Where the Plex library's reading stands.</summary>
public enum PlexStatus { Waiting, Reading, Ready, Failed }

/// <summary>One library as the admin sees it.</summary>
/// <param name="Kind">What it holds: <c>films</c>, <c>shows</c> or <c>music</c>.</param>
/// <param name="Capped">More items than Lapillos reads, so only the first were read.</param>
public record PlexLibraryView(string Key, string Name, string Kind, int Items, bool Capped);

/// <summary>The Plex library as the admin sees it: whether it was read, and what it holds. Never the token.</summary>
/// <param name="Server">The Plex server's machine identifier, which every link names. Empty until it is known.</param>
/// <param name="Problem">Why the last read failed. Empty when it didn't.</param>
public record PlexView(PlexStatus Status, string? Server, DateTime? ReadAt, string? Problem, IReadOnlyList<PlexLibraryView> Libraries);

/// <summary>
/// The reader's Plex libraries, read when the server starts and every six hours after, and when an admin asks: the
/// server's machine identifier, for links, and each film, show and music library's items, by title, year, summary, genres,
/// collections and credits, kept in memory so that the Source can browse them, find a Concept in them and tie topics to
/// them. A read that fails keeps what was read before.
/// </summary>
public sealed class PlexLibrary(PlexSettings settings, IPlex plex, ILogger<PlexLibrary> log) : BackgroundService
{
    public static readonly TimeSpan UpdateGap = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan ReadEvery = TimeSpan.FromHours(6);
    public static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(5);

    /// <summary>The most items read from one library, and from all of them.</summary>
    public const int MaxPerLibrary = 20_000;
    public const int MaxItems = 50_000;
    private const int PageSize = 200;
    /// <summary>A summary is kept to this, for finding and for passages: enough to say what a work is.</summary>
    private const int MaxSummary = 1_200;

    /// <summary>The kinds of library read. Photo libraries, and any other kind, are left alone.</summary>
    private static readonly Dictionary<string, string> Kinds = new() { ["movie"] = "films", ["show"] = "shows", ["artist"] = "music" };

    private sealed record Snapshot(
        string? Server, IReadOnlyList<PlexSection> Sections, IReadOnlyDictionary<string, PlexItem> Items,
        IReadOnlyDictionary<string, bool> Capped, DateTime? ReadAt);

    private Snapshot current = new(null, [], new Dictionary<string, PlexItem>(), new Dictionary<string, bool>(), null);
    private PlexStatus status = PlexStatus.Waiting;
    private string? problem;
    private DateTime? lastAsked;
    private readonly SemaphoreSlim wake = new(0);
    private readonly SemaphoreSlim one = new(1, 1);
    private readonly Lock _lock = new();

    /// <summary>The Plex server's machine identifier, for links, or nothing before it is known.</summary>
    public string? Server => current.Server;

    /// <summary>The libraries read, in Plex's order.</summary>
    public IReadOnlyList<PlexSection> Sections => current.Sections;

    /// <summary>Every item read, by its rating key.</summary>
    public IReadOnlyDictionary<string, PlexItem> Items => current.Items;

    public PlexSection? Section(string key) => current.Sections.FirstOrDefault(s => s.Key == key);

    public PlexItem? Item(string ratingKey) => current.Items.GetValueOrDefault(ratingKey);

    /// <summary>Whether an item from Plex is in one of the libraries read.</summary>
    public bool Holds(PlexItem item) => item.SectionKey is { } key && Section(key) is not null;

    /// <summary>What the library holds now, for the admin.</summary>
    public PlexView View()
    {
        var snapshot = current;
        lock (_lock)
        {
            return new(status, snapshot.Server, snapshot.ReadAt, problem, [.. snapshot.Sections.Select(s => new PlexLibraryView(
                s.Key, s.Title, Kinds.GetValueOrDefault(s.Type, s.Type), snapshot.Items.Values.Count(i => i.SectionKey == s.Key),
                snapshot.Capped.GetValueOrDefault(s.Key)))]);
        }
    }

    public enum Asked { Started, TooSoon, Running }

    /// <summary>Asks for the libraries to be read again now.</summary>
    public Asked AskUpdate(DateTime now)
    {
        lock (_lock)
        {
            if (status is PlexStatus.Reading or PlexStatus.Waiting)
            {
                return Asked.Running;
            }

            if (lastAsked is { } last && now - last < UpdateGap)
            {
                return Asked.TooSoon;
            }

            lastAsked = now;
            status = PlexStatus.Waiting;
        }

        wake.Release();
        return Asked.Started;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            bool read = await ReadAsync(stoppingToken);
            try
            {
                await wake.WaitAsync(read ? ReadEvery : RetryAfter, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>
    /// Reads the server's identity and its libraries' items. True when it worked. When it fails, what was read before
    /// stays, and the identity falls back to <c>Sources:Plex:ServerId</c>.
    /// </summary>
    public async Task<bool> ReadAsync(CancellationToken ct)
    {
        await one.WaitAsync(ct);
        long started = Stopwatch.GetTimestamp();
        try
        {
            lock (_lock)
            {
                status = PlexStatus.Reading;
            }

            string server = await plex.IdentityAsync(ct);
            if (settings.ServerId is { } set && set != server)
            {
                log.LogWarning("Sources:Plex:ServerId is {Set}, but the Plex server says it is {Server}. Links use what the server says.", set, server);
            }

            current = current with { Server = server };
            var sections = (await plex.SectionsAsync(ct)).Where(s => Kinds.ContainsKey(s.Type)).ToList();
            foreach (string name in settings.Libraries.Where(n => !sections.Any(s => s.Title.Equals(n, StringComparison.OrdinalIgnoreCase))))
            {
                log.LogWarning("Sources:Plex:Libraries names {Library}, but the Plex server has no film, show or music library by that name.", name);
            }

            if (settings.Libraries.Count > 0)
            {
                sections = [.. sections.Where(s => settings.Libraries.Contains(s.Title, StringComparer.OrdinalIgnoreCase))];
            }

            var items = new Dictionary<string, PlexItem>();
            var capped = new Dictionary<string, bool>();
            foreach (var section in sections)
            {
                int read = 0;
                int total = int.MaxValue;
                while (read < total && read < MaxPerLibrary && items.Count < MaxItems)
                {
                    var (page, all) = await plex.SectionItemsAsync(section.Key, read, PageSize, ct);
                    total = all;
                    foreach (var item in page.Where(i => i.Type == section.Type).Take(MaxItems - items.Count))
                    {
                        items[item.RatingKey] = item with
                        {
                            SectionKey = section.Key,
                            Summary = item.Summary is { Length: > MaxSummary } s ? s[..MaxSummary] : item.Summary,
                        };
                    }

                    if (page.Count == 0)
                    {
                        break;
                    }

                    read += page.Count;
                }

                capped[section.Key] = read < total;
            }

            current = new Snapshot(server, sections, items, capped, DateTime.UtcNow);
            lock (_lock)
            {
                status = PlexStatus.Ready;
                problem = null;
            }

            log.LogInformation("Read {Count} items from {Libraries} Plex libraries in {Elapsed:0} ms",
                items.Count, sections.Count, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            return true;
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            if (current.Server is null && settings.ServerId is { } fallback)
            {
                current = current with { Server = fallback };
            }

            lock (_lock)
            {
                status = PlexStatus.Failed;
                problem = e is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized }
                    ? "Plex didn't accept the token. Check Sources:Plex:Token."
                    : "Plex couldn't be reached, or answered in a way Lapillos couldn't read. The server's log has the details.";
            }

            log.LogWarning("Couldn't read the Plex library after {Elapsed:0} ms: {Reason}", Stopwatch.GetElapsedTime(started).TotalMilliseconds, e.Message);
            return false;
        }
        finally
        {
            one.Release();
        }
    }

    public override void Dispose()
    {
        wake.Dispose();
        one.Dispose();
        base.Dispose();
    }
}

/// <summary>
/// The reader's Plex libraries as a Source: films, shows and music, by title, summary and credits, never by what anyone
/// watched, how they rated it or how often they played it. It complements a Concept, as "film noir" cites the films in the
/// library, and can be explored, from a library to its items and from an artist to their albums. Its text is the reader's
/// own. Every Passage and item links to Plex Web at app.plex.tv, built here from the server's machine identifier and the
/// item's rating key, both checked, and never with the token.
/// </summary>
public sealed partial class PlexSource(PlexLibrary library, IPlex plex, ILogger<PlexSource> log) : IExplorableSource, ISettingsLinkedSource
{
    public const string Id = "plex";
    public const string Host = "app.plex.tv";

    public const int MaxPassages = 6;
    public const int MaxCharacters = 12_000;
    public const int MaxPassageCharacters = 2_000;
    /// <summary>The most items listed under a library, by title.</summary>
    public const int MaxListed = 500;
    private const int MaxNeighbours = 8;
    private const int SearchLimit = 10;
    private const int MaxChildrenNamed = 30;

    /// <summary>Words too common in what is asked of a media library to find anything by.</summary>
    private static readonly HashSet<string> CommonWords =
    [
        "about", "after", "also", "and", "are", "before", "between", "film", "films", "for", "from", "have", "into", "more",
        "movie", "movies", "over", "than", "that", "the", "their", "them", "then", "they", "this", "what", "when", "where",
        "which", "while", "with", "within", "without", "your",
    ];

    public static SourceManifest Manifest { get; } = new(
        Id, "Your Plex library", "the reader's own Plex media library: films, shows and music, by title, summary and credits",
        [SourceRole.Complements, SourceRole.Explorable], [Presentation.Record], [Host], [],
        new(DataKind.Personal, ToModel.Text, SourceHosting.HomeOnly), null, TimeSpan.FromSeconds(3), Concurrency: 4)
    {
        Link = p => LinkOf(p.ItemKey),
        IsItemKey = IsItemKey,
        PromptLabel = p => $"From the reader's Plex library: {p.Heading} \"{p.Title}\"{(p.Byline is null ? "" : $", {p.Byline}")}",
        // The machine identifier in a Passage's key is checked against this server's Plex when a journey is imported.
        LinksCheckedWhenStored = true,
        NearbyHint = "the people, genres, styles, movements and works these show, named as they are known in general",
        // Searched in the copy the app keeps in memory, so an agent's search seldom reaches the Plex server (ADR 0019).
        Agents = new(PerMinute: null),
    };

    SourceManifest ISource.Manifest => Manifest;

    /// <summary>A Passage's key: the Plex server's machine identifier, then the item's rating key.</summary>
    public static string PassageKey(string server, string ratingKey) => $"{server}/{ratingKey}";

    /// <summary>The server and rating key in a Passage's key, or nothing when it isn't one.</summary>
    public static (string Server, string RatingKey)? SplitPassageKey(string? key) =>
        key is not null && PassageKeyShape().Match(key) is { Success: true } m ? (m.Groups[1].Value, m.Groups[2].Value) : null;

    /// <summary>Whether a key is one a Passage of this Source would have, for a journey read from a file.</summary>
    public static bool IsPassageKey(string? key) => SplitPassageKey(key) is not null;

    /// <summary>Whether a key is one of the items this Source can be browsed by: a library or an item.</summary>
    public static bool IsItemKey(string? key) => key is not null && ItemKeyShape().IsMatch(key);

    /// <summary>
    /// The item's page in Plex Web, where the reader can press play, built from a Passage's key and never from text. The
    /// base is fixed here, the server checked as hexadecimal and the rating key as digits, and no token goes in it.
    /// </summary>
    public static string? LinkOf(string? passageKey) =>
        SplitPassageKey(passageKey) is var (server, ratingKey) ? ItemLink(server, ratingKey) : null;

    private static string ItemLink(string server, string ratingKey) =>
        $"https://{Host}/desktop#!/server/{server}/details?key=%2Flibrary%2Fmetadata%2F{ratingKey}";

    /// <summary>Only a Passage from this server's own Plex keeps its link: another server's rating keys are other items.</summary>
    public bool MayLinkTo(string? itemKey) =>
        SplitPassageKey(itemKey) is var (server, _) && library.Server is { } mine && server == mine;

    public async Task<SourceFinding> FindAsync(SourceQuery query, CancellationToken ct)
    {
        long started = Stopwatch.GetTimestamp();
        if (library.Server is not { } server)
        {
            return SourceFinding.Failed(SourceUse.Unreachable);
        }

        int budget = Math.Min(query.MaxCharacters, MaxCharacters);
        var now = DateTime.UtcNow;
        var found = new List<Passage>();
        string? scope = SectionOf(query.ScopeKey) ?? SectionOf(query.AnchorKey);
        SourceUse? failure = null;

        if (ItemKeyOf(query.AnchorKey) is { } anchored)
        {
            try
            {
                if (await plex.ItemAsync(anchored, ct) is { } item && library.Holds(item))
                {
                    var children = item.HasChildren ? await plex.ChildrenAsync(anchored, ct) : [];
                    Add(found, PassageOf(server, item, children, now), budget / (query.Question is null ? 1 : 2));
                }
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                failure = FailureOf(e);
                log.LogWarning("Couldn't read the Plex item a Concept is tied to: {Reason}", e.Message);
            }

            if (query.Question is null)
            {
                return Finish(found, failure, started);
            }
        }

        // Plex's own search finds titles and people; the library read at start finds genres, collections and summaries.
        IReadOnlyList<PlexItem> searched = [];
        try
        {
            searched = [.. (await plex.SearchAsync(query.Concept, SearchLimit, ct)).Where(library.Holds)];
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            failure ??= FailureOf(e);
            log.LogWarning("Plex's search failed, so only the library read before is searched: {Reason}", e.Message);
        }

        var words = WordsOf(query.Question is null ? query.Concept : $"{query.Concept} {query.Question}");
        var ranked = searched
            .Select((item, i) => (Item: library.Item(item.RatingKey) ?? item, Score: Score(item, words) + 4 - (i / 3.0)))
            .Concat(library.Items.Values.Select(item => (Item: item, Score: Score(item, words))).Where(x => x.Score >= 2))
            .Where(x => scope is null || x.Item.SectionKey == scope)
            .Where(x => found.All(p => p.Locator != x.Item.RatingKey))
            .GroupBy(x => x.Item.RatingKey)
            .Select(g => g.MaxBy(x => x.Score))
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Item.Title, StringComparer.OrdinalIgnoreCase)
            .Take(MaxPassages - found.Count);
        foreach (var (item, _) in ranked)
        {
            Add(found, PassageOf(server, item, [], now), budget);
        }

        // A failed search with something still found from the library read before is no failure.
        return Finish(found, found.Count > 0 ? null : failure, started);
    }

    private SourceFinding Finish(List<Passage> found, SourceUse? failure, long started)
    {
        log.LogInformation("Read {Count} passages from Plex in {Elapsed:0} ms", found.Count, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        return failure is { } f && found.Count == 0
            ? SourceFinding.Failed(f)
            : new([.. found.Select((p, i) => p.Numbered(i + 1))]);
    }

    private static SourceUse FailureOf(Exception e) =>
        e is HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } ? SourceUse.Limited : SourceUse.Unreachable;

    private static void Add(List<Passage> found, Passage passage, int budget)
    {
        if (found.Count < MaxPassages && found.Sum(p => p.Text.Length) + passage.Text.Length <= budget)
        {
            found.Add(passage);
        }
    }

    /// <summary>
    /// What a Passage of an item says: what it is, its year, genres, credits and collections, and its summary, as a Record.
    /// Children, when given, are named: an artist's albums, a show's seasons.
    /// </summary>
    public static Passage PassageOf(string server, PlexItem item, IReadOnlyList<PlexItem> children, DateTime retrievedAt)
    {
        var text = new StringBuilder();
        RecordLines.Add(text, "Kind", KindOf(item.Type));
        RecordLines.Add(text, "Year", item.Year?.ToString(System.Globalization.CultureInfo.InvariantCulture));
        RecordLines.Add(text, item.Type == "track" ? "Album" : "Part of", item.Type == "track" ? item.ParentTitle : PartOf(item));
        RecordLines.Add(text, "Genres", item.Genres);
        RecordLines.Add(text, "Styles", item.Styles);
        RecordLines.Add(text, "Directed by", item.Directors);
        RecordLines.Add(text, "Written by", item.Writers);
        RecordLines.Add(text, "Starring", item.Cast);
        RecordLines.Add(text, "Collections", item.Collections);
        RecordLines.Add(text, "Country", item.Countries);
        RecordLines.Add(text, "Studio", item.Studio);
        RecordLines.Add(text, "Similar artists", item.Similar);
        RecordLines.Add(text, ChildrenLabel(item.Type), children.Take(MaxChildrenNamed)
            .Select(c => c.Year is { } y && item.Type != "show" ? $"{c.Title} ({y})" : c.Title), MaxChildrenNamed);
        RecordLines.Add(text, "Summary", item.Summary);
        string body = text.ToString().TrimEnd();
        return new Passage(0, item.Title, KindOf(item.Type), body.Length <= MaxPassageCharacters ? body : body[..MaxPassageCharacters],
            item.RatingKey, retrievedAt)
        {
            SourceId = Id,
            ItemKey = PassageKey(server, item.RatingKey),
            Byline = BylineOf(item),
            Presentation = Presentation.Record,
        };
    }

    private static string KindOf(string type) => type switch
    {
        "movie" => "Film",
        "show" => "TV show",
        "season" => "Season",
        "episode" => "Episode",
        "artist" => "Artist",
        "album" => "Album",
        "track" => "Track",
        _ => "Item",
    };

    private static string ChildrenLabel(string type) => type switch
    {
        "show" => "Seasons",
        "season" => "Episodes",
        "artist" => "Albums",
        "album" => "Tracks",
        _ => "Items",
    };

    private static string? PartOf(PlexItem item) => item.Type switch
    {
        "season" or "album" => item.ParentTitle,
        "episode" => item.GrandparentTitle is { } show ? item.ParentTitle is { } season ? $"{show}, {season}" : show : item.ParentTitle,
        _ => null,
    };

    /// <summary>A few words on who made it and when, such as "1974, Roman Polanski" or "Simon &amp; Garfunkel, 1968".</summary>
    private static string? BylineOf(PlexItem item)
    {
        string? year = item.Year?.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string? who = item.Type switch
        {
            "movie" => item.Directors.FirstOrDefault(),
            "album" => item.ParentTitle,
            "track" => item.GrandparentTitle,
            "episode" => item.GrandparentTitle,
            _ => null,
        };
        string?[] parts = item.Type is "album" or "track" or "episode" ? [who, year] : [year, who];
        string line = string.Join(", ", parts.Where(p => p is not null));
        return line.Length == 0 ? null : line;
    }

    /// <summary>How well an item answers the words: a title counts most, then genres, styles, collections and people, then the summary.</summary>
    private static double Score(PlexItem item, IReadOnlyList<string> words)
    {
        if (words.Count == 0)
        {
            return 0;
        }

        var title = Tokens(item.Title);
        var tags = Tokens(string.Join(' ', item.Genres.Concat(item.Styles).Concat(item.Collections)));
        var people = Tokens(string.Join(' ', item.Directors.Concat(item.Writers).Concat(item.Cast)));
        var summary = Tokens(item.Summary ?? "");
        double score = 0;
        foreach (string word in words)
        {
            score += title.Contains(word) ? 3 : tags.Contains(word) ? 2 : people.Contains(word) ? 2 : summary.Contains(word) ? 1 : 0;
        }

        return score;
    }

    private static List<string> WordsOf(string text) => [.. Tokens(text).Where(w => w.Length >= 3 && !CommonWords.Contains(w)).Take(12)];

    private static HashSet<string> Tokens(string text) =>
        [.. WordSplit().Split(text.ToLowerInvariant()).Where(w => w.Length > 0)];

    // Browsing.

    private static string? SectionOf(string? key) => key is not null && key.StartsWith("section/", StringComparison.Ordinal) ? key[8..] : null;

    private static string? ItemKeyOf(string? key) =>
        key is not null && key.StartsWith("item/", StringComparison.Ordinal) && PlexClient.IsDigits(key[5..]) ? key[5..] : null;

    private SourceItem ItemOf(PlexItem item) => new(
        $"item/{item.RatingKey}", item.Title, KindOf(item.Type).ToLowerInvariant(), DetailOf(item), item.HasChildren,
        library.Server is { } server ? ItemLink(server, item.RatingKey) : null, null, null);

    private static string? DetailOf(PlexItem item)
    {
        string? year = item.Year?.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string? genres = item.Genres.Count > 0 ? string.Join(", ", item.Genres.Take(2)) : null;
        string line = string.Join(", ", new[] { year, genres }.Where(p => p is not null));
        return line.Length == 0 ? null : line;
    }

    private SourceItem SectionItem(PlexSection section) => new(
        $"section/{section.Key}", section.Title, "library",
        $"{library.View().Libraries.FirstOrDefault(l => l.Key == section.Key)?.Kind}, {library.Items.Values.Count(i => i.SectionKey == section.Key)} items",
        true, null, null, null);

    public async Task<IReadOnlyList<SourceItem>> ChildrenAsync(string? parentKey, CancellationToken ct)
    {
        if (parentKey is null)
        {
            return [.. library.Sections.Select(SectionItem)];
        }

        if (SectionOf(parentKey) is { } section && library.Section(section) is not null)
        {
            return [.. library.Items.Values.Where(i => i.SectionKey == section)
                .OrderBy(i => SortTitle(i.Title), StringComparer.OrdinalIgnoreCase)
                .Take(MaxListed)
                .Select(ItemOf)];
        }

        if (ItemKeyOf(parentKey) is { } ratingKey && await HeldItemAsync(ratingKey, ct) is { HasChildren: true })
        {
            try
            {
                return [.. (await plex.ChildrenAsync(ratingKey, ct)).Take(MaxListed).Select(ItemOf)];
            }
            catch (HttpRequestException e)
            {
                log.LogWarning("Couldn't list a Plex item's children: {Reason}", e.Message);
            }
        }

        return [];
    }

    public async Task<SourceItem?> ItemAsync(string key, CancellationToken ct)
    {
        if (SectionOf(key) is { } section)
        {
            return library.Section(section) is { } s ? SectionItem(s) : null;
        }

        return ItemKeyOf(key) is { } ratingKey && await HeldItemAsync(ratingKey, ct) is { } item ? ItemOf(item) : null;
    }

    /// <summary>An item in a library read here, from what was read at start, or else from Plex. Nothing when Plex fails.</summary>
    private async Task<PlexItem?> HeldItemAsync(string ratingKey, CancellationToken ct)
    {
        if (library.Item(ratingKey) is { } known)
        {
            return known;
        }

        try
        {
            return await plex.ItemAsync(ratingKey, ct) is { } item && library.Holds(item) ? item : null;
        }
        catch (HttpRequestException e)
        {
            log.LogWarning("Couldn't read a Plex item: {Reason}", e.Message);
            return null;
        }
    }

    public Task<IReadOnlyDictionary<string, SourceItem>> MatchAsync(string? scopeKey, IEnumerable<string> names, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<string, SourceItem>>(Match(scopeKey, names));

    private Dictionary<string, SourceItem> Match(string? scopeKey, IEnumerable<string> names)
    {
        string? section = SectionOf(scopeKey) ?? (ItemKeyOf(scopeKey) is { } rk ? library.Item(rk)?.SectionKey : null);
        var byTitle = library.Items.Values
            .Where(i => section is null || i.SectionKey == section)
            .GroupBy(i => SortTitle(i.Title), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var matched = new Dictionary<string, SourceItem>();
        foreach (string name in names.Distinct())
        {
            if (byTitle.TryGetValue(SortTitle(name), out var item))
            {
                matched[name] = ItemOf(item);
            }
        }

        return matched;
    }

    public Task<IReadOnlyList<SourceItem>> NeighboursAsync(string key, CancellationToken ct) => Task.FromResult(Neighbours(key));

    private IReadOnlyList<SourceItem> Neighbours(string key)
    {
        if (ItemKeyOf(key) is not { } ratingKey || library.Item(ratingKey) is not { } item)
        {
            return [];
        }

        var genres = item.Genres.Concat(item.Styles).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var people = item.Directors.Concat(item.Writers).Concat(item.Cast).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var collections = item.Collections.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var similar = item.Similar.Select(SortTitle).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. library.Items.Values
            .Where(i => i.RatingKey != item.RatingKey && i.SectionKey == item.SectionKey)
            .Select(i => (Item: i, Score:
                (similar.Contains(SortTitle(i.Title)) ? 4 : 0)
                + (3 * i.Collections.Count(collections.Contains))
                + (2 * i.Directors.Concat(i.Writers).Concat(i.Cast).Count(people.Contains))
                + i.Genres.Concat(i.Styles).Count(genres.Contains)))
            .Where(x => x.Score >= 2)
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Item.Title, StringComparer.OrdinalIgnoreCase)
            .Take(MaxNeighbours)
            .Select(x => ItemOf(x.Item))];
    }

    /// <summary>A title as it sorts and matches: without a leading "The", "A" or "An", and with "and" for "&amp;".</summary>
    private static string SortTitle(string title)
    {
        string t = title.Trim().Replace("&", "and", StringComparison.Ordinal);
        foreach (string article in new[] { "The ", "A ", "An " })
        {
            if (t.StartsWith(article, StringComparison.OrdinalIgnoreCase) && t.Length > article.Length)
            {
                return t[article.Length..];
            }
        }

        return t;
    }

    [GeneratedRegex("^([0-9a-f]{16,64})/([0-9]{1,12})$")]
    private static partial Regex PassageKeyShape();

    [GeneratedRegex("^(section|item)/[0-9]{1,12}$")]
    private static partial Regex ItemKeyShape();

    [GeneratedRegex("[^\\p{L}\\p{N}]+")]
    private static partial Regex WordSplit();
}
