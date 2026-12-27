using System.Net;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lapillos.Tests;

/// <summary>
/// Web pages readers give: which addresses are read at all, what a reply in a Chat cites and says of a page it couldn't
/// have, and keeping a page with a Concept, so that what is written there reads it. Nothing here goes online.
/// </summary>
public sealed class GivenPagesTests : IAsyncDisposable
{
    private const string Article = "https://example.com/news/Munsey";

    private readonly LogRecorder logs = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> prompts = new();
    private readonly List<HttpClient> clients = [];
    private RunningApp? running;

    public async ValueTask DisposeAsync()
    {
        foreach (var client in clients)
        {
            client.Dispose();
        }

        if (running is not null)
        {
            await running.DisposeAsync();
        }
    }

    [Theory]
    [InlineData("https://www.scriptype.com/2022/12/27/detective/", "https://www.scriptype.com/2022/12/27/detective/")]
    [InlineData("http://example.com/a?b=c#part", "https://example.com/a?b=c")]
    [InlineData("https://example.com", "https://example.com/")]
    [InlineData("https://example.com:8443/", null)]
    [InlineData("https://user:secret@example.com/", null)]
    [InlineData("https://localhost/", null)]
    [InlineData("https://intranet/", null)]
    [InlineData("https://printer.local/", null)]
    [InlineData("https://lapillos.internal/", null)]
    [InlineData("https://lapillos.flycast/", null)]
    [InlineData("https://example.com./", null)]
    [InlineData("https://127.0.0.1/", null)]
    [InlineData("https://2130706433/", null)]
    [InlineData("https://0x7f.1/", null)]
    [InlineData("https://[::1]/", null)]
    [InlineData("ftp://example.com/", null)]
    [InlineData("file:///etc/passwd", null)]
    [InlineData("example.com", null)]
    [InlineData(null, null)]
    public void Only_a_page_on_the_public_web_has_an_address(string? given, string? address) =>
        Assert.Equal(address, GivenPages.AddressOf(given));

    [Theory]
    [InlineData("93.184.216.34", true)]
    [InlineData("2606:2800:220:1:248:1893:25c8:1946", true)]
    [InlineData("127.0.0.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.31.0.1", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("::", false)]
    [InlineData("::1", false)]
    [InlineData("::ffff:10.0.0.1", false)]
    [InlineData("::ffff:93.184.216.34", true)]
    [InlineData("64:ff9b::a00:1", false)]
    [InlineData("2002:a00:1::", false)]
    [InlineData("fe80::1", false)]
    [InlineData("fdaa::3", false)]
    [InlineData("ff02::1", false)]
    public void Only_public_addresses_are_connected_to(string address, bool isPublic) =>
        Assert.Equal(isPublic, PublicWeb.IsPublic(IPAddress.Parse(address)));

    [Fact]
    public async Task A_name_that_leads_to_this_computer_is_never_connected_to()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var http = new HttpClient(PublicWeb.Handler());

        await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync($"http://localhost:{((IPEndPoint)listener.LocalEndpoint).Port}/"));

