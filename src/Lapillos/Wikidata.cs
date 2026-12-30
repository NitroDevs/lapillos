using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

using Microsoft.Extensions.Caching.Memory;

namespace Lapillos;

/// <summary>An item Wikidata's search gave for a name.</summary>
/// <param name="Id">Such as <c>Q185867</c>.</param>
/// <param name="Name">The label or other name that matched.</param>
/// <param name="Label">Its own name in English, which another name may have led to. Empty when it has none.</param>
public record WikidataMatch(string Id, string Name, string? Description, string? Label = null);

/// <summary>How a film or show is tied to an item it was looked up by, the closest last.</summary>
public enum WikidataTieKind
{
    /// <summary>The item is its genre, movement or series, an award it won, or one of the people or companies behind it.</summary>
    Of,
    /// <summary>The item directed or created it.</summary>
    MadeBy,
    /// <summary>The item is itself the film or show.</summary>
    Itself,
}

/// <summary>A film or show tied to an item.</summary>
/// <param name="Name">Its name, when it has one in English.</param>
/// <param name="Links">How many Wikipedias and sister projects have a page on it, a fair stand-in for how well known it is.</param>
public record WikidataTie(string Topic, string Work, string? Name, int Links, WikidataTieKind Kind);

/// <summary>One item of Wikidata, with what Lapillos reads of it.</summary>
/// <param name="Revision">The revision that was read, so that a citation leads to exactly that.</param>
/// <param name="Article">Its article on English Wikipedia, if it has one.</param>
/// <param name="Values">
/// Its values by property, in Wikidata's order: items by id, dates as years, amounts as whole numbers, and text as it is.
/// </param>
public record WikidataItem(
    string Id, long Revision, string? Name, string? Description, string? Article, IReadOnlyDictionary<string, IReadOnlyList<string>> Values,
    DateTime ReadAt)
{
    public IReadOnlyList<string> Of(string property) => Values.GetValueOrDefault(property) ?? [];
}

/// <summary>The seam to Wikidata. Every method throws <see cref="HttpRequestException"/> for its failures, and the caller decides.</summary>
public interface IWikidata
{
    /// <summary>The items whose English name or other name starts with a name, best first.</summary>
    /// <param name="most">The most items to give, up to <see cref="WikidataClient.MaxAtATime"/>.</param>
    public Task<IReadOnlyList<WikidataMatch>> SearchAsync(string name, CancellationToken ct, int most = WikidataClient.Candidates);

    /// <summary>
    /// The films and shows that are, or are tied to, any of some items, best known first, each once for each item. Only
    /// what some Wikipedia has a page on.
    /// </summary>
    public Task<IReadOnlyList<WikidataTie>> TiesAsync(IReadOnlyList<string> ids, CancellationToken ct);

    /// <summary>Items by id. One Wikidata doesn't have is left out.</summary>
    public Task<IReadOnlyDictionary<string, WikidataItem>> ItemsAsync(IReadOnlyList<string> ids, CancellationToken ct);

    /// <summary>The English names of items, by id. One without a name is left out.</summary>
    public Task<IReadOnlyDictionary<string, string>> NamesAsync(IReadOnlyList<string> ids, CancellationToken ct);
}

/// <summary>
/// Reads Wikidata through its Action API and its query service, only at the two addresses here. Every address and query is
/// built from ids checked to be Wikidata's, and a name is only ever a search's words. Wikimedia lets an app that says who
/// it is make 200 requests a minute, with three under way at once at most, across all its sites, so Lapillos asks each of
/// the two for one thing at a time, beside Wikipedia's one, and shares one allowance for a minute with it. What was read
/// is remembered a while.
/// </summary>
public sealed partial class WikidataClient : IWikidata, IDisposable
{
    public const string Host = "www.wikidata.org";

    /// <summary>
    /// The query service as it is since November 2026. The one before it, query.wikidata.org, is switched off on
    /// 30 June 2027.
    /// </summary>
    public const string QueryHost = "query-next.wikidata.org";

