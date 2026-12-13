using System.Net;
using System.Text;
using System.Text.Json;
using Lapillos;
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
        string date = "2024-03-01", params string[] lastNames) => new
    {
        key,
        version = 7,
        data = new
        {
            key,
            version = 7,
            itemType = "journalArticle",
            title,
            abstractNote,
            citationKey,
            extra,
            date,
            creators = lastNames.Select(n => new { creatorType = "author", firstName = "A.", lastName = n }),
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
            found.Passages.Select(p => (p.Number, p.Title, p.Heading, p.Text, p.ItemKey!, p.CitationKey, p.Reference)));
        Assert.All(found.Passages, p => Assert.Equal(Source.Zotero, p.Source));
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
        var filler = string.Join(" ", Enumerable.Repeat("Unrelated words about the weather and the sea.", 20));
        var text = $"{filler}\n\nSpores of Bacillus survive for decades inside the cement paste.\n\n{filler}";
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

        Assert.Equal((0, (SourceUse?)null), (found.Passages.Count, found.Failure));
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

        public Answer this[string start]
        {
            get => new(_answers[start]);
            set => _answers[start] = value.Reply;
        }

        public List<Uri> Asked { get; } = [];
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
            var asked = request.RequestUri!.PathAndQuery["/users/1234567/".Length..];
            var (status, body) = _answers.FirstOrDefault(a => asked.StartsWith(a.Key)).Value is { Body: not null } a
                ? a
                : (HttpStatusCode.NotFound, "Not found");
            var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            if (Backoff > 0) response.Headers.Add("Backoff", Backoff.ToString());
            if ((int)status is >= 300 and < 400) response.Headers.Location = new Uri("https://elsewhere.example/");
            return response;
        }

        public IEnumerator<KeyValuePair<string, (HttpStatusCode, string)>> GetEnumerator() =>
            _answers.Select(a => KeyValuePair.Create(a.Key, ((HttpStatusCode, string))a.Value)).GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
