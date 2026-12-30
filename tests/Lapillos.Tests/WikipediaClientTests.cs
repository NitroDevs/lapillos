using System.Net;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

namespace Lapillos.Tests;

/// <summary>
/// Wikipedia's answers here are written by hand in the shape of its Action API (formatversion 2), so that the tests
/// never go online.
/// </summary>
public class WikipediaClientTests
{
    [Fact]
    public async Task One_request_checks_each_Hop_in_either_direction_and_skips_unknown_articles()
    {
        var answers = new Answers("""
            {"query":{"normalized":[{"from":"lava","to":"Lava"}],"pages":[
              {"pageid":1,"ns":0,"title":"Lava","links":[{"title":"Basalt"},{"title":"Glass"}]},
              {"pageid":2,"ns":0,"title":"Basalt"},
              {"pageid":3,"ns":0,"title":"Glass"},
              {"pageid":4,"ns":0,"title":"Ice"},
              {"pageid":5,"ns":0,"title":"Mercury","pageprops":{"disambiguation":""}},
              {"ns":0,"title":"Missing","missing":true},
              {"pageid":6,"ns":0,"title":"Alias","redirect":true}
            ]}}
            """);
        using var client = Hasty(answers);
        bool?[] checks = await client.LinksAsync(["Basalt", "lava", "Glass", "Ice", "Mercury", "Missing", "Alias", "Ice"], CancellationToken.None);
        Assert.Equal(new bool?[] { true, true, false, null, null, null, null }, checks);
        Assert.Contains("pltitles=", Assert.Single(answers.Asked).Query);
    }

    [Theory]
    [InlineData("P(A | B)")]
    [InlineData("C#")]
    [InlineData("List<T>")]
    [InlineData("Array[index]")]
    [InlineData("{set}")]
    public async Task An_invalid_article_title_only_skips_its_adjacent_Hops(string name)
    {
        var answers = new Answers("""
            {"query":{"pages":[
              {"pageid":1,"ns":0,"title":"Lava","links":[{"title":"Basalt"}]},
              {"pageid":2,"ns":0,"title":"Basalt"},
              {"pageid":3,"ns":0,"title":"Glass"},
              {"pageid":4,"ns":0,"title":"Ice"}
            ]}}
            """);
        using var client = Hasty(answers);
        bool?[] checks = await client.LinksAsync(["Lava", "Basalt", name, "Glass", "Ice"], CancellationToken.None);
        Assert.Equal(new bool?[] { true, null, null, false }, checks);
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(Assert.Single(answers.Asked).Query);
        Assert.Equal("Lava|Basalt|Glass|Ice", query["titles"].ToString());
        Assert.Equal(query["titles"], query["pltitles"]);
    }

    [Fact]
    public async Task Unavailable_Wikipedia_leaves_Hops_unchecked()
    {
        using var client = Hasty(new Answers((HttpStatusCode.TooManyRequests, "")));
        Assert.Null(Assert.Single(await client.LinksAsync(["Lava", "Basalt"], CancellationToken.None)));
    }

    [Fact]
    public async Task A_slow_link_check_leaves_the_Bridge_usable()
    {
        using var client = Hasty(new Answers("{}") { Lost = 1 });
        using var deadline = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        Assert.Null(Assert.Single(await client.LinksAsync(["Lava", "Basalt"], deadline.Token)));
    }

    private const string Contact = "https://github.com/NitroDevs/lapillos";

    private static readonly string Search = """
        {
          "batchcomplete": true,
          "query": {
            "pages": [
              { "pageid": 30, "ns": 0, "title": "Mercury (element)", "index": 3, "lastrevid": 3003,
                "extract": "Mercury is a chemical element with symbol Hg." },
              { "pageid": 10, "ns": 0, "title": "Mercury", "index": 1, "lastrevid": 1001,
                "extract": "Mercury may refer to:", "pageprops": { "disambiguation": "" } },
              { "pageid": 20, "ns": 0, "title": "Mercury (planet)", "index": 2, "lastrevid": 2002,
                "extract": "Mercury is the first planet from the Sun." },
              { "pageid": 50, "ns": 0, "title": "Mercury (mythology)", "index": 5, "lastrevid": 5005,
                "extract": "Mercury is a Roman god." },
              { "pageid": 40, "ns": 0, "title": "Freddie Mercury", "index": 4, "lastrevid": 4004,
                "extract": "Freddie Mercury was a singer." }
            ]
          }
        }
        """;

