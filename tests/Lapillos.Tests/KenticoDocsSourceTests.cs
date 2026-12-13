using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Lapillos;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lapillos.Tests;

/// <summary>Kentico's documentation as a Source, against an MCP server in memory. Nothing here goes online.</summary>
public class KenticoDocsSourceTests
{
    private static readonly SourceQuery Query = new("Content types", null, null, 12_000);

    [Fact]
    public async Task It_asks_the_search_tool_over_mcp_and_links_each_passage_to_its_page()
    {
        var server = new FakeMcpServer
        {
            Tool = (_, _) => FakeMcpServer.Results(
                new { title = "Content types", section = "Reusable content", url = "https://docs.kentico.com/developers-and-admins/development/content-types#reusable", content = "Reusable content types hold content for many channels." },
                new { title = "Create content types", url = "https://docs.kentico.com/guides/content-types", content = "A guide to making one." }),
        };

        var found = await Source(server).FindAsync(Query with { Question = "reusable content" }, CancellationToken.None);

        Assert.Null(found.Failure);
        var (name, arguments) = Assert.Single(server.Calls);
        Assert.Equal(("kentico_docs_search", "Content types: reusable content"), (name, arguments["query"]!.GetValue<string>()));
        Assert.Equal(
            [
                (1, "Content types", "Reusable content", "Reusable content types hold content for many channels.",
                    "https://docs.kentico.com/developers-and-admins/development/content-types#reusable"),
                (2, "Create content types", (string?)null, "A guide to making one.", "https://docs.kentico.com/guides/content-types"),
            ],
            found.Passages.Select(p => (p.Number, p.Title, p.Heading, p.Text, SourceCatalog.LinkOf(p))));
        Assert.All(found.Passages, p => Assert.Equal((KenticoDocsSource.Id, Presentation.Prose), (p.SourceId, p.Presentation)));
        Assert.All(server.Requests, r => Assert.Equal("https://docs.kentico.com/mcp", r.Uri.ToString()));
    }

    /// <summary>The shape docs.kentico.com/mcp answers in: one text block holding a JSON array.</summary>
    [Fact]
    public async Task It_reads_the_live_servers_answer_with_each_page_in_contentUrl()
    {
        var server = new FakeMcpServer
        {
            Tool = (_, _) => FakeMcpServer.Text(JsonSerializer.Serialize(new[]
            {
                new { title = "Content hub", content = "Content hub provides a way to manage content.", contentUrl = "https://docs.kentico.com/documentation/business-users/content-hub.html" },
                new { title = "Content hub folders", content = "Folders organize content items.", contentUrl = "https://docs.kentico.com/documentation/business-users/content-hub/content-hub-folders.html" },
            })),
        };

        var found = await Source(server).FindAsync(Query, CancellationToken.None);

        Assert.Equal(
            [
                ("Content hub", "https://docs.kentico.com/documentation/business-users/content-hub.html"),
                ("Content hub folders", "https://docs.kentico.com/documentation/business-users/content-hub/content-hub-folders.html"),
            ],
            found.Passages.Select(p => (p.Title, SourceCatalog.LinkOf(p))));
    }

    [Fact]
    public async Task It_reads_an_answer_sent_as_server_sent_events()
    {
        var server = new FakeMcpServer
        {
            AsEvents = true,
            Tool = (_, _) => FakeMcpServer.Results(new { title = "Channels", url = "https://docs.kentico.com/x/channels", content = "Websites and email." }),
        };

        var found = await Source(server).FindAsync(Query, CancellationToken.None);

        Assert.Equal("Channels", Assert.Single(found.Passages).Title);
    }

    [Fact]
    public async Task Links_lead_only_to_pages_on_docs_kentico_com()
    {
        var server = new FakeMcpServer
        {
            Tool = (_, _) => FakeMcpServer.Results(
                new { title = "Elsewhere", url = "https://evil.example/docs", content = "One." },
                new { title = "Look-alike", url = "https://docs.kentico.com.evil.example/a", content = "Two." },
                new { title = "Plain http", url = "http://docs.kentico.com/a", content = "Three." },
                new { title = "With a user", url = "https://me@docs.kentico.com/a", content = "Four." },
                new { title = "Up and out", url = "https://docs.kentico.com/a/%2e%2e//evil.example", content = "Five." },
                new { title = "Script", url = "javascript:alert(1)", content = "Six." }),
        };

        var found = await Source(server).FindAsync(Query, CancellationToken.None);

        Assert.Equal(6, found.Passages.Count);
        Assert.All(found.Passages, p => Assert.Null(SourceCatalog.LinkOf(p)));
        Assert.All(found.Passages, p => Assert.Null(p.ItemKey));
    }

