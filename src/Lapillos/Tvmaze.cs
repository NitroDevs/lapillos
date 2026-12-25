using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

using Microsoft.Extensions.Caching.Memory;

namespace Lapillos;

/// <summary>A show on TVmaze, with what Lapillos reads of it.</summary>
/// <param name="Network">The network or web channel it is on.</param>
/// <param name="From">The year it premiered.</param>
/// <param name="To">The year it ended, if it has.</param>
/// <param name="Status">TVmaze's own word, such as <c>Running</c> or <c>Ended</c>.</param>
/// <param name="Episodes">How many there are in all, when every season says.</param>
/// <param name="Summary">What it is about, as text.</param>
public record TvmazeShow(
    long Id, string Name, string? Network, int? From, int? To, string? Status, int? Seasons, int? Episodes, IReadOnlyList<string> Genres,
    IReadOnlyList<string> Cast, string? Summary, DateTime ReadAt);

/// <summary>The seam to TVmaze. Every method throws <see cref="HttpRequestException"/> for its failures, and the caller decides.</summary>
public interface ITvmaze
{
    /// <summary>The show with an IMDb title id, such as <c>tt0944947</c>, or nothing when TVmaze has none.</summary>
    public Task<TvmazeShow?> ByImdbAsync(string imdb, CancellationToken ct);

    /// <summary>The one show TVmaze thinks best matches a name, which may be quite another, or nothing.</summary>
    public Task<TvmazeShow?> ByNameAsync(string name, CancellationToken ct);
}

/// <summary>
/// Reads TVmaze's public api, which needs no key and lets one address ask at least 20 times in 10 seconds: Lapillos asks at
/// most 15 times, two at once. Its data is under CC BY-SA, credited by a link to each show's page. Its pictures are never
/// read, as they aren't free to reuse. What was read is remembered for an hour, as long as TVmaze keeps an answer itself.
/// </summary>
public sealed partial class TvmazeClient : ITvmaze, IDisposable
{
    public const string Host = "api.tvmaze.com";
    public const int MaxAnswer = 4 * 1024 * 1024;
    private const string With = "embed[]=cast&embed[]=seasons";
    private const int MaxName = 200;
    private const int MaxSummary = 1_200;
    private const int MaxListed = 12;

    private static readonly OpenDataLimits Limits = new("TVmaze", new($"https://{Host}/"), 2, 15, TimeSpan.FromSeconds(10), MaxAnswer);
    private static readonly TimeSpan Keep = TimeSpan.FromHours(1);

    private readonly OpenDataHttp http;
    private readonly MemoryCache remembered = new(new MemoryCacheOptions { SizeLimit = 1_000 });
    private readonly TimeProvider time;

    /// <summary>A show, or that there is none, so that both are remembered.</summary>
    private sealed record Answer(TvmazeShow? Show);

    public TvmazeClient(string contact, HttpMessageHandler? handler = null, TimeProvider? time = null)
    {
        this.time = time ?? TimeProvider.System;
        http = new(Limits, contact, handler, time);
    }

    /// <summary>Whether text is an IMDb title id.</summary>
    public static bool IsImdbTitle(string? text) => text is not null && ImdbShape().IsMatch(text);

    public async Task<TvmazeShow?> ByImdbAsync(string imdb, CancellationToken ct)
    {
        if (!IsImdbTitle(imdb))
        {
            throw new ArgumentException("An IMDb title id is tt and digits.", nameof(imdb));
        }

        return await RememberAsync($"imdb {imdb}", async () =>
        {
            // The lookup answers with a redirect to the show. Only its number is taken from that.
            var found = await http.RedirectAsync($"lookup/shows?imdb={imdb}", ct);
            if (found is null)
            {
                return null;
            }

            string id = found.Host == Host && ShowPath().Match(found.AbsolutePath) is { Success: true } show
                ? show.Groups[1].Value
                : throw new HttpRequestException("TVmaze's lookup led somewhere other than a show.");
            using var answer = await http.JsonAsync($"shows/{id}?{With}", ct);
            return Read(answer);
        });
    }

