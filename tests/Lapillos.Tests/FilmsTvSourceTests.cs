using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lapillos.Tests;

/// <summary>
/// Films and TV as a Source, against Wikidata and TVmaze answered by hand in the shapes both gave on 25 December 2026, cut
/// down. Nothing here goes online.
/// </summary>
public class FilmsTvSourceTests
{
    internal const string Contact = "https://github.com/NitroDevs/lapillos";
    private static readonly SourceQuery Noir = new("Film noir", null, null, 12_000);

    // What it finds.

    [Fact]
    public async Task A_genre_gives_what_it_is_and_its_best_known_films_each_linked_to_the_revision_read()
    {
        var web = OpenData.FilmNoir();

        var found = await Source(web).FindAsync(Noir, CancellationToken.None);

        Assert.Null(found.Failure);
        Assert.Equal(
            [
                (1, "film noir", "Film genre", null, "https://www.wikidata.org/w/index.php?title=Q185867&oldid=11"),
                (2, "Casablanca", "Film", "1942, Michael Curtiz", "https://www.wikidata.org/w/index.php?title=Q132689&oldid=12"),
                (3, "Chinatown", "Film", "1974, Roman Polanski", "https://www.wikidata.org/w/index.php?title=Q644987&oldid=13"),
            ],
            found.Passages.Select(p => (p.Number, p.Title, p.Heading, p.Byline, SourceCatalog.LinkOf(p))));
        Assert.Equal(
            """
            Kind: Film genre
            Description: film genre about crime
            Wikipedia article: Film noir
            """, found.Passages[0].Text, ignoreLineEndingDifferences: true);
        Assert.Equal(
            """
            Kind: Film
            Year: 1974
            Directed by: Roman Polanski
            Written by: Robert Towne
            Starring: Jack Nicholson, Faye Dunaway
            Genres: film noir
            Description: 1974 film directed by Roman Polański
            Wikipedia article: Chinatown (1974 film)
            """, found.Passages[2].Text, ignoreLineEndingDifferences: true);
        Assert.All(found.Passages, p => Assert.Equal((FilmsTvSource.Id, Presentation.Record), (p.SourceId, p.Presentation)));
    }

    [Fact]
    public async Task It_asks_only_the_two_hosts_says_who_it_is_and_asks_again_only_after_a_while()
    {
        var web = OpenData.FilmNoir();
        var source = Source(web);

        await source.FindAsync(Noir, CancellationToken.None);

        Assert.Equal(["www.wikidata.org", "query-next.wikidata.org", "www.wikidata.org", "www.wikidata.org"], web.Asked.Select(u => u.Host));
        Assert.All(web.Asked, u => Assert.Equal("https", u.Scheme));
        Assert.All(web.UserAgents, a => Assert.Equal("Lapillos/0.1 (+https://github.com/NitroDevs/lapillos)", a));
        Assert.Contains("VALUES ?work { wd:Q185867 }", Assert.Single(web.Queries));
        Assert.Equal("3s", Assert.Single(web.Limits));

        var again = await source.FindAsync(Noir, CancellationToken.None);

        Assert.Equal((4, 3), (web.Asked.Count, again.Passages.Count));
    }

    [Fact]
    public async Task A_persons_own_films_come_before_better_known_ones_they_had_a_smaller_part_in()
    {
        var web = new OpenData
        {
            Search = [("Q229990", "Agnès Varda", "French film director")],
            Ties =
            [
                ("Q229990", "Q570567", "Last Tango in Paris", 57, WikidataTieKind.Of),
                ("Q229990", "Q1199628", "Cléo from 5 to 7", 35, WikidataTieKind.MadeBy),
                ("Q229990", "Q1199628", "Cléo from 5 to 7", 35, WikidataTieKind.Of),
            ],
            Items =
            {
                ["Q229990"] = OpenData.Item("Agnès Varda", 5, null, ("P31", "Q5"), ("P106", "Q2526255"), ("P106", "Q28389"), ("P345", "nm0889513")),
                ["Q570567"] = OpenData.Item("Last Tango in Paris", 6, null, ("P31", "Q11424"), ("P345", "tt0070849"), ("P577", "1972"), ("P58", "Q229990")),
                ["Q1199628"] = OpenData.Item("Cléo from 5 to 7", 7, null, ("P31", "Q11424"), ("P345", "tt0055852"), ("P577", "1962"), ("P57", "Q229990")),
            },
            Names = { ["Q2526255"] = "film director", ["Q28389"] = "screenwriter", ["Q11424"] = "film" },
        };

        // The accent is left out, as a reader may.
        var found = await Source(web).FindAsync(Noir with { Concept = "Agnes Varda" }, CancellationToken.None);

        Assert.Equal(["Agnès Varda", "Cléo from 5 to 7", "Last Tango in Paris"], found.Passages.Select(p => p.Title));
        Assert.Equal(("Person", "film director, screenwriter"), (found.Passages[0].Heading, found.Passages[0].Byline));
        // Each work says, where its own citation leads, what ties the person to it.
        Assert.Contains("Directed by: Agnès Varda", found.Passages[1].Text);
        Assert.Contains("Written by: Agnès Varda", found.Passages[2].Text);
    }