    private static string Article(string text, int id = 20, long revision = 2010) => $$"""
        { "batchcomplete": true, "query": { "pages": [
          { "pageid": {{id}}, "ns": 0, "title": "Mercury (planet)", "lastrevid": {{revision}},
            "extract": {{System.Text.Json.JsonSerializer.Serialize(text)}} } ] } }
        """;

    private const string PlanetArticle = """
        Mercury is the first planet from the Sun and the smallest in the Solar System.

        == Physical characteristics ==
        Mercury has a large iron core.

        === Interior ===
        The core is partly molten.

        == See also ==
        List of planets

        === Lists ===
        Planets in fiction

        == Exploration ==
        Two spacecraft have visited Mercury.

        == References ==
        Smith 2020.
        """;

    [Fact]
    public async Task Numbers_the_best_article_then_the_next_two_introductions()
    {
        var wikipedia = new Answers(Search, Article(PlanetArticle));

        var found = await Client(wikipedia).FindAsync("Mercury", null, null, CancellationToken.None);

        Assert.Null(found.Failure);
        Assert.Equal(
            [
                (1, "Mercury (planet)", null, "Mercury is the first planet from the Sun and the smallest in the Solar System.", 2010L),
                (2, "Mercury (planet)", "Physical characteristics", "Mercury has a large iron core.", 2010L),
                (3, "Mercury (planet)", "Interior", "The core is partly molten.", 2010L),
                (4, "Mercury (planet)", "Exploration", "Two spacecraft have visited Mercury.", 2010L),
                (5, "Mercury (element)", null, "Mercury is a chemical element with symbol Hg.", 3003L),
                (6, "Freddie Mercury", null, "Freddie Mercury was a singer.", 4004L),
            ],
            found.Passages.Select(p => (p.Number, p.Title, p.Heading, p.Text, long.Parse(p.Locator!))));
        Assert.Contains("pageids=20", wikipedia.Asked[1].Query);
    }

    [Fact]
    public async Task The_start_of_the_journey_picks_the_meaning_of_a_name()
    {
        string nearStart = """
            { "query": { "pages": [
              { "pageid": 60, "title": "Vulcan (mythology)", "index": 1, "lastrevid": 6, "extract": "Vulcan is the god of fire." },
              { "pageid": 50, "title": "Mercury (mythology)", "index": 2, "lastrevid": 5, "extract": "Mercury is a Roman god." } ] } }
            """;
        var wikipedia = new Answers(Search, nearStart, Article("Mercury is the god of commerce.", id: 50));

        var found = await Client(wikipedia).FindAsync("mercury", "Roman religion", null, CancellationToken.None);

        Assert.Contains("gsrsearch=mercury%20Roman%20religion", wikipedia.Asked[1].Query);
        Assert.Contains("pageids=50", wikipedia.Asked[2].Query);
        Assert.Equal(
            ["Mercury (mythology)", "Mercury (planet)", "Vulcan (mythology)", "Mercury (element)", "Freddie Mercury"],
            found.Passages.Select(p => p.Title));
    }

    private static string Found(params (int Id, string Title, string Text)[] pages) =>
        System.Text.Json.JsonSerializer.Serialize(new
        {
            query = new { pages = pages.Select((p, i) => new { pageid = p.Id, title = p.Title, index = i + 1, lastrevid = p.Id, extract = p.Text }) },
        });

    /// <summary>The introductions are cut from Wikipedia's own. The planet's tells of Roman religion too.</summary>
    private static readonly string Jupiters = Found(
        (1, "Jupiter", "Jupiter is the fifth planet from the Sun. It was named after Jupiter, the chief deity of ancient Roman religion."),
        (2, "Jupiter (god)", "In ancient Roman religion and mythology, Jupiter is the god of the sky and thunder."));

    private static readonly string RomanReligion = Found((3, "Religion in ancient Rome", "Religion in ancient Rome consisted of varying practices."));

    private static ChooseArticle Choosing(int? answer, List<ArticleCandidate> offered) => (found, _) =>
    {
        offered.AddRange(found);
        return Task.FromResult(answer);
    };

