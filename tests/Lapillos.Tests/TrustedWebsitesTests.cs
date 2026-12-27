using System.Net;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lapillos.Tests;

/// <summary>Trusted websites as a Source, with the provider's search and the pages in memory. Nothing here goes online.</summary>
public class TrustedWebsitesTests
{
    private static readonly SourceQuery Query = new("Plate tectonics", null, null, 12_000);

    private static readonly TrustedWebsitesSettings OpenAi =
        new(["britannica.com", "usgs.gov"], "OpenAI", "gpt-test", "sk-test", Live: false, Scripted: false);

    [Fact]
    public void It_is_off_unless_switched_on() => Assert.Null(TrustedWebsitesSettings.From(Settings()));

    [Fact]
    public void It_searches_the_default_sites_with_the_first_provider_that_has_a_key()
    {
        var settings = TrustedWebsitesSettings.From(Settings(
            ("Sources:Websites:Enabled", "true"), ("Anthropic:ApiKey", "a-key"), ("Anthropic:Model", "claude-test")))!;

        Assert.Equal(TrustedWebsitesSettings.DefaultSites, settings.Sites);
        Assert.Equal(("Anthropic", "claude-test", "a-key"), (settings.Provider, settings.Model, settings.ApiKey));
    }

    [Fact]
    public void Its_own_sites_and_search_model_can_be_named()
    {
        var settings = TrustedWebsitesSettings.From(Settings(
            ("Sources:Websites:Enabled", "true"), ("Sources:Websites:Sites", "Britannica.com, usgs.gov britannica.com"),
            ("Sources:Websites:SearchWith", "openai"), ("Sources:Websites:Model", "gpt-cheap"),
            ("OpenAI:ApiKey", "sk"), ("OpenAI:Model", "gpt-test"), ("Anthropic:ApiKey", "a"), ("Anthropic:Model", "c")))!;

        Assert.Equal(["britannica.com", "usgs.gov"], settings.Sites);
        Assert.Equal(("OpenAI", "gpt-cheap"), (settings.Provider, settings.Model));
    }

    [Fact]
    public void It_refuses_to_start_with_settings_it_cant_use()
    {
        var refused = Assert.Throws<SettingsException>(() => TrustedWebsitesSettings.From(Settings(
            ("Sources:Websites:Enabled", "true"), ("Sources:Websites:Sites", "https://britannica.com/science, .gov"))));

        Assert.Contains("\"https://britannica.com/science\", which isn't a domain", refused.Message);
        Assert.Contains("\".gov\", which isn't a domain", refused.Message);
        Assert.Contains("neither OpenAI:ApiKey nor Anthropic:ApiKey is set", refused.Message);

        refused = Assert.Throws<SettingsException>(() => TrustedWebsitesSettings.From(Settings(
            ("Sources:Websites:Enabled", "true"), ("Sources:Websites:SearchWith", "Gemini"), ("Gemini:ApiKey", "g"))));
        Assert.Contains("Sources:Websites:SearchWith is \"Gemini\"", refused.Message);
    }

    [Theory]
    [InlineData("https://www.britannica.com/science/plate-tectonics", true)]
    [InlineData("https://britannica.com/science", true)]
    [InlineData("https://pubs.usgs.gov/gip/dynamic/", true)]
    [InlineData("http://www.britannica.com/science", false)]
    [InlineData("https://britannica.com.example.org/science", false)]
    [InlineData("https://notbritannica.com/science", false)]
    [InlineData("https://britannica.com:8443/science", false)]
    [InlineData("https://user@britannica.com/science", false)]
    public void Only_https_pages_on_a_trusted_site_or_its_subdomains_are_allowed(string address, bool allowed) => Assert.Equal(allowed, OpenAi.Allows(new Uri(address)));