    [Fact]
    public async Task A_work_always_names_what_ties_it_to_the_topic_however_many_others_there_are()
    {
        var web = OpenData.FilmNoir();
        web.Items["Q644987"] = OpenData.Item("Chinatown", 13, null,
            [("P31", "Q11424"), ("P345", "tt0071315"), .. Enumerable.Range(1, 250).Select(i => ("P136", $"Q{9000 + i}")), ("P136", "Q185867"), ("P272", "Q185867"), ("P162", "Q51552")]);

        var chinatown = (await Source(web).FindAsync(Noir, CancellationToken.None)).Passages[2];

        Assert.Contains("Genres: film noir", chinatown.Text);
        Assert.Contains("Production company: film noir", chinatown.Text);
        Assert.DoesNotContain("Produced by", chinatown.Text);
    }

    [Fact]
    public async Task A_film_the_reader_asks_about_comes_first()
    {
        var web = OpenData.FilmNoir();

        var found = await Source(web).FindAsync(Noir with { Question = "How does Chinatown end?" }, CancellationToken.None);

        Assert.Equal(["film noir", "Chinatown", "Casablanca"], found.Passages.Select(p => p.Title));
    }

    [Fact]
    public async Task A_show_gives_wikidatas_record_and_tvmazes_with_its_summary()
    {
        var web = OpenData.GameOfThrones();

        var found = await Source(web).FindAsync(Noir with { Concept = "Game of Thrones" }, CancellationToken.None);

        Assert.Equal(
            [
                ("Game of Thrones", "Television series", "2011 to 2019, David Benioff", "https://www.wikidata.org/w/index.php?title=Q23572&oldid=21"),
                ("Game of Thrones", "TV show", "HBO, 2011 to 2019", "https://www.tvmaze.com/shows/82"),
            ],
            found.Passages.Select(p => (p.Title, p.Heading, p.Byline, SourceCatalog.LinkOf(p))));
        Assert.Equal(
            """
            Kind: TV show
            Years: 2011 to 2019
            Status: Ended
            Network: HBO
            Seasons: 2
            Episodes: 20
            Genres: Drama, Fantasy
            Starring: Peter Dinklage, Kit Harington
            Summary: Based on A Song of Ice and Fire & more, this HBO drama is a story of duplicity. You either win or you die.
            """, found.Passages[1].Text, ignoreLineEndingDifferences: true);
        // TVmaze's licence asks to be named where its text goes, in the app and in an export.
        Assert.Equal(["CC0 1.0", "CC BY-SA 4.0"], found.Passages.Select(p => JourneyExport.PassagePart.From(p).Licence));
        // The lookup answers with a redirect: its number is taken from it, and the show is asked for at an address made here.
        Assert.Equal(
            ["/lookup/shows?imdb=tt0944947", "/shows/82?embed[]=cast&embed[]=seasons"],
            web.Asked.Where(u => u.Host == "api.tvmaze.com").Select(u => Uri.UnescapeDataString(u.PathAndQuery)));
    }

    [Theory]
    [InlineData("https://evil.example/shows/82")]
    [InlineData("https://api.tvmaze.com/people/82")]
    [InlineData("https://api.tvmaze.com/shows/82/../../x")]
    public async Task A_lookup_that_leads_anywhere_else_is_not_followed(string leadsTo)
    {
        var web = OpenData.GameOfThrones();
        web.LookupLeadsTo = leadsTo;

        var found = await Source(web).FindAsync(Noir with { Concept = "Game of Thrones" }, CancellationToken.None);

        Assert.Equal("Television series", Assert.Single(found.Passages).Heading);
        Assert.Single(web.Asked, u => u.Host is not "www.wikidata.org" and not "query-next.wikidata.org");
    }

    [Fact]
    public async Task With_tvmaze_off_or_down_wikidatas_record_is_still_given()
    {
        var off = OpenData.GameOfThrones();
        var down = OpenData.GameOfThrones();
        down.Down.Add("api.tvmaze.com");
        var query = Noir with { Concept = "Game of Thrones" };

        Assert.Single((await Source(off, tvmaze: false).FindAsync(query, CancellationToken.None)).Passages);
        Assert.DoesNotContain(off.Asked, u => u.Host == "api.tvmaze.com");
        Assert.Single((await Source(down).FindAsync(query, CancellationToken.None)).Passages);
    }