    [Theory]
    [InlineData(1, "Jupiter", 1)]
    [InlineData(3, "Jupiter (god)", 2)]
    [InlineData(null, "Jupiter", 1)]
    public async Task A_name_with_several_meanings_is_chosen_between(int? answer, string title, int id)
    {
        var wikipedia = new Answers(Jupiters, RomanReligion, "{}");
        List<ArticleCandidate> offered = [];

        var found = await Client(wikipedia).FindAsync("Jupiter", "Roman religion", null, CancellationToken.None, Choosing(answer, offered));

        Assert.Equal(["Jupiter", "Religion in ancient Rome", "Jupiter (god)"], offered.Select(o => o.Title));
        Assert.Contains("fifth planet", offered[0].Opening);
        Assert.Contains($"pageids={id}&", wikipedia.Asked[2].Query + "&");
        Assert.Equal(title, found.Passages[0].Title);
    }

    [Fact]
    public async Task When_no_article_is_about_the_Concept_none_is_used()
    {
        var wikipedia = new Answers(Jupiters, RomanReligion, "{}");

        var found = await Client(wikipedia).FindAsync("Jupiter", "Roman religion", null, CancellationToken.None, Choosing(0, []));

        Assert.Null(found.Failure);
        Assert.Empty(found.Passages);
        Assert.Equal(2, wikipedia.Asked.Count);
    }

    [Fact]
    public async Task A_name_that_is_an_articles_whole_title_brackets_and_all_takes_that_article()
    {
        var wikipedia = new Answers(Jupiters, RomanReligion, "{}");
        List<ArticleCandidate> offered = [];

        var found = await Client(wikipedia).FindAsync("Jupiter (god)", "Roman religion", null, CancellationToken.None, Choosing(1, offered));

        Assert.Empty(offered);
        Assert.Equal("Jupiter (god)", found.Passages[0].Title);
    }

    /// <summary>Concept, what its name finds, what it finds with the start, and whether to ask.</summary>
    public static TheoryData<string, string, string, bool> Names => new()
    {
        // The only article of exactly that name.
        { "New Hampshire", Found((1, "New Hampshire", "A state."), (2, "New Hampshire primary", "A vote.")), Found((3, "New England Colonies", "Colonies.")), false },
        // The name says itself which article is meant, though others have the name without its brackets.
        { "Jupiter (god)", Jupiters, RomanReligion, false },
        // Another article has the name too.
        { "Jupiter", Jupiters, RomanReligion, true },
        // The title says that the name has other meanings, or the page that lists them was found.
        { "Crema", Found((1, "Crema (dairy product)", "A cream.")), Found((3, "Espresso", "Coffee.")), true },
        { "Mercury", Search.Replace("(planet)", "(x) y").Replace("(element)", "(x) y").Replace("(mythology)", "(x) y"), Found((3, "Metal", "A metal.")), true },
        // Something narrower comes first with the start, and no article has the name at all.
        { "Roasting", Found((1, "Roasting", "A cooking method.")), Found((2, "Coffee roasting", "It changes coffee.")), true },
        { "Heart attack", Found((1, "Myocardial infarction", "Commonly known as a heart attack.")), Found((3, "Heart", "It pumps.")), true },
    };

    [Theory]
    [MemberData(nameof(Names))]
    public async Task Only_a_name_that_leaves_it_open_is_asked_about(string concept, string byName, string near, bool asked)
    {
        List<ArticleCandidate> offered = [];

        await Client(new Answers(byName, near, "{}")).FindAsync(concept, "Start", null, CancellationToken.None, Choosing(1, offered));

        Assert.Equal(asked, offered.Count > 0);
    }

    private const string Busy = """{ "error": { "code": "cirrussearch-too-busy-error" } }""";

    [Fact]
    public async Task A_busy_Wikipedia_is_asked_again()
    {
        var wikipedia = new Answers(Busy, Busy, Search, Article(PlanetArticle));

        var found = await Client(wikipedia).FindAsync("Mercury", null, null, CancellationToken.None);

        Assert.Null(found.Failure);
        Assert.Equal("Mercury (planet)", found.Passages[0].Title);
        Assert.Equal(4, wikipedia.Asked.Count);
    }