    public async Task<TvmazeShow?> ByNameAsync(string name, CancellationToken ct)
    {
        string words = name.Trim();
        if (words.Length is 0 or > MaxName)
        {
            return null;
        }

        return await RememberAsync($"name {words.ToLowerInvariant()}", async () =>
        {
            using var answer = await http.JsonAsync($"singlesearch/shows?q={Uri.EscapeDataString(words)}&{With}", ct);
            return Read(answer);
        });
    }

    public void Dispose()
    {
        http.Dispose();
        remembered.Dispose();
    }

    private async Task<TvmazeShow?> RememberAsync(string key, Func<Task<TvmazeShow?>> read)
    {
        if (remembered.TryGetValue(key, out Answer? known) && known is not null)
        {
            return known.Show;
        }

        var show = await read();
        remembered.Set(key, new Answer(show), new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = Keep, Size = 1 });
        return show;
    }

    private TvmazeShow? Read(JsonDocument? answer)
    {
        var show = answer?.RootElement;
        if (show.Get("id").Number() is not ({ } id and > 0) || Line(show.Get("name").Text()) is not { } name)
        {
            return null;
        }

        var seasons = show.Get("_embedded").Get("seasons").Items().Select(s => s.Get("episodeOrder").Number()).ToList();
        return new(
            id, name, Line(show.Get("network").Get("name").Text() ?? show.Get("webChannel").Get("name").Text()),
            YearOf(show.Get("premiered").Text()), YearOf(show.Get("ended").Text()), Line(show.Get("status").Text()),
            seasons.Count > 0 ? seasons.Count : null,
            seasons.Count > 0 && seasons.All(s => s is > 0 and < 10_000) ? (int)seasons.Sum(s => s!.Value) : null,
            Lines(show.Get("genres").Items().Select(g => g.Text())),
            Lines(show.Get("_embedded").Get("cast").Items().Select(c => c.Get("person").Get("name").Text())),
            Plain(show.Get("summary").Text()), time.GetUtcNow().UtcDateTime);
    }

    private static List<string> Lines(IEnumerable<string?> words) => [.. words.Select(Line).OfType<string>().Distinct().Take(MaxListed)];

    private static string? Line(string? words) => KenticoDocsSource.Line(words, MaxName);

    private static int? YearOf(string? date) =>
        date is { Length: >= 4 } && int.TryParse(date[..4], NumberStyles.None, CultureInfo.InvariantCulture, out int year) && year is > 1900 and < 3000 ? year : null;

    /// <summary>A summary's words as one line, without its HTML, cut at the end of a sentence where there is one.</summary>
    internal static string? Plain(string? html)
    {
        if (html is null)
        {
            return null;
        }

        string text = WebUtility.HtmlDecode(Tag().Replace(html, " "));
        string line = SpaceBeforeMark().Replace(string.Join(' ', new string([.. text.Select(c => char.IsControl(c) ? ' ' : c)])
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), "$1");
        return line.Length == 0 ? null : WikipediaClient.Shorten(line, MaxSummary);
    }

    [GeneratedRegex(@"\Att[0-9]{7,10}\z")]
    private static partial Regex ImdbShape();

    [GeneratedRegex(@"\A/shows/([1-9][0-9]{0,8})\z")]
    private static partial Regex ShowPath();

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tag();

    [GeneratedRegex(@" ([,.;:!?)])")]
    private static partial Regex SpaceBeforeMark();
}

/// <summary>One made-up show, Harbor Lights, for <see cref="ScriptedWikidata"/>'s, answered without going online.</summary>
public sealed class ScriptedTvmaze : ITvmaze
{
    public const string HarborLights = "tt9000003";

    private static readonly TvmazeShow Show = new(
        900_000_001, "Harbor Lights", "Scripted Network", 2011, 2014, "Ended", 3, 30, ["Drama", "Crime"], ["Tomas Reyes"],
        "A scripted summary: a harbor pilot finds that the lights have been moved.", DateTime.UnixEpoch);

    public Task<TvmazeShow?> ByImdbAsync(string imdb, CancellationToken ct) =>
        Task.FromResult(imdb == HarborLights ? Show with { ReadAt = DateTime.UtcNow } : null);

    public Task<TvmazeShow?> ByNameAsync(string name, CancellationToken ct) => Task.FromResult<TvmazeShow?>(null);
}
