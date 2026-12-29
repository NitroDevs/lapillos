using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

using Microsoft.Extensions.Caching.Memory;

namespace Lapillos;

/// <summary>The settings of the Films and TV Source. Off unless <c>Sources:FilmsTv:Enabled</c> is true. It needs no key.</summary>
/// <param name="Tvmaze">Whether TV shows' summaries are read from TVmaze too. Wikidata alone when false.</param>
/// <param name="Scripted">Read a few made-up films, shows and people, without going online, for trying the app and tests.</param>
public sealed record FilmsTvSettings(bool Tvmaze, bool Scripted)
{
    /// <summary>The settings, or nothing when the Source is off.</summary>
    /// <exception cref="SettingsException">A setting is not true or false.</exception>
    public static FilmsTvSettings? From(IConfiguration configuration)
    {
        bool enabled = Flag(configuration, "Sources:FilmsTv:Enabled", false);
        bool tvmaze = Flag(configuration, "Sources:FilmsTv:Tvmaze", true);
        bool scripted = Flag(configuration, "Sources:FilmsTv:Scripted", false);
        return enabled || scripted ? new(tvmaze, scripted) : null;
    }

    private static bool Flag(IConfiguration configuration, string key, bool otherwise)
    {
        string? value = configuration[key]?.Trim();
        return string.IsNullOrEmpty(value) ? otherwise
            : bool.TryParse(value, out bool flag) ? flag
            : throw new SettingsException($"{key} is \"{value}\". Set it to true or false.");
    }
}

/// <summary>The properties of a Wikidata item that say what a film, show or person is.</summary>
internal static class FilmFacts
{
    public const string InstanceOf = "P31";
    public const string Director = "P57";
    public const string Writer = "P58";
    public const string Composer = "P86";
    public const string Occupation = "P106";
    public const string Movement = "P135";
    public const string Genre = "P136";
    public const string BasedOn = "P144";
    public const string Cast = "P161";
    public const string Producer = "P162";
    public const string Award = "P166";
    public const string Creator = "P170";
    public const string Series = "P179";
    public const string Company = "P272";
    public const string Photographer = "P344";
    public const string Imdb = "P345";
    public const string Network = "P449";
    public const string Country = "P495";
    public const string Released = "P577";
    public const string Began = "P580";
    public const string Ended = "P582";
    public const string Editor = "P1040";
    public const string Episodes = "P1113";
    public const string Seasons = "P2437";
    public const string Franchise = "P8345";

    /// <summary>A person.</summary>
    public const string Human = "Q5";

    /// <summary>A video game, which has an IMDb title id too.</summary>
    public const string VideoGame = "Q7889";

    public static readonly IReadOnlyList<string> Properties =
    [
        InstanceOf, Director, Writer, Composer, Occupation, Movement, Genre, BasedOn, Cast, Award, Creator, Series, Imdb, Network, Country,
        Released, Began, Ended, Episodes, Seasons, Producer, Company, Photographer, Editor, Franchise,
    ];

    /// <summary>What Wikidata calls the kinds of show TVmaze has: television series, program, miniseries, animated and anime series, and web series.</summary>
    public static readonly IReadOnlySet<string> ShowKinds = new HashSet<string>
    {
        "Q5398426", "Q15416", "Q1259759", "Q581714", "Q117467246", "Q63952888", "Q526877",
    };
}

