using System.Text.Json;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Lapillos.Tests;

/// <summary>
/// MCP step 2 (ADR 0019): agents search and browse the Sources the app holds, behind <c>Mcp:Sources</c>, the personal ones
/// only through a token that includes personal text, within each Source's limit, and cite what they find by ref.
/// </summary>
public sealed class AgentSourceToolsTests : IAsyncDisposable
{
    /// <summary>Words of the scripted Zotero passages, which come from a personal Source.</summary>
    private const string ZoteroText = "It stands in for a paper in your Zotero library";

    private static readonly string[] SourceTools = ["list_sources", "browse_source", "search_sources"];

    private static readonly string[] On =
        ["--Mcp:Enabled", "true", "--Mcp:Write", "true", "--Mcp:Sources", "true", "--Zotero:Scripted", "true", "--Sources:Plex:Scripted", "true"];

    private readonly List<RunningApp> apps = [];
    private readonly List<IAsyncDisposable> clients = [];
    private readonly List<HttpClient> https = [];

    public async ValueTask DisposeAsync()
    {
        foreach (var client in clients)
        {
            await client.DisposeAsync();
        }

        foreach (var http in https)
        {
            http.Dispose();
        }

        foreach (var app in apps)
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task Without_mcp_sources_the_search_tools_are_neither_listed_nor_callable()
    {
        var app = await StartAsync("--Mcp:Enabled", "true", "--Mcp:Write", "true", "--Zotero:Scripted", "true");
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));