    /// <summary>A well-known film's item is a few hundred thousand characters, most of them its references.</summary>
    public const int MaxAnswer = 8 * 1024 * 1024;

    /// <summary>The most items asked for in one request, as Wikidata allows.</summary>
    public const int MaxAtATime = 50;
    /// <summary>The items a search gives unless it is asked for more.</summary>
    public const int Candidates = 10;
    /// <summary>The most films and shows asked for that are tied to one item.</summary>
    private const int MaxTies = 50;
    /// <summary>
    /// How many of the items asked about may be a topic films are tied to, the first ones. Any may be a film itself. Each
    /// makes the query slower: with ten, the service ran out of time.
    /// </summary>
    private const int MaxTopics = 4;
    private const int MaxName = 200;
    private const int MaxDescription = 300;

    private static readonly OpenDataLimits ApiLimits = new("Wikidata", new($"https://{Host}/"), 1, 100, TimeSpan.FromMinutes(1), MaxAnswer);
    private static readonly OpenDataLimits QueryLimits =
        new("Wikidata's query service", new($"https://{QueryHost}/"), 1, 60, TimeSpan.FromMinutes(1), 1024 * 1024);
    private static readonly TimeSpan KeepNames = TimeSpan.FromDays(1);
    private static readonly TimeSpan KeepItems = TimeSpan.FromHours(1);

    /// <summary>
    /// What ties a film or show to an item, besides its director (P57) and creator (P170): writer, composer, movement, genre,
    /// cast, producer, award received, series it is part of, production company, cinematographer, original broadcaster,
    /// editor and franchise.
    /// </summary>
    private const string TiedBy =
        "wdt:P58|wdt:P86|wdt:P135|wdt:P136|wdt:P161|wdt:P162|wdt:P166|wdt:P179|wdt:P272|wdt:P344|wdt:P449|wdt:P1040|wdt:P8345";

    private readonly OpenDataHttp api;
    private readonly OpenDataHttp queries;
    private readonly MemoryCache remembered = new(new MemoryCacheOptions { SizeLimit = 10_000 });
    private readonly TimeProvider time;

    /// <param name="wikimedia">What Wikimedia's sites may be asked in all, shared with Wikipedia's client.</param>
    public WikidataClient(string contact, HttpMessageHandler? handler = null, TimeProvider? time = null, RequestWindow? wikimedia = null)
    {
        this.time = time ?? TimeProvider.System;
        api = new(ApiLimits, contact, handler, time, wikimedia);
        queries = new(QueryLimits, contact, handler, time);
    }

    /// <summary>Whether text is one of Wikidata's ids for an item.</summary>
    public static bool IsId(string? text) => text is not null && IdShape().IsMatch(text);

    public async Task<IReadOnlyList<WikidataMatch>> SearchAsync(string name, CancellationToken ct, int most = Candidates)
    {
        string words = name.Trim();
        if (words.Length is 0 or > MaxName)
        {
            return [];
        }

        return await RememberAsync($"search {most} {words.ToLowerInvariant()}", KeepItems, async () =>
        {
            using var answer = await AskAsync(
                $"action=wbsearchentities&search={Uri.EscapeDataString(words)}&language=en&uselang=en&type=item&props=&limit={most}", ct);
            return (IReadOnlyList<WikidataMatch>)[.. Root(answer).Get("search").Items()
                .Select(found => (
                    Id: found.Get("id").Text(), Name: Line(found.Get("match").Get("text").Text() ?? found.Get("label").Text(), MaxName),
                    Description: Line(found.Get("description").Text(), MaxDescription), Label: Line(found.Get("label").Text(), MaxName)))
                .Where(found => IsId(found.Id) && found.Name is not null)
                .Select(found => new WikidataMatch(found.Id!, found.Name!, found.Description, found.Label))];
        });
    }