    [Fact]
    public async Task One_search_failing_leaves_the_other()
    {
        var wikipedia = new Answers(Search, Busy, Busy, Busy, Article(PlanetArticle));

        var found = await Client(wikipedia).FindAsync("Mercury", "Solar System", null, CancellationToken.None);

        Assert.Null(found.Failure);
        Assert.Equal("Mercury (planet)", found.Passages[0].Title);
    }

    [Fact]
    public async Task The_name_is_looked_for_near_the_start_when_its_own_search_fails()
    {
        string nearStart = Found((3, "Religion in ancient Rome", "Practices."), (4, "Mercury (mythology)", "Mercury is a Roman god."));
        var wikipedia = new Answers(Busy, Busy, Busy, nearStart, "{}");

        var found = await Client(wikipedia).FindAsync("Mercury", "Roman religion", null, CancellationToken.None);

        Assert.Equal("Mercury (mythology)", found.Passages[0].Title);
    }

    [Fact]
    public async Task Wikipedia_busy_for_long_is_unreachable()
    {
        var wikipedia = new Answers(Busy);

        Assert.Equal(SourceUse.Unreachable, (await Client(wikipedia).FindAsync("Mercury", null, null, CancellationToken.None)).Failure);
        Assert.Equal(3, wikipedia.Asked.Count);
    }

    [Fact]
    public async Task Without_an_article_of_that_name_near_the_start_the_name_alone_decides()
    {
        string nearStart = """
            { "query": { "pages": [
              { "pageid": 60, "title": "Vulcan (mythology)", "index": 1, "lastrevid": 6, "extract": "Vulcan is the god of fire." } ] } }
            """;
        var wikipedia = new Answers(Search, nearStart, Article(PlanetArticle));

        var found = await Client(wikipedia).FindAsync("Mercury", "Roman religion", null, CancellationToken.None);

        Assert.Equal("Mercury (planet)", found.Passages[0].Title);
        Assert.Contains("Vulcan (mythology)", found.Passages.Select(p => p.Title));
    }

    [Fact]
    public async Task Asks_only_Wikipedia_naming_the_app_and_its_contact()
    {
        var wikipedia = new Answers(Search, Article(PlanetArticle));

        await Client(wikipedia).FindAsync("Rock & roll", null, null, CancellationToken.None);

        Assert.All(wikipedia.Asked, uri => Assert.Equal("https://en.wikipedia.org/w/api.php", uri.GetLeftPart(UriPartial.Path)));
        Assert.Contains("gsrsearch=Rock%20%26%20roll", wikipedia.Asked[0].Query);
        Assert.All(wikipedia.UserAgents, agent => Assert.Equal($"Lapillos/0.1 (+{Contact})", agent));
    }

    [Fact]
    public async Task Keeps_all_passages_under_the_cap()
    {
        string paragraph = string.Concat(Enumerable.Repeat("Mercury has a thin exosphere. ", 30)).Trim();
        string longArticle = string.Join("\n\n", Enumerable.Repeat(paragraph, 40));

        var found = await Client(new Answers(Search, Article(longArticle))).FindAsync("Mercury", null, null, CancellationToken.None);

        Assert.InRange(found.Passages.Sum(p => p.Text.Length), WikipediaClient.MaxCharacters - 1_000, WikipediaClient.MaxCharacters);
        Assert.All(found.Passages, p => Assert.InRange(p.Text.Length, 1, 1_000));
        Assert.All(found.Passages, p => Assert.EndsWith(".", p.Text));
        Assert.Equal(Enumerable.Range(1, found.Passages.Count), found.Passages.Select(p => p.Number));
    }

    [Fact]
    public async Task A_question_brings_the_part_of_a_long_article_that_may_answer_it()
    {
        string filler = string.Concat(Enumerable.Repeat("Mercury has a thin exosphere. ", 30)).Trim();
        string article = string.Join("\n\n", Enumerable.Repeat(filler, 40)) + "\n\n== Exploration ==\nTwo spacecraft have visited it.";

        var plain = await Client(new Answers(Search, Article(article))).FindAsync("Mercury", null, null, CancellationToken.None);
        var asked = await Client(new Answers(Search, Article(article)))
            .FindAsync("Mercury", null, "Has any spacecraft been there?", CancellationToken.None);

        Assert.DoesNotContain(plain.Passages, p => p.Heading == "Exploration");
        Assert.Contains(asked.Passages, p => p.Text == "Two spacecraft have visited it.");
        Assert.Null(asked.Passages[0].Heading);
        Assert.InRange(asked.Passages.Sum(p => p.Text.Length), 1, WikipediaClient.MaxCharacters);
    }