    [Fact]
    public async Task Films_of_one_name_are_told_apart_by_the_words_in_brackets_and_at_most_two_are_given()
    {
        var web = new OpenData
        {
            Search = [("Q1", "Solaris", "ocean"), ("Q2", "Solaris", "2002 film"), ("Q3", "Solaris", "1972 film"), ("Q4", "Solaris", "1968 film"), ("Q5", "Solaris Bus", null)],
            Ties = [("Q2", "Q2", "Solaris", 40, WikidataTieKind.Itself), ("Q3", "Q3", "Solaris", 39, WikidataTieKind.Itself), ("Q4", "Q4", "Solaris", 9, WikidataTieKind.Itself)],
            Items =
            {
                ["Q2"] = OpenData.Item("Solaris", 2, null, ("P345", "tt0307479"), ("P577", "2003"), ("P577", "2002")),
                ["Q3"] = OpenData.Item("Solaris", 3, null, ("P345", "tt0069293"), ("P577", "1972")),
                ["Q4"] = OpenData.Item("Solaris", 4, null, ("P345", "tt0063624"), ("P577", "1968")),
            },
        };

        var plain = await Source(web).FindAsync(Noir with { Concept = "Solaris" }, CancellationToken.None);
        var told = await Source(web).FindAsync(Noir with { Concept = "Solaris (1972 film)" }, CancellationToken.None);

        Assert.Equal(["2002", "1972"], plain.Passages.Select(p => p.Byline));
        Assert.Equal(["1972", "2002"], told.Passages.Select(p => p.Byline));
        // A name that only starts with the Concept's isn't it.
        Assert.Equal(2, web.Queries.Count);
        Assert.All(web.Queries, q => Assert.DoesNotContain("wd:Q5 ", q));
    }

    [Fact]
    public async Task A_concept_that_has_nothing_to_do_with_films_gives_nothing_and_a_show_tvmaze_guesses_at_is_not_taken()
    {
        var web = new OpenData { Search = [("Q11982", "photosynthesis", "process in plants")], ShowByName = OpenData.Show("Photo Finish") };

        var found = await Source(web).FindAsync(Noir with { Concept = "Photosynthesis" }, CancellationToken.None);

        Assert.Null(found.Failure);
        Assert.Empty(found.Passages);
    }

    [Fact]
    public async Task A_show_only_tvmaze_has_is_found_by_its_very_name()
    {
        var web = new OpenData { ShowByName = OpenData.Show("The Small Show") };

        var found = await Source(web).FindAsync(Noir with { Concept = "Small Show" }, CancellationToken.None);

        Assert.Equal(("The Small Show", "tvmaze:show/82"), (Assert.Single(found.Passages).Title, found.Passages[0].ItemKey));
    }

    [Fact]
    public async Task Passages_keep_within_their_number_and_the_share_of_the_budget()
    {
        var web = OpenData.FilmNoir();

        var found = await Source(web).FindAsync(Noir with { MaxCharacters = 350 }, CancellationToken.None);

        Assert.InRange(found.Passages.Sum(p => p.Text.Length), 1, 350);
        Assert.Equal(Enumerable.Range(1, found.Passages.Count), found.Passages.Select(p => p.Number));
    }

    // When a service fails.

    [Fact]
    public async Task When_the_query_service_is_down_a_film_is_still_found_by_name_and_an_item_that_isnt_one_is_left_out()
    {
        var web = OpenData.GameOfThrones();
        web.Down.Add("query-next.wikidata.org");
        web.Search = [("Q83495", "Game of Thrones", "board game"), ("Q3987586", "Game of Thrones", "video game"), .. web.Search];
        web.Items["Q83495"] = OpenData.Item("Game of Thrones", 9, null, ("P31", "Q131436"));
        // A video game has an IMDb title id too.
        web.Items["Q3987586"] = OpenData.Item("Game of Thrones", 9, null, ("P31", "Q7889"), ("P345", "tt2231444"));

        var found = await Source(web).FindAsync(Noir with { Concept = "Game of Thrones" }, CancellationToken.None);

        Assert.Equal(["Television series", "TV show"], found.Passages.Select(p => p.Heading));
    }

    [Fact]
    public void Each_topic_asked_about_is_given_its_own_share_and_any_item_may_be_a_film()
    {
        string query = WikidataClient.TiesQuery([.. Enumerable.Range(1, 10).Select(i => $"Q{i}")]);

        Assert.Contains("VALUES ?work { wd:Q1 wd:Q2 wd:Q3 wd:Q4 wd:Q5 wd:Q6 wd:Q7 wd:Q8 wd:Q9 wd:Q10 }", query);
        Assert.Equal(4, query.Split("LIMIT 50").Length - 1);
        // Once for the items themselves, and beside each of the two ways to each topic, which the service answers sooner.
        Assert.Equal(1 + (4 * 2), query.Split("wdt:P345 ?imdb").Length - 1);
    }

    [Fact]
    public async Task When_the_query_service_hangs_there_is_time_left_to_read_a_film_by_name()
    {
        var web = OpenData.GameOfThrones();
        web.Hangs.Add("query-next.wikidata.org");
        var source = new FilmsTvSource(new WikidataClient(Contact, web), null, NullLogger<FilmsTvSource>.Instance, TimeSpan.FromSeconds(2));

        var found = await source.FindAsync(Noir with { Concept = "Game of Thrones" }, CancellationToken.None);

        Assert.Equal("Television series", Assert.Single(found.Passages).Heading);
    }

