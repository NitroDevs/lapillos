using System.Net;
using System.Text.Json;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lapillos.Tests;

/// <summary>Trusted MCP servers as a Source, against MCP servers in memory. Nothing here goes online.</summary>
public class TrustedMcpServersTests
{
    private static readonly SourceQuery Query = new("Onboarding", null, "first week", 12_000);

    private static readonly TrustedMcpServer Handbook = new(
        "Handbook", "Company handbook", new("https://handbook.example.com/mcp"), "search_handbook", "q", ["handbook.example.com"],
        "the company's handbook", "secret-token", Scripted: false);

    private static readonly TrustedMcpServer Wiki = new(
        "Wiki", "Team wiki", new("https://wiki.example.com/mcp"), "search", "query", [], "the team's wiki", null, Scripted: false);

    [Fact]
    public void It_is_off_unless_switched_on() => Assert.Null(TrustedMcpServersSettings.From(Settings()));

    [Fact]
    public void Each_server_is_read_from_its_own_section()
    {
        var settings = TrustedMcpServersSettings.From(Settings(
            ("Sources:Mcp:Enabled", "true"),
            ("Sources:Mcp:Servers:Handbook:Name", "Company handbook"),
            ("Sources:Mcp:Servers:Handbook:Url", "https://handbook.example.com/mcp"),
            ("Sources:Mcp:Servers:Handbook:Tool", "search_handbook"),
            ("Sources:Mcp:Servers:Handbook:Argument", "q"),
            ("Sources:Mcp:Servers:Handbook:LinkHosts", "Handbook.example.com"),
            ("Sources:Mcp:Servers:Handbook:Token", "secret-token"),
            ("Sources:Mcp:Servers:Local:Name", "Local notes"),
            ("Sources:Mcp:Servers:Local:Url", "http://localhost:3001/mcp"),
            ("Sources:Mcp:Servers:Local:Tool", "search")))!;

        Assert.Equal(
            [
                ("Company handbook", "https://handbook.example.com/mcp", "search_handbook", "q", "handbook.example.com", "Company handbook", "secret-token"),
                ("Local notes", "http://localhost:3001/mcp", "search", "query", "", "Local notes", null),
            ],
            settings.Servers.OrderBy(s => s.Name).Select(s =>
                (s.Name, s.Url.ToString(), s.Tool, s.Argument, string.Join(",", s.LinkHosts), s.Describe, s.Token)));
    }

    [Fact]
    public void It_refuses_to_start_with_settings_it_cant_use()
    {
        var refused = Assert.Throws<SettingsException>(() => TrustedMcpServersSettings.From(Settings(
            ("Sources:Mcp:Enabled", "true"),
            ("Sources:Mcp:Servers:Bad:Url", "http://handbook.example.com/mcp"),
            ("Sources:Mcp:Servers:Bad:Tool", "search tool"),
            ("Sources:Mcp:Servers:Bad:LinkHosts", "https://handbook.example.com"))));

        Assert.Contains("Sources:Mcp:Servers:Bad:Name is not set", refused.Message);
        Assert.Contains("Sources:Mcp:Servers:Bad:Url must be the server's https address", refused.Message);
        Assert.Contains("Sources:Mcp:Servers:Bad:Tool must name", refused.Message);
        Assert.Contains("isn't a host", refused.Message);

        refused = Assert.Throws<SettingsException>(() => TrustedMcpServersSettings.From(Settings(("Sources:Mcp:Enabled", "true"))));
        Assert.Contains("no server is set under Sources:Mcp:Servers", refused.Message);
    }