/// <summary>
/// Open data about films, TV shows and the people who make them, from Wikidata, with each show's summary, network and cast
/// from TVmaze. For a film or show it gives that; for a genre, movement, award, person, company or series, what that is
/// and the best-known films and shows tied to it. A Concept that is neither gives nothing. Plots are Wikipedia's to give,
/// ticked beside it. Every Passage is a Record, and links to the page it was read from, built here from a checked id.
/// A journey can start from any of these, found by search, and is then written from that very item of Wikidata, never from
/// another of its name (ADR 0037).
/// </summary>
public sealed partial class FilmsTvSource(
    IWikidata wikidata, ITvmaze? tvmaze, ILogger<FilmsTvSource> log, TimeSpan? deadline = null, TimeProvider? time = null)
    : ISearchableSource, IDisposable
{
    public const string Id = "films-tv";
    public const string TvmazeHost = "www.tvmaze.com";

    public const int MaxPassages = 6;
    public const int MaxCharacters = 12_000;
    public const int MaxPassageCharacters = 2_000;

    /// <summary>The most films and shows given for a genre, person or the like.</summary>
    private const int MaxWorks = 5;
    /// <summary>The most films and shows of the Concept's very name, such as a film and its remake.</summary>
    private const int MaxNamesakes = 2;
    /// <summary>The most shows looked up on TVmaze for one Section.</summary>
    private const int MaxShows = 2;
    /// <summary>How many items are looked at one by one when the query service can't say which are films.</summary>
    private const int MaxUnsorted = 3;
    /// <summary>
    /// How many items of a name a reader's search looks at, for the few of them that have to do with films, and how many of
    /// those it gives.
    /// </summary>
    private const int MaxLookedAt = 20;
    private const int MaxResults = 6;
    /// <summary>The most items near one, and how many of them are other works by whoever made it.</summary>
    private const int MaxNear = 20;
    private const int MaxOtherWorks = 5;
    /// <summary>How many times readers may search in a minute, all together. The query service answers 60, and writing needs it too.</summary>
    public const int SearchesAMinute = 20;
    /// <summary>
    /// How long what is near an item is remembered, so that the topics written meanwhile are tied to what the model was shown,
    /// without asking again.
    /// </summary>
    private static readonly TimeSpan KeepNear = TimeSpan.FromMinutes(10);
    /// <summary>
    /// How long, when a part of it couldn't be found: long enough for the topics being written now, and no longer than that
    /// for everyone after them.
    /// </summary>
    private static readonly TimeSpan KeepPartly = TimeSpan.FromMinutes(2);

    /// <summary>
    /// How long the whole search may take, just under <see cref="SourceManifest.Wait"/>, so that what was found by then is
    /// given rather than lost.
    /// </summary>
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(4.7);
    /// <summary>How much of that the query service may take, so that a film can still be read by name when it hangs.</summary>
    private const double TiesShare = 0.6;

    public static SourceManifest Manifest { get; } = new(
        Id, "Films and TV", "open data about films, TV shows and the people who make them, from Wikidata and TVmaze",
        [SourceRole.Complements, SourceRole.Searchable], [Presentation.Record], [WikidataClient.Host, TvmazeHost], [],
        new(DataKind.Public, ToModel.Text, SourceHosting.Anywhere), "Data from Wikidata (CC0) and TVmaze (CC BY-SA 4.0).",
        TimeSpan.FromSeconds(5), Concurrency: 1)
    {
        Link = LinkOf,
        IsItemKey = key => IdOf(key) is not null,
        NearbyHint = "the people, films, shows, genres and movements these name",
        PromptLabel = p =>
            $"{(p.ItemKey?.StartsWith(TvmazePrefix, StringComparison.Ordinal) == true ? "TVmaze" : "Wikidata")}: {p.Heading} \"{p.Title}\"{(p.Byline is null ? "" : $", {p.Byline}")}",
        Licence = p => p.ItemKey?.StartsWith(TvmazePrefix, StringComparison.Ordinal) == true ? "CC BY-SA 4.0" : "CC0 1.0",
        CitingNote = "Passages from Wikidata and TVmaze are lists of facts: use the ones that help explain the Concept, and don't recite the rest. The films and shows after a genre, person or the like are the most widely known ones tied to it.",
    };

    private const string WikidataPrefix = "wikidata:";
    private const string TvmazePrefix = "tvmaze:show/";

    SourceManifest ISource.Manifest => Manifest;

    private readonly RequestWindow searches = new(SearchesAMinute, TimeSpan.FromMinutes(1), time);
    private readonly MemoryCache nearby = new(new MemoryCacheOptions { SizeLimit = 1_000 });
    private readonly TimeProvider clock = time ?? TimeProvider.System;

    /// <summary>What was found near an item, and until when that will do.</summary>
    private sealed record Near(IReadOnlyList<SourceItem> Items, DateTimeOffset Until);

    public void Dispose() => nearby.Dispose();

    private static string KeyOf(string id) => $"{WikidataPrefix}{id}";

    /// <summary>Wikidata's id in the key of an item, or nothing when it isn't one. A show only TVmaze has is no item.</summary>
    private static string? IdOf(string? key) =>
        key is not null && key.StartsWith(WikidataPrefix, StringComparison.Ordinal) && key[WikidataPrefix.Length..] is var id && WikidataClient.IsId(id)
            ? id : null;

    /// <summary>Whether a key is one a Passage of this Source would have, for a journey read from a file.</summary>
    public static bool IsPassageKey(string? key) => key is not null && PassageKeyShape().IsMatch(key);

    /// <summary>
    /// The page a Passage was read from: the item on Wikidata at the revision that was read, or the show on TVmaze, which is
    /// also the credit TVmaze asks for. Built from the key and revision, both checked, and never from text.
    /// </summary>
    private static string? LinkOf(Passage passage)
    {
        if (!IsPassageKey(passage.ItemKey))
        {
            return null;
        }

        if (passage.ItemKey!.StartsWith(TvmazePrefix, StringComparison.Ordinal))
        {
            return $"https://{TvmazeHost}/shows/{passage.ItemKey[TvmazePrefix.Length..]}";
        }

        string item = passage.ItemKey[WikidataPrefix.Length..];
        return passage.Locator is { } revision && RevisionShape().IsMatch(revision)
            ? $"https://{WikidataClient.Host}/w/index.php?title={item}&oldid={revision}"
            : $"https://{WikidataClient.Host}/wiki/{item}";
    }

    public async Task<SourceFinding> FindAsync(SourceQuery query, CancellationToken ct)
    {
        long started = Stopwatch.GetTimestamp();
        using var limited = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limited.CancelAfter(deadline ?? Deadline);
        using var tying = CancellationTokenSource.CreateLinkedTokenSource(limited.Token);
        tying.CancelAfter((deadline ?? Deadline) * TiesShare);
        var look = new Look(query, limited.Token, tying.Token, ct);
        try
        {
            var found = await ReadAsync(look);
            if (found.Count == 0 && look.Failure is { } missed)
            {
                return SourceFinding.Failed(missed);
            }

            log.LogInformation("Read {Count} passages from Wikidata and TVmaze in {Elapsed:0} ms",
                found.Count, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            return new(found);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            var failure = FailureOf(e);
            log.LogWarning("Wrote without films and TV ({Failure}) after {Elapsed:0} ms: {Reason}",
                failure, Stopwatch.GetElapsedTime(started).TotalMilliseconds, e.Message);
            return SourceFinding.Failed(failure);
        }
    }

    /// <summary>One search, and why a step of it failed, which is said only when nothing was found.</summary>
    /// <param name="Limited">Ends when the reader leaves or the time for the whole search is over.</param>
    /// <param name="Tying">Ends sooner, when the query service has had its share of that time.</param>
    /// <param name="Left">Ends when the reader leaves.</param>
    private sealed record Look(SourceQuery Query, CancellationToken Limited, CancellationToken Tying, CancellationToken Left)
    {
        public SourceUse? Failure { get; set; }
    }

    /// <summary>What was found for a Concept: which of Wikidata's items it names, and the films and shows they are or lead to.</summary>
    /// <param name="Works">The films and shows, in the order they are given.</param>
    /// <param name="TopicAt">Where among them the Topic's own Passage goes: before the ones tied to it.</param>
    private sealed record Chosen(string? Topic, IReadOnlyList<string> Works, int TopicAt = 0);

    private async Task<IReadOnlyList<Passage>> ReadAsync(Look look)
    {
        if (IdOf(look.Query.AnchorKey) is { } tied)
        {
            // Another film may have the Concept's name, so one tied to an item is never looked for by it.
            return await ChooseTiedAsync(tied, look) is { } itself ? await PassagesAsync(itself, look) : [];
        }

        var (name, about) = Split(look.Query.Concept);
        // Wikidata looks for names that start with these words, so a leading article is left on: The Godfather needs it.
        var named = InOrder((await wikidata.SearchAsync(name, look.Limited)).Where(m => SameName(m.Name, name)), about);
        var chosen = await ChooseAsync([.. named.Select(m => m.Id)], look);
        return await PassagesAsync(chosen, look) is { Count: > 0 } found ? found : await ShowNamedAsync(name, look);
    }

    /// <summary>
    /// Items of one name, those first whose description has the words after it, as in "Solaris (1972 film)", which tell its
    /// namesakes apart.
    /// </summary>
    private static List<WikidataMatch> InOrder(IEnumerable<WikidataMatch> named, IReadOnlySet<string> about) =>
        [.. named.OrderByDescending(m => WordsOf(m.Description) is var words ? about.Count(words.Contains) : 0)];

    /// <summary>The item a Concept is tied to, with the works tied to it when it is none itself. Nothing when Wikidata no longer has it.</summary>
    private async Task<Chosen?> ChooseTiedAsync(string id, Look look)
    {
        if ((await wikidata.ItemsAsync([id], look.Limited)).GetValueOrDefault(id) is not { } item)
        {
            return null;
        }

        if (IsWork(item))
        {
            return new(null, [id]);
        }

        var ties = await OrNothingAsync("the films tied to it", async () => await wikidata.TiesAsync([id], look.Tying), look);
        return new(id, [.. BestTied(id, ties ?? [], look).Take(MaxPassages - 1)]);
    }

    /// <summary>What the items chosen say, each work's own Passages after its Topic's. Empty when none is left.</summary>
    private async Task<IReadOnlyList<Passage>> PassagesAsync(Chosen chosen, Look look)
    {
        string[] ids = [.. chosen.Topic is { } t ? [t] : Array.Empty<string>(), .. chosen.Works];
        if (ids.Length == 0)
        {
            return [];
        }

        var items = await wikidata.ItemsAsync(ids, look.Limited);
        // An item is kept only when it is a film or show, as the query service would have said had it answered.
        var works = chosen.Works.Select(id => items.GetValueOrDefault(id)).OfType<WikidataItem>().Where(IsWork).ToList();
        var topic = chosen.Topic is { } id ? items.GetValueOrDefault(id) : null;
        if (topic is null)
        {
            // All of them namesakes, and not yet limited when the query service couldn't say which were films.
            works = [.. works.Take(MaxNamesakes)];
        }

        if (works.Count == 0 && topic is null)
        {
            return [];
        }

        // Names and shows are asked for at once, and either may fail: what is known already is still worth giving.
        var naming = OrNothingAsync(
            "the names", async () => await wikidata.NamesAsync([.. NamesNeeded(topic, works).Take(WikidataClient.MaxAtATime)], look.Limited), look);
        var showing = ShowsAsync(works, look);
        var names = new Dictionary<string, string>(await naming ?? new Dictionary<string, string>());
        if (topic?.Name is { } topicName)
        {
            names[topic.Id] = topicName;
        }

        var shows = await showing;

        var passages = new List<Passage>();
        int budget = Math.Min(look.Query.MaxCharacters, MaxCharacters);
        for (int i = 0; i <= chosen.Works.Count; i++)
        {
            if (topic is not null && i == chosen.TopicAt)
            {
                Add(passages, TopicPassage(topic, names), budget);
            }

            if (i == chosen.Works.Count || works.FirstOrDefault(w => w.Id == chosen.Works[i]) is not { } work)
            {
                continue;
            }

            Add(passages, WorkPassage(work, topic?.Id, names), budget);
            if (shows.GetValueOrDefault(work.Id) is { } show)
            {
                Add(passages, ShowPassage(show), budget);
            }
        }

        return Numbered(passages);
    }

    /// <summary>
    /// Which of the items named as the Concept to write from, in Wikidata's order: a film or show itself, and the first that
    /// films or shows are tied to, such as a genre or a director. When the query service can't say, the first few are taken
    /// as they are, and only films and shows among them are kept later.
    /// </summary>
    private async Task<Chosen> ChooseAsync(IReadOnlyList<string> ids, Look look)
    {
        if (ids.Count == 0)
        {
            return new(null, []);
        }

        if (await OrNothingAsync("the films tied to it", async () => await wikidata.TiesAsync(ids, look.Tying), look) is not { } ties)
        {
            return new(null, [.. ids.Take(MaxUnsorted)]);
        }

        var itself = ties.Where(t => t.Kind == WikidataTieKind.Itself).Select(t => t.Topic).ToHashSet();
        var works = new List<string>();
        string? topic = null;
        int topicAt = 0;
        foreach (string id in ids)
        {
            if (itself.Contains(id))
            {
                if (works.Count(itself.Contains) < MaxNamesakes)
                {
                    works.Add(id);
                }
            }
            else if (topic is null && ties.Any(t => t.Topic == id))
            {
                topic = id;
                topicAt = works.Count;
                works.AddRange(BestTied(id, ties, look).Where(w => !works.Contains(w)));
            }
        }

        return new(topic, [.. works.Distinct().Take(MaxPassages)], topicAt);
    }

    /// <summary>
    /// The works to give for an item they are tied to. What someone made comes before what they had some other part in, and
    /// what the reader asks about before both.
    /// </summary>
    private static List<string> BestTied(string id, IReadOnlyList<WikidataTie> ties, Look look)
    {
        string asked = $"{look.Query.Question} {look.Query.Goal}";
        return [.. ties.Where(t => t.Topic == id)
            .OrderByDescending(t => t.Name is { } n && Mentions(asked, n)).ThenByDescending(t => t.Kind).ThenByDescending(t => t.Links)
            .Take(MaxWorks).Select(t => t.Work)];
    }

    /// <summary>A show of the Concept's very name that Wikidata doesn't have, from TVmaze.</summary>
    private async Task<IReadOnlyList<Passage>> ShowNamedAsync(string name, Look look)
    {
        if (tvmaze is null || await OrNothingAsync("TVmaze", () => tvmaze.ByNameAsync(name, look.Limited), look) is not { } show || !SameName(show.Name, name))
        {
            return [];
        }

        var passages = new List<Passage>();
        Add(passages, ShowPassage(show), Math.Min(look.Query.MaxCharacters, MaxCharacters));
        return Numbered(passages);
    }

    /// <summary>What TVmaze has on the first TV shows among some works, by the work's id.</summary>
    private async Task<IReadOnlyDictionary<string, TvmazeShow>> ShowsAsync(IReadOnlyList<WikidataItem> works, Look look)
    {
        if (tvmaze is null)
        {
            return new Dictionary<string, TvmazeShow>();
        }

        var found = await Task.WhenAll(works
            .Where(w => IsShow(w) && ImdbOf(w) is not null)
            .Take(MaxShows)
            .Select(async w => (w.Id, Show: await OrNothingAsync("TVmaze", () => tvmaze.ByImdbAsync(ImdbOf(w)!, look.Limited), look))));
        return found.Where(f => f.Show is not null).ToDictionary(f => f.Id, f => f.Show!);
    }

    /// <summary>What a step gives, or nothing when it fails or takes too long, for a step the text can do without.</summary>
    private async Task<T?> OrNothingAsync<T>(string what, Func<Task<T?>> step, Look look) where T : class
    {
        try
        {
            return await step();
        }
        catch (Exception e) when (!look.Left.IsCancellationRequested)
        {
            look.Failure ??= FailureOf(e);
            log.LogWarning("Read films and TV without {What} ({Failure}): {Reason}", what, FailureOf(e), e.Message);
            return null;
        }
    }

    private static SourceUse FailureOf(Exception e) => e switch
    {
        OperationCanceledException => SourceUse.TooSlow,
        HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } => SourceUse.Limited,
        _ => SourceUse.Unreachable,
    };

    private static void Add(List<Passage> passages, Passage passage, int budget)
    {
        if (passages.Count < MaxPassages && passages.Sum(p => p.Text.Length) + passage.Text.Length <= budget)
        {
            passages.Add(passage);
        }
    }

    private static List<Passage> Numbered(List<Passage> passages) => [.. passages.Select((p, i) => p.Numbered(i + 1))];

    // Items to start from, and to tie topics to.

    public Task<IReadOnlyList<SourceItem>> SearchAsync(string words, CancellationToken ct)
    {
        if (!searches.TryTake(out var wait))
        {
            throw new ServiceBusyException($"Films and TV was searched {SearchesAMinute} times in the last minute, as many as Lapillos allows itself.", wait);
        }

        return InTimeAsync("search", async Task<IReadOnlyList<SourceItem>> (limited) =>
        {
            var (name, about) = Split(words);
            var named = InOrder((await wikidata.SearchAsync(name, limited, MaxLookedAt)).Where(m => m.Label is not null), about);
            if (named.Count == 0)
            {
                return [];
            }

            // Whatever is a film or show, or has one tied to it. Everything else of that name has nothing to do with films.
            var ties = await wikidata.TiesAsync([.. named.Select(m => m.Id)], limited);
            var works = ties.Where(t => t.Kind == WikidataTieKind.Itself).Select(t => t.Topic).ToHashSet();
            var tied = ties.Select(t => t.Topic).ToHashSet();
            var found = named.Where(m => tied.Contains(m.Id)).Take(MaxResults).ToList();
            var years = await YearAndKindAsync([.. found.Where(m => works.Contains(m.Id) && !Year().IsMatch(m.Description ?? "")).Select(m => m.Id)], limited);
            return [.. found.Select(m => ItemOf(
                m.Id, m.Label!, works.Contains(m.Id) ? "film or show" : "topic", years.GetValueOrDefault(m.Id) ?? m.Description))];
        }, ct);
    }

    /// <summary>
    /// The year and kind of some works, such as "1982 film", for those whose description doesn't tell them from others of
    /// their name. Without them, when Wikidata doesn't say in time, a search still gives what it found.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, string>> YearAndKindAsync(IReadOnlyList<string> ids, CancellationToken ct)
    {
        if (ids.Count == 0)
        {
            return new Dictionary<string, string>();
        }

        try
        {
            var items = await wikidata.ItemsAsync(ids, ct);
            var names = await wikidata.NamesAsync([.. items.Values.SelectMany(i => i.Of(FilmFacts.InstanceOf).Take(1)).Where(WikidataClient.IsId).Distinct()], ct);
            return items.Values.Where(i => FirstYearOf(i) is not null).ToDictionary(i => i.Id, i => $"{FirstYearOf(i)} {KindOf(i, names)}");
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException)
        {
            log.LogWarning("Searched films and TV without some years ({Failure}): {Reason}", FailureOf(e), e.Message);
            return new Dictionary<string, string>();
        }
    }

    /// <summary>None: there is too much to list, so items are found by search.</summary>
    public Task<IReadOnlyList<SourceItem>> ChildrenAsync(string? parentKey, CancellationToken ct) => Task.FromResult<IReadOnlyList<SourceItem>>([]);

    /// <summary>
    /// One item, under the name a journey started from it gets: its English Wikipedia article's title, such as "Dune (1984
    /// film)", which tells it from its namesakes wherever only a Concept's name is seen, as by the model and by Wikipedia.
    /// </summary>
    public async Task<SourceItem?> ItemAsync(string key, CancellationToken ct)
    {
        if (IdOf(key) is not { } id)
        {
            return null;
        }

        return await InTimeAsync("read an item", async limited =>
        {
            if ((await wikidata.ItemsAsync([id], limited)).GetValueOrDefault(id) is not { } item || (item.Article ?? item.Name) is not { } name)
            {
                return null;
            }

            string kind = KindOf(item, new Dictionary<string, string>());
            if (item.Article is null)
            {
                // Only a name that needs telling apart waits for what the item is called.
                var names = await wikidata.NamesAsync(
                    [.. item.Of(FilmFacts.InstanceOf).Take(1).Concat(item.Of(FilmFacts.Occupation).Take(1)).Where(WikidataClient.IsId)], limited);
                kind = KindOf(item, names);
                string apart = $"{name} ({(IsWork(item) && FirstYearOf(item) is { } year ? $"{year} " : "")}{Named(item, FilmFacts.Occupation, names, 1).FirstOrDefault() ?? kind})";
                name = apart.Length <= MapLimits.StartName ? apart : name;
            }

            return ItemOf(id, name, kind, item.Description);
        }, ct);
    }

    /// <summary>
    /// The items near one, by the name given: only when just one of them has that name, as "Dune" may be a film's book and a
    /// film by the same director, and a topic tied to the wrong one would be written from it. Each is given under its
    /// article's title, as <see cref="ItemAsync"/> gives it, where that can be read soon. Without an item to be near, none, as
    /// every name would take a search.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, SourceItem>> MatchAsync(string? scopeKey, IEnumerable<string> names, CancellationToken ct)
    {
        var matched = new Dictionary<string, SourceItem>();
        if (IdOf(scopeKey) is null)
        {
            return matched;
        }

        var near = await NeighboursAsync(scopeKey!, ct);
        foreach (string name in names.Distinct())
        {
            if (near.Where(n => SameName(n.Name, name)).ToList() is [var only])
            {
                matched[name] = only;
            }
        }

        var titles = await TitlesAsync([.. matched.Values.Select(i => IdOf(i.Key)!).Distinct()], ct);
        return matched.ToDictionary(m => m.Key, m => titles.GetValueOrDefault(m.Value.Key) is { } title ? m.Value with { Name = title } : m.Value);
    }

    /// <summary>The titles of some items' articles, by the item's key. None when Wikidata doesn't say soon: a tie does without.</summary>
    private async Task<IReadOnlyDictionary<string, string>> TitlesAsync(IReadOnlyList<string> ids, CancellationToken ct)
    {
        using var limited = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limited.CancelAfter((deadline ?? Deadline) / 2);
        try
        {
            return (await wikidata.ItemsAsync(ids, limited.Token)).Values.Where(i => i.Article is not null).ToDictionary(i => KeyOf(i.Id), i => i.Article!);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            log.LogWarning("Tied topics to films and TV without their titles ({Failure}): {Reason}", FailureOf(e), e.Message);
            return new Dictionary<string, string>();
        }
    }

    /// <summary>
    /// For a film or show, who made it and is in it, its genres, movements and series, what it is based on, and other works by
    /// its first director or creator. For anything else, the films and shows tied to it. Each says what part it has.
    /// </summary>
    public async Task<IReadOnlyList<SourceItem>> NeighboursAsync(string key, CancellationToken ct)
    {
        if (IdOf(key) is not { } id)
        {
            return [];
        }

        if (nearby.TryGetValue(id, out Near? known) && known is not null && clock.GetUtcNow() < known.Until)
        {
            return known.Items;
        }

        var (near, whole) = await InTimeAsync("find what is near an item", async Task<(IReadOnlyList<SourceItem> Items, bool Whole)> (limited) =>
            (await wikidata.ItemsAsync([id], limited)).GetValueOrDefault(id) switch
            {
                null => ([], true),
                var item when IsWork(item) => await NearWorkAsync(item, limited, ct),
                _ => (WorksOf(await wikidata.TiesAsync([id], limited), id, MaxNear, "film or show they made", "film or show tied to it"), true),
            }, ct);
        nearby.Set(
            id, new Near(near, clock.GetUtcNow() + (whole ? KeepNear : KeepPartly)),
            new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = KeepNear, Size = 1 });
        return near;
    }

    /// <returns>Whether that is all, or the other works by its maker couldn't be found.</returns>
    private async Task<(IReadOnlyList<SourceItem> Items, bool Whole)> NearWorkAsync(WikidataItem work, CancellationToken limited, CancellationToken left)
    {
        // The closest first, as only so many are given, and a name's first part in the work is the one said.
        (string Property, string Part, int Most)[] parts =
        [
            (FilmFacts.Director, "director", 3), (FilmFacts.Creator, "creator", 3), (FilmFacts.BasedOn, "what it is based on", 2),
            (FilmFacts.Series, "series", 2), (FilmFacts.Movement, "movement", 2), (FilmFacts.Writer, "writer", 3),
            (FilmFacts.Genre, "genre", 4), (FilmFacts.Cast, "cast", 6),
        ];
        var named = parts.SelectMany(p => work.Of(p.Property).Where(WikidataClient.IsId).Take(p.Most).Select(id => (Id: id, p.Part)))
            .Where(p => p.Id != work.Id).DistinctBy(p => p.Id).ToList();
        string[] makers = IsShow(work) ? [FilmFacts.Creator, FilmFacts.Director] : [FilmFacts.Director, FilmFacts.Creator];
        string? maker = makers.SelectMany(work.Of).FirstOrDefault(WikidataClient.IsId);

        var naming = wikidata.NamesAsync([.. named.Select(p => p.Id)], limited);
        IReadOnlyList<SourceItem> others = [];
        bool whole = true;
        // As for the text, the query service may only have part of the time, so that the names are still given when it hangs.
        using var tying = CancellationTokenSource.CreateLinkedTokenSource(limited);
        tying.CancelAfter((deadline ?? Deadline) * TiesShare);
        try
        {
            others = maker is null ? []
                : WorksOf([.. (await wikidata.TiesAsync([maker], tying.Token)).Where(t => t.Kind == WikidataTieKind.MadeBy && t.Work != work.Id)],
                    maker, MaxOtherWorks, "film or show by the same maker", "");
        }
        catch (Exception e) when (!left.IsCancellationRequested)
        {
            whole = false;
            log.LogWarning("Found what is near a film without others by its maker ({Failure}): {Reason}", FailureOf(e), e.Message);
        }

        var names = await naming;
        return ([.. named.Where(p => names.ContainsKey(p.Id)).Take(MaxNear - others.Count)
            .Select(p => ItemOf(p.Id, names[p.Id], p.Part, null)).Concat(others).DistinctBy(i => i.Key)], whole);
    }

    /// <summary>The works tied to an item, what it made first and then the best known.</summary>
    private static List<SourceItem> WorksOf(IReadOnlyList<WikidataTie> ties, string id, int most, string made, string tied) =>
        [.. ties.Where(t => t.Topic == id && t.Work != id && t.Name is not null)
            .OrderByDescending(t => t.Kind).ThenByDescending(t => t.Links).Take(most)
            .Select(t => ItemOf(t.Work, t.Name!, t.Kind == WikidataTieKind.MadeBy ? made : tied, null))];

    private static SourceItem ItemOf(string id, string name, string kind, string? detail) =>
        new(KeyOf(id), name, kind, detail, HasChildren: false, $"https://{WikidataClient.Host}/wiki/{id}", null, null);

    /// <summary>What Wikidata gives within the Source's own deadline. Every failure, being slow among them, is an <see cref="HttpRequestException"/>.</summary>
    private async Task<T> InTimeAsync<T>(string what, Func<CancellationToken, Task<T>> read, CancellationToken ct)
    {
        using var limited = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limited.CancelAfter(deadline ?? Deadline);
        try
        {
            return await read(limited.Token);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            log.LogWarning("Films and TV couldn't {What} ({Failure}): {Reason}", what, FailureOf(e), e.Message);
            if (e is HttpRequestException)
            {
                throw;
            }

            throw new HttpRequestException("Wikidata didn't answer, or not in time.", e);
        }
    }

    // What a Passage says.

    private static bool IsWork(WikidataItem item) =>
        ImdbOf(item) is not null && !item.Of(FilmFacts.InstanceOf).Contains(FilmFacts.VideoGame);

    /// <summary>The item's IMDb title id. A person's starts with nm instead.</summary>
    private static string? ImdbOf(WikidataItem item) => item.Of(FilmFacts.Imdb).FirstOrDefault(TvmazeClient.IsImdbTitle);

    private static bool IsShow(WikidataItem item) =>
        item.Of(FilmFacts.InstanceOf).Any(FilmFacts.ShowKinds.Contains) || item.Of(FilmFacts.Seasons).Count > 0;

    /// <summary>The items whose names the Passages use, the ones that matter most first.</summary>
    private static IEnumerable<string> NamesNeeded(WikidataItem? topic, IReadOnlyList<WikidataItem> works)
    {
        // Every kind and director first, since headings and bylines need them, then the rest work by work.
        (string Property, int Most)[] first = [(FilmFacts.InstanceOf, 1), (FilmFacts.Director, 3), (FilmFacts.Creator, 3)];
        (string Property, int Most)[] rest =
        [
            (FilmFacts.Writer, 3), (FilmFacts.Cast, 8), (FilmFacts.Genre, 5), (FilmFacts.Movement, 2), (FilmFacts.Series, 2),
            (FilmFacts.BasedOn, 2), (FilmFacts.Composer, 2), (FilmFacts.Network, 2), (FilmFacts.Country, 3), (FilmFacts.Award, 6),
        ];
        var ids = new List<string>();
        if (topic is not null)
        {
            ids.AddRange(topic.Of(FilmFacts.InstanceOf).Take(1));
            ids.AddRange(topic.Of(FilmFacts.Occupation).Take(5));
            ids.AddRange(topic.Of(FilmFacts.Movement).Take(3));
            ids.AddRange(topic.Of(FilmFacts.Award).Take(6));
        }

        ids.AddRange(works.SelectMany(w => first.SelectMany(p => w.Of(p.Property).Take(p.Most))));
        // Property by property, so that when there are too many, every work loses its awards before any loses its cast.
        ids.AddRange(rest.SelectMany(p => works.SelectMany(w => w.Of(p.Property).Take(p.Most))));
        return ids.Where(WikidataClient.IsId).Distinct();
    }

    /// <param name="topic">
    /// The item the work was found through, such as its genre. Whatever ties them is always named, and first, so that the
    /// work's own Passage, which links to where it is stated, bears it out.
    /// </param>
    private static Passage WorkPassage(WikidataItem work, string? topic, IReadOnlyDictionary<string, string> names)
    {
        bool show = IsShow(work);
        string kind = Named(work, FilmFacts.InstanceOf, names, 1).FirstOrDefault() is { } k ? Capitalized(k) : show ? "TV series" : "Film or show";
        string? years = YearsOf(work);
        var directors = Of(FilmFacts.Director, 3);
        var creators = Of(FilmFacts.Creator, 3);
        // A long show has dozens of directors and writers, in no order that says anything.
        bool created = show && creators.Count > 0;
        var text = new StringBuilder();
        RecordLines.Add(text, "Kind", kind);
        RecordLines.Add(text, show ? "Years" : "Year", years);
        RecordLines.Add(text, "Created by", creators);
        RecordLines.Add(text, "Directed by", created ? IfTopic(FilmFacts.Director) : directors);
        RecordLines.Add(text, "Written by", created ? IfTopic(FilmFacts.Writer) : Of(FilmFacts.Writer, 3));
        RecordLines.Add(text, "Starring", Of(FilmFacts.Cast, 8), 8);
        RecordLines.Add(text, "Genres", Of(FilmFacts.Genre, 5));
        RecordLines.Add(text, "Movement", Of(FilmFacts.Movement, 2));
        RecordLines.Add(text, "Music by", Of(FilmFacts.Composer, 2));
        RecordLines.Add(text, "Photographed by", IfTopic(FilmFacts.Photographer));
        RecordLines.Add(text, "Edited by", IfTopic(FilmFacts.Editor));
        RecordLines.Add(text, "Produced by", IfTopic(FilmFacts.Producer));
        RecordLines.Add(text, "Production company", IfTopic(FilmFacts.Company));
        RecordLines.Add(text, "Country", Of(FilmFacts.Country, 3));
        RecordLines.Add(text, "Network", Of(FilmFacts.Network, 2));
        RecordLines.Add(text, "Seasons", work.Of(FilmFacts.Seasons).FirstOrDefault());
        RecordLines.Add(text, "Episodes", work.Of(FilmFacts.Episodes).FirstOrDefault());
        RecordLines.Add(text, "Based on", Of(FilmFacts.BasedOn, 2));
        RecordLines.Add(text, "Part of", Of(FilmFacts.Series, 2));
        RecordLines.Add(text, "Franchise", IfTopic(FilmFacts.Franchise));
        RecordLines.Add(text, "Awards", Of(FilmFacts.Award, 6));
        RecordLines.Add(text, "Description", work.Description);
        RecordLines.Add(text, "Wikipedia article", work.Article);
        string?[] byline = [years, (show ? creators : directors).FirstOrDefault()];
        return ItemPassage(work, kind, string.Join(", ", byline.OfType<string>()), text);

        List<string> Of(string property, int most) => Named(work, property, names, most, topic);
        List<string> IfTopic(string property) => topic is not null && work.Of(property).Contains(topic) ? Of(property, 1) : [];
    }

    /// <summary>What a genre, movement, award, person or company is. The films and shows tied to it have Passages of their own.</summary>
    private static Passage TopicPassage(WikidataItem topic, IReadOnlyDictionary<string, string> names)
    {
        bool person = topic.Of(FilmFacts.InstanceOf).Contains(FilmFacts.Human);
        string kind = person ? "Person" : Named(topic, FilmFacts.InstanceOf, names, 1).FirstOrDefault() is { } k ? Capitalized(k) : "Topic";
        var occupations = Named(topic, FilmFacts.Occupation, names, 5);
        var text = new StringBuilder();
        RecordLines.Add(text, "Kind", kind);
        RecordLines.Add(text, "Occupations", occupations);
        RecordLines.Add(text, "Movement", Named(topic, FilmFacts.Movement, names, 3));
        RecordLines.Add(text, "Awards", person ? Named(topic, FilmFacts.Award, names, 6) : []);
        RecordLines.Add(text, "Description", topic.Description);
        RecordLines.Add(text, "Wikipedia article", topic.Article);
        return ItemPassage(topic, kind, string.Join(", ", occupations.Take(2)), text);
    }

    private static Passage ItemPassage(WikidataItem item, string kind, string byline, StringBuilder text) =>
        new(0, item.Name ?? item.Id, kind, Cut(text), item.Revision.ToString(CultureInfo.InvariantCulture), item.ReadAt)
        {
            SourceId = Id,
            ItemKey = KeyOf(item.Id),
            Byline = byline.Length == 0 ? null : byline,
            Presentation = Presentation.Record,
        };

    private static Passage ShowPassage(TvmazeShow show)
    {
        var text = new StringBuilder();
        string? years = Years(show.From, show.To, ongoing: show.Status != "Ended");
        RecordLines.Add(text, "Kind", "TV show");
        RecordLines.Add(text, "Years", years);
        RecordLines.Add(text, "Status", show.Status);
        RecordLines.Add(text, "Network", show.Network);
        RecordLines.Add(text, "Seasons", show.Seasons?.ToString(CultureInfo.InvariantCulture));
        RecordLines.Add(text, "Episodes", show.Episodes?.ToString(CultureInfo.InvariantCulture));
        RecordLines.Add(text, "Genres", show.Genres);
        RecordLines.Add(text, "Starring", show.Cast);
        RecordLines.Add(text, "Summary", show.Summary);
        string byline = string.Join(", ", new[] { show.Network, years }.OfType<string>());
        return new(0, show.Name, "TV show", Cut(text), null, show.ReadAt)
        {
            SourceId = Id,
            ItemKey = $"{TvmazePrefix}{show.Id.ToString(CultureInfo.InvariantCulture)}",
            Byline = byline.Length == 0 ? null : byline,
            Presentation = Presentation.Record,
        };
    }

    private static string Cut(StringBuilder text)
    {
        string body = text.ToString().TrimEnd();
        return body.Length <= MaxPassageCharacters ? body : body[..MaxPassageCharacters];
    }

    /// <param name="first">An id to name first when it is among them.</param>
    private static List<string> Named(
        WikidataItem item, string property, IReadOnlyDictionary<string, string> names, int most, string? first = null) =>
        [.. item.Of(property).OrderByDescending(id => id == first).Select(id => names.GetValueOrDefault(id)).OfType<string>().Take(most)];

    /// <summary>The year a film came out, or the years a show ran.</summary>
    private static string? YearsOf(WikidataItem work)
    {
        // A film has a date for each country it came out in.
        int? released = work.Of(FilmFacts.Released).Select(YearIn).Min();
        return IsShow(work) ? Years(work.Of(FilmFacts.Began).Select(YearIn).Min() ?? released, work.Of(FilmFacts.Ended).Select(YearIn).Max(), ongoing: false)
            : released?.ToString(CultureInfo.InvariantCulture);

        static int? YearIn(string year) => int.TryParse(year, NumberStyles.None, CultureInfo.InvariantCulture, out int y) ? y : null;
    }

    /// <summary>The year a film came out or a show began.</summary>
    private static string? FirstYearOf(WikidataItem work) =>
        (IsShow(work) ? work.Of(FilmFacts.Began).Order(StringComparer.Ordinal).FirstOrDefault() : null)
            ?? work.Of(FilmFacts.Released).Order(StringComparer.Ordinal).FirstOrDefault();

    /// <summary>What an item is, in a word or two, as Wikidata calls it, such as "film", "television series" or "film genre".</summary>
    private static string KindOf(WikidataItem item, IReadOnlyDictionary<string, string> names) =>
        item.Of(FilmFacts.InstanceOf).Contains(FilmFacts.Human) ? "person"
            : Named(item, FilmFacts.InstanceOf, names, 1).FirstOrDefault()
                ?? (IsShow(item) ? "television series" : IsWork(item) ? "film or show" : "topic");

    private static string? Years(int? from, int? to, bool ongoing) =>
        (from, to) switch
        {
            (null, null) => null,
            ({ } f, { } t) when f == t => $"{f}",
            ({ } f, { } t) => $"{f} to {t}",
            ({ } f, null) => ongoing ? $"since {f}" : $"from {f}",
            (null, { } t) => $"until {t}",
        };

    private static string Capitalized(string words) => char.ToUpperInvariant(words[0]) + words[1..];

    // Names.

    /// <summary>A Concept's name, and the words in brackets after it that tell it from its namesakes, as in "Solaris (1972 film)".</summary>
    private static (string Name, IReadOnlySet<string> About) Split(string concept) =>
        Bracketed().Match(concept.Trim()) is { Success: true } m ? (m.Groups[1].Value.Trim(), WordsOf(m.Groups[2].Value)) : (concept.Trim(), []);

    /// <summary>Whether two names are the same, whatever their capitals, accents, marks and a leading "the", "a" or "an".</summary>
    public static bool SameName(string one, string other) => Folded(one) is { Length: > 0 } folded && folded == Folded(other);

    private static string Folded(string name)
    {
        string plain = new([.. name.Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)]);
        var words = NotInWord().Split(plain.ToLowerInvariant().Replace("&", " and ").Replace("'", "").Replace("\u2019", ""))
            .Where(w => w.Length > 0).ToList();
        if (words.Count > 1 && words[0] is "the" or "a" or "an")
        {
            words.RemoveAt(0);
        }

        return string.Join(' ', words);
    }

    /// <summary>Whether what the reader asks names a film or show.</summary>
    private static bool Mentions(string asked, string name) =>
        Folded(name) is { Length: >= 4 } folded && $" {Folded(asked)} ".Contains($" {folded} ", StringComparison.Ordinal);

    private static HashSet<string> WordsOf(string? text) =>
        [.. NotInWord().Split((text ?? "").ToLowerInvariant()).Where(w => w.Length > 0)];

    [GeneratedRegex(@"\A(?:wikidata:Q[1-9][0-9]{0,11}|tvmaze:show/[1-9][0-9]{0,8})\z")]
    private static partial Regex PassageKeyShape();

    [GeneratedRegex(@"\A[1-9][0-9]{0,18}\z")]
    private static partial Regex RevisionShape();

    [GeneratedRegex(@"\b(?:18|19|20)[0-9]{2}\b")]
    private static partial Regex Year();

    [GeneratedRegex(@"\A([^()]+)\(([^()]+)\)\z")]
    private static partial Regex Bracketed();

    [GeneratedRegex(@"[^\p{L}\p{N}]+")]
    private static partial Regex NotInWord();
}
