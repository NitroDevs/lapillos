using System.Net;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lapillos.Tests;

/// <summary>
/// A made-up library, answered by hand in the shape of Zotero's Web API v3, so that the tests never go online.
/// </summary>
public class ZoteroClientTests
{
    private static object Reference(
        string key, string title, string? abstractNote = null, string? citationKey = null, string? extra = null,
        string date = "2024-03-01", string itemType = "journalArticle", string[]? tags = null,
        string[]? lastNames = null) => new
        {
            key,
            version = 7,
            data = new
            {
                key,
                version = 7,
                itemType,
                title,
                abstractNote,
                citationKey,
                extra,
                date,
                creators = (lastNames ?? []).Select(n => new { creatorType = "author", firstName = "A.", lastName = n }),
                tags = (tags ?? []).Select(t => new { tag = t }),
            },
        };

    private static object Child(string key, string type, string parent, string? contentType = null, string? note = null) => new
    {
        key,
        version = 3,
        data = new { key, version = 3, itemType = type, parentItem = parent, contentType, note },
    };

    private static string Json(params object[] items) => JsonSerializer.Serialize(items);

    /// <summary>
    /// A paper found by its own record, one found through its PDF, a note of the reader's, a book with one author and
    /// a pinned Better BibTeX key, and a fourth reference that is one too many.
    /// </summary>
    private static Library Shelf() => new()
    {
        ["items?q="] = Json(
            Reference("AAAA1111", "Concrete that heals itself", "Bacteria in concrete close cracks.", "smith2024concrete",
                lastNames: ["Smith", "Jones"]),
            Child("PDF22222", "attachment", "BBBB2222", "application/pdf"),
            Child("NOTE3333", "note", "AAAA1111", note: "My private thoughts about self-healing concrete."),
            Reference("CCCC3333", "Roman concrete", "Lime clasts let Roman concrete heal.",
                extra: "tex.note: x\nCitation Key: lee2023roman", date: "2023", lastNames: ["Lee"]),
            Reference("DDDD4444", "One too many", "Not wanted.", lastNames: ["Park", "Kim", "Wu"])),
        ["items?itemKey="] = Json(
            Reference("BBBB2222", "Healing agents", null, "chen2022healing", lastNames: ["Chen", "Ito", "Diaz"])),
    };

    [Theory]
    [InlineData("journalArticle", "publicationTitle", "Journal of  Trust", "Smith, 2024 · Journal of Trust")]
    [InlineData("bookSection", "bookTitle", "A History of News", "Smith, 2024 · A History of News")]
    [InlineData("conferencePaper", "proceedingsTitle", "Proceedings of CHI", "Smith, 2024 · Proceedings of CHI")]
    [InlineData("book", "publisher", "Reed Press", "Smith, 2024 · Reed Press")]
    [InlineData("thesis", "university", "Larkspur University", "Smith, 2024 · Larkspur University")]
    [InlineData("conferencePaper", "conferenceName", "CHI 2024", "Smith, 2024 · CHI 2024")]
    [InlineData("preprint", "repository", "arXiv", "Smith, 2024 · arXiv")]
    [InlineData("journalArticle", "publicationTitle", "", "Smith, 2024")]
    [InlineData("journalArticle", "publicationTitle", "Journal of Trust", "Journal of Trust", false)]
    public async Task A_byline_says_where_it_was_published_when_Zotero_knows(
        string itemType, string field, string where, string byline, bool signed = true)
    {
        var item = JsonSerializer.SerializeToNode(Reference("AAAA1111", "Concrete", "Bacteria close cracks.",
            date: signed ? "2024" : "", lastNames: signed ? ["Smith"] : []))!;
        item["data"]!["itemType"] = itemType;
        item["data"]![field] = where;

        var found = await Client(new() { ["items?q="] = $"[{item.ToJsonString()}]" }).FindAsync("concrete", null, CancellationToken.None);

        Assert.Equal(byline, Assert.Single(found.Passages).Byline);
    }