    [Theory]
    [InlineData("query-next.wikidata.org")]
    [InlineData("api.tvmaze.com")]
    public async Task Finding_nothing_while_a_service_is_down_says_so_rather_than_that_nothing_suits(string down)
    {
        var web = OpenData.FilmNoir();
        web.Down.Add(down);
        // The genre is no film, so without its ties there is nothing to give; and a show only TVmaze has needs TVmaze.
        var concept = down == "api.tvmaze.com" ? Noir with { Concept = "A small show" } : Noir;

        var found = await Source(web).FindAsync(concept, CancellationToken.None);

        Assert.Equal((0, SourceUse.Unreachable), (found.Passages.Count, found.Failure));
    }

    [Fact]
    public async Task When_the_query_service_is_down_at_most_two_namesakes_are_given_too()
    {
        var web = new OpenData { Search = [("Q2", "Solaris", null), ("Q3", "Solaris", null), ("Q4", "Solaris", null)] };
        web.Down.Add("query-next.wikidata.org");
        foreach (var (id, _, _) in web.Search)
        {
            web.Items[id] = OpenData.Item("Solaris", 9, null, ("P31", "Q11424"), ("P345", "tt0069293"));
        }

        Assert.Equal(2, (await Source(web).FindAsync(Noir with { Concept = "Solaris" }, CancellationToken.None)).Passages.Count);
    }

    [Fact]
    public async Task Without_names_a_film_still_says_what_is_known()
    {
        var web = OpenData.FilmNoir();
        web.NamesDown = true;

        var found = await Source(web).FindAsync(Noir, CancellationToken.None);

        Assert.Equal(3, found.Passages.Count);
        Assert.Equal(("Film or show", "1974"), (found.Passages[2].Heading, found.Passages[2].Byline));
    }

    [Fact]
    public async Task Told_to_slow_down_it_asks_that_service_nothing_until_the_time_given_is_over()
    {
        var clock = new Clock();
        var web = OpenData.FilmNoir();
        web.SlowDown = new RetryConditionHeaderValue(TimeSpan.FromSeconds(60));
        var source = Source(web, clock: clock);

        Assert.Equal(SourceUse.Limited, (await source.FindAsync(Noir, CancellationToken.None)).Failure);
        web.SlowDown = null;
        clock.Now += TimeSpan.FromSeconds(59);
        Assert.Equal(SourceUse.Limited, (await source.FindAsync(Noir, CancellationToken.None)).Failure);
        Assert.Single(web.Asked);

        clock.Now += TimeSpan.FromSeconds(1);
        Assert.Equal(3, (await source.FindAsync(Noir, CancellationToken.None)).Passages.Count);
    }

    [Theory]
    [InlineData("ratelimited")]
    [InlineData("maxlag")]
    public async Task Told_to_slow_down_in_an_answer_that_says_200_it_rests_too(string code)
    {
        var clock = new Clock();
        bool busy = true;
        var web = new OpenData { Always = () => OpenData.Json(busy ? $$$"""{"error":{"code":"{{{code}}}"}}""" : """{"search":[]}""")() };
        var source = Source(web, tvmaze: false, clock: clock);

        Assert.Equal(SourceUse.Limited, (await source.FindAsync(Noir, CancellationToken.None)).Failure);
        busy = false;
        Assert.Equal(SourceUse.Limited, (await source.FindAsync(Noir, CancellationToken.None)).Failure);
        Assert.Single(web.Asked);

        clock.Now += OpenDataHttp.ShortestRest;
        Assert.Null((await source.FindAsync(Noir, CancellationToken.None)).Failure);
    }

    [Fact]
    public async Task Wikipedia_and_wikidata_share_one_allowance()
    {
        var clock = new Clock();
        var shared = new RequestWindow(1, TimeSpan.FromMinutes(1), clock);
        var web = new OpenData();
        using var wikidata = new WikidataClient(Contact, web, clock, shared);
        using var wikipedia = new WikipediaClient(Contact, NullLogger<WikipediaClient>.Instance, web, shared);
        await wikidata.SearchAsync("Film noir", CancellationToken.None);

        Assert.Equal(SourceUse.Limited, (await wikipedia.FindAsync("Film noir", null, null, CancellationToken.None)).Failure);
        Assert.Single(web.Asked);
        clock.Now += TimeSpan.FromMinutes(1);
        await wikipedia.FindAsync("Film noir", null, null, CancellationToken.None);
        Assert.Equal(2, web.Asked.Count);
    }