        Assert.False(listener.Pending());
    }

    [Fact]
    public async Task A_redirect_off_the_public_web_is_not_followed()
    {
        var site = new Site(url => url.AbsolutePath == "/moved"
            ? new(HttpStatusCode.Redirect) { Headers = { Location = new("https://169.254.169.254/latest/meta-data") } }
            : new(HttpStatusCode.Redirect) { Headers = { Location = new("http://example.com/plain") } });
        var pages = new GivenPages(new WebPages("test@example.com", site), NullLogger<GivenPages>.Instance);

        Assert.Null(await pages.TitleAsync("https://example.com/moved", CancellationToken.None));
        Assert.Null(await pages.TitleAsync("https://example.com/other", CancellationToken.None));

        Assert.Equal(["https://example.com/moved", "https://example.com/other"], site.Asked);
    }

    [Fact]
    public void Addresses_are_found_in_a_sentence_and_left_out_of_what_to_look_for()
    {
        const string said = "What does https://example.com/a_(b) say of Munsey? See (http://example.org/x), https://example.com/a_(b) and https://localhost/.";

        Assert.Equal(["https://example.com/a_(b)", "https://example.org/x"], GivenPages.AddressesIn(said));
        Assert.DoesNotContain("http", GivenPages.WithoutAddresses(said), StringComparison.Ordinal);
        Assert.Contains("Munsey", GivenPages.WithoutAddresses(said), StringComparison.Ordinal);
    }

    [Fact]
    public void An_underscore_at_the_end_of_an_address_is_part_of_it() =>
        Assert.Equal(["https://example.com/doc?sig=abc_"], GivenPages.AddressesIn("Read https://example.com/doc?sig=abc_, please."));

    [Fact]
    public async Task A_long_page_gives_its_start_and_the_parts_about_what_was_asked_in_order()
    {
        string filler = string.Concat(Enumerable.Repeat("Weather and traffic were ordinary that day. ", 40));
        string html = $"<title>Town news</title><body><h2>Start</h2><p>{filler}</p><h2>Roads</h2><p>{filler}</p>"
            + $"<h2>Detective</h2><p>Richard Munsey retired. {filler}</p><h2>Sport</h2><p>{filler}</p></body>";
        var site = new Site(_ => new(HttpStatusCode.OK) { Content = new StringContent(html, System.Text.Encoding.UTF8, "text/html") });
        var pages = new GivenPages(new WebPages("test@example.com", site), NullLogger<GivenPages>.Instance);

        var found = await pages.FindAsync([Article], "Jeffrey Dahmer", "Who was Richard Munsey?", 4_000, CancellationToken.None);

        Assert.Equal(["Start", "Detective"], found.Passages.Select(p => p.Heading));
        Assert.All(found.Passages, p => Assert.Equal((GivenPages.Id, Article, "example.com", "Town news"), (p.SourceId, p.ItemKey, p.Byline, p.Title)));
        Assert.Equal([1, 2], found.Passages.Select(p => p.Number));
    }

    [Fact]
    public async Task A_page_with_no_part_short_enough_gives_its_start()
    {
        string text = string.Concat(Enumerable.Repeat("Munsey was a detective in Bath. ", 90));
        var found = await PagesOf($"<title>News</title><body><p>{text}</p></body>").FindAsync([Article], "Munsey", null, 1_000, CancellationToken.None);

        var passage = Assert.Single(found.Passages);
        Assert.InRange(passage.Text.Length, 800, 1_000);
        Assert.StartsWith("Munsey was a detective", passage.Text, StringComparison.Ordinal);
        Assert.EndsWith("…", passage.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_page_of_nothing_but_headings_gives_few_Passages_and_their_labels_count()
    {
        string title = new('t', 190);
        string html = $"<title>{title}</title><body>{string.Concat(Enumerable.Range(0, 2_000).Select(n => $"<h2>Part {n}</h2><p>Word {n}</p>"))}</body>";

        Assert.Equal(20, (await PagesOf(html).FindAsync([Article], "Munsey", null, 24_000, CancellationToken.None)).Passages.Count);
        Assert.InRange((await PagesOf(html).FindAsync([Article], "Munsey", null, 1_000, CancellationToken.None)).Passages.Count, 1, 5);
    }

    [Fact]
    public async Task A_page_in_a_character_set_that_isnt_read_is_taken_as_UTF_8()
    {
        var site = new Site(_ =>
        {
            var content = new ByteArrayContent("<title>Old news</title><body><p>Munsey retired.</p></body>"u8.ToArray());
            content.Headers.TryAddWithoutValidation("Content-Type", "text/html; charset=utf-7");
            return new(HttpStatusCode.OK) { Content = content };
        });

        Assert.Equal("Old news", await new GivenPages(new WebPages("test@example.com", site), NullLogger<GivenPages>.Instance)
            .TitleAsync(Article, CancellationToken.None));
    }

    [Fact]
    public async Task Turned_off_no_page_is_read_and_the_Sources_keep_their_whole_share()
    {
        var app = await StartAsync(null, "--Sources:Pages:Enabled", "false");
        var (id, root) = await StartJourneyAsync(app.Client);
        string concept = $"/api/journeys/{id}/concepts/{root}";

        await SayAsync(app.Client, concept, $"What does {Article} say?");

        Assert.Contains($"could not be read: {Article}", prompts.Last(), StringComparison.Ordinal);
        await RefusedAsync(app.Client, concept, Article, HttpStatusCode.UnprocessableEntity, "pagesOff");
        Assert.False(app.Services.GetRequiredService<GivenPages>().IsOn);
    }

    [Fact]
    public async Task Pages_added_at_the_same_time_are_kept_once_and_never_pass_the_most()
    {
        var app = await StartAsync(null, "--Sources:Pages:Scripted", "true", "--WritingLimit:AtOnce", "20", "--WritingLimit:PerPerson:AtOnce", "20");
        var (id, root) = await StartJourneyAsync(app.Client);
        string pages = $"/api/journeys/{id}/concepts/{root}/pages";

        var same = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => app.Client.PostAsJsonAsync(pages, new { url = Article })));
        Assert.Equal([200, 200, 200, 201], same.Select(r => (int)r.StatusCode).Order());

        var many = await Task.WhenAll(Enumerable.Range(0, LinkedPage.Most + 2)
            .Select(n => app.Client.PostAsJsonAsync(pages, new { url = $"https://example.com/{n}" })));
        Assert.Equal(LinkedPage.Most - 1, many.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(3, many.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.Equal(LinkedPage.Most, (await ConceptAsync(app.Client, id)).GetProperty("pages").GetArrayLength());
    }

    [Fact]
    public async Task A_page_named_by_its_host_comes_back_from_a_file()
    {
        const string untitled = "https://www.example.com/untitled";
        var app = await StartAsync(s => s.AddSingleton(PagesOf("<body><p>Munsey retired.</p></body>")));
        var (id, root) = await StartJourneyAsync(app.Client);
        string concept = $"/api/journeys/{id}/concepts/{root}";
        Assert.Equal(HttpStatusCode.Created, (await app.Client.PostAsJsonAsync($"{concept}/pages", new { url = untitled })).StatusCode);
        await app.Client.PostAsJsonAsync($"{concept}/question", new { question = "Who was Munsey?" });

        byte[] file = await app.Client.GetByteArrayAsync($"/api/journeys/{id}/export");
        var imported = await app.Client.PostAsync("/api/journeys/import", new ByteArrayContent(file));

        Assert.True(imported.IsSuccessStatusCode, await imported.Content.ReadAsStringAsync());
        string copy = (await imported.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        var page = Assert.Single((await ConceptAsync(app.Client, copy)).GetProperty("pages").EnumerateArray());
        Assert.Equal((untitled, "www.example.com"), (page.GetProperty("url").GetString(), page.GetProperty("title").GetString()));

        string tooLong = System.Text.Encoding.UTF8.GetString(file)
            .Replace("\"title\": \"www.example.com\"", $"\"title\": \"{new string('t', 201)}\"", StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, (await app.Client.PostAsync("/api/journeys/import", new StringContent(tooLong))).StatusCode);
    }

    [Fact]
    public async Task A_reply_cites_a_page_pasted_in_the_Chat_and_the_page_can_be_kept_with_the_Concept()
    {
        var app = await StartAsync(null, "--Sources:Pages:Scripted", "true", "--Logging:LogLevel:Lapillos", "Information");
        var (id, root) = await StartJourneyAsync(app.Client);
        string concept = $"/api/journeys/{id}/concepts/{root}";

        var reply = await SayAsync(app.Client, concept, $"What does {Article} say?");

        // It is to be drawn on for what the reader asks, whatever the Concept is.
        Assert.Contains("even where that is not about the Concept", prompts.Last(), StringComparison.Ordinal);
        var passage = reply.GetProperty("passages")[0];
        Assert.Equal((GivenPages.Id, Article), (passage.GetProperty("sourceId").GetString(), passage.GetProperty("link").GetString()));
        // Asked again without the address, it is read again.
        Assert.Equal(Article, (await SayAsync(app.Client, concept, "What else?")).GetProperty("passages")[0].GetProperty("link").GetString());
        // The message says which pages it gave, so that one the reply doesn't cite can be added too.
        var said = (await JsonAsync(app.Client, HttpMethod.Get, $"{concept}/chat")).GetProperty("messages")[0];
        Assert.Equal(Article, Assert.Single(said.GetProperty("pages").EnumerateArray()).GetString());
        // Reading a page adds nothing to the Concept by itself.
        Assert.Equal(JsonValueKind.Null, (await ConceptAsync(app.Client, id)).GetProperty("pages").ValueKind);

        var added = await app.Client.PostAsJsonAsync($"{concept}/pages", new { url = Article + "#part" });
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.Client.PostAsJsonAsync($"{concept}/pages", new { url = Article })).StatusCode);
        var page = Assert.Single((await ConceptAsync(app.Client, id)).GetProperty("pages").EnumerateArray());
        Assert.Equal((Article, "Munsey | Scripted site", "Ada"),
            (page.GetProperty("url").GetString(), page.GetProperty("title").GetString(), page.GetProperty("reader").GetString()));

        // A Question there now reads it, though the journey uses no Sources.
        Assert.Contains("\"type\":\"done\"", await (await app.Client.PostAsJsonAsync($"{concept}/question", new { question = "Who was Munsey?" }))
            .Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var section = (await JsonAsync(app.Client, HttpMethod.Get, $"{concept}/sections")).EnumerateArray().Last();
        Assert.Equal(Article, section.GetProperty("passages")[0].GetProperty("link").GetString());
        // The log names its host, and nothing that says what was read.
        Assert.True(logs.Holds("[1]* example.com"));
        Assert.False(logs.Holds("Munsey | Scripted site"));

        // It goes into a file and comes back, with what was written from it.
        byte[] file = await app.Client.GetByteArrayAsync($"/api/journeys/{id}/export");
        var imported = await app.Client.PostAsync("/api/journeys/import", new ByteArrayContent(file));
        Assert.True(imported.IsSuccessStatusCode, await imported.Content.ReadAsStringAsync());
        string copy = (await imported.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        var copied = await ConceptAsync(app.Client, copy);
        Assert.Equal(Article, Assert.Single(copied.GetProperty("pages").EnumerateArray()).GetProperty("url").GetString());
        var copiedSection = (await JsonAsync(app.Client, HttpMethod.Get, $"/api/journeys/{copy}/concepts/{copied.GetProperty("id").GetString()}/sections"))
            .EnumerateArray().Last();
        Assert.Equal(Article, copiedSection.GetProperty("passages")[0].GetProperty("link").GetString());

        // A file may give a topic pages before it is explored, as the example journey does: it is then written from them.
        var before = System.Text.Json.Nodes.JsonNode.Parse(file)!;
        before["concepts"]!.AsArray().First(c => (string?)c!["status"] == "Unexplored")!["pages"] = before["concepts"]![0]!["pages"]!.DeepClone();
        var waiting = await (await app.Client.PostAsync("/api/journeys/import", new StringContent(before.ToJsonString()))).Content.ReadFromJsonAsync<JsonElement>();
        string waits = waiting.GetProperty("concepts").EnumerateArray().First(c => c.GetProperty("status").GetString() == "Unexplored").GetProperty("id").GetString()!;
        string explored = $"/api/journeys/{waiting.GetProperty("id").GetString()}/concepts/{waits}";
        await (await app.Client.PostAsync($"{explored}/explore", null)).Content.ReadAsStringAsync();
        Assert.Equal(Article, (await JsonAsync(app.Client, HttpMethod.Get, $"{explored}/sections"))[0].GetProperty("passages")[0].GetProperty("link").GetString());

        // Taking it away leaves what was written from it.
        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.DeleteAsync($"{concept}/pages/{page.GetProperty("id").GetInt32()}")).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await ConceptAsync(app.Client, id)).GetProperty("pages").ValueKind);
        Assert.Equal(section.GetRawText(), (await JsonAsync(app.Client, HttpMethod.Get, $"{concept}/sections")).EnumerateArray().Last().GetRawText());
    }

    [Fact]
    public async Task A_page_that_cant_be_read_is_said_to_be_so_and_never_added()
    {
        var app = await StartAsync();
        var (id, root) = await StartJourneyAsync(app.Client);
        string concept = $"/api/journeys/{id}/concepts/{root}";

        var reply = await SayAsync(app.Client, concept, "What does https://example.com/missing say?");
        Assert.Equal(0, reply.GetProperty("passages").GetArrayLength());
        Assert.Contains("could not be read: https://example.com/missing", prompts.Last(), StringComparison.Ordinal);
        // Later it is tried again, and only spoken of where it matters.
        await SayAsync(app.Client, concept, "What else?");
        Assert.Contains("given before, could not be read this time: https://example.com/missing", prompts.Last(), StringComparison.Ordinal);
        // An address that is never read is said to be so too.
        await SayAsync(app.Client, concept, "And https://localhost:8080/admin?");
        Assert.Contains("could not be read: https://localhost:8080/admin", prompts.Last(), StringComparison.Ordinal);

        await RefusedAsync(app.Client, concept, "https://example.com/missing", HttpStatusCode.UnprocessableEntity, "pageUnreadable");
        await RefusedAsync(app.Client, concept, "https://169.254.169.254/latest", HttpStatusCode.BadRequest, "pageAddressInvalid");
        await RefusedAsync(app.Client, concept, null, HttpStatusCode.BadRequest, "pageAddressInvalid");
        for (int n = 0; n < LinkedPage.Most; n++)
        {
            Assert.Equal(HttpStatusCode.Created, (await app.Client.PostAsJsonAsync($"{concept}/pages", new { url = $"https://example.com/{n}" })).StatusCode);
        }

        await RefusedAsync(app.Client, concept, "https://example.com/more", HttpStatusCode.Conflict, "pagesFull");
    }

    [Fact]
    public async Task Only_those_who_may_change_a_journey_add_pages_and_a_public_link_shows_none()
    {
        var app = await StartAsync();
        var (id, root) = await StartJourneyAsync(app.Client);
        string concept = $"/api/journeys/{id}/concepts/{root}";
        Assert.Equal(HttpStatusCode.Created, (await app.Client.PostAsJsonAsync($"{concept}/pages", new { url = Article })).StatusCode);
        var other = await AddPersonAsync(app, "Grace", "grace@example.com");
        await app.Client.PutAsJsonAsync($"/api/journeys/{id}/sharing", new { sharing = "read" });

        // They may still have a page read in their own Chat.
        Assert.Equal(1, (await SayAsync(other, concept, $"And {Article}?")).GetProperty("passages").GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync($"{concept}/pages", new { url = Article })).StatusCode);

        string link = (await JsonAsync(app.Client, HttpMethod.Put, $"/api/journeys/{id}/public")).GetProperty("link").GetString()!;
        using var visitor = new HttpClient { BaseAddress = app.Client.BaseAddress };
        string shown = await visitor.GetStringAsync($"/api/public/{link.Split('/')[^1]}");
        Assert.DoesNotContain("example.com", shown, StringComparison.Ordinal);
    }

    private static async Task RefusedAsync(HttpClient client, string concept, string? url, HttpStatusCode status, string code)
    {
        var response = await client.PostAsJsonAsync($"{concept}/pages", new { url });
        Assert.Equal((status, code), (response.StatusCode, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()));
    }

    /// <summary>What reads this HTML at any address.</summary>
    private static GivenPages PagesOf(string html) => new(
        new WebPages("test@example.com", new Site(_ => new(HttpStatusCode.OK) { Content = new StringContent(html, System.Text.Encoding.UTF8, "text/html") })),
        NullLogger<GivenPages>.Instance);

    private Task<RunningApp> StartAsync() => StartAsync(null, "--Sources:Pages:Scripted", "true");

    private async Task<RunningApp> StartAsync(Action<IServiceCollection>? services, params string[] settings)
    {
        running = await RunningApp.StartAsync(
            s =>
            {
                s.AddSingleton<ILoggerProvider>(logs);
                s.AddSingleton<ILanguageModel>(new Prompted(new ScriptedLanguageModel(), prompts));
                services?.Invoke(s);
            },
            [.. settings, "--SignIn:Mode", "Links", "--SignIn:PublicUrl", "http://127.0.0.1"]);
        string token = logs.Newest("SetupLink")!.Split('#')[1];
        await JsonAsync(running.Client, HttpMethod.Post, "/api/invites/accept", new { token, name = "Ada", email = "ada@example.com" });
        return running;
    }

    private async Task<HttpClient> AddPersonAsync(RunningApp app, string name, string email)
    {
        var made = await JsonAsync(app.Client, HttpMethod.Post, "/api/admin/invites", new { role = "reader" });
        var client = new HttpClient { BaseAddress = app.Client.BaseAddress };
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        clients.Add(client);
        await JsonAsync(client, HttpMethod.Post, "/api/invites/accept", new { token = made.GetProperty("link").GetString()!.Split('#')[1], name, email });
        return client;
    }

    private static async Task<(string Id, string Root)> StartJourneyAsync(HttpClient client)
    {
        var journey = await JsonAsync(client, HttpMethod.Post, "/api/journeys", new { concept = "Jeffrey Dahmer" });
        string id = journey.GetProperty("id").GetString()!, root = journey.GetProperty("rootId").GetString()!;
        Assert.Contains("\"type\":\"done\"",
            await (await client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null)).Content.ReadAsStringAsync(), StringComparison.Ordinal);
        return (id, root);
    }

    private static async Task<JsonElement> ConceptAsync(HttpClient client, string id) =>
        (await JsonAsync(client, HttpMethod.Get, $"/api/journeys/{id}")).GetProperty("concepts")[0];

    private static async Task<JsonElement> SayAsync(HttpClient client, string concept, string message)
    {
        var response = await client.PostAsJsonAsync($"{concept}/chat", new { message });
        Assert.Contains("\"type\":\"done\"", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        return (await JsonAsync(client, HttpMethod.Get, $"{concept}/chat")).GetProperty("messages").EnumerateArray().Last();
    }

    private static async Task<JsonElement> JsonAsync(HttpClient client, HttpMethod method, string address, object? body = null)
    {
        using var request = new HttpRequestMessage(method, address) { Content = body is null ? null : JsonContent.Create(body) };
        var response = await client.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private sealed class Site(Func<Uri, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add(request.RequestUri!.AbsoluteUri);
            return Task.FromResult(answer(request.RequestUri));
        }
    }
}