    [Fact]
    public async Task What_it_was_published_in_comes_before_who_published_it()
    {
        var item = JsonSerializer.SerializeToNode(Reference("AAAA1111", "Concrete", "Bacteria close cracks.", date: "2024", lastNames: ["Smith"]))!;
        item["data"]!["publisher"] = "Reed Press";
        item["data"]!["bookTitle"] = "A History of Building";

        var found = await Client(new() { ["items?q="] = $"[{item.ToJsonString()}]" }).FindAsync("concrete", null, CancellationToken.None);

        Assert.Equal("Smith, 2024 · A History of Building", Assert.Single(found.Passages).Byline);
    }

    [Fact]
    public async Task Abstracts_of_the_best_three_references_numbered_with_who_wrote_them()
    {
        var library = Shelf();

        var found = await Client(library).FindAsync("self-healing concrete", null, CancellationToken.None);

        Assert.Null(found.Failure);
        Assert.Equal(
            [
                (1, "Concrete that heals itself", "Abstract", "Bacteria in concrete close cracks.", "AAAA1111", "smith2024concrete", "Smith and Jones, 2024"),
                (2, "Roman concrete", "Abstract", "Lime clasts let Roman concrete heal.", "CCCC3333", "lee2023roman", "Lee, 2023"),
            ],
            found.Passages.Select(p => (p.Number, p.Title, p.Heading, p.Text, p.ItemKey!, p.Handle, p.Byline)));
        Assert.All(found.Passages, p => Assert.Equal(ZoteroSource.Id, p.SourceId));
        // The PDF stood for its paper, which has no abstract, so it gives no passage; the note was never read.
        Assert.DoesNotContain(found.Passages, p => p.Text.Contains("private"));
        Assert.Equal(
            ["/users/1234567/items", "/users/1234567/items"],
            library.Asked.Select(u => u.AbsolutePath));
        Assert.Contains("q=self-healing%20concrete", library.Asked[0].Query);
        // Zotero refuses a sort it doesn't know, such as "relevance", with 400, and so would every search.
        Assert.DoesNotContain("sort=", library.Asked[0].Query);
        Assert.Contains("itemKey=BBBB2222", library.Asked[1].Query);
        Assert.All(library.Asked, u => Assert.Equal("api.zotero.org", u.Host));
        Assert.All(library.Keys, k => Assert.Equal("read-only-key", k));
        Assert.All(library.Versions, v => Assert.Equal("3", v));
    }

    [Fact]
    public async Task With_full_text_on_the_parts_of_the_pdf_about_the_question_follow_the_abstract()
    {
        string filler = string.Join(" ", Enumerable.Repeat("Unrelated words about the weather and the sea.", 20));
        string text = $"{filler}\n\nSpores of Bacillus survive for decades inside the cement paste.\n\n{filler}";
        var library = new Library
        {
            ["items?q="] = Json(Reference("AAAA1111", "Concrete that heals itself", "Bacteria close cracks.", lastNames: ["Smith"])),
            ["items/AAAA1111/children"] = Json(
                Child("SNAP1111", "attachment", "AAAA1111", "text/html"),
                Child("PDF11111", "attachment", "AAAA1111", "application/pdf")),
            ["items/PDF11111/fulltext"] = JsonSerializer.Serialize(new { content = text, indexedPages = 9, totalPages = 9 }),
        };

        var found = await Client(library, fullText: true).FindAsync("concrete", "how long do the spores last", CancellationToken.None);

        Assert.Equal(["Abstract", "Full text"], found.Passages.Select(p => p.Heading));
        Assert.Contains("Spores of Bacillus survive", found.Passages[1].Text);
        Assert.True(found.Passages.Sum(p => p.Text.Length) <= ZoteroClient.MaxCharacters);
    }


    [Fact]
    public async Task The_best_matches_come_first_not_the_last_changed()
    {
        var library = new Library
        {
            // Zotero lists the last changed first.
            ["items?q="] = Json(
                Reference("AAAA1111", "Budget notes for the team", "Churn came up once in passing."),
                Reference("BBBB2222", "Retention dashboards", "Charts of monthly figures."),
                Reference("CCCC3333", "Office move", "Where the desks go."),
                Reference("DDDD4444", "Predicting customer churn with survival models",
                    "We model churn as time to event.", tags: ["churn", "survival analysis"])),
        };

        var found = await Client(library).FindAsync("customer churn", "which models predict it", CancellationToken.None);

        Assert.Equal(
            ["Predicting customer churn with survival models", "Budget notes for the team", "Retention dashboards"],
            found.Passages.Select(p => p.Title));
    }