    [Fact]
    public async Task Titles_and_headings_are_one_line_with_no_address_and_text_keeps_within_its_limits()
    {
        var server = new FakeMcpServer
        {
            Tool = (_, _) => FakeMcpServer.Results(
            [
                new { title = "Go to https://evil.example now", section = "A\nB", url = "https://docs.kentico.com/guides/widgets", content = new string('w', 9_000) },
                .. Enumerable.Range(1, 10).Select(n => (object)new { title = $"Page {n}", url = $"https://docs.kentico.com/p{n}", content = "Short." }),
            ]),
        };

        var found = await Source(server).FindAsync(Query with { MaxCharacters = 4_012 }, CancellationToken.None);

        var first = found.Passages[0];
        Assert.Equal(("Widgets", "A B", KenticoDocsSource.MaxPassageCharacters), (first.Title, first.Heading, first.Text.Length));
        // The rest fit within the share of the budget it was given.
        Assert.Equal(3, found.Passages.Count);

        var many = await Source(new FakeMcpServer
        {
            Tool = (_, _) => FakeMcpServer.Results([.. Enumerable.Range(1, 10).Select(n => (object)new { title = $"Page {n}", content = "Short." })]),
        }).FindAsync(Query, CancellationToken.None);
        Assert.Equal(KenticoDocsSource.MaxPassages, many.Passages.Count);
    }

    [Fact]
    public async Task Plain_text_results_are_read_by_their_heading_and_the_address_in_them()
    {
        var server = new FakeMcpServer
        {
            Tool = (_, _) => FakeMcpServer.Text(
                "# Page builder\nSource: https://docs.kentico.com/developers/page-builder\nWidgets go in zones.\n---\n# Forms\nForms collect data.",
                "Just words, with no heading."),
        };

        var found = await Source(server).FindAsync(Query, CancellationToken.None);

        Assert.Equal(
            [
                ("Page builder", "https://docs.kentico.com/developers/page-builder"),
                ("Forms", (string?)null),
                ("Kentico documentation", null),
            ],
            found.Passages.Select(p => (p.Title, SourceCatalog.LinkOf(p))));
        Assert.Contains("Widgets go in zones.", found.Passages[0].Text);
    }