    [Fact]
    public async Task OpenAI_is_asked_for_a_search_kept_to_the_sites_and_its_answer_read()
    {
        var provider = new Recorder(Recorder.Json(new
        {
            output = new object[]
            {
                new { type = "web_search_call", action = new { type = "search", sources = new[] { new { type = "url", url = "https://usgs.gov/plates" } } } },
                new
                {
                    type = "message",
                    content = new[]
                    {
                        new
                        {
                            type = "output_text",
                            text = "https://www.britannica.com/science/plate-tectonics\nhttps://usgs.gov/plates",
                            annotations = Array.Empty<object>(),
                        },
                    },
                },
            },
            usage = new { input_tokens = 900, output_tokens = 40, input_tokens_details = new { cached_tokens = 100 }, output_tokens_details = new { reasoning_tokens = 10 } },
        }));

        var found = await WebSearch.For(OpenAi, provider).SearchAsync(new("Plate tectonics", null, "how plates move", OpenAi.Sites, 3), CancellationToken.None);

        Assert.Equal(["https://www.britannica.com/science/plate-tectonics", "https://usgs.gov/plates"], found.Pages);
        Assert.Equal(new ModelUsage("OpenAI", "gpt-test", 900, 40, 100, 10, WebSearches: 1), found.Usage);
        var request = Assert.Single(provider.Requests);
        Assert.Equal(("https://api.openai.com/v1/responses", "Bearer sk-test"), (request.Uri, request.Headers["authorization"]));
        var tool = request.Body!["tools"]![0]!;
        Assert.Equal("web_search", tool["type"]!.GetValue<string>());
        Assert.Equal(["britannica.com", "usgs.gov"], tool["filters"]!["allowed_domains"]!.AsArray().Select(d => d!.GetValue<string>()));
        Assert.False(tool["external_web_access"]!.GetValue<bool>());
        Assert.Equal(WebSearch.MaxSearches, request.Body["max_tool_calls"]!.GetValue<int>());
        Assert.False(request.Body["store"]!.GetValue<bool>());
        Assert.Contains("\"Plate tectonics\"", request.Body["input"]!.GetValue<string>());
        Assert.Contains("\"how plates move\"", request.Body["input"]!.GetValue<string>());
    }