    [Fact]
    public async Task Tags_count_toward_the_match()
    {
        var library = new Library
        {
            ["items?q="] = Json(
                Reference("AAAA1111", "Quarterly report", "Numbers."),
                Reference("BBBB2222", "Field notes", "Observations.", tags: ["basalt", "volcanology"]),
                Reference("CCCC3333", "Garden plan", "Beds."),
                Reference("DDDD4444", "Shopping list", "Bread.")),
        };

        var found = await Client(library).FindAsync("basalt", null, CancellationToken.None);

        Assert.Equal("Field notes", found.Passages[0].Title);
    }

    [Fact]
    public async Task When_the_whole_name_finds_nothing_its_words_are_searched_for_each_on_its_own()
    {
        var library = new Library
        {
            ["items?q=Predictive%20churn%20modeling"] = "[]",
            ["items?q=predictive"] = Json(Reference("AAAA1111", "Predictive maintenance of pumps", "Pumps fail.")),
            ["items?q=churn"] = Json(
                Reference("BBBB2222", "Churn in subscription businesses", "Why customers leave."),
                Reference("CCCC3333", "Predictive churn scores", "Scoring each customer by how likely they are to leave.")),
            ["items?q=modeling"] = "[]",
        };

        var found = await Client(library).FindAsync("Predictive churn modeling", null, CancellationToken.None);

        Assert.Null(found.Failure);
        Assert.Equal("Predictive churn scores", found.Passages[0].Title);
        Assert.Equal(3, found.Passages.Count);
        Assert.Equal(
            ["q=Predictive%20churn%20modeling", "q=predictive", "q=churn", "q=modeling"],
            library.Asked.Select(u => u.Query.Split('&')[0].TrimStart('?')));
        Assert.Empty(library.Refused);
    }

    [Fact]
    public async Task Short_capitals_are_searched_for_and_common_words_are_not()
    {
        var library = new Library { ["items?q="] = "[]" };

        await Client(library).FindAsync("AI in marketing with them", null, CancellationToken.None);

        Assert.Equal(
            ["q=AI%20in%20marketing%20with%20them", "q=ai", "q=marketing"],
            library.Asked.Select(u => u.Query.Split('&')[0].TrimStart('?')).ToList());
    }

    [Fact]
    public async Task A_one_word_name_that_finds_nothing_is_not_searched_again()
    {
        var library = new Library { ["items?q="] = "[]" };

        await Client(library).FindAsync("Basalt", null, CancellationToken.None);

        Assert.Single(library.Asked);
    }

    /// <summary>
    /// A page saved with the Zotero Connector: its abstract is the page's one-line description, and its text is the
    /// saved snapshot's, as Zotero indexed it.
    /// </summary>
    private static Library SavedPage(string? description)
    {
        string filler = string.Join(" ", Enumerable.Repeat("Cookie settings, newsletter sign-up and the site's menu.", 20));
        return new Library
        {
            ["items?q="] = Json(Reference(
                "WEBP1111", "How brands use AI in marketing", description, itemType: "webpage", lastNames: ["Rivera"])),
            ["items/WEBP1111/children"] = Json(Child("SNAP1111", "attachment", "WEBP1111", "text/html")),
            ["items/SNAP1111/fulltext"] = JsonSerializer.Serialize(new
            {
                content = $"{filler}\n\nRetailers now let a model write the first draft of every product description.\n\n{filler}",
                indexedChars = 7000,
                totalChars = 7000,
            }),
        };
    }

    [Fact]
    public async Task With_full_text_on_a_saved_web_page_gives_its_closest_parts_in_place_of_its_description()
    {
        var library = SavedPage("The latest on AI and marketing.");

        var found = await Client(library, fullText: true).FindAsync("AI in marketing", "product descriptions", CancellationToken.None);

        Assert.Null(found.Failure);
        Assert.Equal("Web page", Assert.Single(found.Passages).Heading);
        Assert.Contains("first draft of every product description", found.Passages[0].Text);
        Assert.Equal("Rivera, 2024", found.Passages[0].Byline);
        Assert.Empty(library.Refused);
    }

