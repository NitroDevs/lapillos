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

    /// <summary>The introductions are cut from Wikipedia's own, as its search gave them in December 2026.</summary>
    public static TheoryData<string, string, string, string, int> Meanings => new()
    {
        // A namesake that tells of the start, though only the name's own search found it.
        {
            "Georgia", "Thirteen colonies",
            Found((1, "Georgia (country)", "Georgia is a country in the Caucasus."), (2, "Georgia (U.S. state)", "Georgia was the last of the original Thirteen Colonies.")),
            Found((3, "Thirteen Colonies", "The Thirteen Colonies were British colonies.")), 2
        },
        // The name's own article stays, though others tell more of the start.
        {
            "New Hampshire", "Thirteen colonies", Found((1, "New Hampshire", "New Hampshire is a state in New England.")),
            Found((2, "New England Colonies", "The New England Colonies, of the Thirteen Colonies, included New Hampshire.")), 1
        },
        // No article has the name, and what it finds shares only its words.
        {
            "Trade and Communication", "Thirteen colonies",
            Found((1, "Nusantao Maritime Trading and Communication Network", "It is a trade and communication network of the Neolithic.")),
            Found((2, "Thirteen Colonies", "The Thirteen Colonies were British colonies.")), 2
        },
        { "Roasting", "Coffee", Found((1, "Roasting", "Roasting is a cooking method.")), Found((2, "Coffee roasting", "Roasting coffee changes it.")), 2 },
        // An article under another name is the right one, and a film of the name is not.
        {
            "Heart attack", "Human heart", Found((1, "Myocardial infarction", "A myocardial infarction, commonly known as a heart attack, is damage.")),
            Found((2, "Heart Attack (2014 film)", "Heart Attack is a film about a human."), (3, "Heart", "The human heart pumps blood.")), 1
        },
        { "Zzxq", "Coffee", Found(), Found((2, "Coffee", "Coffee is a drink.")), 2 },
    };

    [Theory]
    [MemberData(nameof(Meanings))]
    public async Task The_article_fits_both_the_name_and_the_journey(string concept, string start, string byName, string near, int best)
    {
        var wikipedia = new Answers(byName, near, "{}");

        await Client(wikipedia).FindAsync(concept, start, null, CancellationToken.None);

        Assert.Contains($"pageids={best}&", wikipedia.Asked[2].Query + "&");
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

        var found = await Client(wikipedia).FindAsync("Mercury", "Blacksmiths", null, CancellationToken.None);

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

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            MostAtOnce = Math.Max(MostAtOnce, Interlocked.Increment(ref atOnce));
            try
            {
                Asked.Add(request.RequestUri!);
                UserAgents.Add(request.Headers.UserAgent.ToString());
                await Task.Delay(Delay, ct);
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