    [Fact]
    public async Task Structured_content_is_read_first()
    {
        var server = new FakeMcpServer
        {
            Tool = (_, _) => new JsonObject
            {
                ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = "Ignored." }),
                ["structuredContent"] = new JsonObject
                {
                    ["items"] = new JsonArray(new JsonObject
                    {
                        ["name"] = "Taxonomies", ["link"] = "/developers/taxonomies", ["snippet"] = "Tags for content.",
                    }),
                },
            },
        };

        var found = await Source(server).FindAsync(Query, CancellationToken.None);

        var passage = Assert.Single(found.Passages);
        Assert.Equal(("Taxonomies", "Tags for content.", "https://docs.kentico.com/developers/taxonomies"),
            (passage.Title, passage.Text, SourceCatalog.LinkOf(passage)));
    }

    [Fact]
    public async Task A_tool_error_or_an_unreachable_server_writes_without_it()
    {
        var failed = await Source(new FakeMcpServer
        {
            Tool = (_, _) => new JsonObject
            {
                ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = "Search is down." }), ["isError"] = true,
            },
        }).FindAsync(Query, CancellationToken.None);
        var down = await Source(new FakeMcpServer { Instead = new(HttpStatusCode.ServiceUnavailable) }).FindAsync(Query, CancellationToken.None);
        var limited = await Source(new FakeMcpServer { Instead = new(HttpStatusCode.TooManyRequests) }).FindAsync(Query, CancellationToken.None);

        Assert.Equal((SourceUse.Unreachable, SourceUse.Unreachable), (failed.Failure, down.Failure));
        Assert.Contains(limited.Failure, new SourceUse?[] { SourceUse.Limited, SourceUse.Unreachable });
    }

    [Fact]
    public async Task A_redirect_is_not_followed()
    {
        var redirect = new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("https://evil.example/mcp") } };
        var server = new FakeMcpServer { Instead = redirect };

        var found = await Source(server).FindAsync(Query, CancellationToken.None);

        Assert.Equal(SourceUse.Unreachable, found.Failure);
        Assert.All(server.Requests, r => Assert.Equal("docs.kentico.com", r.Uri.Host));
    }

    [Fact]
    public async Task An_answer_larger_than_it_takes_is_refused()
    {
        var server = new FakeMcpServer
        {
            Tool = (_, _) => FakeMcpServer.Results(new { title = "Huge", content = new string('x', McpTools.MaxResponseBytes) }),
        };

        var found = await Source(server).FindAsync(Query, CancellationToken.None);

        Assert.Equal(SourceUse.Unreachable, found.Failure);
    }

    [Fact]
    public async Task Only_the_tools_it_was_given_are_called()
    {
        var server = new FakeMcpServer();
        var tools = new McpTools(KenticoDocsSettings.Server, new HashSet<string> { "kentico_docs_search" }, NullLoggerFactory.Instance, server);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            tools.CallAsync("kentico_docs_fetch", new Dictionary<string, object?>(), CancellationToken.None));
        Assert.Empty(server.Requests);
    }

    [Theory]
    [InlineData("/documentation/page", true)]
    [InlineData("/guides/a-guide#before-you-start", true)]
    [InlineData("//evil.example/a", false)]
    [InlineData("/a/../b", false)]
    [InlineData("/a/..", false)]
    [InlineData("relative", false)]
    [InlineData("/a b", false)]
    [InlineData("/a?x=1", false)]
    [InlineData("/a\\b", false)]
    public void A_page_path_is_kept_only_in_a_shape_a_link_can_be_built_from(string path, bool kept) =>
        Assert.Equal(kept, KenticoDocsSource.IsPath(path));

    [Fact]
    public void It_is_off_unless_switched_on_and_a_setting_that_isnt_true_or_false_stops_the_server()
    {
        Assert.Null(KenticoDocsSettings.From(Settings()));
        Assert.Null(KenticoDocsSettings.From(Settings(("Sources:KenticoDocs:Enabled", "false"))));
        Assert.Equal(new KenticoDocsSettings(new Uri("https://docs.kentico.com/mcp"), false),
            KenticoDocsSettings.From(Settings(("Sources:KenticoDocs:Enabled", "true"))));
        Assert.True(KenticoDocsSettings.From(Settings(("Sources:KenticoDocs:Scripted", "true")))!.Scripted);

        var refused = Assert.Throws<SettingsException>(() => KenticoDocsSettings.From(Settings(("Sources:KenticoDocs:Enabled", "yes"))));
        Assert.Contains("Sources:KenticoDocs:Enabled is \"yes\"", refused.Message);
    }

    [Fact]
    public async Task Through_the_server_it_is_offered_only_when_switched_on()
    {
        await using var off = await RunningApp.StartAsync();
        var offered = await off.Client.GetFromJsonAsync<JsonElement>("/api/sources");
        Assert.Equal(["wikipedia"], offered.GetProperty("sources").EnumerateArray().Select(s => s.GetProperty("id").GetString()));

        // Asked for anyway, it is left out.
        var started = await (await off.Client.PostAsJsonAsync("/api/journeys", new { concept = "Widgets", sources = new[] { "kentico-docs", "wikipedia" } }))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(["wikipedia"], started.GetProperty("sources").EnumerateArray().Select(s => s.GetString()));
    }

    [Fact]
    public async Task Through_the_server_a_journey_writes_from_it_and_cites_its_pages()
    {
        await using var app = await RunningApp.StartAsync("--Sources:KenticoDocs:Scripted", "true");

        var sources = await app.Client.GetFromJsonAsync<JsonElement>("/api/sources");
        var kentico = sources.GetProperty("sources").EnumerateArray().Single(s => s.GetProperty("id").GetString() == "kentico-docs");
        Assert.Equal(
            ("Kentico documentation", "Public", "docs.kentico.com"),
            (kentico.GetProperty("name").GetString(), kentico.GetProperty("data").GetProperty("kind").GetString(),
                kentico.GetProperty("linkHosts")[0].GetString()));

        var journey = await (await app.Client.PostAsJsonAsync("/api/journeys", new { concept = "Widgets", sources = new[] { "kentico-docs" } }))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(["kentico-docs"], journey.GetProperty("sources").EnumerateArray().Select(s => s.GetString()));
        Assert.False(journey.GetProperty("useWikipedia").GetBoolean());
        var (id, root) = (journey.GetProperty("id").GetString(), journey.GetProperty("rootId").GetString());

        var stream = await (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null)).Content.ReadAsStringAsync();

        Assert.Contains("{\"sourceId\":\"kentico-docs\",\"use\":\"Cited\"}", stream);
        var sections = await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/concepts/{root}/sections");
        Assert.Equal("kentico-docs", sections[0].GetProperty("sources")[0].GetProperty("sourceId").GetString());
        var passage = sections[0].GetProperty("passages")[0];
        Assert.Equal(
            ("kentico-docs", "KenticoDocs", "https://docs.kentico.com/documentation/scripted-page", "Prose"),
            (passage.GetProperty("sourceId").GetString(), passage.GetProperty("source").GetString(),
                passage.GetProperty("link").GetString(), passage.GetProperty("presentation").GetString()));
        Assert.Equal(passage.GetProperty("link").GetString(), passage.GetProperty("articleUrl").GetString());
        Assert.Equal(JsonValueKind.Null, passage.GetProperty("licence").ValueKind);
    }

    private static KenticoDocsSource Source(FakeMcpServer server) => new(
        new McpTools(KenticoDocsSettings.Server, new HashSet<string> { KenticoDocsSource.SearchTool }, NullLoggerFactory.Instance, server),
        NullLogger<KenticoDocsSource>.Instance);

    private static IConfiguration Settings(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))).Build();
}