    [Fact]
    public async Task Only_disambiguation_pages_is_nothing_suitable()
    {
        string search = """
            { "query": { "pages": [
              { "pageid": 10, "title": "Mercury", "index": 1, "lastrevid": 1,
                "extract": "Mercury may refer to:", "pageprops": { "disambiguation": "" } } ] } }
            """;

        var found = await Client(new Answers(search)).FindAsync("Mercury", null, null, CancellationToken.None);

        Assert.Null(found.Failure);
        Assert.Empty(found.Passages);
    }

    [Fact]
    public async Task No_results_is_nothing_suitable()
    {
        var found = await Client(new Answers("""{ "batchcomplete": true }""")).FindAsync("Zzxq", null, null, CancellationToken.None);

        Assert.Null(found.Failure);
        Assert.Empty(found.Passages);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "{}", SourceUse.Unreachable)]
    [InlineData(HttpStatusCode.TooManyRequests, "{}", SourceUse.Limited)]
    [InlineData(HttpStatusCode.OK, """{ "error": { "code": "ratelimited" } }""", SourceUse.Limited)]
    [InlineData(HttpStatusCode.OK, """{ "error": { "code": "internal_api_error" } }""", SourceUse.Unreachable)]
    [InlineData(HttpStatusCode.OK, "<html>not json</html>", SourceUse.Unreachable)]
    public async Task A_failed_search_says_why(HttpStatusCode status, string body, SourceUse failure)
    {
        var found = await Client(new Answers((status, body))).FindAsync("Mercury", null, null, CancellationToken.None);

        Assert.Equal(failure, found.Failure);
        Assert.Empty(found.Passages);
    }

    [Fact]
    public async Task Redirects_are_not_followed()
    {
        var redirect = new Answers((HttpStatusCode.Found, "")) { Location = new("https://example.com/w/api.php") };

        var found = await Client(redirect).FindAsync("Mercury", null, null, CancellationToken.None);

        Assert.Equal(SourceUse.Unreachable, found.Failure);
        Assert.Single(redirect.Asked);
    }

    [Fact]
    public async Task Too_slow_says_so()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        var found = await Client(new Answers(Search) { Delay = TimeSpan.FromSeconds(10) }).FindAsync("Mercury", null, null, limit.Token);

        Assert.Equal(SourceUse.TooSlow, found.Failure);
    }

    [Fact]
    public async Task A_search_that_takes_too_long_is_sent_once_more()
    {
        var wikipedia = new Answers(Search, Article(PlanetArticle)) { Lost = 1 };

        var found = await Hasty(wikipedia).FindAsync("Mercury", null, null, CancellationToken.None);

        Assert.Null(found.Failure);
        Assert.Equal("Mercury (planet)", found.Passages[0].Title);
        Assert.Equal(3, wikipedia.Asked.Count);
        Assert.Equal(wikipedia.Asked[0], wikipedia.Asked[1]);
    }

    [Fact]
    public async Task A_search_that_never_answers_is_sent_twice_and_no_more()
    {
        var wikipedia = new Answers(Search) { Lost = 9 };

        Assert.Equal(SourceUse.TooSlow, (await Hasty(wikipedia).FindAsync("Mercury", null, null, CancellationToken.None)).Failure);
        Assert.Equal(2, wikipedia.Asked.Count);
    }

    [Fact]
    public async Task Waiting_for_another_request_does_not_count_against_a_search()
    {
        // The last search waits its turn for longer than one try may take. An answer comes well within that, on a busy computer too.
        var wikipedia = new Answers(Search, Article(PlanetArticle)) { Delay = TimeSpan.FromMilliseconds(300) };
        var client = new WikipediaClient(Contact, NullLogger<WikipediaClient>.Instance, wikipedia, searchTry: TimeSpan.FromSeconds(1));

        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => client.FindAsync("Mercury", null, null, CancellationToken.None)));

        Assert.Equal(12, wikipedia.Asked.Count);
    }

    private static WikipediaClient Hasty(HttpMessageHandler wikipedia) =>
        new(Contact, NullLogger<WikipediaClient>.Instance, wikipedia, searchTry: TimeSpan.FromMilliseconds(100));

    [Fact]
    public async Task Without_the_article_the_introductions_are_used()
    {
        var found = await Client(new Answers((HttpStatusCode.OK, Search), (HttpStatusCode.ServiceUnavailable, "")))
            .FindAsync("Mercury", null, null, CancellationToken.None);

        Assert.Equal(["Mercury (planet)", "Mercury (element)", "Freddie Mercury"], found.Passages.Select(p => p.Title));
        Assert.Equal("2002", found.Passages[0].Locator);
    }

    [Fact]
    public async Task Asks_one_question_at_a_time()
    {
        var wikipedia = new Answers(Search, Article(PlanetArticle), Search, Article(PlanetArticle)) { Delay = TimeSpan.FromMilliseconds(30) };
        var client = Client(wikipedia);

        await Task.WhenAll(client.FindAsync("Mercury", null, null, CancellationToken.None), client.FindAsync("Mercury", null, null, CancellationToken.None));

        Assert.Equal(4, wikipedia.Asked.Count);
        Assert.Equal(1, wikipedia.MostAtOnce);
    }

    [Fact]
    public async Task An_image_comes_with_its_credit_as_plain_text()
    {
        var found = await Client(new Answers(Image(
            "https://upload.wikimedia.org/a/960px-Planet.jpg?utm_source=x",
            """
            <p><a href=\"//x\">Ann &amp; Bo</a>\n</p><p><br></p>Something else
            """))).ImageAsync("Planet.jpg", "Mercury (planet)", CancellationToken.None);

        Assert.Equal(
            ("Mercury (planet)", "https://upload.wikimedia.org/a/960px-Planet.jpg", 960, 720, "Ann & Bo", "CC BY-SA 3.0"),
            (found!.Title, found.Url, found.Width, found.Height, found.Author, found.Licence));
    }

    [Fact]
    public async Task A_thumbnail_from_wikimedias_thumbnail_host_is_kept()
    {
        string url = "https://thumb.wikimedia.org/wikipedia/commons/thumb/a/ab/Planet.jpg/960px-Planet.jpg";

        var found = await Client(new Answers(Image(url, "Ann"))).ImageAsync("Planet.jpg", "Mercury", CancellationToken.None);

        Assert.Equal(url, found?.Url);
    }

    [Theory]
    [InlineData("https://example.com/a.jpg")]
    [InlineData("https://commons.wikimedia.org/a.jpg")]
    [InlineData("http://upload.wikimedia.org/a.jpg")]
    [InlineData("https://upload.wikimedia.org:8443/a.jpg")]
    [InlineData("https://ann@upload.wikimedia.org/a.jpg")]
    public async Task An_image_from_anywhere_but_wikimedias_image_host_is_left_out(string url) =>
        Assert.Null(await Client(new Answers(Image(url, "Ann"))).ImageAsync("Planet.jpg", "Mercury", CancellationToken.None));

    [Fact]
    public async Task An_image_not_found_is_left_out()
    {
        var missing = Client(new Answers("""{ "query": { "pages": [ { "title": "File:Planet.jpg", "missing": true } ] } }"""));

        Assert.Null(await missing.ImageAsync("Planet.jpg", "Mercury", CancellationToken.None));
    }

    private static string Image(string url, string author) => $$"""
        { "query": { "pages": [ { "title": "File:Planet.jpg", "missing": true, "known": true, "imageinfo": [ {
          "thumburl": "{{url}}", "thumbwidth": 960, "thumbheight": 720,
          "extmetadata": { "Artist": { "value": "{{author}}" }, "LicenseShortName": { "value": "CC BY-SA 3.0" } } } ] } ] } }
        """;

    [Fact]
    public async Task Sound_film_and_pdfs_from_commons_with_a_licence_are_kept_and_nothing_else()
    {
        string[] pages =
        [
            Media("Bird.ogg", "audio/ogg", "https://upload.wikimedia.org/c/Bird.ogg"),
            Media("Leaf.jpg", "image/jpeg", "https://upload.wikimedia.org/c/Leaf.jpg"),
            Media("Song.mid", "audio/midi", "https://upload.wikimedia.org/c/Song.mid"),
            Media("Local.ogg", "audio/ogg", "https://upload.wikimedia.org/c/Local.ogg", repository: "local"),
            Media("Away.webm", "video/webm", "https://evil.example/Away.webm"),
            Media("Free.webm", "video/webm", "https://upload.wikimedia.org/c/Free.webm", licence: false),
            Media("Growth.webm", "video/webm", "https://upload.wikimedia.org/c/Growth.webm"),
            Media("Paper.pdf", "application/pdf", "https://upload.wikimedia.org/c/Paper.pdf"),
            Media("More.ogg", "audio/ogg", "https://upload.wikimedia.org/c/More.ogg"),
        ];
        var answers = new Answers($$"""{ "query": { "pages": [ {{string.Join(", ", pages)}} ] } }""");

        var found = await Client(answers).MediaAsync("Leaf", CancellationToken.None);

        Assert.Equal(
            [("Bird.ogg", AssetKind.Audio, "audio/ogg"), ("Growth.webm", AssetKind.Video, "video/webm"), ("Paper.pdf", AssetKind.Document, "application/pdf")],
            found.Select(m => (m.Key, m.Kind, m.MediaType)));
        Assert.All(found, m => Assert.Equal(("Leaf", "CC BY-SA 4.0", "Ann", WikipediaSource.Id), (m.Title, m.Licence, m.Author, m.SourceId)));
        Assert.Contains("generator=images", answers.Asked.Single().Query);
    }

    [Fact]
    public async Task An_article_without_files_has_no_sound_film_or_pdfs()
    {
        Assert.Empty(await Client(new Answers("""{ "batchcomplete": true }""")).MediaAsync("Leaf", CancellationToken.None));
        Assert.Empty(await Client(new Answers((HttpStatusCode.InternalServerError, ""))).MediaAsync("Leaf", CancellationToken.None));
    }

    private static string Media(string file, string mime, string url, string repository = "shared", bool licence = true)
    {
        string licensed = licence ? """, "LicenseShortName": { "value": "CC BY-SA 4.0" }""" : "";
        return $$"""
            { "title": "File:{{file}}", "missing": true, "known": true, "imagerepository": "{{repository}}", "imageinfo": [ {
              "url": "{{url}}", "mime": "{{mime}}", "width": 0, "height": 0,
              "extmetadata": { "Artist": { "value": "Ann" }{{licensed}} } } ] }
            """;
    }

    [Fact]
    public void Links_are_built_from_the_title_and_revision()
    {
        Assert.Equal("https://en.wikipedia.org/wiki/AC%2FDC_%28band%29", WikipediaClient.ArticleUrl("AC/DC (band)"));
        Assert.Equal("https://en.wikipedia.org/w/index.php?oldid=1234", WikipediaClient.RevisionUrl(1234));
    }

    private static WikipediaClient Client(Answers answers) => new(Contact, NullLogger<WikipediaClient>.Instance, answers);

    /// <summary>Answers each request with the next of its replies.</summary>
    private class Answers(params (HttpStatusCode Status, string Body)[] replies) : HttpMessageHandler
    {
        private int _next;
        private int atOnce;

        public Answers(params string[] bodies) : this([.. bodies.Select(b => (HttpStatusCode.OK, b))]) { }

        public List<Uri> Asked { get; } = [];
        public List<string> UserAgents { get; } = [];
        public int MostAtOnce { get; private set; }
        public TimeSpan Delay { get; init; }
        public Uri? Location { get; init; }
        /// <summary>How many of the first requests are never answered.</summary>
        public int Lost { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            MostAtOnce = Math.Max(MostAtOnce, Interlocked.Increment(ref atOnce));
            try
            {
                Asked.Add(request.RequestUri!);
                UserAgents.Add(request.Headers.UserAgent.ToString());
                await Task.Delay(Asked.Count <= Lost ? Timeout.InfiniteTimeSpan : Delay, ct);
                var (status, body) = replies[Math.Min(_next++, replies.Length - 1)];
                var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                if (Location is not null)
                {
                    response.Headers.Location = Location;
                }

                return response;
            }
            finally
            {
                Interlocked.Decrement(ref atOnce);
            }
        }
    }
}