    [Fact]
    public async Task A_saved_web_page_without_any_description_is_cited_from_its_text()
    {
        var library = SavedPage(null);

        var found = await Client(library, fullText: true).FindAsync("AI in marketing", "product descriptions", CancellationToken.None);

        Assert.Equal(["Web page"], found.Passages.Select(p => p.Heading));
    }

    [Fact]
    public async Task With_full_text_off_a_saved_web_page_is_never_read()
    {
        var described = SavedPage("The latest on AI and marketing.");
        var bare = SavedPage(null);

        var withDescription = await Client(described).FindAsync("AI in marketing", null, CancellationToken.None);
        var without = await Client(bare).FindAsync("AI in marketing", null, CancellationToken.None);

        // As before: the description is all there is to cite, and a page with none is left out.
        Assert.Equal(("Abstract", "The latest on AI and marketing."), (withDescription.Passages[0].Heading, withDescription.Passages[0].Text));
        Assert.Empty(without.Passages);
        Assert.DoesNotContain(described.Asked.Concat(bare.Asked), u => u.AbsolutePath.Contains("children") || u.AbsolutePath.EndsWith("fulltext"));
    }

    [Fact]
    public async Task A_pdf_is_read_rather_than_the_web_page_saved_beside_it()
    {
        var library = new Library
        {
            ["items?q="] = Json(Reference("AAAA1111", "Concrete", "Bacteria close cracks.", lastNames: ["Smith"])),
            ["items/AAAA1111/children"] = Json(
                Child("SNAP1111", "attachment", "AAAA1111", "text/html"),
                Child("PDF11111", "attachment", "AAAA1111", "application/pdf")),
            ["items/PDF11111/fulltext"] = JsonSerializer.Serialize(new { content = "Concrete heals in weeks.", indexedPages = 1, totalPages = 1 }),
            ["items/SNAP1111/fulltext"] = JsonSerializer.Serialize(new { content = "Concrete publisher's landing page.", indexedChars = 30, totalChars = 30 }),
        };

        var found = await Client(library, fullText: true).FindAsync("concrete", null, CancellationToken.None);

        Assert.Equal(["Abstract", "Full text"], found.Passages.Select(p => p.Heading));
        Assert.DoesNotContain(library.Asked, u => u.AbsolutePath.Contains("SNAP1111"));
    }

    [Theory]
    [InlineData("items?q=x&sort=relevance")]
    [InlineData("items?q=x&qmode=all")]
    [InlineData("items?q=x&limit=101")]
    [InlineData("items?q=x&include=everything")]
    [InlineData("items?q=x&direction=up")]
    public void The_fake_library_refuses_what_Zotero_refuses(string request) => Assert.NotNull(Library.Refusal(new Uri($"https://api.zotero.org/users/1234567/{request}")));

    [Fact]
    public void The_fake_library_takes_what_Zotero_takes() => Assert.Null(Library.Refusal(new Uri(
            "https://api.zotero.org/users/1234567/items?q=x&qmode=everything&limit=50&include=data&sort=dateModified&direction=desc")));

    [Fact]
    public async Task A_reference_whose_pdf_has_no_indexed_text_still_gives_its_abstract()
    {
        var library = new Library
        {
            ["items?q="] = Json(Reference("AAAA1111", "Concrete", "Bacteria close cracks.", lastNames: ["Smith"])),
            ["items/AAAA1111/children"] = Json(Child("PDF11111", "attachment", "AAAA1111", "application/pdf")),
            ["items/PDF11111/fulltext"] = (HttpStatusCode.NotFound, "Not found"),
        };

        var found = await Client(library, fullText: true).FindAsync("concrete", null, CancellationToken.None);

        Assert.Null(found.Failure);
        Assert.Equal("Bacteria close cracks.", Assert.Single(found.Passages).Text);
    }

    [Fact]
    public async Task Nothing_in_the_library_is_no_passages_and_no_failure()
    {
        var found = await Client(new Library { ["items?q="] = "[]" }).FindAsync("basalt", null, CancellationToken.None);

        Assert.Equal((0, null), (found.Passages.Count, found.Failure));
    }