    [Fact]
    public async Task Anthropic_is_asked_for_a_search_kept_to_the_sites_and_its_answer_read()
    {
        var settings = Anthropic;
        var provider = new Recorder(Recorder.Json(new
        {
            content = new object[]
            {
                new { type = "server_tool_use", id = "s1", name = "web_search" },
                new
                {
                    type = "web_search_tool_result",
                    content = new[] { new { type = "web_search_result", url = "https://www.britannica.com/science/plate-tectonics", title = "Plate tectonics" } },
                },
                new { type = "text", text = "https://usgs.gov/plates" },
            },
            usage = new { input_tokens = 1200, output_tokens = 30, cache_read_input_tokens = 0, server_tool_use = new { web_search_requests = 1 } },
        }));

        var found = await WebSearch.For(settings, provider).SearchAsync(new("Plate tectonics", null, null, settings.Sites, 3), CancellationToken.None);

        Assert.Equal(["https://usgs.gov/plates", "https://www.britannica.com/science/plate-tectonics"], found.Pages);
        Assert.Equal(new ModelUsage("Anthropic", "claude-test", 1200, 30, 0, WebSearches: 1), found.Usage);
        var request = Assert.Single(provider.Requests);
        Assert.Equal(("https://api.anthropic.com/v1/messages", "a-key", "2023-06-01"),
            (request.Uri, request.Headers["x-api-key"], request.Headers["anthropic-version"]));
        var tool = request.Body!["tools"]![0]!;
        Assert.Equal(("web_search_20250305", 2), (tool["type"]!.GetValue<string>(), tool["max_uses"]!.GetValue<int>()));
        Assert.Equal(["britannica.com", "usgs.gov"], tool["allowed_domains"]!.AsArray().Select(d => d!.GetValue<string>()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task OpenAIs_searches_are_counted_and_not_the_pages_it_opened(int searches)
    {
        object[] opened = [new { type = "web_search_call", status = "completed", action = new { type = "open_page", url = "https://usgs.gov/plates" } }];
        var provider = new Recorder(Recorder.Json(new
        {
            output = Enumerable.Repeat<object>(new { type = "web_search_call", status = "completed", action = new { type = "search" } }, searches).Concat(opened),
            usage = new { input_tokens = 900, output_tokens = 40 },
        }));

        Assert.Equal(new ModelUsage("OpenAI", "gpt-test", 900, 40, WebSearches: searches), await UsageAsync(OpenAi, provider));
    }

    [Fact]
    public async Task OpenAIs_search_that_failed_is_counted_even_with_no_tokens_given()
    {
        var provider = new Recorder(Recorder.Json(new
        {
            status = "failed",
            output = new[] { new { type = "web_search_call", status = "failed", action = new { type = "search" } } },
        }));

        Assert.Equal(new ModelUsage("OpenAI", "gpt-test", 0, 0, WebSearches: 1), await UsageAsync(OpenAi, provider));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Anthropics_own_count_of_searches_is_taken(int searches)
    {
        var provider = new Recorder(Recorder.Json(new
        {
            content = Array.Empty<object>(),
            usage = new { input_tokens = 1200, output_tokens = 30, server_tool_use = new { web_search_requests = searches } },
        }));

        Assert.Equal(new ModelUsage("Anthropic", "claude-test", 1200, 30, WebSearches: searches), await UsageAsync(Anthropic, provider));
    }

    [Fact]
    public async Task Anthropics_search_that_failed_counts_only_if_it_says_it_charged()
    {
        // One search answered and was charged for, and the next failed, which Anthropic doesn't charge for.
        var provider = new Recorder(Recorder.Json(new
        {
            content = new object[]
            {
                new { type = "web_search_tool_result", content = Array.Empty<object>() },
                new { type = "web_search_tool_result", content = new { type = "web_search_tool_result_error", error_code = "unavailable" } },
            },
            usage = new { input_tokens = 1200, output_tokens = 30, server_tool_use = new { web_search_requests = 1 } },
        }));

        Assert.Equal(new ModelUsage("Anthropic", "claude-test", 1200, 30, WebSearches: 1), await UsageAsync(Anthropic, provider));
    }

    [Fact]
    public async Task A_search_the_provider_refuses_is_reported_without_its_body()
    {
        var provider = new Recorder(Recorder.Json("{\"error\":\"echo of sk-test\"}", HttpStatusCode.TooManyRequests));

        var failed = await Assert.ThrowsAsync<WebSearchException>(() =>
            WebSearch.For(OpenAi, provider).SearchAsync(new("X", null, null, OpenAi.Sites, 3), CancellationToken.None));

        Assert.Equal(SourceUse.Limited, failed.Failure);
        Assert.DoesNotContain("sk-test", failed.Message);
    }

    [Fact]
    public void A_pages_words_are_read_without_its_menus_scripts_or_links()
    {
        var (title, parts) = WebPageText.Read("""
            <html><head><title>Fallback</title><meta property="og:title" content="Plate tectonics &amp; you"></head>
            <body><nav><a href="/">Home</a> Menu</nav><header>Site header</header>
            <main><h1>Plate tectonics</h1><p>The <a href="https://evil.example">plates</a> of Earth's crust move.</p>
            <script>steal()</script><style>p{}</style>
            <h2>History</h2><p>Wegener proposed continental drift.</p><!-- hidden -->
            <aside>Advert</aside><form><input name=q></form></main>
            <footer>Footer</footer></body></html>
            """);

        Assert.Equal("Plate tectonics & you", title);
        Assert.Equal(
            [("Plate tectonics", "The plates of Earth's crust move."), ("History", "Wegener proposed continental drift.")],
            parts.Select(p => (p.Heading, p.Text)));
    }

    [Fact]
    public void A_long_part_is_cut_into_pieces_a_citation_can_point_at()
    {
        string paragraph = $"<p>{string.Join(' ', Enumerable.Repeat("rock", 400))}</p>";
        var (_, parts) = WebPageText.Read($"<body><h2>Rocks</h2>{paragraph}{paragraph}</body>");

        Assert.Equal(2, parts.Count);
        Assert.All(parts, p => Assert.True(p.Text.Length <= WebPageText.MaxPart));
        Assert.All(parts, p => Assert.Equal("Rocks", p.Heading));
    }

    [Fact]
    public async Task It_reads_only_pages_on_the_sites_and_cites_their_best_parts()
    {
        var search = new FixedSearch(
            "https://evil.example.com/plates", "https://www.britannica.com/science/plate-tectonics#history",
            "https://usgs.gov/plates", "http://usgs.gov/insecure", "https://www.britannica.com/science/plate-tectonics");
        var pages = new FixedPages
        {
            ["https://www.britannica.com/science/plate-tectonics"] = """
                <title>Plate tectonics | Britannica</title><main><p>Plate tectonics is the theory of Earth's moving plates.</p>
                <h2>Cooking</h2><p>Nothing about the topic here.</p>
                <h2>Plate boundaries</h2><p>Where tectonics plates meet, mountains rise.</p></main>
                """,
            ["https://usgs.gov/plates"] = "<title>Plates</title><body><p>USGS on the plates.</p></body>",
        };
        var used = new List<ModelUsage>();

        var found = await Source(search, pages).FindAsync(Query with { Used = used.Add }, CancellationToken.None);

        Assert.Null(found.Failure);
        Assert.Equal(["https://www.britannica.com/science/plate-tectonics", "https://usgs.gov/plates"], pages.Asked);
        Assert.Equal(
            [
                (1, "Plate tectonics | Britannica", null, "https://www.britannica.com/science/plate-tectonics", "www.britannica.com"),
                (2, "Plate tectonics | Britannica", "Plate boundaries", "https://www.britannica.com/science/plate-tectonics", "www.britannica.com"),
                (3, "Plates", null, "https://usgs.gov/plates", "usgs.gov"),
            ],
            found.Passages.Select(p => (p.Number, p.Title, p.Heading, SourceCatalog.LinkOf(p), p.Byline)));
        Assert.All(found.Passages, p => Assert.Equal((TrustedWebsitesSource.Id, Presentation.Prose), (p.SourceId, p.Presentation)));
        Assert.Equal([search.Usage], used);
    }

    [Fact]
    public async Task A_search_that_fails_counts_what_it_used_and_writes_without_it()
    {
        var spent = new ModelUsage("OpenAI", "gpt-test", 10, 0);
        var used = new List<ModelUsage>();
        var source = Source(new FailingSearch(new WebSearchException("down", SourceUse.Unreachable, spent)), new FixedPages());

        var found = await source.FindAsync(Query with { Used = used.Add }, CancellationToken.None);

        Assert.Equal(SourceUse.Unreachable, found.Failure);
        Assert.Equal([spent], used);
    }

    [Fact]
    public async Task No_page_found_is_nothing_suitable_and_no_page_read_is_unreachable()
    {
        Assert.Equal((null, 0), Summary(await Source(new FixedSearch(), new FixedPages()).FindAsync(Query, CancellationToken.None)));
        Assert.Equal((SourceUse.Unreachable, 0),
            Summary(await Source(new FixedSearch("https://usgs.gov/gone"), new FixedPages()).FindAsync(Query, CancellationToken.None)));
    }

    [Fact]
    public async Task A_redirect_is_followed_only_to_a_trusted_site()
    {
        var site = new Recorder(
            () => Redirect("https://usgs.gov/moved"),
            () => Redirect("https://evil.example.com/"),
            () => new(HttpStatusCode.OK) { Content = new StringContent("<p>Never read</p>", Encoding.UTF8, "text/html") });

        var page = await new WebPages("test@example.com", site).GetAsync(new("https://usgs.gov/plates"), OpenAi.Allows, CancellationToken.None);

        Assert.Null(page);
        Assert.Equal(["https://usgs.gov/plates", "https://usgs.gov/moved"], site.Requests.Select(r => r.Uri));
        Assert.Contains("Lapillos/0.1", site.Requests[0].Headers["user-agent"]);
    }

    [Fact]
    public async Task Only_html_is_read()
    {
        var site = new Recorder(() => new(HttpStatusCode.OK) { Content = new StringContent("%PDF", Encoding.UTF8, "application/pdf") });

        Assert.Null(await new WebPages("test@example.com", site).GetAsync(new("https://usgs.gov/a.pdf"), OpenAi.Allows, CancellationToken.None));
    }

    [Fact]
    public void A_link_is_kept_only_to_a_site_this_server_trusts()
    {
        ISettingsLinkedSource source = Source(new FixedSearch(), new FixedPages());

        Assert.True(source.MayLinkTo("https://www.britannica.com/science"));
        Assert.False(source.MayLinkTo("https://evil.example.com/"));
        Assert.False(source.MayLinkTo(null));
    }

    [Fact]
    public async Task Through_the_server_a_journey_writes_from_it_and_cites_its_pages()
    {
        await using var app = await RunningApp.StartAsync("--Sources:Websites:Scripted", "true");

        var sources = await app.Client.GetFromJsonAsync<JsonElement>("/api/sources");
        var websites = sources.GetProperty("sources").EnumerateArray().Single(s => s.GetProperty("id").GetString() == "websites");
        Assert.Equal("Trusted websites", websites.GetProperty("name").GetString());
        Assert.Contains("britannica.com", websites.GetProperty("includes").EnumerateArray().Select(s => s.GetString()));

        var journey = await (await app.Client.PostAsJsonAsync("/api/journeys", new { concept = "Widgets", sources = new[] { "websites" } }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var (id, root) = (journey.GetProperty("id").GetString(), journey.GetProperty("rootId").GetString());
        string stream = await (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null)).Content.ReadAsStringAsync();

        Assert.Contains("{\"sourceId\":\"websites\",\"use\":\"Cited\"}", stream);
        var sections = await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/concepts/{root}/sections");
        var passage = sections[0].GetProperty("passages")[0];
        Assert.Equal(
            ("websites", "https://plato.stanford.edu/scripted/Widgets", "Widgets | Scripted site"),
            (passage.GetProperty("sourceId").GetString(), passage.GetProperty("link").GetString(), passage.GetProperty("title").GetString()));
    }

    [Fact]
    public async Task An_imported_journey_keeps_a_pages_link_only_where_this_server_trusts_its_site()
    {
        await using var app = await RunningApp.StartAsync("--Sources:Websites:Scripted", "true", "--Sources:Websites:Sites", "plato.stanford.edu");
        var journey = await (await app.Client.PostAsJsonAsync("/api/journeys", new { concept = "Widgets", sources = new[] { "websites" } }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var (id, root) = (journey.GetProperty("id").GetString(), journey.GetProperty("rootId").GetString());
        await (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null)).Content.ReadAsStringAsync();
        string file = await app.Client.GetStringAsync($"/api/journeys/{id}/export");

        // The same file, as if another server had trusted another site.
        string elsewhere = file.Replace("https://plato.stanford.edu/scripted/Widgets", "https://elsewhere.example.org/scripted/Widgets", StringComparison.Ordinal);
        foreach (var (content, link) in new[] { (file, "https://plato.stanford.edu/scripted/Widgets"), (elsewhere, null) })
        {
            var imported = await (await app.Client.PostAsync("/api/journeys/import", new StringContent(content, Encoding.UTF8, "application/json")))
                .Content.ReadFromJsonAsync<JsonElement>();
            string importedRoot = imported.GetProperty("concepts")[0].GetProperty("id").GetString()!;
            var sections = await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{imported.GetProperty("id").GetString()}/concepts/{importedRoot}/sections");
            var passage = sections[0].GetProperty("passages")[0];
            Assert.Equal(link, passage.GetProperty("link").GetString());
            Assert.Contains("A scripted passage from a trusted website", passage.GetProperty("text").GetString());
        }
    }

    private static TrustedWebsitesSettings Anthropic => OpenAi with { Provider = "Anthropic", Model = "claude-test", ApiKey = "a-key" };

    private static async Task<ModelUsage?> UsageAsync(TrustedWebsitesSettings settings, Recorder provider) =>
        (await WebSearch.For(settings, provider).SearchAsync(new("Plate tectonics", null, null, settings.Sites, 3), CancellationToken.None)).Usage;

    private static (SourceUse?, int) Summary(SourceFinding found) => (found.Failure, found.Passages.Count);

    private static HttpResponseMessage Redirect(string to) => new(HttpStatusCode.Found) { Headers = { Location = new Uri(to) } };

    private static TrustedWebsitesSource Source(IWebSearch search, IWebPages pages) =>
        new(OpenAi, search, pages, NullLogger<TrustedWebsitesSource>.Instance);

    private static IConfiguration Settings(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))).Build();

    private sealed class FixedSearch(params string[] pages) : IWebSearch
    {
        public ModelUsage Usage { get; } = new("OpenAI", "gpt-test", 500, 20);

        public Task<WebSearchResult> SearchAsync(WebSearchQuery query, CancellationToken ct) => Task.FromResult(new WebSearchResult(pages, Usage));
    }

    private sealed class FailingSearch(WebSearchException failure) : IWebSearch
    {
        public Task<WebSearchResult> SearchAsync(WebSearchQuery query, CancellationToken ct) => throw failure;
    }

    private sealed class FixedPages : Dictionary<string, string>, IWebPages
    {
        public List<string> Asked { get; } = [];

        public Task<WebPage?> GetAsync(Uri url, Func<Uri, bool> allowed, CancellationToken ct)
        {
            lock (Asked)
            {
                Asked.Add(url.AbsoluteUri);
            }

            return Task.FromResult(allowed(url) && TryGetValue(url.AbsoluteUri, out string? html) ? new WebPage(url, html) : null);
        }
    }
}