    [Fact]
    public async Task Every_server_is_asked_with_its_own_tool_and_token_and_each_passage_names_its_server()
    {
        var handbook = new FakeMcpServer
        {
            Tool = (_, _) => FakeMcpServer.Results(
                new { title = "Your first week", section = "Day one", url = "https://handbook.example.com/first-week", content = "On day one you meet your team." },
                new { title = "Elsewhere", url = "https://evil.example.com/page", content = "A link to a host the server may not link to." }),
        };
        var wiki = new FakeMcpServer
        {
            Tool = (_, _) => FakeMcpServer.Results(new { title = "Onboarding checklist", url = "https://wiki.example.com/onboarding", content = "Laptop, badge, accounts." }),
        };

        var found = await Source((Handbook, handbook), (Wiki, wiki)).FindAsync(Query, CancellationToken.None);

        Assert.Null(found.Failure);
        Assert.Equal(("search_handbook", "Onboarding: first week"), (handbook.Calls.Single().Name, handbook.Calls.Single().Arguments["q"]!.GetValue<string>()));
        Assert.Equal(("search", "Onboarding: first week"), (wiki.Calls.Single().Name, wiki.Calls.Single().Arguments["query"]!.GetValue<string>()));
        Assert.All(handbook.Authorizations, a => Assert.Equal("Bearer secret-token", a));
        Assert.All(wiki.Authorizations, Assert.Null);
        Assert.Equal(
            [
                (1, "Your first week", "Day one", "Company handbook", "https://handbook.example.com/first-week"),
                (2, "Elsewhere", null, "Company handbook", null),
                (3, "Onboarding checklist", null, "Team wiki", null),
            ],
            found.Passages.Select(p => (p.Number, p.Title, p.Heading, p.Byline, SourceCatalog.LinkOf(p))));
        Assert.All(found.Passages, p => Assert.Equal(TrustedMcpServersSource.Id, p.SourceId));
    }

    [Fact]
    public async Task One_server_failing_leaves_the_others_and_all_failing_is_reported()
    {
        var down = new FakeMcpServer { Instead = new HttpResponseMessage(HttpStatusCode.TooManyRequests) };
        var wiki = new FakeMcpServer { Tool = (_, _) => FakeMcpServer.Results(new { title = "Page", content = "Text." }) };

        var found = await Source((Handbook, down), (Wiki, wiki)).FindAsync(Query, CancellationToken.None);
        Assert.Equal((null, "Team wiki"), (found.Failure, Assert.Single(found.Passages).Byline));

        var failed = await Source((Handbook, new FakeMcpServer { Instead = new HttpResponseMessage(HttpStatusCode.TooManyRequests) }))
            .FindAsync(Query, CancellationToken.None);
        Assert.Equal(SourceUse.Limited, failed.Failure);
    }

    [Fact]
    public void A_link_is_kept_only_to_a_host_one_of_this_servers_trusted_servers_names()
    {
        ISettingsLinkedSource source = Source((Handbook, new FakeMcpServer()), (Wiki, new FakeMcpServer()));

        Assert.True(source.MayLinkTo("https://handbook.example.com/first-week"));
        Assert.False(source.MayLinkTo("https://wiki.example.com/onboarding"));
        Assert.False(source.MayLinkTo("http://handbook.example.com/first-week"));
    }

    [Fact]
    public async Task Through_the_server_a_journey_writes_from_it_and_names_each_server()
    {
        await using var app = await RunningApp.StartAsync("--Sources:Mcp:Scripted", "true");

        var sources = await app.Client.GetFromJsonAsync<JsonElement>("/api/sources");
        var mcp = sources.GetProperty("sources").EnumerateArray().Single(s => s.GetProperty("id").GetString() == "mcp");
        Assert.Equal(("Trusted MCP servers", "Scripted MCP server"),
            (mcp.GetProperty("name").GetString(), mcp.GetProperty("includes")[0].GetString()));

        var journey = await (await app.Client.PostAsJsonAsync("/api/journeys", new { concept = "Widgets", sources = new[] { "mcp" } }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var (id, root) = (journey.GetProperty("id").GetString(), journey.GetProperty("rootId").GetString());
        string stream = await (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null)).Content.ReadAsStringAsync();

        Assert.Contains("{\"sourceId\":\"mcp\",\"use\":\"Cited\"}", stream);
        var sections = await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/concepts/{root}/sections");
        var passage = sections[0].GetProperty("passages")[0];
        Assert.Equal(("mcp", "https://docs.example.com/scripted"), (passage.GetProperty("sourceId").GetString(), passage.GetProperty("link").GetString()));
    }

    private static TrustedMcpServersSource Source(params (TrustedMcpServer Server, FakeMcpServer Fake)[] servers) => new(
        new([.. servers.Select(s => s.Server)]),
        server => new McpTools(server.Url, new HashSet<string> { server.Tool }, NullLoggerFactory.Instance,
            servers.Single(s => s.Server == server).Fake, server.Token),
        NullLogger<TrustedMcpServersSource>.Instance);

    private static IConfiguration Settings(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))).Build();
}
