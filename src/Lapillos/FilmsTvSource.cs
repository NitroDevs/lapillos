using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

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
/// </summary>
public sealed partial class FilmsTvSource(
    IWikidata wikidata, ITvmaze? tvmaze, ILogger<FilmsTvSource> log, TimeSpan? deadline = null) : ISource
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
    /// How long the whole search may take, just under <see cref="SourceManifest.Wait"/>, so that what was found by then is
    /// given rather than lost.
    /// </summary>
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(4.7);
    /// <summary>How much of that the query service may take, so that a film can still be read by name when it hangs.</summary>
    private const double TiesShare = 0.6;

    public static SourceManifest Manifest { get; } = new(
        Id, "Films and TV", "open data about films, TV shows and the people who make them, from Wikidata and TVmaze",
        [SourceRole.Complements], [Presentation.Record], [WikidataClient.Host, TvmazeHost], [],
        new(DataKind.Public, ToModel.Text, SourceHosting.Anywhere), "Data from Wikidata (CC0) and TVmaze (CC BY-SA 4.0).",
        TimeSpan.FromSeconds(5), Concurrency: 1)
    {
        Link = LinkOf,
        PromptLabel = p =>
            $"{(p.ItemKey?.StartsWith(TvmazePrefix, StringComparison.Ordinal) == true ? "TVmaze" : "Wikidata")}: {p.Heading} \"{p.Title}\"{(p.Byline is null ? "" : $", {p.Byline}")}",
        Licence = p => p.ItemKey?.StartsWith(TvmazePrefix, StringComparison.Ordinal) == true ? "CC BY-SA 4.0" : "CC0 1.0",
        CitingNote = "Passages from Wikidata and TVmaze are lists of facts: use the ones that help explain the Concept, and don't recite the rest. The films and shows after a genre, person or the like are the most widely known ones tied to it.",
    };

    private const string WikidataPrefix = "wikidata:";
    private const string TvmazePrefix = "tvmaze:show/";

    SourceManifest ISource.Manifest => Manifest;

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
            var found = await SearchAsync(look);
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

    private async Task<IReadOnlyList<Passage>> SearchAsync(Look look)
    {
        var (name, about) = Split(look.Query.Concept);
        // Wikidata looks for names that start with these words, so a leading article is left on: The Godfather needs it.
        var named = (await wikidata.SearchAsync(name, look.Limited))
            .Where(m => SameName(m.Name, name))
            // The words after a name, as in "Solaris (1972 film)", tell its namesakes apart.
            .OrderByDescending(m => about.Count(w => WordsOf(m.Description).Contains(w)))
            .ToList();
        var chosen = await ChooseAsync([.. named.Select(m => m.Id)], look);
        string[] ids = [.. chosen.Topic is { } t ? [t] : Array.Empty<string>(), .. chosen.Works];
        if (ids.Length == 0)
        {
            return await ShowNamedAsync(name, look);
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
            return await ShowNamedAsync(name, look);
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

        string asked = $"{look.Query.Question} {look.Query.Goal}";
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
                // What someone made comes before what they had some other part in, and what the reader asks about before both.
                var tied = ties.Where(t => t.Topic == id).OrderByDescending(t => t.Name is { } n && Mentions(asked, n)).ThenByDescending(t => t.Kind).ThenByDescending(t => t.Links);
                works.AddRange(tied.Take(MaxWorks).Select(t => t.Work).Where(w => !works.Contains(w)));
            }
        }

        return new(topic, [.. works.Distinct().Take(MaxPassages)], topicAt);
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
            ItemKey = $"{WikidataPrefix}{item.Id}",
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

    [GeneratedRegex(@"\A([^()]+)\(([^()]+)\)\z")]
    private static partial Regex Bracketed();

    [GeneratedRegex(@"[^\p{L}\p{N}]+")]
    private static partial Regex NotInWord();
}