    public async Task<IReadOnlyList<WikidataTie>> TiesAsync(IReadOnlyList<string> ids, CancellationToken ct)
    {
        RequireIds(ids);
        if (ids.Count == 0)
        {
            return [];
        }

        return await RememberAsync($"ties {string.Join(' ', ids)}", KeepItems, async () =>
        {
            // Sent as a body: in an address, the service refuses a query for four topics as too long. It then reads the time
            // limit from there too, and not from the address.
            using var query = new FormUrlEncodedContent([new("timeout", "3s"), new("query", TiesQuery(ids))]);
            using var answer = await queries.JsonAsync("sparql", ct, sent: query)
                ?? throw new HttpRequestException("Wikidata's query service wasn't found.", null, HttpStatusCode.NotFound);
            return (IReadOnlyList<WikidataTie>)[.. Root(answer).Get("results").Get("bindings").Items()
                .Select(row => (
                    Topic: IdIn(Value(row, "topic")), Work: IdIn(Value(row, "work")), Name: Value(row, "workLabel"),
                    Links: int.TryParse(Value(row, "links"), CultureInfo.InvariantCulture, out int links) ? links : 0,
                    Kind: int.TryParse(Value(row, "tie"), CultureInfo.InvariantCulture, out int tie) && Enum.IsDefined((WikidataTieKind)tie)
                        ? (WikidataTieKind)tie : WikidataTieKind.Of))
                .Where(row => row is { Topic: not null, Work: not null })
                .GroupBy(row => (row.Topic, row.Work))
                .Select(same => same.MaxBy(row => row.Kind))
                // Without a name, the service gives the id in its place.
                .Select(row => new WikidataTie(row.Topic!, row.Work!, IsId(row.Name) ? null : Line(row.Name, MaxName), row.Links, row.Kind))
                .OrderByDescending(row => row.Links)];
        });

        static string? Value(JsonElement? row, string name) => row.Get(name).Get("value").Text();
    }

    public async Task<IReadOnlyDictionary<string, WikidataItem>> ItemsAsync(IReadOnlyList<string> ids, CancellationToken ct) =>
        await FillAsync<WikidataItem>(ids, "item", KeepItems, async (missing, found) =>
        {
            using var answer = await AskAsync(
                $"action=wbgetentities&ids={string.Join("%7C", missing)}&props=info%7Clabels%7Cdescriptions%7Cclaims%7Csitelinks&languages=en%7Cmul&sitefilter=enwiki", ct);
            var now = time.GetUtcNow().UtcDateTime;
            foreach (var (id, entity) in Root(answer).Get("entities").Fields().Where(e => missing.Contains(e.Name)))
            {
                if (entity.Get("lastrevid").Number() is { } revision)
                {
                    found[id] = new WikidataItem(
                        id, revision, NameOf(entity), Line(entity.Get("descriptions").Get("en").Get("value").Text(), MaxDescription),
                        Line(entity.Get("sitelinks").Get("enwiki").Get("title").Text(), MaxName), ValuesOf(entity.Get("claims")), now);
                }
            }
        });

    public async Task<IReadOnlyDictionary<string, string>> NamesAsync(IReadOnlyList<string> ids, CancellationToken ct) =>
        await FillAsync<string>(ids, "name", KeepNames, async (missing, found) =>
        {
            using var answer = await AskAsync(
                $"action=wbgetentities&ids={string.Join("%7C", missing)}&props=labels&languages=en%7Cmul", ct);
            foreach (var (id, entity) in Root(answer).Get("entities").Fields().Where(e => missing.Contains(e.Name)))
            {
                if (NameOf(entity) is { } name)
                {
                    found[id] = name;
                }
            }
        });

    public void Dispose()
    {
        api.Dispose();
        queries.Dispose();
        remembered.Dispose();
    }