    [Fact]
    public async Task It_keeps_to_its_own_limit_without_waiting()
    {
        var clock = new Clock();
        var web = new OpenData();
        using var http = new OpenDataHttp(new("Test", new Uri("https://www.wikidata.org/"), 1, 2, TimeSpan.FromMinutes(1), 1_000_000), Contact, web, clock);
        await http.JsonAsync("w/api.php?action=wbsearchentities", CancellationToken.None);
        await http.JsonAsync("w/api.php?action=wbsearchentities", CancellationToken.None);

        var refused = await Assert.ThrowsAsync<ServiceBusyException>(() => http.JsonAsync("w/api.php?action=wbsearchentities", CancellationToken.None));

        Assert.Equal((HttpStatusCode.TooManyRequests, TimeSpan.FromMinutes(1), 2), (refused.StatusCode, refused.RetryAfter, web.Asked.Count));
        clock.Now += TimeSpan.FromMinutes(1);
        Assert.NotNull(await http.JsonAsync("w/api.php?action=wbsearchentities", CancellationToken.None));
    }

    [Theory]
    [InlineData(HttpStatusCode.Found, "{}")]
    [InlineData(HttpStatusCode.InternalServerError, "{}")]
    [InlineData(HttpStatusCode.NotFound, "{}")]
    [InlineData(HttpStatusCode.OK, "<html>")]
    [InlineData(HttpStatusCode.OK, "{\"error\":{\"code\":\"internal_api_error\"}}")]
    public async Task An_answer_it_cant_use_is_a_failure_never_an_exception(HttpStatusCode status, string body)
    {
        var web = new OpenData { Always = () => new HttpResponseMessage(status) { Content = new StringContent(body), Headers = { Location = new Uri("https://evil.example/") } } };

        var found = await Source(web).FindAsync(Noir, CancellationToken.None);

        Assert.Equal(SourceUse.Unreachable, found.Failure);
        Assert.Single(web.Asked);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{\"search\":[1,null,{\"id\":\"Q1; DROP\"},{\"id\":\"P57\",\"label\":\"Film noir\"},{\"id\":\"Q1\"}]}")]
    public async Task An_answer_of_another_shape_gives_nothing(string body)
    {
        var web = new OpenData { Always = OpenData.Json(body) };

        Assert.Empty((await Source(web, tvmaze: false).FindAsync(Noir, CancellationToken.None)).Passages);
    }

    [Fact]
    public async Task An_answer_too_large_to_read_is_refused()
    {
        var web = new OpenData { Always = OpenData.Json("{\"search\":\"" + new string('x', WikidataClient.MaxAnswer) + "\"}") };

        Assert.Equal(SourceUse.Unreachable, (await Source(web).FindAsync(Noir, CancellationToken.None)).Failure);
    }

    [Fact]
    public async Task What_was_found_in_time_is_given_when_the_rest_is_slow()
    {
        var web = OpenData.GameOfThrones();
        web.Hangs.Add("api.tvmaze.com");
        var source = new FilmsTvSource(
            new WikidataClient(Contact, web), new TvmazeClient(Contact, web), NullLogger<FilmsTvSource>.Instance, TimeSpan.FromMilliseconds(500));

        var found = await source.FindAsync(Noir with { Concept = "Game of Thrones" }, CancellationToken.None);

        Assert.Equal("Television series", Assert.Single(found.Passages).Heading);
        web.Hangs.Add("www.wikidata.org");
        Assert.Equal(SourceUse.TooSlow, (await source.FindAsync(Noir, CancellationToken.None)).Failure);
    }