        Assert.DoesNotContain((await mcp.ListToolsAsync()).Select(t => t.Name), SourceTools.Contains);
        Assert.Equal((403, "sourcesRefused"), Refusal(await mcp.CallToolAsync("list_sources", Args(new { }))));
        Assert.False((await app.Client.GetFromJsonAsync<JsonElement>("/api/me")).GetProperty("mcp").GetProperty("sources").GetBoolean());
    }

    [Fact]
    public async Task With_it_any_token_has_the_search_tools_and_the_web_app_is_told()
    {
        var app = await StartAsync(On);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "read"));

        Assert.Subset((await mcp.ListToolsAsync()).Select(t => t.Name).ToHashSet(), SourceTools.ToHashSet());
        Assert.True((await app.Client.GetFromJsonAsync<JsonElement>("/api/me")).GetProperty("mcp").GetProperty("sources").GetBoolean());
    }

    [Fact]
    public async Task Only_sources_the_app_holds_are_listed_and_the_personal_ones_only_with_personal_text()
    {
        var app = await StartAsync([.. On, "--Sources:KenticoDocs:Scripted", "true"]);
        await WaitForPlexAsync(app);
        var plain = await ConnectAsync(app, await TokenAsync(app.Client, "read"));
        var personal = await ConnectAsync(app, await TokenAsync(app.Client, "read", includesPersonal: true));

        // Wikipedia and the Kentico docs are on here, but an agent reaches them itself.
        Assert.Empty(Json(await plain.CallToolAsync("list_sources", Args(new { }))).EnumerateArray());
        var listed = Json(await personal.CallToolAsync("list_sources", Args(new { }))).EnumerateArray().ToList();
        Assert.Equal(["zotero", "plex"], listed.Select(s => s.GetProperty("id").GetString()));
        Assert.All(listed, s => Assert.True(s.GetProperty("personal").GetBoolean()));
        Assert.Equal(BuiltInSourcesLimit, listed[0].GetProperty("perMinute").GetInt32());
        Assert.Equal(JsonValueKind.Null, listed[1].GetProperty("perMinute").ValueKind);
        Assert.DoesNotContain("plex.invalid", listed[1].GetRawText(), StringComparison.Ordinal);

        // Without personal text, a personal Source can be neither browsed nor searched.
        Assert.Equal((404, AgentSourceTools.SourceUnknown), Refusal(await plain.CallToolAsync("browse_source", Args(new { source = "plex" }))));
        Assert.Equal((404, AgentSourceTools.SourceUnknown),
            Refusal(await plain.CallToolAsync("search_sources", Args(new { query = "noir", sources = new[] { "zotero" } }))));
        Assert.Empty(Json(await plain.CallToolAsync("search_sources", Args(new { query = "noir" }))).GetProperty("sources").EnumerateArray());
        Assert.Equal((404, AgentSourceTools.SourceUnknown),
            Refusal(await personal.CallToolAsync("search_sources", Args(new { query = "lava", sources = new[] { "wikipedia" } }))));
    }

    [Fact]
    public async Task A_search_gives_passages_with_refs_and_server_built_links_and_browsing_scopes_it()
    {
        var app = await StartAsync(On);
        await WaitForPlexAsync(app);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "read", includesPersonal: true));

        var libraries = Json(await mcp.CallToolAsync("browse_source", Args(new { source = "plex" }))).EnumerateArray().ToList();
        Assert.Contains(libraries, l => l.GetProperty("name").GetString() == "Films");
        string? films = libraries.Single(l => l.GetProperty("name").GetString() == "Films").GetProperty("key").GetString();

        var found = Json(await mcp.CallToolAsync("search_sources", Args(new { query = "private detective", sources = new[] { "plex" }, within = films })));
        var plex = Assert.Single(found.GetProperty("sources").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, plex.GetProperty("failure").ValueKind);
        var passages = plex.GetProperty("passages").EnumerateArray().ToList();
        Assert.NotEmpty(passages);
        Assert.All(passages, p =>
        {
            Assert.StartsWith("p_", p.GetProperty("ref").GetString(), StringComparison.Ordinal);
            Assert.Equal("personal", p.GetProperty("visibility").GetString());
            Assert.StartsWith("https://app.plex.tv/desktop#!/server/", p.GetProperty("link").GetString(), StringComparison.Ordinal);
        });
        Assert.DoesNotContain(passages, p => p.GetProperty("title").GetString() == "Simon & Garfunkel");

        // Without sources it searches every one this token may, as the Person has chosen no defaults.
        var all = Json(await mcp.CallToolAsync("search_sources", Args(new { query = "detective" })));
        Assert.Equal(["zotero", "plex"], all.GetProperty("sources").EnumerateArray().Select(s => s.GetProperty("id").GetString()));
        Assert.Contains(ZoteroText, all.GetRawText(), StringComparison.Ordinal);

        // within needs the one Source it is in, and an item the token may reach.
        Assert.Equal(400, Refusal(await mcp.CallToolAsync("search_sources", Args(new { query = "noir", within = films }))).Status);
        Assert.Equal(400, Refusal(await mcp.CallToolAsync("search_sources", Args(new { query = "noir", maxCharacters = 100 }))).Status);
    }

    [Fact]
    public async Task A_journey_and_a_concept_choose_and_scope_the_search()
    {
        var app = await StartAsync(On);
        await WaitForPlexAsync(app);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "read", includesPersonal: true));
        var journey = await PostJsonAsync(app.Client, "/api/journeys",
            new { sources = new[] { "wikipedia", "plex" }, anchor = new { sourceId = "plex", itemKey = "item/101" } });
        string id = journey.GetProperty("id").GetString()!, root = journey.GetProperty("rootId").GetString()!;

        var found = Json(await mcp.CallToolAsync("search_sources", Args(new { query = "who directed it", journeyId = id, conceptId = root })));

        var plex = Assert.Single(found.GetProperty("sources").EnumerateArray());
        Assert.Equal("plex", plex.GetProperty("id").GetString());
        Assert.Equal("Chinatown", plex.GetProperty("passages")[0].GetProperty("title").GetString());
        Assert.Equal(400, Refusal(await mcp.CallToolAsync("search_sources", Args(new { query = "noir", conceptId = root }))).Status);
        Assert.Equal(404, Refusal(await mcp.CallToolAsync("search_sources", Args(new { query = "noir", journeyId = id, conceptId = "c999" }))).Status);
    }

    [Fact]
    public async Task A_passage_cited_by_ref_is_filled_in_from_the_search_and_stays_personal()
    {
        var app = await StartAsync(On);
        string token = await TokenAsync(app.Client, "write", includesPersonal: true);
        var mcp = await ConnectAsync(app, token);
        var started = await PostJsonAsync(app.Client, "/api/journeys", new { concept = "Lava", useWikipedia = true, useZotero = false });
        string id = started.GetProperty("id").GetString()!, root = started.GetProperty("rootId").GetString()!;
        var found = Json(await mcp.CallToolAsync("search_sources", Args(new { query = "lava", sources = new[] { "zotero" } })));
        var first = found.GetProperty("sources")[0].GetProperty("passages")[0];

        var added = await mcp.CallToolAsync("add_section", Args(new
        {
            journeyId = id,
            conceptId = root,
            section = new { text = "Lava cools into rock [1].", model = "claude", visibility = "personal", passages = new[] { new { @ref = first.GetProperty("ref").GetString(), number = 1 } } },
        }));

        var passage = Json(added).GetProperty("section").GetProperty("passages")[0];
        Assert.Equal((first.GetProperty("title").GetString(), first.GetProperty("text").GetString(), "zotero", "personal"),
            (passage.GetProperty("title").GetString(), passage.GetProperty("text").GetString(), passage.GetProperty("sourceId").GetString(),
                passage.GetProperty("visibility").GetString()));

        // Another token's ref, or a ref with text of its own, is refused, naming where.
        var other = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        var refused = await other.CallToolAsync("add_section", Args(new
        {
            journeyId = id,
            conceptId = root,
            section = new { text = "Again [1].", model = "claude", visibility = "public", passages = new[] { new { @ref = first.GetProperty("ref").GetString(), number = 1 } } },
        }));
        Assert.Equal((400, "journeyInvalid"), Refusal(refused));
        Assert.Contains("$.passages[0].ref", Text(refused), StringComparison.Ordinal);
        var both = await mcp.CallToolAsync("add_section", Args(new
        {
            journeyId = id,
            conceptId = root,
            section = new { text = "Again [1].", model = "claude", visibility = "public", passages = new[] { new { @ref = first.GetProperty("ref").GetString(), number = 1, text = "Not what Zotero said." } } },
        }));
        Assert.Equal((400, "journeyInvalid"), Refusal(both));
    }

    [Fact]
    public async Task Past_a_sources_limit_a_search_is_refused_with_when_to_try_again()
    {
        var app = await StartAsync([.. On, "--Sources:zotero:Mcp:PerMinute", "1"]);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "read", includesPersonal: true));
        var zotero = Args(new { query = "lava", sources = new[] { "zotero" } });

        Json(await mcp.CallToolAsync("search_sources", zotero));
        var refused = await mcp.CallToolAsync("search_sources", zotero);

        Assert.Equal((429, AgentSourceTools.SourceLimit), Refusal(refused));
        Assert.InRange(JsonSerializer.Deserialize<JsonElement>(Text(refused)).GetProperty("retryAfter").GetInt32(), 1, 60);
        // Plex has no limit of its own.
        Json(await mcp.CallToolAsync("search_sources", Args(new { query = "lava", sources = new[] { "plex" } })));
    }

    // Without the server.

    [Fact]
    public void A_limit_counts_the_last_minute_for_every_source_asked_together()
    {
        var time = new ManualTime();
        var limits = new AgentSourceLimits(Configure(("Sources:zotero:Mcp:PerMinute", "2"), ("Sources:plex:Mcp:PerMinute", "1")), time);

        Assert.Null(limits.TryTake(["zotero", "plex"]));
        Assert.Equal(("plex", 60), limits.TryTake(["zotero", "plex"]));
        // Refusing counted nothing, so Zotero alone still has one.
        Assert.Null(limits.TryTake(["zotero"]));
        Assert.Equal("zotero", limits.TryTake(["zotero"])?.SourceId);
        Assert.Null(limits.TryTake(["git", "mcp"]));

        time.Now += TimeSpan.FromSeconds(61);
        Assert.Null(limits.TryTake(["zotero", "plex"]));
    }

    [Fact]
    public void Limits_come_from_the_manifests_unless_set_and_a_bad_setting_is_named()
    {
        var limits = new AgentSourceLimits(Configure(), new ManualTime());

        Assert.Equal(ZoteroSource.ZoteroAgentSearches, limits.Of("zotero"));
        Assert.Null(limits.Of("plex"));
        Assert.Null(limits.Of("wikipedia"));
        Assert.Equal(5, new AgentSourceLimits(Configure(("Sources:plex:Mcp:PerMinute", "5")), new ManualTime()).Of("plex"));
        Assert.Single(AgentSourceLimits.Problems(Configure(("Sources:zotero:Mcp:PerMinute", "lots"))));
        Assert.Single(AgentSourceLimits.Problems(Configure(("Sources:git:Mcp:PerMinute", "0"))));
        Assert.Empty(AgentSourceLimits.Problems(Configure(("Sources:wikipedia:Mcp:PerMinute", "lots"))));
    }

    [Fact]
    public void A_ref_works_for_an_hour_for_the_token_that_searched()
    {
        var time = new ManualTime();
        var refs = new AgentPassageRefs(time);
        var token = Guid.NewGuid();
        string kept = refs.Keep(token, new AgentPassagePart(0, "zotero", "A paper", "Its text.", Visibility.Personal, ItemKey: "ABCD1234"));
        AgentSectionPart Citing(Visibility? visibility = null) =>
            new("Text [2].", "claude", Visibility.Public, [new AgentPassagePart(2, Visibility: visibility, Ref: kept)]);

        var problems = new List<ProblemAt>();
        var filled = Assert.Single(refs.Fill(Citing(Visibility.Public), token, problems).Passages!);
        Assert.Empty(problems);
        Assert.Equal((2, "zotero", "A paper", "Its text.", "ABCD1234", Visibility.Public, null),
            (filled.Number, filled.Source, filled.Title, filled.Text, filled.ItemKey, filled.Visibility, filled.Ref));
        Assert.Equal(Visibility.Personal, refs.Fill(Citing(), token, problems).Passages![0].Visibility);

        refs.Fill(Citing(), Guid.NewGuid(), problems);
        Assert.Equal("$.passages[0].ref", Assert.Single(problems).Path);

        problems.Clear();
        time.Now += AgentPassageRefs.Lifetime;
        refs.Fill(Citing(), token, problems);
        Assert.Single(problems);
    }

    [Fact]
    public void Agents_reach_only_what_the_app_holds_within_the_grant()
    {
        var reader = new CurrentPerson(Guid.NewGuid(), "Ada", null, false, PersonRole.Reader, null);
        var admin = reader with { Role = PersonRole.Admin };
        static AgentCaller Caller(CurrentPerson person, bool personal) => new(Guid.NewGuid(), "Claude Code", AgentAccess.Read, personal, person);
        var readers = new SourceGrant(false, new HashSet<string> { "plex" });

        Assert.False(AgentReachRules.Reaches(Caller(admin, true), SourceGrant.Everything, WikipediaSource.Manifest));
        Assert.False(AgentReachRules.Reaches(Caller(admin, true), SourceGrant.Everything, KenticoDocsSource.Manifest));
        Assert.True(AgentReachRules.Reaches(Caller(admin, false), SourceGrant.Everything, TrustedMcpServersSource.Manifest));
        Assert.False(AgentReachRules.Reaches(Caller(admin, false), SourceGrant.Everything, ZoteroSource.Manifest));
        Assert.True(AgentReachRules.Reaches(Caller(admin, true), SourceGrant.Everything, ZoteroSource.Manifest));

        // A reader reaches a personal Source only where it is opened to them, as in the app.
        Assert.False(AgentReachRules.Reaches(Caller(reader, true), readers, ZoteroSource.Manifest));
        Assert.True(AgentReachRules.Reaches(Caller(reader, true), readers, PlexSource.Manifest));
        Assert.False(AgentReachRules.Reaches(Caller(reader, true), readers, GitRepositorySource.Manifest));

        // Of code, only folders on the server's disk: public repositories an agent clones itself.
        var git = GitRepositorySource.Manifest;
        Assert.True(AgentReachRules.ReachesItem(Caller(admin, true), SourceGrant.Everything, git, "~/example:file:README.md"));
        Assert.False(AgentReachRules.ReachesItem(Caller(admin, true), SourceGrant.Everything, git, "NitroDevs/lapillos:file:README.md"));
        Assert.False(AgentReachRules.ReachesItem(Caller(admin, false), SourceGrant.Everything, git, "~/example:file:README.md"));
    }

    private const int BuiltInSourcesLimit = ZoteroSource.ZoteroAgentSearches;

    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static IConfiguration Configure(params (string Key, string Value)[] settings) =>
        new ConfigurationBuilder().AddInMemoryCollection(settings.Select(s => new KeyValuePair<string, string?>(s.Key, s.Value))).Build();

    private async Task<RunningApp> StartAsync(params string[] settings)
    {
        var app = await RunningApp.StartAsync(settings);
        apps.Add(app);
        return app;
    }

    private static async Task WaitForPlexAsync(RunningApp app)
    {
        for (int i = 0; i < 100; i++)
        {
            var view = await app.Client.GetFromJsonAsync<JsonElement>("/api/sources/plex/libraries");
            if (view.GetProperty("status").GetString() == "Ready")
            {
                return;
            }

            await Task.Delay(100);
        }

        throw new TimeoutException("The scripted Plex library wasn't read.");
    }

    private static async Task<string> TokenAsync(HttpClient client, string access, bool includesPersonal = false) =>
        (await PostJsonAsync(client, "/api/me/agent-tokens", new { name = "Claude Code", access, includesPersonal })).GetProperty("token").GetString()!;

    private async Task<McpClient> ConnectAsync(RunningApp app, string token)
    {
        var http = new HttpClient();
        https.Add(http);
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(app.Client.BaseAddress!, "/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = "Bearer " + token },
            },
            http, NullLoggerFactory.Instance);
        var client = await McpClient.CreateAsync(transport, loggerFactory: NullLoggerFactory.Instance);
        clients.Add(client);
        return client;
    }

    private static Dictionary<string, object?> Args(object value) =>
        JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(value, JsonSerializerOptions.Web))!;

    private static string Text(CallToolResult result) => Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;

    private static JsonElement Json(CallToolResult result)
    {
        Assert.False(result.IsError == true, Text(result));
        return JsonSerializer.Deserialize<JsonElement>(Text(result));
    }

    private static (int Status, string Code) Refusal(CallToolResult result)
    {
        Assert.True(result.IsError == true, Text(result));
        var refusal = JsonSerializer.Deserialize<JsonElement>(Text(result));
        return (refusal.GetProperty("status").GetInt32(), refusal.GetProperty("code").GetString()!);
    }

    private static async Task<JsonElement> PostJsonAsync(HttpClient client, string address, object body)
    {
        var response = await client.PostAsJsonAsync(address, body);
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