    /// <summary>
    /// The films and shows some items are, or are tied to: anything with an IMDb title and a page on some Wikipedia, but no
    /// video games. What an item is itself comes first, then what it directed or created, so that a few well-known
    /// namesakes or walk-on parts can't crowd those out.
    /// </summary>
    public static string TiesQuery(IReadOnlyList<string> ids)
    {
        const string IsWork = $$"""
            ?work wdt:P345 ?imdb ; wikibase:sitelinks ?links .
            FILTER(STRSTARTS(?imdb, "tt") && ?links > 0)
            FILTER NOT EXISTS { ?work wdt:P31 wd:{{FilmFacts.VideoGame}} }
            """;
        // Each item's best-known works are picked apart, so that one with thousands leaves its namesakes theirs. What a work
        // must be stands beside each way it is found, which the service answers sooner than when it is said once for both.
        var tied = ids.Take(MaxTopics).Select(id => $$"""
            UNION
            { SELECT DISTINCT ?topic ?work ?tie ?links WHERE {
            { ?work {{TiedBy}} wd:{{id}} . {{IsWork}} BIND({{(int)WikidataTieKind.Of}} AS ?tie) }
            UNION { ?work wdt:P57|wdt:P170 wd:{{id}} . {{IsWork}} BIND({{(int)WikidataTieKind.MadeBy}} AS ?tie) }
            BIND(wd:{{id}} AS ?topic)
            } ORDER BY DESC(?tie) DESC(?links) LIMIT {{MaxTies}} }
            """);
        return $$"""
            SELECT ?topic ?work ?workLabel ?tie ?links WHERE {
            { SELECT DISTINCT ?topic ?work ?tie ?links WHERE {
            VALUES ?work { {{string.Join(' ', ids.Select(id => $"wd:{id}"))}} }
            {{IsWork}}
            BIND(?work AS ?topic) BIND({{(int)WikidataTieKind.Itself}} AS ?tie)
            } }
            {{string.Join('\n', tied)}}
            SERVICE wikibase:label { bd:serviceParam wikibase:language "en,mul" . }
            }
            """;
    }

    private async Task<JsonDocument> AskAsync(string query, CancellationToken ct)
    {
        var answer = await api.JsonAsync($"w/api.php?{query}&format=json&formatversion=2", ct,
            answer => ((JsonElement?)answer).Get("error").Get("code").Text() is "ratelimited" or "maxlag")
            ?? throw new HttpRequestException("Wikidata's API wasn't found.", null, HttpStatusCode.NotFound);
        // The Action API reports its errors in an answer that says 200.
        if (Root(answer).Get("error") is { } error)
        {
            string? code = Line(((JsonElement?)error).Get("code").Text(), 100);
            answer.Dispose();
            throw new HttpRequestException($"Wikidata answered with the error {code}.");
        }

        return answer;
    }

    /// <summary>What is remembered under a key, or else what is read now, which is then remembered. A failure never is.</summary>
    private async Task<T> RememberAsync<T>(string key, TimeSpan keep, Func<Task<T>> read)
    {
        if (remembered.TryGetValue(key, out T? known) && known is not null)
        {
            return known;
        }

        var found = await read();
        return Remember(key, found, keep);
    }