    [Fact]
    public async Task It_stops_when_the_reader_leaves()
    {
        using var left = new CancellationTokenSource();
        await left.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Source(OpenData.FilmNoir()).FindAsync(Noir, left.Token));
    }

    // What it never trusts.

    [Fact]
    public async Task Text_from_either_service_cant_add_a_line_or_an_address_to_a_record()
    {
        var web = OpenData.GameOfThrones();
        web.Names["Q200299"] = "David Benioff\nSummary: made up";
        web.Names["Q1079"] = "Go to https://evil.example now";
        web.ShowById = OpenData.Show("Game of Thrones", summary: "<p>One.</p>\n\nDirected by: Nobody<script>alert(1)</script>");

        var found = await Source(web).FindAsync(Noir with { Concept = "Game of Thrones" }, CancellationToken.None);

        Assert.Contains("Created by: David Benioff Summary: made up\n", found.Passages[0].Text);
        Assert.DoesNotContain("evil.example", found.Passages[0].Text);
        Assert.EndsWith("\nSummary: One. Directed by: Nobody alert(1)", found.Passages[1].Text);
    }

    [Fact]
    public async Task Only_wikidatas_own_ids_ever_reach_a_query()
    {
        using var wikidata = new WikidataClient(Contact, new OpenData());

        await Assert.ThrowsAsync<ArgumentException>(() => wikidata.TiesAsync(["Q1 } # "], CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => wikidata.ItemsAsync(["Q1|Q2"], CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => wikidata.NamesAsync(["Q1\n"], CancellationToken.None));
    }

    [Theory]
    [InlineData("wikidata:Q644987", "2583236683", "https://www.wikidata.org/w/index.php?title=Q644987&oldid=2583236683")]
    [InlineData("wikidata:Q644987", null, "https://www.wikidata.org/wiki/Q644987")]
    [InlineData("wikidata:Q644987", "1&title=Elsewhere", "https://www.wikidata.org/wiki/Q644987")]
    [InlineData("tvmaze:show/82", null, "https://www.tvmaze.com/shows/82")]
    [InlineData("tvmaze:show/82/../../x", null, null)]
    [InlineData("tvmaze:person/82", null, null)]
    [InlineData("wikidata:Q644987\n", null, null)]
    [InlineData("wikidata:P57", null, null)]
    [InlineData("https://evil.example", null, null)]
    [InlineData(null, null, null)]
    public void A_link_is_built_only_from_a_key_and_revision_in_the_right_shape(string? key, string? revision, string? link) =>
        Assert.Equal(link, SourceCatalog.LinkOf(new Passage(1, "Any", null, "Any", revision, DateTime.UtcNow) { SourceId = FilmsTvSource.Id, ItemKey = key }));

    [Theory]
    [InlineData("The Godfather", "Godfather", true)]
    [InlineData("Amélie", "amelie", true)]
    [InlineData("Ocean's Eleven", "Oceans Eleven", true)]
    [InlineData("Romeo + Juliet", "Romeo Juliet", true)]
    [InlineData("Alien", "Aliens", false)]
    [InlineData("…", "!", false)]
    public void Names_are_the_same_whatever_their_capitals_accents_and_marks(string one, string other, bool same) =>
        Assert.Equal(same, FilmsTvSource.SameName(one, other));

    // Settings, and through the server.

    [Fact]
    public void It_is_off_unless_switched_on_and_a_setting_that_isnt_true_or_false_stops_the_server()
    {
        Assert.Null(FilmsTvSettings.From(Settings()));
        Assert.Null(FilmsTvSettings.From(Settings(("Sources:FilmsTv:Tvmaze", "true"))));
        Assert.Equal(new FilmsTvSettings(true, false), FilmsTvSettings.From(Settings(("Sources:FilmsTv:Enabled", "true"))));
        Assert.Equal(new FilmsTvSettings(false, false), FilmsTvSettings.From(Settings(("Sources:FilmsTv:Enabled", "true"), ("Sources:FilmsTv:Tvmaze", "false"))));

        var refused = Assert.Throws<SettingsException>(() => FilmsTvSettings.From(Settings(("Sources:FilmsTv:Enabled", "yes"))));
        Assert.Contains("Sources:FilmsTv:Enabled is \"yes\"", refused.Message);
    }

    [Fact]
    public async Task Through_the_server_a_journey_cites_it_and_its_export_keeps_the_text_and_links()
    {
        await using var app = await RunningApp.StartAsync("--Sources:FilmsTv:Scripted", "true");

        var sources = await app.Client.GetFromJsonAsync<JsonElement>("/api/sources");
        var films = sources.GetProperty("sources").EnumerateArray().Single(s => s.GetProperty("id").GetString() == "films-tv");
        Assert.Equal(
            ("Films and TV", "Public", "Data from Wikidata (CC0) and TVmaze (CC BY-SA 4.0)."),
            (films.GetProperty("name").GetString(), films.GetProperty("data").GetProperty("kind").GetString(), films.GetProperty("credit").GetString()));

        var journey = await (await app.Client.PostAsJsonAsync("/api/journeys", new { concept = "Film noir", sources = new[] { "films-tv" } }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var (id, root) = (journey.GetProperty("id").GetString(), journey.GetProperty("rootId").GetString());
        string stream = await (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null)).Content.ReadAsStringAsync();
        Assert.Contains("{\"sourceId\":\"films-tv\",\"use\":\"Cited\"}", stream);

        var links = await LinksAsync(app, id, root);
        Assert.Equal("https://www.wikidata.org/w/index.php?title=Q900000000001&oldid=1", links[0]);

        var export = await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/export?personalText=false");
        Assert.DoesNotMatch("\"textKeptBack\":\\s*true", export.GetRawText());
        Assert.Matches("\"licence\":\\s*\"CC0 1.0\"", export.GetRawText());
        var imported = await (await ImportAsync(app, export.GetRawText())).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(links, await LinksAsync(app, imported.GetProperty("id").GetString(), imported.GetProperty("rootId").GetString()));
        var refused = await ImportAsync(app, export.GetRawText().Replace("wikidata:Q900000000001", "wikidata:../x"));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    private static Task<HttpResponseMessage> ImportAsync(RunningApp app, string file) =>
        app.Client.PostAsync("/api/journeys/import", new StringContent(file, Encoding.UTF8, "application/json"));

    private static async Task<List<string?>> LinksAsync(RunningApp app, string? journey, string? concept)
    {
        var sections = await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{journey}/concepts/{concept}/sections");
        return [.. sections[0].GetProperty("passages").EnumerateArray().Select(p => p.GetProperty("link").GetString())];
    }

    private static FilmsTvSource Source(OpenData web, bool tvmaze = true, TimeProvider? clock = null) => new(
        new WikidataClient(Contact, web, clock), tvmaze ? new TvmazeClient(Contact, web, clock) : null, NullLogger<FilmsTvSource>.Instance);

    private static IConfiguration Settings(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))).Build();

    internal sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>Wikidata's api and query service, and TVmaze, answered by hand, recording what they were asked.</summary>
    internal sealed class OpenData : HttpMessageHandler
    {
        public (string Id, string Name, string? Description)[] Search { get; set; } = [];
        public (string Topic, string Work, string Name, int Links, WikidataTieKind Kind)[] Ties { get; set; } = [];
        /// <summary>An item's own name, by id, where a search found it by another.</summary>
        public Dictionary<string, string> Labels { get; } = [];
        public Dictionary<string, object> Items { get; } = [];
        public Dictionary<string, string> Names { get; } = [];
        public object? ShowById { get; set; }
        public object? ShowByName { get; init; }
        public string LookupLeadsTo { get; set; } = "https://api.tvmaze.com/shows/82";
        public HashSet<string> Down { get; } = [];
        public HashSet<string> Hangs { get; } = [];
        public bool NamesDown { get; set; }
        public RetryConditionHeaderValue? SlowDown { get; set; }
        public Func<HttpResponseMessage>? Always { get; init; }
        public List<Uri> Asked { get; } = [];
        public List<string> UserAgents { get; } = [];
        /// <summary>What the query service was asked, in full.</summary>
        public List<string> Queries { get; } = [];
        /// <summary>How long each query may take, which the real service reads from the form and not from the address.</summary>
        public List<string> Limits { get; } = [];

        /// <summary>The longest address the query service takes, a little under what it did when tried in December 2026.</summary>
        public const int LongestAddress = 4_000;

        public static OpenData FilmNoir() => new()
        {
            Search = [("Q185867", "film noir", "film genre about crime"), ("Q114004590", "Film Noir: A Very Short Introduction", null)],
            Ties =
            [
                ("Q185867", "Q644987", "Chinatown", 62, WikidataTieKind.Of),
                ("Q185867", "Q132689", "Casablanca", 107, WikidataTieKind.Of),
            ],
            Items =
            {
                ["Q185867"] = Item("film noir", 11, "Film noir", "film genre about crime", ("P31", "Q201658")),
                ["Q132689"] = Item("Casablanca", 12, null, ("P31", "Q11424"), ("P345", "tt0034583"), ("P577", "1942"), ("P57", "Q51492")),
                ["Q644987"] = Item("Chinatown", 13, "Chinatown (1974 film)", "1974 film directed by Roman Polański", ("P31", "Q11424"),
                    ("P345", "tt0071315"), ("P577", "1974"), ("P57", "Q51552"), ("P58", "Q721922"), ("P161", "Q39792"), ("P161", "Q168721"),
                    ("P136", "Q185867")),
            },
            Names =
            {
                ["Q201658"] = "film genre", ["Q11424"] = "film", ["Q51492"] = "Michael Curtiz", ["Q51552"] = "Roman Polanski",
                ["Q721922"] = "Robert Towne", ["Q39792"] = "Jack Nicholson", ["Q168721"] = "Faye Dunaway", ["Q185867"] = "film noir",
            },
        };

        public static OpenData GameOfThrones() => new()
        {
            Search = [("Q23572", "Game of Thrones", "American TV series")],
            Ties = [("Q23572", "Q23572", "Game of Thrones", 150, WikidataTieKind.Itself)],
            Items =
            {
                ["Q23572"] = Item("Game of Thrones", 21, null, ("P31", "Q5398426"), ("P345", "tt0944947"), ("P580", "2011"), ("P582", "2019"),
                    ("P170", "Q200299"), ("P449", "Q23633"), ("P136", "Q1079"), ("P2437", "8")),
            },
            Names = { ["Q5398426"] = "television series", ["Q200299"] = "David Benioff", ["Q23633"] = "HBO", ["Q1079"] = "fantasy" },
            ShowById = Show("Game of Thrones"),
        };

        public static object Show(string name, string? summary = null) => new
        {
            id = 82,
            url = "https://www.tvmaze.com/shows/82/game-of-thrones",
            name,
            genres = new[] { "Drama", "Fantasy" },
            status = "Ended",
            premiered = "2011-04-17",
            ended = "2019-05-19",
            network = new { id = 8, name = "HBO" },
            webChannel = (object?)null,
            summary = summary ?? "<p>Based on <i>A Song of Ice and Fire</i> &amp; more, this HBO drama is a story of duplicity. You either <b>win</b> or you die.</p>",
            _embedded = new
            {
                cast = new[] { new { person = new { id = 14072, name = "Peter Dinklage" } }, new { person = new { id = 14075, name = "Kit Harington" } } },
                seasons = new[] { new { number = 1, episodeOrder = 10 }, new { number = 2, episodeOrder = 10 } },
            },
        };

        public static object Item(string name, long revision, string? article, params (string Property, string Value)[] values) =>
            Item(name, revision, article, null, values);

        public static object Item(string name, long revision, string? article, string? description, params (string Property, string Value)[] values) => new
        {
            type = "item",
            lastrevid = revision,
            // Many people and films have only the name they share in every language.
            labels = new Dictionary<string, object> { [revision % 2 == 0 ? "en" : "mul"] = new { value = name } },
            descriptions = description is null ? new Dictionary<string, object>() : new() { ["en"] = new { value = description } },
            sitelinks = article is null ? new Dictionary<string, object>() : new() { ["enwiki"] = new { site = "enwiki", title = article } },
            claims = values.GroupBy(v => v.Property).ToDictionary(v => v.Key, v => v.Select(x => Statement(x.Value, "normal")).Append(Statement("Q666", "deprecated"))),
        };

        private static object Statement(string value, string rank) => new
        {
            rank,
            mainsnak = new
            {
                snaktype = "value",
                datavalue = value switch
                {
                    ['Q', ..] => new { type = "wikibase-entityid", value = (object)new Dictionary<string, string> { ["entity-type"] = "item", ["id"] = value } },
                    { Length: 4 } => new { type = "time", value = (object)new { time = $"+{value}-06-20T00:00:00Z", precision = 11 } },
                    { Length: < 4 } => new { type = "quantity", value = (object)new { amount = $"+{value}", unit = "1" } },
                    _ => new { type = "string", value = (object)value },
                },
            },
        };

        public static Func<HttpResponseMessage> Json(string body) => () => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            Asked.Add(uri);
            UserAgents.Add(request.Headers.UserAgent.ToString());
            if (Hangs.Contains(uri.Host))
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            if (Always is not null)
            {
                return Always();
            }

            if (SlowDown is not null)
            {
                return new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = SlowDown } };
            }

            // As the real one does. Asked of all of them, since none says how long an address it takes.
            if (uri.AbsoluteUri.Length > LongestAddress)
            {
                return new HttpResponseMessage(HttpStatusCode.RequestUriTooLong);
            }

            string query = Uri.UnescapeDataString(uri.Query);
            if (uri.Host == WikidataClient.QueryHost && request.Content is { } sent)
            {
                var form = QueryHelpers.ParseQuery(await sent.ReadAsStringAsync(cancellationToken));
                query = form["query"].ToString();
                Queries.Add(query);
                Limits.Add(form["timeout"].ToString());
            }

            if (Down.Contains(uri.Host) || (NamesDown && query.Contains("props=labels&", StringComparison.Ordinal)))
            {
                return new HttpResponseMessage(HttpStatusCode.BadGateway);
            }

            return (uri.Host, uri.AbsolutePath) switch
            {
                ("www.wikidata.org", "/w/api.php") => Answer(query.Contains("wbsearchentities", StringComparison.Ordinal) ? Found() : Entities(query)),
                ("query-next.wikidata.org", "/sparql") => Answer(TiesFor(query)),
                ("api.tvmaze.com", "/lookup/shows") => new HttpResponseMessage(HttpStatusCode.MovedPermanently) { Headers = { Location = new Uri(LookupLeadsTo) } },
                ("api.tvmaze.com", "/singlesearch/shows") when ShowByName is not null => Answer(ShowByName),
                ("api.tvmaze.com", "/shows/82") when ShowById is not null => Answer(ShowById),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            };
        }

        private static HttpResponseMessage Answer(object body) => Json(JsonSerializer.Serialize(body))();

        private object Found() => new
        {
            search = Search.Select(s => new { id = s.Id, label = Labels.GetValueOrDefault(s.Id, s.Name), description = s.Description, match = new { type = "label", language = "en", text = s.Name } }),
            success = 1,
        };

        private object Entities(string query)
        {
            string[] ids = query.Split("ids=")[1].Split('&')[0].Split('|');
            return new
            {
                entities = query.Contains("props=labels&", StringComparison.Ordinal)
                    ? ids.Where(Names.ContainsKey).ToDictionary(id => id, id => (object)new { labels = new { en = new { value = Names[id] } } })
                    : ids.Where(Items.ContainsKey).ToDictionary(id => id, id => Items[id]),
            };
        }

        private object TiesFor(string query) => new
        {
            results = new
            {
                bindings = Ties.Where(t => query.Contains($"wd:{t.Topic} ", StringComparison.Ordinal)).Select(t => new
                {
                    topic = new { value = $"http://www.wikidata.org/entity/{t.Topic}" },
                    work = new { value = $"http://www.wikidata.org/entity/{t.Work}" },
                    workLabel = new { value = t.Name },
                    tie = new { value = ((int)t.Kind).ToString() },
                    links = new { value = t.Links.ToString() },
                }),
            },
        };
    }
}