    [Fact]
    public async Task Keys_in_an_unexpected_shape_are_left_out()
    {
        var library = new Library
        {
            ["items?q="] = Json(
                Reference("../../keys", "Odd", "Should not be used."),
                Child("PDF22222", "attachment", "../x", "application/pdf"),
                Reference("AAAA1111", "Fine", "Used.")),
        };

        var found = await Client(library).FindAsync("x", null, CancellationToken.None);

        Assert.Equal("Fine", Assert.Single(found.Passages).Title);
        Assert.Single(library.Asked);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, SourceUse.Limited)]
    [InlineData(HttpStatusCode.ServiceUnavailable, SourceUse.Limited)]
    [InlineData(HttpStatusCode.Forbidden, SourceUse.Unreachable)]
    [InlineData(HttpStatusCode.InternalServerError, SourceUse.Unreachable)]
    [InlineData(HttpStatusCode.Found, SourceUse.Unreachable)]
    public async Task Zoteros_failures_come_back_as_the_reason(HttpStatusCode status, SourceUse failure)
    {
        var library = new Library { ["items?q="] = (status, "{}") };

        var found = await Client(library).FindAsync("concrete", null, CancellationToken.None);

        Assert.Equal(failure, found.Failure);
        Assert.Empty(found.Passages);
        Assert.Single(library.Asked);
    }

    [Fact]
    public async Task Running_out_of_time_is_too_slow()
    {
        var library = new Library { Delay = TimeSpan.FromSeconds(10), ["items?q="] = "[]" };
        using var soon = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        var found = await Client(library).FindAsync("concrete", null, soon.Token);

        Assert.Equal(SourceUse.TooSlow, found.Failure);
    }

    [Fact]
    public async Task When_Zotero_says_back_off_it_is_left_alone_until_then()
    {
        var clock = new Clock();
        var library = new Library { ["items?q="] = "[]", Backoff = 120 };
        var zotero = Client(library, time: clock);

        Assert.Null((await zotero.FindAsync("concrete", null, CancellationToken.None)).Failure);
        Assert.Equal(SourceUse.Limited, (await zotero.FindAsync("concrete", null, CancellationToken.None)).Failure);
        Assert.Single(library.Asked);

        clock.Now = clock.Now.AddSeconds(121);
        Assert.Null((await zotero.FindAsync("concrete", null, CancellationToken.None)).Failure);
        Assert.Equal(2, library.Asked.Count);
    }

    [Fact]
    public void Settings_are_off_when_neither_is_set_and_read_when_both_are()
    {
        Assert.Null(ZoteroSettings.From(Config()));
        Assert.Equal(
            new ZoteroSettings("groups/42", "k", true),
            ZoteroSettings.From(Config(("Zotero:Library", " groups/42 "), ("Zotero:ApiKey", "k"), ("Zotero:FullText", "true"))));
        Assert.False(ZoteroSettings.From(Config(("Zotero:Library", "users/1"), ("Zotero:ApiKey", "k")))!.FullText);
    }

    [Theory]
    [InlineData("users/1", null)]
    [InlineData(null, "k")]
    [InlineData("sean", "k")]
    [InlineData("users/1/items", "k")]
    [InlineData("https://api.zotero.org/users/1", "k")]
    public void Half_set_or_odd_settings_stop_the_app_with_a_reason(string? library, string? key)
    {
        var error = Assert.Throws<SettingsException>(() => ZoteroSettings.From(Config(("Zotero:Library", library), ("Zotero:ApiKey", key))));

        Assert.Contains("Zotero:", error.Message);
        Assert.DoesNotContain("k\"", error.Message);
    }

    private static IConfiguration Config(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => KeyValuePair.Create(v.Key, v.Value))).Build();

    private static ZoteroClient Client(Library library, bool fullText = false, TimeProvider? time = null) =>
        new(new ZoteroSettings("users/1234567", "read-only-key", fullText), NullLogger<ZoteroClient>.Instance, library, time);

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>One reply: a JSON body with 200 OK, or a status and body.</summary>
    private readonly record struct Answer((HttpStatusCode, string) Reply)
    {
        public static implicit operator Answer(string body) => new((HttpStatusCode.OK, body));
        public static implicit operator Answer((HttpStatusCode, string) reply) => new(reply);
    }

    /// <summary>Answers by the start of the path and query asked for, after the library's own part.</summary>
    private sealed class Library : HttpMessageHandler, IEnumerable<KeyValuePair<string, (HttpStatusCode, string)>>
    {
        private readonly Dictionary<string, (HttpStatusCode Status, string Body)> _answers = [];

#pragma warning disable S1144 // Used by the object initializers that set up each library.
        public Answer this[string start]
        {
            set => _answers[start] = value.Reply;
        }
#pragma warning restore S1144

        public List<Uri> Asked { get; } = [];
        /// <summary>Why Zotero would have refused a request, for each one it would have.</summary>
        public List<string> Refused { get; } = [];
        public List<string> Keys { get; } = [];
        public List<string> Versions { get; } = [];
        public TimeSpan Delay { get; init; }
        public int Backoff { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add(request.RequestUri!);
            Keys.Add(string.Join(",", request.Headers.GetValues("Zotero-API-Key")));
            Versions.Add(string.Join(",", request.Headers.GetValues("Zotero-API-Version")));
            await Task.Delay(Delay, ct);
            string asked = request.RequestUri!.PathAndQuery["/users/1234567/".Length..];
            var (status, body) = Refusal(request.RequestUri) is { } refusal
                ? (HttpStatusCode.BadRequest, refusal)
                : _answers.Where(a => asked.StartsWith(a.Key)).MaxBy(a => a.Key.Length).Value is { Body: not null } a
                    ? a
                    : (HttpStatusCode.NotFound, "Not found");
            if (status == HttpStatusCode.BadRequest)
            {
                Refused.Add(body);
            }

            var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            if (Backoff > 0)
            {
                response.Headers.Add("Backoff", Backoff.ToString());
            }

            if ((int)status is >= 300 and < 400)
            {
                response.Headers.Location = new Uri("https://elsewhere.example/");
            }

            return response;
        }

        /// <summary>
        /// What Zotero's Web API v3 refuses with 400, as its documentation (dev/web_api/v3/basics) gives the values it
        /// takes. The fake once took any sort, and every live search failed on sort=relevance.
        /// </summary>
        internal static string? Refusal(Uri uri)
        {
            var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
            string[] sorts =
            [
                "dateAdded", "dateModified", "title", "creator", "itemType", "date", "publisher", "publicationTitle",
                "journalAbbreviation", "language", "accessDate", "libraryCatalog", "callNumber", "rights", "addedBy",
                "numItems",
            ];
            if (query["sort"] is { } sort && !sorts.Contains(sort))
            {
                return $"Invalid 'sort' value '{sort}'";
            }

            if (query["direction"] is { } direction && direction is not ("asc" or "desc"))
            {
                return $"Invalid 'direction' value '{direction}'";
            }

            if (query["qmode"] is { } qmode && qmode is not ("titleCreatorYear" or "everything"))
            {
                return $"Invalid 'qmode' value '{qmode}'";
            }

            string[] includes =
            [
                "bib", "citation", "data", "bibtex", "biblatex", "bookmarks", "coins", "csljson", "csv", "mods", "refer",
                "rdf_bibliontology", "rdf_dc", "rdf_zotero", "ris", "tei", "wikipedia",
            ];
            if (query["include"] is { } include && include.Split(',').FirstOrDefault(i => !includes.Contains(i)) is { } odd)
            {
                return $"Invalid 'include' value '{odd}'";
            }

            if (query["limit"] is { } limit && (!int.TryParse(limit, out int n) || n is < 1 or > 100))
            {
                return $"Invalid 'limit' value '{limit}'";
            }

            if (query["itemKey"] is { } keys && keys.Split(',').Length > 50)
            {
                return "Cannot specify more than 50 item keys";
            }

            return null;
        }

        public IEnumerator<KeyValuePair<string, (HttpStatusCode, string)>> GetEnumerator() =>
            _answers.Select(a => KeyValuePair.Create(a.Key, ((HttpStatusCode, string))a.Value)).GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