    private T Remember<T>(string key, T value, TimeSpan keep) =>
        remembered.Set(key, value, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = keep, Size = 1 });

    /// <summary>What is remembered of some ids, and the rest read, <see cref="MaxAtATime"/> in a request.</summary>
    private async Task<IReadOnlyDictionary<string, T>> FillAsync<T>(
        IReadOnlyList<string> ids, string kind, TimeSpan keep, Func<IReadOnlyList<string>, Dictionary<string, T>, Task> read)
    {
        RequireIds(ids);
        var known = new Dictionary<string, T>();
        var missing = new List<string>();
        foreach (string id in ids.Distinct())
        {
            if (remembered.TryGetValue($"{kind} {id}", out T? value) && value is not null)
            {
                known[id] = value;
            }
            else
            {
                missing.Add(id);
            }
        }

        foreach (string[] some in missing.Chunk(MaxAtATime))
        {
            var found = new Dictionary<string, T>();
            await read(some, found);
            foreach (var (id, value) in found)
            {
                known[id] = Remember($"{kind} {id}", value, keep);
            }
        }

        return known;
    }

    private static JsonElement? Root(JsonDocument? answer) => answer?.RootElement;

    /// <summary>An item's English name, or the one it has in every language, as many people and films do.</summary>
    private static string? NameOf(JsonElement? entity) =>
        Line(entity.Get("labels").Get("en").Get("value").Text() ?? entity.Get("labels").Get("mul").Get("value").Text(), MaxName);

    private static Dictionary<string, IReadOnlyList<string>> ValuesOf(JsonElement? claims)
    {
        var values = new Dictionary<string, IReadOnlyList<string>>();
        foreach (string property in FilmFacts.Properties)
        {
            var statements = claims.Get(property).Items().ToList();
            // As Wikidata's own queries do: the preferred values where there are any, and never the deprecated ones.
            string rank = statements.Any(s => s.Get("rank").Text() == "preferred") ? "preferred" : "normal";
            // All of them, which the size of an answer bounds: a show's cast may run to hundreds, and any one may be the topic.
            var read = statements.Where(s => s.Get("rank").Text() == rank).Select(s => ValueOf(s.Get("mainsnak").Get("datavalue")))
                .OfType<string>().Distinct().ToList();
            if (read.Count > 0)
            {
                values[property] = read;
            }
        }

        return values;
    }

    private static string? ValueOf(JsonElement? data)
    {
        var value = data.Get("value");
        return data.Get("type").Text() switch
        {
            "wikibase-entityid" => value.Get("id").Text() is { } id && IsId(id) ? id : null,
            // Such as +1974-06-20T00:00:00Z, with a precision of 9 for a year, and more for a month or day.
            "time" => value.Get("precision").Number() >= 9 && value.Get("time").Text() is { } date && YearShape().Match(date) is { Success: true } year
                ? year.Groups[1].Value : null,
            "quantity" => value.Get("amount").Text() is { } amount && AmountShape().Match(amount) is { Success: true } whole ? whole.Groups[1].Value : null,
            "string" => Line(value.Text(), MaxName),
            _ => null,
        };
    }

    private static string? IdIn(string? address) => address?[(address.LastIndexOf('/') + 1)..] is { } id && IsId(id) ? id : null;

    private static string? Line(string? words, int max) => KenticoDocsSource.Line(words, max);

    private static void RequireIds(IReadOnlyList<string> ids)
    {
        if (!ids.All(IsId))
        {
            throw new ArgumentException("Wikidata's ids are a Q and digits.", nameof(ids));
        }
    }

    [GeneratedRegex(@"\AQ[1-9][0-9]{0,11}\z")]
    private static partial Regex IdShape();

    [GeneratedRegex(@"\A\+0*([1-9][0-9]{3})-")]
    private static partial Regex YearShape();

    [GeneratedRegex(@"\A\+?([0-9]{1,6})\z")]
    private static partial Regex AmountShape();
}

/// <summary>
/// A few made-up films, shows and people, answered without going online: the genre Film noir, with two films and a show, one
/// of the films by the director Vera Lindqvist, and each of those by its own name. The show shares its name, Harbor Lights,
/// with a film by Tomas Reyes, who is in the first of them. Any other name finds nothing. Chosen with
/// <c>Sources:FilmsTv:Scripted</c> set to true. Their ids are ones Wikidata hasn't reached.
/// </summary>
public sealed class ScriptedWikidata : IWikidata
{
    private const string Noir = "Q900000000001";
    private const string Vera = "Q900000000002";
    private const string Rain = "Q900000000003";
    private const string Lantern = "Q900000000004";
    private const string Harbor = "Q900000000005";
    private const string Tomas = "Q900000000006";
    private const string FilmGenre = "Q900000000007";
    private const string Film = "Q900000000008";
    private const string Series = "Q5398426";
    private const string Directing = "Q900000000009";
    private const string HarborFilm = "Q900000000010";

    private static readonly Dictionary<string, string> Names = new()
    {
        [Noir] = "Film noir",
        [Vera] = "Vera Lindqvist",
        [Rain] = "Rain on Fourth Street",
        [Lantern] = "The Paper Lantern",
        [Harbor] = "Harbor Lights",
        [Tomas] = "Tomas Reyes",
        [FilmGenre] = "film genre",
        [Film] = "film",
        [Series] = "television series",
        [Directing] = "film director",
        [HarborFilm] = "Harbor Lights",
    };

    private static readonly IReadOnlyList<WikidataItem> All =
    [
        Item(Noir, "scripted genre of films about crime and doubt", null, (FilmFacts.InstanceOf, FilmGenre)),
        Item(Vera, "scripted film director", null, (FilmFacts.InstanceOf, FilmFacts.Human), (FilmFacts.Occupation, Directing)),
        Item(Rain, "1948 film by Vera Lindqvist", "Rain on Fourth Street", (FilmFacts.InstanceOf, Film), (FilmFacts.Imdb, "tt9000001"),
            (FilmFacts.Released, "1948"), (FilmFacts.Director, Vera), (FilmFacts.Cast, Tomas), (FilmFacts.Genre, Noir)),
        Item(Lantern, "1951 film", null, (FilmFacts.InstanceOf, Film), (FilmFacts.Imdb, "tt9000002"), (FilmFacts.Released, "1951"),
            (FilmFacts.Director, Tomas), (FilmFacts.Genre, Noir)),
        Item(Harbor, "television series", null, (FilmFacts.InstanceOf, Series), (FilmFacts.Imdb, ScriptedTvmaze.HarborLights),
            (FilmFacts.Began, "2011"), (FilmFacts.Ended, "2014"), (FilmFacts.Creator, Vera), (FilmFacts.Genre, Noir), (FilmFacts.Seasons, "3")),
        Item(Tomas, "scripted actor and film director", "Tomas Reyes", (FilmFacts.InstanceOf, FilmFacts.Human), (FilmFacts.Occupation, Directing)),
        Item(HarborFilm, "scripted film about a lighthouse", "Harbor Lights (1961 film)", (FilmFacts.InstanceOf, Film), (FilmFacts.Imdb, "tt9000004"),
            (FilmFacts.Released, "1961"), (FilmFacts.Director, Tomas)),
    ];

    public Task<IReadOnlyList<WikidataMatch>> SearchAsync(string name, CancellationToken ct, int most = WikidataClient.Candidates) =>
        Task.FromResult<IReadOnlyList<WikidataMatch>>([.. All
            .Where(i => i.Name!.StartsWith(name.Trim(), StringComparison.OrdinalIgnoreCase))
            .Take(most)
            .Select(i => new WikidataMatch(i.Id, i.Name!, i.Description, i.Name))]);

    public Task<IReadOnlyList<WikidataTie>> TiesAsync(IReadOnlyList<string> ids, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<WikidataTie>>([.. ids.SelectMany(id => All
            .Where(i => i.Of(FilmFacts.Imdb).Count > 0)
            .Select((work, n) => new WikidataTie(id, work.Id, work.Name, 30 - n,
                work.Id == id ? WikidataTieKind.Itself
                : work.Of(FilmFacts.Director).Concat(work.Of(FilmFacts.Creator)).Contains(id) ? WikidataTieKind.MadeBy : WikidataTieKind.Of))
            .Where(t => t.Kind != WikidataTieKind.Of || All.Single(i => i.Id == t.Work).Values.Values.Any(v => v.Contains(id))))]);

    public Task<IReadOnlyDictionary<string, WikidataItem>> ItemsAsync(IReadOnlyList<string> ids, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<string, WikidataItem>>(
            All.Where(i => ids.Contains(i.Id)).ToDictionary(i => i.Id, i => i with { ReadAt = DateTime.UtcNow }));

    public Task<IReadOnlyDictionary<string, string>> NamesAsync(IReadOnlyList<string> ids, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<string, string>>(Names.Where(n => ids.Contains(n.Key)).ToDictionary());

    private static WikidataItem Item(string id, string description, string? article, params (string Property, string Value)[] values) =>
        new(id, 1, Names[id], description, article,
            values.GroupBy(v => v.Property).ToDictionary(v => v.Key, IReadOnlyList<string> (v) => [.. v.Select(x => x.Value)]), DateTime.UnixEpoch);
}
