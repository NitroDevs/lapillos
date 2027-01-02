using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Lapillos.Tests;

/// <summary>
/// The MCP server at <c>/mcp</c> (ADR 0017): off unless <c>Mcp:Enabled</c>, a token for every call, write tools only with
/// a write token while <c>Mcp:Write</c> is on, and personal text kept back from every read tool unless the token
/// includes it.
/// </summary>
public sealed class McpServerTests : IAsyncDisposable
{
    /// <summary>Words of the scripted Zotero passages, which come from a personal Source.</summary>
    private const string ZoteroText = "It stands in for a paper in your Zotero library";

    /// <summary>Words of a Section an agent marks personal.</summary>
    private const string Secret = "a note kept for me alone";

    private static readonly string[] ReadTools = ["list_journeys", "search", "get_journey", "read_concept", "reading_now", "export_journey", "get_schema", "list_assets", "get_asset", "list_diagrams", "search_document", "get_timeline"];

    private static readonly string[] WriteTools =
        ["import_journey", "start_journey", "add_concept", "add_section", "add_cross_link", "revise_section", "revise_concept", "rename_journey", "set_visibility",
        "add_image", "add_document", "add_map", "rename_asset", "link_asset", "unlink_asset", "extract_diagrams", "set_timeline"];

    private readonly LogRecorder logs = new();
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

    // The door.

    [Fact]
    public async Task While_it_is_off_there_is_no_mcp_address()
    {
        var app = await StartAsync([]);

        Assert.Equal(HttpStatusCode.NotFound, (await PostRawAsync(app, "Bearer lapillos_x")).StatusCode);
    }

    [Fact]
    public async Task Every_call_needs_a_token_that_is_still_good()
    {
        var app = await StartAsync();
        string token = await TokenAsync(app.Client, "read");

        foreach (string? bearer in new[] { null, "Bearer lapillos_nottherealone", "Basic abc" })
        {
            var refused = await PostRawAsync(app, bearer);
            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
            Assert.Equal("Bearer", Assert.Single(refused.Headers.WwwAuthenticate).Scheme);
        }

        Assert.NotEqual(HttpStatusCode.Unauthorized, (await PostRawAsync(app, "Bearer " + token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostRawAsync(app, "Bearer " + token + "x")).StatusCode);

        // A revoked token is no token.
        string id = (await GetJsonAsync(app.Client, "/api/me/agent-tokens"))[0].GetProperty("id").GetString()!;
        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.DeleteAsync($"/api/me/agent-tokens/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostRawAsync(app, "Bearer " + token)).StatusCode);
    }

    [Fact]
    public async Task A_call_from_another_site_is_refused()
    {
        var app = await StartAsync();
        string token = await TokenAsync(app.Client, "read");

        var refused = await PostRawAsync(app, "Bearer " + token, origin: "https://example.com");

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Contains("originRefused", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.NotEqual(HttpStatusCode.Forbidden, (await PostRawAsync(app, "Bearer " + token, origin: app.Client.BaseAddress!.GetLeftPart(UriPartial.Authority))).StatusCode);
    }

    [Fact]
    public async Task A_token_makes_so_many_calls_a_minute_at_most()
    {
        var app = await StartAsync(["--Mcp:Enabled", "true", "--Mcp:PerToken:PerMinute", "2"]);
        string token = await TokenAsync(app.Client, "read");

        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await PostRawAsync(app, "Bearer " + token)).StatusCode);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await PostRawAsync(app, "Bearer " + token)).StatusCode);
        var third = await PostRawAsync(app, "Bearer " + token);

        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(60), third.Headers.RetryAfter!.Delta);

        // Another token has its own calls.
        string other = await TokenAsync(app.Client, "read");
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await PostRawAsync(app, "Bearer " + other)).StatusCode);
    }

    [Fact]
    public async Task Using_a_token_is_seen_in_the_token_list()
    {
        var app = await StartAsync();
        string token = await TokenAsync(app.Client, "read");
        Assert.Equal(JsonValueKind.Null, (await GetJsonAsync(app.Client, "/api/me/agent-tokens"))[0].GetProperty("lastUsedAt").ValueKind);

        var mcp = await ConnectAsync(app, token);
        await mcp.ListToolsAsync();

        Assert.Equal(JsonValueKind.String, (await GetJsonAsync(app.Client, "/api/me/agent-tokens"))[0].GetProperty("lastUsedAt").ValueKind);
    }

    // Which tools a token has.

    [Fact]
    public async Task A_read_token_has_only_the_read_tools_and_cant_call_a_write_tool()
    {
        var app = await StartAsync();
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "read"));

        Assert.Equal(ReadTools.Order(StringComparer.Ordinal), (await mcp.ListToolsAsync()).Select(t => t.Name).Order(StringComparer.Ordinal));
        var refused = await mcp.CallToolAsync("start_journey", Args(new { name = "Lava" }));
        Assert.Equal((403, "writeRefused"), Refusal(refused));
    }

    [Fact]
    public async Task A_write_token_writes_only_while_writing_is_on()
    {
        var off = await StartAsync(["--Mcp:Enabled", "true"]);
        var mcp = await ConnectAsync(off, await TokenAsync(off.Client, "write"));
        Assert.Equal(ReadTools.Length, (await mcp.ListToolsAsync()).Count);
        Assert.Equal((403, "writeRefused"), Refusal(await mcp.CallToolAsync("start_journey", Args(new { name = "Lava" }))));

        var on = await StartAsync();
        var writing = await ConnectAsync(on, await TokenAsync(on.Client, "write"));
        Assert.Equal(
            [.. ReadTools.Concat(WriteTools).Order(StringComparer.Ordinal)],
            (await writing.ListToolsAsync()).Select(t => t.Name).Order(StringComparer.Ordinal));
    }

    // Reading: personal text stays out of every read tool unless the token includes it.

    [Fact]
    public async Task Read_concept_keeps_personal_text_back_unless_the_token_includes_it()
    {
        var setup = await PersonalAsync();

        string plain = Text(await setup.Plain.CallToolAsync("read_concept", Args(new { journeyId = setup.Id, conceptId = setup.Root })));
        string personal = Text(await setup.Personal.CallToolAsync("read_concept", Args(new { journeyId = setup.Id, conceptId = setup.Root })));

        Assert.DoesNotContain(Secret, plain, StringComparison.Ordinal);
        Assert.DoesNotContain(ZoteroText, plain, StringComparison.Ordinal);
        var kept = JsonSerializer.Deserialize<JsonElement>(plain).GetProperty("sections").EnumerateArray()
            .SelectMany(s => s.GetProperty("passages").EnumerateArray())
            .Where(p => p.GetProperty("source").GetString() == "Zotero").ToList();
        Assert.NotEmpty(kept);
        Assert.All(kept, p => Assert.True(p.GetProperty("textKeptBack").GetBoolean()));

        Assert.Contains(Secret, personal, StringComparison.Ordinal);
        Assert.Contains(ZoteroText, personal, StringComparison.Ordinal);
        var section = JsonSerializer.Deserialize<JsonElement>(personal).GetProperty("sections").EnumerateArray()
            .Single(s => s.GetProperty("text").GetString()!.Contains(Secret, StringComparison.Ordinal));
        Assert.Equal("personal", section.GetProperty("visibility").GetString());
        Assert.Equal("Claude Code", section.GetProperty("agent").GetProperty("name").GetString());
    }

    [Fact]
    public async Task An_agent_sees_that_a_journey_is_on_the_Public_list_and_not_its_link()
    {
        var app = await StartSignedInAsync();
        string id = (await PostJsonAsync(app.Client, "/api/journeys", new { concept = "Lava" })).GetProperty("id").GetString()!;
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "read"));
        async Task<(bool Map, bool Library)> ListedAsync() => (
            Json(await mcp.CallToolAsync("get_journey", Args(new { journeyId = id }))).GetProperty("listed").GetBoolean(),
            Json(await mcp.CallToolAsync("list_journeys", Args(new { }))).GetProperty("journeys")[0].GetProperty("listed").GetBoolean());

        (await app.Client.PutAsync($"/api/journeys/{id}/public", null)).EnsureSuccessStatusCode();
        Assert.Equal((false, false), await ListedAsync());
        (await app.Client.PutAsync($"/api/journeys/{id}/public/listed", null)).EnsureSuccessStatusCode();

        Assert.Equal((true, true), await ListedAsync());
        Assert.DoesNotContain("/p/", Text(await mcp.CallToolAsync("get_journey", Args(new { journeyId = id }))), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Search_keeps_personal_text_back_unless_the_token_includes_it()
    {
        var setup = await PersonalAsync();

        string plain = Text(await setup.Plain.CallToolAsync("search", Args(new { query = "Lava" })));
        string personal = Text(await setup.Personal.CallToolAsync("search", Args(new { query = "Lava" })));

        Assert.Contains(setup.Root, plain, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, plain, StringComparison.Ordinal);
        Assert.DoesNotContain(ZoteroText, plain, StringComparison.Ordinal);
        Assert.All(JsonSerializer.Deserialize<JsonElement>(plain).EnumerateArray().Where(r => r.GetProperty("conceptId").GetString() == setup.Root),
            r => Assert.Equal("", r.GetProperty("excerpt").GetString()));
        Assert.Contains(
            JsonSerializer.Deserialize<JsonElement>(personal).EnumerateArray(),
            r => r.GetProperty("conceptId").GetString() == setup.Root && r.GetProperty("excerpt").GetString()!.Length > 0);
    }

    [Fact]
    public async Task Search_finds_a_Concept_with_a_personal_Section_by_its_text_only_with_a_token_that_includes_it()
    {
        var setup = await PersonalAsync();
        async Task<int> FoundAsync(McpClient by, string query) =>
            Json(await by.CallToolAsync("search", Args(new { query }))).EnumerateArray()
                .Count(r => r.GetProperty("conceptId").GetString() == setup.Root);

        Assert.Equal(1, await FoundAsync(setup.Personal, Secret));
        Assert.Equal(0, await FoundAsync(setup.Plain, Secret));
        Assert.Equal(1, await FoundAsync(setup.Plain, "Lava"));
    }

    [Fact]
    public async Task A_search_is_at_most_500_characters()
    {
        var app = await StartAsync();
        await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "read"));

        Assert.False((await mcp.CallToolAsync("search", Args(new { query = new string('a', ConceptSearch.MaxText) }))).IsError == true);
        Assert.Equal((400, "queryInvalid"),
            Refusal(await mcp.CallToolAsync("search", Args(new { query = new string('a', ConceptSearch.MaxText + 1) }))));
    }

    [Fact]
    public async Task The_item_of_a_personal_Source_a_Concept_was_started_from_is_given_only_to_a_token_that_includes_personal_text()
    {
        var app = await StartAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        const string key = "library/12345";
        Assert.True(SourceCatalog.IsPersonal("plex", key));
        async Task AnchorAsync(string concept)
        {
            using var scope = app.Services.CreateScope();
            int number = int.Parse(concept[1..], System.Globalization.CultureInfo.InvariantCulture);
            await scope.ServiceProvider.GetRequiredService<LapillosDb>().Set<Concept>().Where(c => c.Id == number)
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.AnchorSourceId, "plex").SetProperty(c => c.AnchorKey, key));
        }

        await AnchorAsync(root);
        var plain = await ConnectAsync(app, await TokenAsync(app.Client, "read"));
        var personal = await ConnectAsync(app, await TokenAsync(app.Client, "read", includesPersonal: true));
        foreach (string tool in (string[])["get_journey", "export_journey"])
        {
            Assert.DoesNotContain(key, Text(await plain.CallToolAsync(tool, Args(new { journeyId = id }))), StringComparison.Ordinal);
            Assert.Contains(key, Text(await personal.CallToolAsync(tool, Args(new { journeyId = id }))), StringComparison.Ordinal);
        }

        // Nor does the answer to a change, though the agent added the Concept.
        var writer = await ConnectAsync(app, await TokenAsync(app.Client, "write"));
        string added = Json(await writer.CallToolAsync("add_concept", Args(new { journeyId = id, parentId = root, name = "Basalt", why = "It cools" })))
            .GetProperty("conceptId").GetString()!;
        await AnchorAsync(added);
        string revised = Text(await writer.CallToolAsync("revise_concept", Args(new { journeyId = id, conceptId = added, why = "It cools fast" })));
        Assert.Contains("It cools fast", revised, StringComparison.Ordinal);
        Assert.DoesNotContain(key, revised, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Calls_with_whole_files_take_turns_and_are_refused_when_none_comes()
    {
        var app = await StartAsync();
        var (id, _) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        string data = Convert.ToBase64String(Pdfs.OfSize((int)LargeCalls.LargeRequest));
        string assetId = Json(await mcp.CallToolAsync("add_document", Args(new { journeyId = id, title = "Cooling", data }))).GetProperty("id").GetString()!;

        // More at once than have a turn: each waits for its own.
        var all = await Task.WhenAll(Enumerable.Range(0, 3 * LargeCalls.AtOnce).Select(
            async _ => await mcp.CallToolAsync("export_journey", Args(new { journeyId = id }))));
        Assert.All(all, r => Assert.False(r.IsError == true));

        var turns = app.Services.GetRequiredService<LargeCalls>();
        turns.Patience = TimeSpan.FromMilliseconds(50);
        var held = Enumerable.Range(0, LargeCalls.AtOnce).Select(_ => new HeldTurn()).ToList();
        foreach (var one in held)
        {
            Assert.True(await turns.EnterAsync(one.Http, default));
            // A request that has its turn needs no other.
            Assert.True(await turns.EnterAsync(one.Http, default));
        }

        Assert.Equal((429, "largeCallLimit"), Refusal(await mcp.CallToolAsync("export_journey", Args(new { journeyId = id }))));
        Assert.Equal((429, "largeCallLimit"), Refusal(await mcp.CallToolAsync("import_journey", Args(new { journey = new { } }))));
        await Assert.ThrowsAsync<HttpRequestException>(async () =>
            await mcp.CallToolAsync("add_document", Args(new { journeyId = id, title = "Cooling", data })));
        // One whose file is read as it is sent needs none.
        Assert.False((await mcp.CallToolAsync("get_asset", Args(new { journeyId = id, assetId }))).IsError == true);

        held.ForEach(h => h.End());
        Assert.False((await mcp.CallToolAsync("export_journey", Args(new { journeyId = id }))).IsError == true);
    }

    [Fact]
    public async Task Only_so_many_calls_with_whole_files_wait_and_a_turn_comes_back_when_a_call_is_given_up()
    {
        var turns = new LargeCalls();
        var held = Enumerable.Range(0, LargeCalls.AtOnce).Select(_ => new HeldTurn()).ToList();
        Assert.All(held, h => Assert.True(turns.EnterAsync(h.Http, default).IsCompletedSuccessfully));
        using var leaving = new CancellationTokenSource();
        var first = new HeldTurn();
        var waiting = turns.EnterAsync(first.Http, default);
        var others = Enumerable.Range(1, LargeCalls.MostWaiting - 1).Select(_ => turns.EnterAsync(new HeldTurn().Http, leaving.Token)).ToList();

        Assert.False(await turns.EnterAsync(new HeldTurn().Http, default));

        await leaving.CancelAsync();
        foreach (var other in others)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => other);
        }

        Assert.False(waiting.IsCompleted);
        held[0].End();
        Assert.True(await waiting);
        held[1].End();
        Assert.True(await turns.EnterAsync(new HeldTurn().Http, default));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_large_request_that_stops_coming_gives_its_turn_back(bool inChunks)
    {
        var app = await StartAsync();
        var (id, _) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        string token = await TokenAsync(app.Client, "write", includesPersonal: true);
        var mcp = await ConnectAsync(app, token);
        app.Services.GetRequiredService<LargeCalls>().Grace = TimeSpan.FromSeconds(2);
        var stuck = new List<System.Net.Sockets.TcpClient>();
        try
        {
            for (int i = 0; i < LargeCalls.AtOnce; i++)
            {
                var client = new System.Net.Sockets.TcpClient();
                stuck.Add(client);
                await client.ConnectAsync(app.Client.BaseAddress!.Host, app.Client.BaseAddress.Port);
                await client.GetStream().WriteAsync(System.Text.Encoding.ASCII.GetBytes(
                    $"POST /mcp HTTP/1.1\r\nHost: {app.Client.BaseAddress.Authority}\r\nAuthorization: Bearer {token}\r\n" +
                    "Content-Type: application/json\r\nAccept: application/json, text/event-stream\r\n" +
                    (inChunks
                        ? $"Transfer-Encoding: chunked\r\n\r\n{2 * LargeCalls.LargeRequest:x}\r\n{{{new string(' ', (int)LargeCalls.LargeRequest)}"
                        : $"Content-Length: {2 * LargeCalls.LargeRequest}\r\n\r\n{{")));
            }

            // Waits for the turns the two took, well within the 30 seconds it may.
            Assert.False((await mcp.CallToolAsync("export_journey", Args(new { journeyId = id }))).IsError == true);
        }
        finally
        {
            stuck.ForEach(c => c.Dispose());
        }
    }

    [Fact]
    public async Task A_first_Section_isnt_added_to_a_topic_the_map_has_explored_elsewhere()
    {
        var app = await StartAsync();
        var (id, _) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "write"));
        var concepts = (await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("concepts").EnumerateArray()
            .Where(c => c.GetProperty("status").GetString() == "Unexplored").Select(c => c.GetProperty("id").GetString()!).Take(2).ToList();
        using (var scope = app.Services.CreateScope())
        {
            // The app may offer one topic under two Concepts, until one is explored.
            var ids = concepts.ConvertAll(c => int.Parse(c[1..], System.Globalization.CultureInfo.InvariantCulture));
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            foreach (var concept in await db.Set<Concept>().Where(c => ids.Contains(c.Id)).ToListAsync())
            {
                concept.Revise("Basalt", null, null);
            }

            await db.SaveChangesAsync();
        }

        async Task<CallToolResult> AddAsync(string conceptId) => await mcp.CallToolAsync("add_section", Args(new
        {
            journeyId = id,
            conceptId,
            section = new { text = "It cools.", model = "claude-opus", visibility = "public" },
        }));

        Json(await AddAsync(concepts[0]));
        Assert.Equal((409, "alreadyOnMap"), Refusal(await AddAsync(concepts[1])));
        Json(await AddAsync(concepts[0]));
    }

    [Fact]
    public async Task A_call_with_null_for_what_it_must_give_is_refused_with_what_is_wrong()
    {
        var app = await StartAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "write"));

        Assert.Equal((400, "journeyInvalid"),
            Refusal(await mcp.CallToolAsync("add_concept", Args(new { journeyId = id, parentId = root, name = (string?)null, why = "It cools" }))));
        Assert.Equal((400, "journeyInvalid"),
            Refusal(await mcp.CallToolAsync("add_cross_link", Args(new { journeyId = id, fromId = root, toId = root, label = (string?)null }))));
        Assert.Equal(404,
            Refusal(await mcp.CallToolAsync("add_concept", Args(new { journeyId = id, parentId = (string?)null, name = "Basalt", why = "It cools" }))).Status);
    }

    [Fact]
    public async Task Get_journey_gives_the_map_without_any_text()
    {
        var setup = await PersonalAsync();

        string plain = Text(await setup.Plain.CallToolAsync("get_journey", Args(new { journeyId = setup.Id })));

        var map = JsonSerializer.Deserialize<JsonElement>(plain);
        Assert.Equal(setup.Id, map.GetProperty("id").GetString());
        Assert.Contains(map.GetProperty("concepts").EnumerateArray(), c => c.GetProperty("id").GetString() == setup.Root);
        Assert.DoesNotContain(Secret, plain, StringComparison.Ordinal);
        Assert.DoesNotContain(ZoteroText, plain, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_journeys_gives_the_library_without_any_text()
    {
        var setup = await PersonalAsync();

        string plain = Text(await setup.Plain.CallToolAsync("list_journeys", Args(new { })));

        Assert.Contains(setup.Id, plain, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, plain, StringComparison.Ordinal);
        Assert.DoesNotContain(ZoteroText, plain, StringComparison.Ordinal);
        Assert.Equal((400, "whoseInvalid"), Refusal(await setup.Plain.CallToolAsync("list_journeys", Args(new { whose = "everyone" }))));
    }

    [Fact]
    public async Task Reading_now_gives_where_the_Person_reads_without_any_text()
    {
        var setup = await PersonalAsync();

        string plain = Text(await setup.Plain.CallToolAsync("reading_now", Args(new { journeyId = setup.Id })));

        var now = JsonSerializer.Deserialize<JsonElement>(plain);
        Assert.Equal(setup.Root, now.GetProperty("lastReadId").GetString());
        Assert.Contains(now.GetProperty("visits").EnumerateArray(), v => v.GetProperty("conceptId").GetString() == setup.Root);
        Assert.DoesNotContain(Secret, plain, StringComparison.Ordinal);
        Assert.Empty(JsonSerializer.Deserialize<JsonElement>(Text(await setup.Plain.CallToolAsync(
            "reading_now", Args(new { journeyId = setup.Id, since = DateTime.UtcNow.AddHours(1) })))).GetProperty("visits").EnumerateArray());
    }

    [Fact]
    public async Task Export_journey_keeps_personal_text_back_unless_the_token_includes_it()
    {
        var setup = await PersonalAsync();

        string plain = Text(await setup.Plain.CallToolAsync("export_journey", Args(new { journeyId = setup.Id })));
        string personal = Text(await setup.Personal.CallToolAsync("export_journey", Args(new { journeyId = setup.Id })));
        string repository = Text(await setup.Personal.CallToolAsync("export_journey", Args(new { journeyId = setup.Id, forRepository = true })));

        Assert.DoesNotContain(Secret, plain, StringComparison.Ordinal);
        Assert.DoesNotContain(ZoteroText, plain, StringComparison.Ordinal);
        Assert.Contains(Secret, personal, StringComparison.Ordinal);
        Assert.Contains(ZoteroText, personal, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, repository, StringComparison.Ordinal);
        Assert.DoesNotContain(ZoteroText, repository, StringComparison.Ordinal);
        Assert.Empty(JsonSerializer.Deserialize<JsonElement>(repository).GetProperty("visits").EnumerateArray());
    }

    [Fact]
    public async Task Get_schema_gives_the_journey_schema_and_nothing_of_the_Persons()
    {
        var setup = await PersonalAsync();

        string schema = Text(await setup.Plain.CallToolAsync("get_schema", Args(new { })));

        Assert.Equal(JourneyImport.Schema().ToJsonString(), JsonNode.Parse(schema)!.ToJsonString());
        Assert.DoesNotContain(Secret, schema, StringComparison.Ordinal);
    }

    // Writing.

    [Fact]
    public async Task The_first_public_opening_section_can_fill_the_stone_summary()
    {
        var app = await StartAsync();
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "write"));
        var started = Json(await mcp.CallToolAsync("start_journey", Args(new { name = "Virginia" })));
        string journeyId = started.GetProperty("id").GetString()!, conceptId = started.GetProperty("rootId").GetString()!;
        var section = new { text = "Tobacco was exported.", model = "test", visibility = "public" };
        var bad = await mcp.CallToolAsync("add_section", Args(new { journeyId, conceptId, section, summary = new string('x', 161) }));
        Assert.Equal((400, "journeyInvalid"), Refusal(bad));

        const string summary = "Tobacco tied Virginia to British merchants.";
        Json(await mcp.CallToolAsync("add_section", Args(new { journeyId, conceptId, section, summary })));
        Json(await mcp.CallToolAsync("add_section", Args(new { journeyId, conceptId, section, summary = "Replacement" })));
        var child = Json(await mcp.CallToolAsync("add_concept", Args(new { journeyId, parentId = conceptId, name = "Notes", why = "Read more" })));
        Json(await mcp.CallToolAsync("add_section", Args(new
        {
            journeyId,
            conceptId = child.GetProperty("conceptId").GetString(),
            section = new { text = "Private.", model = "test", visibility = "personal" },
            summary = "Private detail",
        })));
        var map = await GetJsonAsync(app.Client, $"/api/journeys/{journeyId}");
        var concepts = map.GetProperty("concepts").EnumerateArray().ToDictionary(c => c.GetProperty("name").GetString()!);
        Assert.Equal(summary, concepts["Virginia"].GetProperty("summary").GetString());
        Assert.Equal("", concepts["Notes"].GetProperty("summary").GetString());
    }

    [Fact]
    public async Task An_agent_builds_a_journey_in_pieces_and_the_app_reads_it_as_its_own()
    {
        var app = await StartAsync();
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "write"));

        var started = Json(await mcp.CallToolAsync("start_journey", Args(new { name = "Lapillos", goal = "How the server is built" })));
        string id = started.GetProperty("id").GetString()!, root = started.GetProperty("rootId").GetString()!;
        Assert.Equal("How the server is built", started.GetProperty("goal").GetString());
        var began = (await GetJsonAsync(app.Client, $"/api/journeys/{id}/overview")).GetProperty("setup").GetProperty("began");
        Assert.Equal(("agent", "Claude Code"), (began.GetProperty("way").GetString(), began.GetProperty("agent").GetString()));

        var first = Json(await mcp.CallToolAsync("add_section", Args(new
        {
            journeyId = id,
            conceptId = root,
            section = new
            {
                text = "Lapillos is a web app for learning [1].",
                model = "claude-opus",
                visibility = "public",
                passages = new[] { new { number = 1, source = "Wikipedia", title = "Lapilli", text = "Lapilli are small stones.", visibility = "public" } },
            },
        })));
        int sectionId = first.GetProperty("section").GetProperty("id").GetInt32();
        Assert.Equal(1, first.GetProperty("version").GetInt32());

        var server = Json(await mcp.CallToolAsync("add_concept", Args(new { journeyId = id, parentId = root, name = "The server", why = "Where journeys are kept" })));
        string serverId = server.GetProperty("conceptId").GetString()!;
        var tools = Json(await mcp.CallToolAsync("add_concept", Args(new { journeyId = id, parentId = serverId, name = "Agent tools", why = "What agents call" })));
        string toolsId = tools.GetProperty("conceptId").GetString()!;
        Assert.Equal((409, "alreadyOnMap"), Refusal(await mcp.CallToolAsync("add_concept", Args(new { journeyId = id, parentId = root, name = "the server", why = "Again" }))));

        var link = Json(await mcp.CallToolAsync("add_cross_link", Args(new { journeyId = id, fromId = toolsId, toId = root, label = "write into" })));
        Assert.Equal("write into", link.GetProperty("crossLink").GetProperty("label").GetString());
        Assert.Equal((409, "alreadyJoined"), Refusal(await mcp.CallToolAsync("add_cross_link", Args(new { journeyId = id, fromId = serverId, toId = root, label = "is part of" }))));

        var revised = Json(await mcp.CallToolAsync("revise_concept", Args(new { journeyId = id, conceptId = serverId, summary = "The ASP.NET Core app behind the web app." })));
        Assert.Equal("The ASP.NET Core app behind the web app.", revised.GetProperty("concept").GetProperty("summary").GetString());

        var rewritten = Json(await mcp.CallToolAsync("revise_section", Args(new
        {
            journeyId = id,
            sectionId,
            section = new { text = "Lapillos is a web app for learning, one Concept at a time.", model = "claude-opus", visibility = "public" },
        })));
        Assert.Equal(2, rewritten.GetProperty("version").GetInt32());
        int newId = rewritten.GetProperty("section").GetProperty("id").GetInt32();

        Assert.Equal("personal", Json(await mcp.CallToolAsync("set_visibility", Args(new { journeyId = id, sectionId = newId, visibility = "personal" })))
            .GetProperty("visibility").GetString());

        // The app reads what the agent wrote as it reads its own, marked as the agent's.
        var map = await GetJsonAsync(app.Client, $"/api/journeys/{id}");
        var concept = map.GetProperty("concepts").EnumerateArray().Single(c => c.GetProperty("id").GetString() == serverId);
        Assert.Equal("Agent", concept.GetProperty("origin").GetString());
        var sections = await GetJsonAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/sections");
        var section = Assert.Single(sections.EnumerateArray());
        Assert.Equal(("Claude Code", "personal"), (section.GetProperty("agent").GetProperty("name").GetString(), section.GetProperty("visibility").GetString()));

        // The first text is kept as an earlier Version.
        var earlier = Json(await mcp.CallToolAsync("read_concept", Args(new { journeyId = id, conceptId = root, version = 1 })));
        Assert.Equal("Lapillos is a web app for learning [1].", Assert.Single(earlier.GetProperty("sections").EnumerateArray()).GetProperty("text").GetString());
    }

    [Fact]
    public async Task A_Section_says_whether_it_and_each_Passage_are_public_and_every_problem_says_where()
    {
        var app = await StartAsync();
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "write"));
        var started = Json(await mcp.CallToolAsync("start_journey", Args(new { name = "Lava" })));

        var refused = await mcp.CallToolAsync("add_section", Args(new
        {
            journeyId = started.GetProperty("id").GetString(),
            conceptId = started.GetProperty("rootId").GetString(),
            section = new { text = "Lava is molten rock [1].", model = "claude-opus", passages = new[] { new { number = 1, source = "Wikipedia", title = "Lava", text = "Molten rock." } } },
        }));

        Assert.Equal((400, "journeyInvalid"), Refusal(refused));
        Assert.Equal(
            ["$.passages[0].visibility", "$.visibility"],
            JsonSerializer.Deserialize<JsonElement>(Text(refused)).GetProperty("problems").EnumerateArray()
                .Select(p => p.GetProperty("path").GetString()!).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_page_an_agent_cites_keeps_its_link_and_says_it_is_a_paraphrase_through_an_export_and_back()
    {
        const string Page = "https://example.org/colonies?id=7";
        var app = await StartAsync();
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "write"));
        var started = Json(await mcp.CallToolAsync("start_journey", Args(new { name = "Colonies" })));
        string id = started.GetProperty("id").GetString()!;
        string root = started.GetProperty("rootId").GetString()!;
        static object Cited(int number, string source, string itemKey, bool paraphrased = false, string visibility = "public") =>
            new { number, source, title = $"Page {number}", text = $"Words {number}.", itemKey, byline = "example.org", visibility, paraphrased };

        var written = Json(await mcp.CallToolAsync("add_section", Args(new
        {
            journeyId = id,
            conceptId = root,
            section = new
            {
                text = "Settled [1], traded [2], taxed [3], and noted [4] and [5].",
                model = "claude-opus",
                visibility = "public",
                passages = new[]
                {
                    // Tidied as the app keeps an address: no fragment.
                    Cited(1, "pages", Page + "#trade", paraphrased: true),
                    Cited(2, "pages", "https://localhost/private"),
                    Cited(3, "pages", "javascript:alert(1)"),
                    // A Source whose links this server's settings allow, and there are no settings here.
                    Cited(4, "websites", "https://example.org/unlisted"),
                    Cited(5, "pages", "https://example.org/diary", visibility: "personal"),
                },
            },
        })));

        // What lost its link is kept, and the agent hears which and why.
        Assert.Equal(
            ["$.passages[1].itemKey", "$.passages[2].itemKey", "$.passages[3].itemKey"],
            written.GetProperty("linksLeftOut").EnumerateArray().Select(p => p.GetProperty("path").GetString()!));
        static void Check(JsonElement passages)
        {
            var all = passages.EnumerateArray().ToList();
            Assert.Equal([Page, null, null, null, "https://example.org/diary"], all.Select(p => p.GetProperty("link").GetString()));
            Assert.Equal([true, false, false, false, false], all.Select(p => p.TryGetProperty("paraphrased", out var said) && said.GetBoolean()));
            Assert.Equal(["public", "public", "public", "public", "personal"], all.Select(p => p.GetProperty("visibility").GetString()));
        }

        Check((await GetJsonAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/sections"))[0].GetProperty("passages"));

        // Read by a token without personal text, then exported whole and brought back.
        string read = Text(await mcp.CallToolAsync("read_concept", Args(new { journeyId = id, conceptId = root })));
        Assert.Contains("Words 1.", read, StringComparison.Ordinal);
        Assert.DoesNotContain("Words 5.", read, StringComparison.Ordinal);
        var file = JsonNode.Parse(await app.Client.GetStringAsync($"/api/journeys/{id}/export"))!;
        var copy = Json(await mcp.CallToolAsync("import_journey", Args(new { journey = file })));
        // Nothing is refused this time, as the export has no link the app wouldn't show.
        Assert.False(copy.TryGetProperty("linksLeftOut", out _));
        string copyId = copy.GetProperty("id").GetString()!;
        Check((await GetJsonAsync(app.Client, $"/api/journeys/{copyId}/concepts/{copy.GetProperty("rootId").GetString()}/sections"))[0]
            .GetProperty("passages"));

        // A file made elsewhere says a link the app wouldn't, and the answer says so.
        file["concepts"]![0]!["sections"]![0]!["passages"]![0]!["itemKey"] = "http://10.0.0.1/";
        var changed = Json(await mcp.CallToolAsync("import_journey", Args(new { journey = file })));
        Assert.Equal("$.concepts[0].sections[0].passages[0].itemKey",
            Assert.Single(changed.GetProperty("linksLeftOut").EnumerateArray()).GetProperty("path").GetString());
    }

    [Fact]
    public async Task An_agent_rewrites_only_what_an_agent_wrote_for_this_Person()
    {
        var app = await StartAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        int appSection = (await GetJsonAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/sections"))[0].GetProperty("id").GetInt32();
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "write"));

        Assert.Equal((404, "notFound"), Refusal(await mcp.CallToolAsync("revise_section", Args(new
        {
            journeyId = id,
            sectionId = appSection,
            section = new { text = "Something else.", model = "claude-opus", visibility = "public" },
        }))));
        Assert.Equal((404, "notFound"), Refusal(await mcp.CallToolAsync("set_visibility", Args(new { journeyId = id, sectionId = appSection, visibility = "personal" }))));
        Assert.Equal((400, "cannotReviseStart"), Refusal(await mcp.CallToolAsync("revise_concept", Args(new { journeyId = id, conceptId = root, name = "Magma" }))));
        var renamed = Json(await mcp.CallToolAsync("rename_journey", Args(new { journeyId = id, name = "Magma" })));
        Assert.Equal("Magma", renamed.GetProperty("concept").GetProperty("name").GetString());
    }

    [Fact]
    public async Task Pages_readers_added_are_shown_only_to_a_token_with_personal_text_and_come_back_whole_from_an_import()
    {
        const string page = "https://example.com/news/Munsey";
        var app = await StartAsync(["--Mcp:Enabled", "true", "--Mcp:Write", "true", "--Sources:Pages:Scripted", "true"]);
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        string concept = $"/api/journeys/{id}/concepts/{root}";
        Assert.Equal(HttpStatusCode.Created, (await app.Client.PostAsJsonAsync($"{concept}/pages", new { url = page })).StatusCode);
        await app.Client.PostAsJsonAsync($"{concept}/question", new { question = "Who was he?" });
        var plain = await ConnectAsync(app, await TokenAsync(app.Client, "write"));
        var personal = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));

        Assert.DoesNotContain(page, Text(await plain.CallToolAsync("get_journey", Args(new { journeyId = id }))), StringComparison.Ordinal);
        Assert.Contains(page, Text(await personal.CallToolAsync("get_journey", Args(new { journeyId = id }))), StringComparison.Ordinal);

        var file = JsonSerializer.Deserialize<JsonElement>(await app.Client.GetStringAsync($"/api/journeys/{id}/export"));
        var copy = Json(await personal.CallToolAsync("import_journey", Args(new { journey = file })));
        string copied = $"/api/journeys/{copy.GetProperty("id").GetString()}/concepts/{copy.GetProperty("rootId").GetString()}/sections";
        Assert.Contains(page, (await GetJsonAsync(app.Client, copied)).GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_agent_imports_a_whole_journey_or_hears_every_problem()
    {
        var app = await StartAsync();
        var (id, _) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "write"));
        var file = JsonSerializer.Deserialize<JsonElement>(Text(await mcp.CallToolAsync("export_journey", Args(new { journeyId = id, forRepository = true }))));

        var imported = Json(await mcp.CallToolAsync("import_journey", Args(new { journey = file })));
        Assert.NotEqual(id, imported.GetProperty("id").GetString());
        var began = (await GetJsonAsync(app.Client, $"/api/journeys/{imported.GetProperty("id").GetString()}/overview"))
            .GetProperty("setup").GetProperty("began");
        Assert.Equal(("import", "Claude Code"), (began.GetProperty("way").GetString(), began.GetProperty("agent").GetString()));
        Assert.Equal(2, (await GetJsonAsync(app.Client, "/api/journeys")).GetProperty("total").GetInt32());

        var broken = JsonNode.Parse(file.GetRawText())!;
        broken["concepts"]![0]!["sections"]![0]!["text"] = "";
        var refused = await mcp.CallToolAsync("import_journey", Args(new { journey = broken }));
        Assert.Equal((400, "journeyInvalid"), Refusal(refused));
        Assert.Equal("$.concepts[0].sections[0]",
            JsonSerializer.Deserialize<JsonElement>(Text(refused)).GetProperty("problems")[0].GetProperty("path").GetString());
    }

    [Fact]
    public async Task An_agent_writes_with_its_Persons_rights_on_a_shared_journey()
    {
        var app = await StartSignedInAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        var mcp = await ConnectAsync(app, await TokenAsync(bea, "write"));
        object add = new { journeyId = id, parentId = root, name = "Basalt", why = "Lava cools into it" };

        Assert.Equal((404, "notFound"), Refusal(await mcp.CallToolAsync("add_concept", Args(add))));

        await ShareAsync(app.Client, id, "read");
        Assert.Equal(403, Refusal(await mcp.CallToolAsync("add_concept", Args(add))).Status);
        Assert.Contains(root, Text(await mcp.CallToolAsync("get_journey", Args(new { journeyId = id }))), StringComparison.Ordinal);

        await ShareAsync(app.Client, id, "edit");
        Assert.Equal(HttpStatusCode.OK, (await app.Client.PutAsync($"/api/journeys/{id}/lock", null)).StatusCode);
        Assert.Equal((423, "locked"), Refusal(await mcp.CallToolAsync("add_concept", Args(add))));

        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.DeleteAsync($"/api/journeys/{id}/lock")).StatusCode);
        Assert.Equal("Agent", Json(await mcp.CallToolAsync("add_concept", Args(add))).GetProperty("concept").GetProperty("origin").GetString());
    }

    // Assets.

    [Fact]
    public async Task An_agent_adds_an_image_links_it_and_reads_it_and_a_token_without_personal_text_never_sees_it()
    {
        var app = await StartAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        string obsidian = (await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("concepts").EnumerateArray()
            .First(c => c.GetProperty("name").GetString() == "Obsidian").GetProperty("id").GetString()!;
        var writer = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        var plain = await ConnectAsync(app, await TokenAsync(app.Client, "read"));

        var added = Json(await writer.CallToolAsync("add_image", Args(new
        {
            journeyId = id,
            title = "Lava at night",
            data = Convert.ToBase64String(Images.Png),
            conceptIds = new[] { root },
        })));
        string assetId = added.GetProperty("id").GetString()!;
        Assert.Equal(("personal", "Claude Code"), (added.GetProperty("visibility").GetString(), added.GetProperty("agent").GetString()));
        var linked = Json(await writer.CallToolAsync("link_asset", Args(new { journeyId = id, assetId, conceptId = obsidian })));
        Assert.Equal([root, obsidian], linked.GetProperty("concepts").EnumerateArray().Select(c => c.GetProperty("id").GetString()));

        var read = await writer.CallToolAsync("get_asset", Args(new { journeyId = id, assetId }));
        Assert.Equal(2, read.Content.Count);
        var image = Assert.IsType<ImageContentBlock>(read.Content[1]);
        Assert.Equal("image/png", image.MimeType);
        Assert.Equal(Images.Png, image.DecodedData.ToArray());
        Assert.Single(Json(await writer.CallToolAsync("list_assets", Args(new { journeyId = id, conceptId = obsidian }))).EnumerateArray());
        // The app sees what the agent added.
        Assert.Single((await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets")).EnumerateArray());

        Assert.Empty(Json(await plain.CallToolAsync("list_assets", Args(new { journeyId = id }))).EnumerateArray());
        Assert.Equal((404, "notFound"), Refusal(await plain.CallToolAsync("get_asset", Args(new { journeyId = id, assetId }))));
        Assert.Equal((403, "writeRefused"), Refusal(await plain.CallToolAsync("add_image", Args(new { journeyId = id, title = "Lava", data = Convert.ToBase64String(Images.Png) }))));

        Assert.Equal((400, "notAnImage"), Refusal(await writer.CallToolAsync("add_image", Args(new
        {
            journeyId = id,
            title = "Not one",
            data = Convert.ToBase64String("<svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8.ToArray()),
        }))));
        Assert.Equal((404, "conceptNotFound"), Refusal(await writer.CallToolAsync("link_asset", Args(new { journeyId = id, assetId, conceptId = "c9999" }))));

        Assert.Equal("Lava, by night", Json(await writer.CallToolAsync("rename_asset", Args(new { journeyId = id, assetId, title = "Lava, by night" }))).GetProperty("title").GetString());
        Assert.Equal((400, "assetTitleInvalid"), Refusal(await writer.CallToolAsync("rename_asset", Args(new { journeyId = id, assetId, title = " " }))));
        Assert.Equal((404, "notFound"), Refusal(await writer.CallToolAsync("rename_asset", Args(new { journeyId = id, assetId = Guid.NewGuid(), title = "None" }))));

        var unlinked = Json(await writer.CallToolAsync("unlink_asset", Args(new { journeyId = id, assetId, conceptId = root })));
        Assert.Equal([obsidian], unlinked.GetProperty("concepts").EnumerateArray().Select(c => c.GetProperty("id").GetString()));
        Assert.Equal((404, "conceptNotFound"), Refusal(await writer.CallToolAsync("unlink_asset", Args(new { journeyId = id, assetId, conceptId = "c9999" }))));
    }

    [Fact]
    public async Task An_agent_supplies_a_PDF_and_reads_it_back_whole_and_one_without_personal_text_never_sees_it()
    {
        var app = await StartAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        var writer = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        var plain = await ConnectAsync(app, await TokenAsync(app.Client, "read"));
        byte[] pdf = Pdfs.Compressed();

        var added = Json(await writer.CallToolAsync("add_document", Args(new
        {
            journeyId = id,
            title = "Field notes",
            data = Convert.ToBase64String(pdf),
            conceptIds = new[] { root },
        })));
        string assetId = added.GetProperty("id").GetString()!;
        Assert.Equal(("Document", "application/pdf", pdf.Length, "personal", "Claude Code"), (
            added.GetProperty("kind").GetString(), added.GetProperty("mediaType").GetString(), added.GetProperty("size").GetInt64(),
            added.GetProperty("visibility").GetString(), added.GetProperty("agent").GetString()));

        var read = await writer.CallToolAsync("get_asset", Args(new { journeyId = id, assetId }));
        var resource = Assert.IsType<EmbeddedResourceBlock>(read.Content[1]);
        var blob = Assert.IsType<BlobResourceContents>(resource.Resource);
        Assert.Equal(("application/pdf", $"lapillos://journeys/{id}/assets/{assetId}"), (blob.MimeType, blob.Uri));
        Assert.True(Uri.TryCreate(blob.Uri, UriKind.Absolute, out _));
        Assert.Equal(pdf, blob.DecodedData.ToArray());
        Assert.Equal(pdf, await app.Client.GetByteArrayAsync($"/api/journeys/{id}/assets/{assetId}/file"));

        Assert.Equal((404, "notFound"), Refusal(await plain.CallToolAsync("get_asset", Args(new { journeyId = id, assetId }))));
        Assert.Equal((403, "writeRefused"), Refusal(await plain.CallToolAsync("add_document", Args(new { journeyId = id, title = "Notes", data = Convert.ToBase64String(pdf) }))));
        Assert.Equal((400, "documentInvalid"), Refusal(await writer.CallToolAsync("add_document", Args(new
        {
            journeyId = id,
            title = "Cut",
            data = Convert.ToBase64String(pdf[..100]),
        }))));
        Assert.Equal((400, "documentInvalid"), Refusal(await writer.CallToolAsync("add_document", Args(new
        {
            journeyId = id,
            title = "An image",
            data = Convert.ToBase64String(Images.Png),
        }))));
        Assert.Equal((400, "documentEncrypted"), Refusal(await writer.CallToolAsync("add_document", Args(new
        {
            journeyId = id,
            title = "Locked",
            data = Convert.ToBase64String(Pdfs.Plain(trailer: "/Encrypt 9 0 R")),
        }))));
        // Base64 of one byte more than the most is as long as that of the most, and is still too large.
        Assert.Equal((413, "assetTooLarge"), Refusal(await writer.CallToolAsync("add_document", Args(new
        {
            journeyId = id,
            title = "Too large",
            data = Convert.ToBase64String(Pdfs.OfSize(AssetLimits.MaxBytes + 1)),
        }))));
        // add_image takes only images, as it did.
        Assert.Equal((400, "notAnImage"), Refusal(await writer.CallToolAsync("add_image", Args(new
        {
            journeyId = id,
            title = "A PDF",
            data = Convert.ToBase64String(pdf),
        }))));
        Assert.Single((await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets")).EnumerateArray());
    }

    [Fact]
    public async Task An_agents_export_comes_whole_up_to_what_an_import_takes_and_is_refused_past_it()
    {
        var app = await StartAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        var reader = await ConnectAsync(app, await TokenAsync(app.Client, "read", includesPersonal: true));
        int section = (await GetJsonAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/sections"))[0].GetProperty("id").GetInt32();
        string text = Text(await reader.CallToolAsync("export_journey", Args(new { journeyId = id })));
        string first = JsonSerializer.Deserialize<JsonElement>(text).GetProperty("concepts")[0].GetProperty("sections")[0].GetProperty("text").GetString()!;
        long room = JourneyImport.MaxBytes - System.Text.Encoding.UTF8.GetByteCount(text);

        // A Section grown by plain letters grows the file by as many bytes: just under the limit, then just past it. The
        // margin is for the time of export, whose length can change by a few digits.
        async Task<CallToolResult> ExportWithAsync(long more)
        {
            using (var scope = app.Services.CreateScope())
            {
                string grown = first + new string('a', (int)more);
                await scope.ServiceProvider.GetRequiredService<LapillosDb>().Set<Section>().Where(s => s.Id == section)
                    .ExecuteUpdateAsync(u => u.SetProperty(s => s.Text, grown));
            }

            return await reader.CallToolAsync("export_journey", Args(new { journeyId = id }));
        }

        var whole = await ExportWithAsync(room - 64);
        Assert.False(whole.IsError == true);
        Assert.InRange(System.Text.Encoding.UTF8.GetByteCount(Text(whole)), JourneyImport.MaxBytes - 128, JourneyImport.MaxBytes);
        Assert.Equal(id, JsonSerializer.Deserialize<JsonElement>(Text(whole)).GetProperty("journey").GetProperty("id").GetString());

        var refused = await ExportWithAsync(room + 64);
        Assert.Equal((413, "exportTooLarge"), Refusal(refused));
        Assert.False(JsonSerializer.Deserialize<JsonElement>(Text(refused)).TryGetProperty("journey", out _));

        // The app says so before the download, for the export that holds the text and for the one for a repository.
        async Task<(bool, bool)> TooLargeAsync()
        {
            var found = await GetJsonAsync(app.Client, $"/api/journeys/{id}/export/tooLarge");
            return (found.GetProperty("journey").GetBoolean(), found.GetProperty("repository").GetBoolean());
        }

        await ExportWithAsync(room + 100_000);
        Assert.Equal((true, true), await TooLargeAsync());
        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<LapillosDb>().Set<Section>().Where(s => s.Id == section)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.Visibility, Visibility.Personal));
        }

        Assert.Equal((true, false), await TooLargeAsync());

        // A public Asset that fits once and wouldn't twice.
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            string drawing = new('a', (int)(JourneyImport.MaxBytes * 6 / 10));
            db.Assets.Add(new JourneyAsset
            {
                Id = Guid.CreateVersion7(),
                JourneyId = Guid.Parse(id),
                Kind = AssetKind.Diagram,
                Origin = AssetOrigin.Extraction,
                Title = "Large",
                MediaType = DiagramTitles.MediaType,
                Size = drawing.Length,
                Sha256 = AssetStore.Hash(System.Text.Encoding.UTF8.GetBytes(drawing)),
                Text = drawing,
                Visibility = Visibility.Public,
                PersonId = People.Owner,
                AddedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        Assert.Equal((true, false), await TooLargeAsync());
        await ExportWithAsync(0);
        Assert.Equal((false, false), await TooLargeAsync());
    }

    [Fact]
    public async Task An_agents_export_names_images_and_PDFs_by_reference_and_carries_Diagrams_by_whom_it_may()
    {
        var app = await StartSignedInAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        await WriteSectionAsync(app, id, root, $"Lava flows.\n\n```mermaid\n{Flowchart}\n```\n");
        var owner = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        var plain = await ConnectAsync(app, await TokenAsync(app.Client, "read"));
        byte[] pdf = Pdfs.Compressed();
        string image = Json(await owner.CallToolAsync("add_image", Args(new { journeyId = id, title = "Night flow", data = Convert.ToBase64String(Images.Png), conceptIds = new[] { root } })))
            .GetProperty("id").GetString()!;
        string document = Json(await owner.CallToolAsync("add_document", Args(new { journeyId = id, title = "Field notes", data = Convert.ToBase64String(pdf), conceptIds = new[] { root } })))
            .GetProperty("id").GetString()!;
        string diagram = Json(await owner.CallToolAsync("extract_diagrams", Args(new { journeyId = id, conceptId = root })))
            .GetProperty("diagrams")[0].GetProperty("asset").GetProperty("id").GetString()!;
        foreach (string shown in new[] { document, diagram })
        {
            (await app.Client.PutAsJsonAsync($"/api/journeys/{id}/assets/{shown}/visibility", new { visibility = "public" })).EnsureSuccessStatusCode();
        }

        // The owner, with personal text: every Asset, the image and PDF named by reference and the Diagram whole.
        var all = JsonSerializer.Deserialize<JsonElement>(Text(await owner.CallToolAsync("export_journey", Args(new { journeyId = id }))));
        Assert.Equal(DataVersion.Current, all.GetProperty("version").GetInt32());
        var assets = all.GetProperty("assets").EnumerateArray().ToDictionary(a => a.GetProperty("title").GetString()!);
        Assert.Equal(3, assets.Count);
        var notes = assets["Field notes"];
        Assert.Equal(JsonValueKind.Null, notes.GetProperty("data").ValueKind);
        Assert.Equal((id, document, pdf.Length, AssetStore.Hash(pdf), "get_asset"), (
            notes.GetProperty("reference").GetProperty("journeyId").GetString(), notes.GetProperty("reference").GetProperty("assetId").GetString(),
            notes.GetProperty("reference").GetProperty("size").GetInt64(), notes.GetProperty("reference").GetProperty("sha256").GetString(),
            notes.GetProperty("reference").GetProperty("retrieve").GetString()));
        Assert.Equal(image, assets["Night flow"].GetProperty("reference").GetProperty("assetId").GetString());
        var kept = assets.Values.Single(a => a.GetProperty("kind").GetString() == "Diagram");
        Assert.Equal((Flowchart, false), (kept.GetProperty("text").GetString(), kept.TryGetProperty("reference", out _)));
        Assert.Equal([root], notes.GetProperty("conceptIds").EnumerateArray().Select(c => c.GetString()));

        // Without personal text, and for another reader of a shared journey even with it: only public Assets.
        var publicOnly = JsonSerializer.Deserialize<JsonElement>(Text(await plain.CallToolAsync("export_journey", Args(new { journeyId = id }))));
        Assert.Equal(["Field notes", kept.GetProperty("title").GetString()], publicOnly.GetProperty("assets").EnumerateArray().Select(a => a.GetProperty("title").GetString()));
        await ShareAsync(app.Client, id, "read");
        var reader = await ConnectAsync(app, await TokenAsync(bea, "write", includesPersonal: true));
        string shared = Text(await reader.CallToolAsync("export_journey", Args(new { journeyId = id })));
        Assert.Equal(2, JsonSerializer.Deserialize<JsonElement>(shared).GetProperty("assets").GetArrayLength());

        // With files, the same file as the app's export, to the byte but for when it was made: each image and PDF inside, and
        // no reference.
        string withFiles = Text(await owner.CallToolAsync("export_journey", Args(new { journeyId = id, withFiles = true })));
        Assert.Equal(Undated(await app.Client.GetStringAsync($"/api/journeys/{id}/export")), Undated(withFiles));
        var carried = JsonSerializer.Deserialize<JsonElement>(withFiles).GetProperty("assets").EnumerateArray().ToDictionary(a => a.GetProperty("title").GetString()!);
        Assert.Equal(3, carried.Count);
        Assert.Equal(pdf, carried["Field notes"].GetProperty("data").GetBytesFromBase64());
        Assert.False(carried["Field notes"].TryGetProperty("reference", out _));
        Assert.Equal(Images.Png, carried["Night flow"].GetProperty("data").GetBytesFromBase64());

        // Asking for the files widens nothing: the same Assets as without them, by whom it may.
        foreach (var asking in new[] { plain, reader })
        {
            string theirs = Text(await asking.CallToolAsync("export_journey", Args(new { journeyId = id, withFiles = true })));
            Assert.Equal(["Field notes", kept.GetProperty("title").GetString()], JsonSerializer.Deserialize<JsonElement>(theirs).GetProperty("assets").EnumerateArray().Select(a => a.GetProperty("title").GetString()));
            Assert.DoesNotContain(Convert.ToBase64String(Images.Png), theirs, StringComparison.Ordinal);
        }
    }

    /// <summary>An export without when it was made, which is all that differs between two of an unchanged journey.</summary>
    private static string Undated(string export)
    {
        string at = JsonSerializer.Deserialize<JsonElement>(export).GetProperty("exportedAt").GetRawText();
        return export.Replace($"\"exportedAt\": {at}", "", StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_export_for_a_repository_is_the_same_file_from_the_app_and_an_agent_with_its_public_files_inside()
    {
        var app = await StartSignedInAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        await WriteSectionAsync(app, id, root, $"Lava flows.\n\n```mermaid\n{Flowchart}\n```\n");
        var owner = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        byte[] pdf = Pdfs.Compressed();
        Json(await owner.CallToolAsync("add_image", Args(new { journeyId = id, title = "Kept to myself", data = Convert.ToBase64String(Images.Jpeg), conceptIds = new[] { root } })));
        string image = Json(await owner.CallToolAsync("add_image", Args(new { journeyId = id, title = "Night flow", data = Convert.ToBase64String(Images.Png), conceptIds = new[] { root } })))
            .GetProperty("id").GetString()!;
        string document = Json(await owner.CallToolAsync("add_document", Args(new { journeyId = id, title = "Field notes", data = Convert.ToBase64String(pdf), conceptIds = new[] { root } })))
            .GetProperty("id").GetString()!;
        string diagram = Json(await owner.CallToolAsync("extract_diagrams", Args(new { journeyId = id, conceptId = root })))
            .GetProperty("diagrams")[0].GetProperty("asset").GetProperty("id").GetString()!;
        foreach (string shown in new[] { image, document, diagram })
        {
            (await app.Client.PutAsJsonAsync($"/api/journeys/{id}/assets/{shown}/visibility", new { visibility = "public" })).EnsureSuccessStatusCode();
        }

        string file = Text(await owner.CallToolAsync("export_journey", Args(new { journeyId = id, forRepository = true })));

        var assets = JsonSerializer.Deserialize<JsonElement>(file).GetProperty("assets").EnumerateArray().ToList();
        Assert.Equal(["Image", "Document", "Diagram"], assets.Select(a => a.GetProperty("kind").GetString()));
        Assert.Equal([Images.Png, pdf, null], assets.Select(a => a.GetProperty("data").ValueKind == JsonValueKind.Null ? null : a.GetProperty("data").GetBytesFromBase64()));
        Assert.All(assets, a => Assert.False(a.TryGetProperty("reference", out _) || a.TryGetProperty("reader", out _)));
        // In a stable order: exported again unchanged, it is the same file, from the app too, and with files or not.
        Assert.Equal(file, Text(await owner.CallToolAsync("export_journey", Args(new { journeyId = id, forRepository = true, withFiles = true }))));
        Assert.Equal(file, await app.Client.GetStringAsync($"/api/journeys/{id}/export?for=repository"));

        // Another Lapillos, which has never seen the journey, takes it with every file.
        var other = await StartAsync();
        var there = await ConnectAsync(other, await TokenAsync(other.Client, "write"));
        string copy = Json(await there.CallToolAsync("import_journey", Args(new { journey = JsonSerializer.Deserialize<JsonElement>(file) }))).GetProperty("id").GetString()!;
        var copied = (await GetJsonAsync(other.Client, $"/api/journeys/{copy}/assets")).EnumerateArray().ToList();
        Assert.Equal(["Night flow", "Field notes"], copied.Take(2).Select(a => a.GetProperty("title").GetString()));
        Assert.Equal(Images.Png, await other.Client.GetByteArrayAsync(copied[0].GetProperty("url").GetString()));
        Assert.Equal(pdf, await other.Client.GetByteArrayAsync(copied[1].GetProperty("url").GetString()));

        // Whoever may read the journey gets the same file, and nobody else any.
        var reader = await ConnectAsync(app, await TokenAsync(bea, "read", includesPersonal: true));
        Assert.Equal((404, "notFound"), Refusal(await reader.CallToolAsync("export_journey", Args(new { journeyId = id, forRepository = true }))));
        await ShareAsync(app.Client, id, "read");
        Assert.Equal(
            await app.Client.GetStringAsync($"/api/journeys/{id}/export?for=repository"),
            Text(await reader.CallToolAsync("export_journey", Args(new { journeyId = id, forRepository = true }))));
    }

    [Fact]
    public async Task An_export_with_files_restores_what_was_deleted_since_and_carries_the_largest_file_whole()
    {
        var app = await StartAsync();
        var (id, _) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        var writer = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        byte[] largest = Pdfs.OfSize(AssetLimits.MaxBytes);
        string document = Json(await writer.CallToolAsync("add_document", Args(new { journeyId = id, title = "Survey", data = Convert.ToBase64String(largest) })))
            .GetProperty("id").GetString()!;
        string references = Text(await writer.CallToolAsync("export_journey", Args(new { journeyId = id })));
        string snapshot = Text(await writer.CallToolAsync("export_journey", Args(new { journeyId = id, withFiles = true })));
        Assert.True(references.Length < 100_000);
        (await app.Client.DeleteAsync($"/api/journeys/{id}/assets/{document}")).EnsureSuccessStatusCode();

        Assert.Equal((400, "journeyInvalid"), Refusal(await writer.CallToolAsync("import_journey", Args(new { journey = JsonSerializer.Deserialize<JsonElement>(references) }))));
        var restored = await app.Client.PostAsync("/api/journeys/import", new StringContent(snapshot));

        restored.EnsureSuccessStatusCode();
        string copy = (await restored.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        var asset = Assert.Single((await GetJsonAsync(app.Client, $"/api/journeys/{copy}/assets")).EnumerateArray());
        Assert.Equal(largest, await app.Client.GetByteArrayAsync(asset.GetProperty("url").GetString()));
    }

    [Fact]
    public async Task An_image_whose_file_is_cut_short_or_missing_is_named_but_never_sent_or_referred_to()
    {
        var app = await StartAsync();
        var (id, _) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        var owner = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        string image = Json(await owner.CallToolAsync("add_image", Args(new { journeyId = id, title = "Night flow", data = Convert.ToBase64String(Images.Png) })))
            .GetProperty("id").GetString()!;
        string file = app.Services.GetRequiredService<AssetStore>().PathOf(Guid.Parse(id), Guid.Parse(image));

        await File.WriteAllBytesAsync(file, [1, 2, 3]);
        await IsNamedOnlyAsync();
        File.Delete(file);
        await IsNamedOnlyAsync();

        async Task IsNamedOnlyAsync()
        {
            Assert.Contains("\"fileMissing\":true", Assert.IsType<TextContentBlock>(
                Assert.Single((await owner.CallToolAsync("get_asset", Args(new { journeyId = id, assetId = image }))).Content)).Text);
            foreach (bool withFiles in new[] { false, true })
            {
                var without = JsonSerializer.Deserialize<JsonElement>(Text(await owner.CallToolAsync("export_journey", Args(new { journeyId = id, withFiles }))));
                var lost = Assert.Single(without.GetProperty("assets").EnumerateArray());
                Assert.Equal(("Night flow", JsonValueKind.Null, false),
                    (lost.GetProperty("title").GetString(), lost.GetProperty("data").ValueKind, lost.TryGetProperty("reference", out _)));
                var imported = JsonSerializer.Deserialize<JsonElement>(Text(await owner.CallToolAsync("import_journey", Args(new { journey = without }))));
                Assert.Equal(["Night flow"], imported.GetProperty("assetsLeftOut").EnumerateArray().Select(t => t.GetString()));
            }
        }
    }

    [Fact]
    public async Task An_export_that_cant_open_a_file_closes_those_it_opened()
    {
        var app = await StartAsync();
        var (id, _) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        var writer = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        var store = app.Services.GetRequiredService<AssetStore>();
        var paths = new List<string>();
        foreach (string title in new[] { "First", "Second" })
        {
            string asset = Json(await writer.CallToolAsync("add_image", Args(new { journeyId = id, title, data = Convert.ToBase64String(Images.Png) })))
                .GetProperty("id").GetString()!;
            paths.Add(store.PathOf(Guid.Parse(id), Guid.Parse(asset)));
        }

        // There, but held by someone who shares it with nobody.
        await using (new FileStream(paths[1], FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.True((await writer.CallToolAsync("export_journey", Args(new { journeyId = id, withFiles = true }))).IsError);
        }

        // Opened by nobody else, or this would be refused.
        await using var alone = new FileStream(paths[0], FileMode.Open, FileAccess.Read, FileShare.None);
    }

    [Fact]
    public async Task An_import_reads_referenced_files_only_where_the_Person_may_read_them_and_says_which_it_cant()
    {
        var app = await StartSignedInAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        var owner = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        byte[] pdf = Pdfs.Compressed();
        string document = Json(await owner.CallToolAsync("add_document", Args(new { journeyId = id, title = "Field notes", data = Convert.ToBase64String(pdf), conceptIds = new[] { root } })))
            .GetProperty("id").GetString()!;
        Json(await owner.CallToolAsync("add_image", Args(new { journeyId = id, title = "Night flow", data = Convert.ToBase64String(Images.Png) })));
        string file = Text(await owner.CallToolAsync("export_journey", Args(new { journeyId = id })));

        // The owner's own export comes back whole, each file read from where it is kept.
        var copy = Json(await owner.CallToolAsync("import_journey", Args(new { journey = JsonSerializer.Deserialize<JsonElement>(file) })));
        string copyId = copy.GetProperty("id").GetString()!;
        var copied = (await GetJsonAsync(app.Client, $"/api/journeys/{copyId}/assets")).EnumerateArray().ToList();
        Assert.Equal(["Field notes", "Night flow"], copied.Select(a => a.GetProperty("title").GetString()));
        Assert.Equal(pdf, await app.Client.GetByteArrayAsync(copied[0].GetProperty("url").GetString()));
        Assert.NotEqual(document, copied[0].GetProperty("id").GetString());
        Assert.Equal(["Lava"], copied[0].GetProperty("concepts").EnumerateArray().Select(c => c.GetProperty("name").GetString()));

        // Through the app too, which reads what its Person may read.
        var byApp = await app.Client.PostAsync("/api/journeys/import", new StringContent(file));
        Assert.Equal(HttpStatusCode.OK, byApp.StatusCode);

        // Someone who may not read that journey gets neither file, and is told which and what to do instead.
        var stranger = await ConnectAsync(app, await TokenAsync(bea, "write", includesPersonal: true));
        var refused = await stranger.CallToolAsync("import_journey", Args(new { journey = JsonSerializer.Deserialize<JsonElement>(file) }));
        Assert.Equal((400, "journeyInvalid"), Refusal(refused));
        var why = JsonSerializer.Deserialize<JsonElement>(Text(refused));
        Assert.StartsWith("2 Assets' files aren't in this file", why.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Contains("Export the journey from the app", why.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Equal(["$.assets[0]", "$.assets[1]"], why.GetProperty("problems").EnumerateArray().Select(p => p.GetProperty("path").GetString()));

        // Shared with them, they read the public PDF and not the personal image, which a token without personal text never reads.
        (await app.Client.PutAsJsonAsync($"/api/journeys/{id}/assets/{document}/visibility", new { visibility = "public" })).EnsureSuccessStatusCode();
        await ShareAsync(app.Client, id, "read");
        var one = JsonSerializer.Deserialize<JsonElement>(Text(await stranger.CallToolAsync("import_journey", Args(new { journey = JsonSerializer.Deserialize<JsonElement>(file) }))));
        Assert.Equal(["$.assets[1]"], one.GetProperty("problems").EnumerateArray().Select(p => p.GetProperty("path").GetString()));
        // So does their import through the app, which saves nothing when a file can't be read.
        int before = (await GetJsonAsync(bea, "/api/journeys")).GetProperty("journeys").GetArrayLength();
        var byReader = await bea.PostAsync("/api/journeys/import", new StringContent(file));
        Assert.Equal(HttpStatusCode.BadRequest, byReader.StatusCode);
        var readerWhy = await byReader.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(["$.assets[1]"], readerWhy.GetProperty("problems").EnumerateArray().Select(p => p.GetProperty("path").GetString()));
        Assert.Equal(before, (await GetJsonAsync(bea, "/api/journeys")).GetProperty("journeys").GetArrayLength());
        var withoutPersonal = await ConnectAsync(app, await TokenAsync(app.Client, "write"));
        Assert.Equal((400, "journeyInvalid"), Refusal(await withoutPersonal.CallToolAsync("import_journey", Args(new { journey = JsonSerializer.Deserialize<JsonElement>(file) }))));

        // Bytes other than the reference says are refused; bytes given in data are taken, wherever the reference points.
        string other = file.Replace(AssetStore.Hash(pdf), new string('0', 64), StringComparison.Ordinal);
        Assert.Equal((400, "journeyInvalid"), Refusal(await owner.CallToolAsync("import_journey", Args(new { journey = JsonSerializer.Deserialize<JsonElement>(other) }))));
        // So is a size other than the file's, which the journey's and the server's room are counted by.
        var smaller = JsonSerializer.Deserialize<JsonNode>(file)!;
        smaller["assets"]![0]!["reference"]!["size"] = 1;
        Assert.Equal((400, "journeyInvalid"), Refusal(await owner.CallToolAsync("import_journey", Args(new { journey = JsonSerializer.Deserialize<JsonElement>(smaller.ToJsonString()) }))));
        var supplied = JsonSerializer.Deserialize<JsonNode>(file)!;
        foreach (var asset in supplied["assets"]!.AsArray())
        {
            asset!["data"] = asset["title"]!.GetValue<string>() == "Field notes" ? Convert.ToBase64String(pdf) : Convert.ToBase64String(Images.Png);
            asset["reference"]!["journeyId"] = Guid.NewGuid().ToString();
        }

        string mine = Json(await stranger.CallToolAsync("import_journey", Args(new { journey = JsonSerializer.Deserialize<JsonElement>(supplied.ToJsonString()) })))
            .GetProperty("id").GetString()!;
        Assert.Equal(2, (await GetJsonAsync(bea, $"/api/journeys/{mine}/assets")).GetArrayLength());

        // A file the server can't read is said so with the rest, not answered with an error of its own.
        string kept = app.Services.GetRequiredService<AssetStore>().PathOf(Guid.Parse(id), Guid.Parse(document));
        File.Delete(kept);
        Directory.CreateDirectory(kept);
        var unread = await owner.CallToolAsync("import_journey", Args(new { journey = JsonSerializer.Deserialize<JsonElement>(file) }));
        Assert.Equal((400, "journeyInvalid"), Refusal(unread));
        Assert.Equal(["$.assets[0]"], JsonSerializer.Deserialize<JsonElement>(Text(unread)).GetProperty("problems").EnumerateArray().Select(p => p.GetProperty("path").GetString()));
    }

    [Fact]
    public async Task An_agent_supplies_a_map_and_every_export_carries_it_whole_to_another_server()
    {
        var app = await StartAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        var writer = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        var plain = await ConnectAsync(app, await TokenAsync(app.Client, "read"));

        var added = Json(await writer.CallToolAsync("add_map", Args(new
        {
            journeyId = id,
            link = "https://www.google.com/maps/place/Mount+Etna/@37.7510042,14.9124349,12z/data=!4m2!8m2!3d37.7510042!4d14.9934349?entry=ttu",
            conceptIds = new[] { root },
        })));
        string assetId = added.GetProperty("id").GetString()!;
        Assert.Equal(("Map", "Mount Etna", "personal", "Claude Code", "https://www.google.com/maps/search/?api=1&query=Mount%20Etna"), (
            added.GetProperty("kind").GetString(), added.GetProperty("title").GetString(), added.GetProperty("visibility").GetString(),
            added.GetProperty("agent").GetString(), added.GetProperty("mapUrl").GetString()));
        Json(await writer.CallToolAsync("add_map", Args(new { journeyId = id, title = "Around it", latitude = 37.75, longitude = 14.99, zoom = 9 })));

        // What it is, and no file.
        var read = await writer.CallToolAsync("get_asset", Args(new { journeyId = id, assetId }));
        Assert.Single(read.Content);
        const string Etna = """{"place":"Mount Etna","latitude":37.7510042,"longitude":14.9934349,"zoom":12}""";
        Assert.Equal(Etna, Json(read).GetProperty("map").GetRawText());
        Assert.Equal((404, "notFound"), Refusal(await plain.CallToolAsync("get_asset", Args(new { journeyId = id, assetId }))));
        Assert.DoesNotContain("Etna", Text(await plain.CallToolAsync("list_assets", Args(new { journeyId = id }))), StringComparison.Ordinal);
        Assert.DoesNotContain("Etna", Text(await plain.CallToolAsync("export_journey", Args(new { journeyId = id }))), StringComparison.Ordinal);

        Assert.Equal((403, "writeRefused"), Refusal(await plain.CallToolAsync("add_map", Args(new { journeyId = id, place = "Mount Etna" }))));
        Assert.Equal((400, "mapLinkShortened"), Refusal(await writer.CallToolAsync("add_map", Args(new { journeyId = id, link = "https://maps.app.goo.gl/AbCdEf123" }))));
        Assert.Equal((400, "mapInvalid"), Refusal(await writer.CallToolAsync("add_map", Args(new { journeyId = id, title = "Nowhere" }))));
        Assert.Equal((400, "mapInvalid"), Refusal(await writer.CallToolAsync("add_map", Args(new { journeyId = id, latitude = 91, longitude = 0 }))));
        Assert.Equal((400, "assetTitleInvalid"), Refusal(await writer.CallToolAsync("add_map", Args(new { journeyId = id, place = "Mount Etna", title = "www.example.com" }))));
        Assert.Equal((404, "conceptNotFound"), Refusal(await writer.CallToolAsync("add_map", Args(new { journeyId = id, place = "Mount Etna", conceptIds = new[] { "c9999" } }))));

        // The agent's own export, which names images by reference, has the map itself, as the app's file does.
        var elsewhere = await StartAsync();
        var there = await ConnectAsync(elsewhere, await TokenAsync(elsewhere.Client, "write", includesPersonal: true));
        foreach (object how in new object[] { new { journeyId = id }, new { journeyId = id, withFiles = true } })
        {
            var file = JsonSerializer.Deserialize<JsonElement>(Text(await writer.CallToolAsync("export_journey", Args(how))));
            var first = file.GetProperty("assets")[0];
            Assert.Equal(Etna, JsonSerializer.Serialize(first.GetProperty("map")));
            Assert.False(first.TryGetProperty("reference", out _));
            string copy = Json(await there.CallToolAsync("import_journey", Args(new { journey = file }))).GetProperty("id").GetString()!;
            var copied = (await GetJsonAsync(elsewhere.Client, $"/api/journeys/{copy}/assets")).EnumerateArray().ToList();
            Assert.Equal(["Mount Etna", "Around it"], copied.Select(a => a.GetProperty("title").GetString()));
            Assert.Equal(Etna, copied[0].GetProperty("map").GetRawText());
        }
    }

    [Fact]
    public async Task An_agent_reads_a_Diagram_Asset_as_its_Mermaid_text()
    {
        var app = await StartAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        int section = (await GetJsonAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/sections"))[0].GetProperty("id").GetInt32();
        const string diagram = "flowchart LR\nA --> B";
        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<LapillosDb>().Set<Section>().Where(s => s.Id == section)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.Text, $"```mermaid\n{diagram}\n```"));
        }

        var saved = await app.Client.PostAsJsonAsync($"/api/journeys/{id}/assets/diagrams", new { sectionId = section, at = 0, text = diagram });
        Assert.Equal(HttpStatusCode.Created, saved.StatusCode);
        string assetId = (await saved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        var writer = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));

        var read = await writer.CallToolAsync("get_asset", Args(new { journeyId = id, assetId }));

        var described = Json(read);
        Assert.Equal(("Diagram", diagram), (described.GetProperty("kind").GetString(), described.GetProperty("text").GetString()));
        Assert.Single(read.Content);
    }

    /// <summary>A Section's text with three Inline Diagrams: a flowchart, one the app doesn't draw, and a timeline.</summary>
    private const string Flowchart = "flowchart LR\nA[Lava] --> B[Pumice]";
    private const string Undrawn = "graph TD\nA-->B";
    private const string Timeline = "timeline\ntitle Eruptions\n79 : Vesuvius";
    private const string WithDiagrams =
        $"Lava cools.\n\n```mermaid\n{Flowchart}\n```\n\nSome of it froths.\n\n```mermaid\n{Undrawn}\n```\n\n```mermaid\n{Timeline}\n```\n";

    [Fact]
    public async Task An_agent_keeps_chosen_Diagrams_or_a_Concepts_and_asking_again_finds_what_was_kept()
    {
        var app = await StartAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        int section = await WriteSectionAsync(app, id, root, WithDiagrams);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        var before = Json(await mcp.CallToolAsync("read_concept", Args(new { journeyId = id, conceptId = root })));

        var listed = Json(await mcp.CallToolAsync("list_diagrams", Args(new { journeyId = id, conceptId = root }))).EnumerateArray().ToList();
        Assert.Equal([Flowchart, Undrawn, Timeline], listed.Select(d => d.GetProperty("text").GetString()));
        Assert.Equal([true, false, true], listed.Select(d => d.GetProperty("supported").GetBoolean()));
        Assert.Equal(["Flowchart", null, "Timeline"], listed.Select(d => d.TryGetProperty("kind", out var kind) ? kind.GetString() : null));
        Assert.All(listed, d => Assert.Equal((root, section), (d.GetProperty("conceptId").GetString(), d.GetProperty("sectionId").GetInt32())));
        Assert.All(listed, d => Assert.False(d.TryGetProperty("assetId", out _)));
        int first = listed[0].GetProperty("at").GetInt32();

        var chosen = Json(await mcp.CallToolAsync("extract_diagrams", Args(new
        {
            journeyId = id,
            diagrams = new[] { new { sectionId = section, at = first, text = Flowchart, title = "Lava to pumice" } },
        })));
        Assert.Equal((1, 0), (chosen.GetProperty("saved").GetInt32(), chosen.GetProperty("alreadySaved").GetInt32()));
        var kept = chosen.GetProperty("diagrams")[0];
        Assert.Equal(("saved", section, first), (kept.GetProperty("status").GetString(), kept.GetProperty("sectionId").GetInt32(), kept.GetProperty("at").GetInt32()));
        var asset = kept.GetProperty("asset");
        string assetId = asset.GetProperty("id").GetString()!;
        Assert.Equal(
            ("Diagram", "Lava to pumice", Flowchart, "personal", "Claude Code"),
            (asset.GetProperty("kind").GetString(), asset.GetProperty("title").GetString(), asset.GetProperty("text").GetString(),
                asset.GetProperty("visibility").GetString(), asset.GetProperty("agent").GetString()));
        Assert.Equal([root], asset.GetProperty("concepts").EnumerateArray().Select(c => c.GetProperty("id").GetString()));
        Assert.Equal(section, asset.GetProperty("derivation").GetProperty("sectionId").GetInt32());
        Assert.Equal(assetId, Json(await mcp.CallToolAsync("list_diagrams", Args(new { journeyId = id, conceptId = root })))[0].GetProperty("assetId").GetString());

        var whole = Json(await mcp.CallToolAsync("extract_diagrams", Args(new { journeyId = id, conceptId = root })));
        Assert.Equal(["alreadySaved", "notSupported", "saved"], whole.GetProperty("diagrams").EnumerateArray().Select(d => d.GetProperty("status").GetString()));
        Assert.Equal((1, 1), (whole.GetProperty("saved").GetInt32(), whole.GetProperty("alreadySaved").GetInt32()));
        Assert.Equal(assetId, whole.GetProperty("diagrams")[0].GetProperty("asset").GetProperty("id").GetString());
        Assert.False(whole.GetProperty("diagrams")[1].TryGetProperty("asset", out _));
        string timeline = whole.GetProperty("diagrams")[2].GetProperty("asset").GetProperty("id").GetString()!;

        // A retry, after an answer that was lost, keeps nothing twice.
        var again = Json(await mcp.CallToolAsync("extract_diagrams", Args(new { journeyId = id, conceptId = root })));
        Assert.Equal(["alreadySaved", "notSupported", "alreadySaved"], again.GetProperty("diagrams").EnumerateArray().Select(d => d.GetProperty("status").GetString()));
        Assert.Equal(timeline, again.GetProperty("diagrams")[2].GetProperty("asset").GetProperty("id").GetString());
        Assert.Equal(2, (await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets")).GetArrayLength());

        var stale = Json(await mcp.CallToolAsync("extract_diagrams", Args(new
        {
            journeyId = id,
            diagrams = new object[]
            {
                new { sectionId = section, at = first + 1, text = Flowchart },
                new { sectionId = section, at = first, text = Timeline },
                new { sectionId = 99999, at = 0, text = Flowchart },
            },
        })));
        Assert.Equal(["stale", "stale", "sectionNotFound"], stale.GetProperty("diagrams").EnumerateArray().Select(d => d.GetProperty("status").GetString()));

        // Keeping them changed neither the text nor its Version.
        var after = Json(await mcp.CallToolAsync("read_concept", Args(new { journeyId = id, conceptId = root })));
        Assert.Equal(before.GetProperty("version").GetInt32(), after.GetProperty("version").GetInt32());
        Assert.Equal(before.GetProperty("sections").GetRawText(), after.GetProperty("sections").GetRawText());
    }

    [Fact]
    public async Task Keeping_Diagrams_needs_a_write_token_that_includes_personal_text_and_a_whole_request()
    {
        var app = await StartAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        int section = await WriteSectionAsync(app, id, root, WithDiagrams);
        var reading = await ConnectAsync(app, await TokenAsync(app.Client, "read", includesPersonal: true));
        var plain = await ConnectAsync(app, await TokenAsync(app.Client, "write"));
        var writer = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        object all = new { journeyId = id, conceptId = root };

        Assert.Equal(3, Json(await reading.CallToolAsync("list_diagrams", Args(all))).GetArrayLength());
        Assert.Equal((403, "writeRefused"), Refusal(await reading.CallToolAsync("extract_diagrams", Args(all))));
        Assert.Equal((403, "personalTextNeeded"), Refusal(await plain.CallToolAsync("extract_diagrams", Args(all))));

        Assert.Equal((400, "diagramRequestInvalid"), Refusal(await writer.CallToolAsync("extract_diagrams", Args(new { journeyId = id }))));
        Assert.Equal((400, "diagramRequestInvalid"), Refusal(await writer.CallToolAsync("extract_diagrams", Args(new
        {
            journeyId = id,
            conceptId = root,
            diagrams = new[] { new { sectionId = section, at = 0, text = Flowchart } },
        }))));
        var incomplete = await writer.CallToolAsync("extract_diagrams", Args(new
        {
            journeyId = id,
            diagrams = new object[] { new { sectionId = section, at = 0 }, new { sectionId = section, at = -1, text = Flowchart, title = "https://example.com" } },
        }));
        Assert.Equal((400, "diagramRequestInvalid"), Refusal(incomplete));
        Assert.Equal(
            ["$.diagrams[0].text", "$.diagrams[1].at", "$.diagrams[1].title"],
            JsonSerializer.Deserialize<JsonElement>(Text(incomplete)).GetProperty("problems").EnumerateArray().Select(p => p.GetProperty("path").GetString()));
        Assert.Equal((404, "conceptNotFound"), Refusal(await writer.CallToolAsync("extract_diagrams", Args(new { journeyId = id, conceptId = "c9999" }))));
        Assert.Equal((404, "conceptNotFound"), Refusal(await reading.CallToolAsync("list_diagrams", Args(new { journeyId = id, conceptId = "c9999" }))));
        Assert.Empty((await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets")).EnumerateArray());
    }

    [Fact]
    public async Task A_Diagram_in_a_personal_Section_is_listed_only_to_a_token_with_personal_text_and_kept_personal()
    {
        var app = await StartAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        int section = await WriteSectionAsync(app, id, root, WithDiagrams, Visibility.Personal);
        var plain = await ConnectAsync(app, await TokenAsync(app.Client, "read"));
        var writer = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        object all = new { journeyId = id, conceptId = root };

        Assert.Empty(Json(await plain.CallToolAsync("list_diagrams", Args(all))).EnumerateArray());
        var kept = Json(await writer.CallToolAsync("extract_diagrams", Args(all)));
        var asset = kept.GetProperty("diagrams")[0].GetProperty("asset");
        Assert.True(asset.GetProperty("derivation").GetProperty("personal").GetBoolean());
        Assert.Equal(section, asset.GetProperty("derivation").GetProperty("sectionId").GetInt32());

        // The owner can't publish it while its Section is personal.
        var published = await app.Client.PutAsJsonAsync(
            $"/api/journeys/{id}/assets/{asset.GetProperty("id").GetString()}/visibility", new { visibility = "public" });
        Assert.Equal(HttpStatusCode.Conflict, published.StatusCode);
        Assert.Empty(Json(await plain.CallToolAsync("list_assets", Args(new { journeyId = id }))).EnumerateArray());
    }

    [Fact]
    public async Task An_empty_or_oversized_Diagram_is_answered_not_supported_and_nothing_is_kept()
    {
        var app = await StartAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        // Within 4,000 characters once its line endings are read, but not as it stands, which is what an import checks.
        string oversized = "flowchart LR\r\n" + string.Join("\r\n", Enumerable.Range(10, 32).Select(i => $"N{i}[{new string('a', 110)}] --> M{i}"));
        Assert.True(oversized.Length > 4000 && oversized.ReplaceLineEndings("\n").Length <= 4000);
        int section = await WriteSectionAsync(app, id, root, $"```mermaid\n```\n\n```mermaid\r\n{oversized}\r\n```\r\n");
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        object all = new { journeyId = id, conceptId = root };

        var listed = Json(await mcp.CallToolAsync("list_diagrams", Args(all))).EnumerateArray().ToList();
        // Text longer than a Diagram may be as it stands, which can't be kept, isn't sent.
        Assert.Equal("", listed[0].GetProperty("text").GetString());
        Assert.False(listed[1].TryGetProperty("text", out _));
        Assert.All(listed, d => Assert.False(d.GetProperty("supported").GetBoolean() || d.TryGetProperty("kind", out _)));

        var whole = Json(await mcp.CallToolAsync("extract_diagrams", Args(all)));
        Assert.Equal(["notSupported", "notSupported"], whole.GetProperty("diagrams").EnumerateArray().Select(d => d.GetProperty("status").GetString()));
        var empty = Json(await mcp.CallToolAsync("extract_diagrams", Args(new
        {
            journeyId = id,
            diagrams = new[] { new { sectionId = section, at = listed[0].GetProperty("at").GetInt32(), text = "" } },
        })));
        Assert.Equal("notSupported", empty.GetProperty("diagrams")[0].GetProperty("status").GetString());

        // The writer refuses it however it is asked for.
        using var scope = app.Services.CreateScope();
        var writer = scope.ServiceProvider.GetRequiredService<JourneyWriter>();
        var result = await writer.ExtractDiagramAsync(
            Guid.Parse(id), Guid.Empty, null, new DiagramOccurrence(section, listed[1].GetProperty("at").GetInt32(), oversized));
        Assert.Equal(ExtractionChange.NotSupported, result.Change);
        Assert.Empty((await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets")).EnumerateArray());
    }

    [Fact]
    public async Task A_Concepts_Diagram_is_kept_only_while_its_Section_is_current()
    {
        var app = await StartAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        object section = new { text = $"```mermaid\n{Flowchart}\n```", model = "claude-opus", visibility = "public" };
        int written = Json(await mcp.CallToolAsync("add_section", Args(new { journeyId = id, conceptId = root, section })))
            .GetProperty("section").GetProperty("id").GetInt32();
        Json(await mcp.CallToolAsync("revise_section", Args(new { journeyId = id, sectionId = written, section })));

        // As if the Concept was written again between reading it and keeping its Diagrams.
        using var scope = app.Services.CreateScope();
        var writer = scope.ServiceProvider.GetRequiredService<JourneyWriter>();
        var stale = await writer.ExtractDiagramAsync(Guid.Parse(id), Guid.Empty, null, new DiagramOccurrence(written, 0, Flowchart, CurrentOnly: true));
        Assert.Equal(ExtractionChange.Stale, stale.Change);

        // Named by its id, an earlier Version's Section is kept.
        var named = Json(await mcp.CallToolAsync("extract_diagrams", Args(new
        {
            journeyId = id,
            diagrams = new[] { new { sectionId = written, at = 0, text = Flowchart } },
        })));
        Assert.Equal("saved", named.GetProperty("diagrams")[0].GetProperty("status").GetString());
    }

    /// <summary>A Section's text with this many different Inline Diagrams.</summary>
    private static string ManyDiagrams(int count) =>
        string.Join("\n\n", Enumerable.Range(1, count).Select(i => $"```mermaid\nflowchart LR\nA{i} --> B{i}\n```"));

    [Fact]
    public async Task Keeping_many_Diagrams_reads_no_more_than_keeping_a_few_and_lists_them_in_the_order_of_the_text()
    {
        int read = 0;
        var hook = new DatabaseHook
        {
            Before = command => _ = command.CommandText.StartsWith("SELECT", StringComparison.Ordinal) ? Interlocked.Increment(ref read) : 0,
        };
        // Nor does any query join several collections into one, which multiplies what it reads.
        var app = await StartAsync(
            s =>
            {
                hook.In(s);
                s.ConfigureDbContext<LapillosDb>(o => o.ConfigureWarnings(w => w.Throw(RelationalEventId.MultipleCollectionIncludeWarning)));
            },
            ["--Mcp:Enabled", "true", "--Mcp:Write", "true"]);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        var reads = new List<int>();
        foreach (int count in new[] { 2, AssetLimits.MaxPerJourney })
        {
            var (id, root) = await StartAndExploreAsync(app.Client, $"Lava {count}", useZotero: false);
            await WriteSectionAsync(app, id, root, ManyDiagrams(count));
            foreach (string status in new[] { "saved", "alreadySaved" })
            {
                Interlocked.Exchange(ref read, 0);
                var kept = Json(await mcp.CallToolAsync("extract_diagrams", Args(new { journeyId = id, conceptId = root })));
                reads.Add(Interlocked.Exchange(ref read, 0));
                Assert.Equal(Enumerable.Repeat(status, count), kept.GetProperty("diagrams").EnumerateArray().Select(d => d.GetProperty("status").GetString()));
            }

            var listed = await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets");
            Assert.Equal(
                Enumerable.Range(1, count).Select(i => $"flowchart LR\nA{i} --> B{i}"),
                listed.EnumerateArray().Select(a => a.GetProperty("text").GetString()));
        }

        Assert.Equal(reads[..2], reads[2..]);

        // Nor does naming Diagrams of several Concepts read more than naming one Concept's.
        var (journey, start) = await StartAndExploreAsync(app.Client, "Rocks", useZotero: false);
        var concepts = (await GetJsonAsync(app.Client, $"/api/journeys/{journey}")).GetProperty("concepts").EnumerateArray()
            .Select(c => c.GetProperty("id").GetString()!).Where(c => c != start).Take(3).ToList();
        var named = new List<object>();
        foreach (string concept in concepts)
        {
            await (await app.Client.PostAsync($"/api/journeys/{journey}/concepts/{concept}/explore", null)).Content.ReadAsStringAsync();
            named.Add(new { sectionId = await WriteSectionAsync(app, journey, concept, ManyDiagrams(1)), at = 0, text = "flowchart LR\nA1 --> B1" });
        }

        Interlocked.Exchange(ref read, 0);
        var across = Json(await mcp.CallToolAsync("extract_diagrams", Args(new { journeyId = journey, diagrams = named })));
        int across3 = Interlocked.Exchange(ref read, 0);
        Assert.Equal(["saved", "saved", "saved"], across.GetProperty("diagrams").EnumerateArray().Select(d => d.GetProperty("status").GetString()));
        Assert.Equal(concepts, across.GetProperty("diagrams").EnumerateArray().Select(d => d.GetProperty("asset").GetProperty("concepts")[0].GetProperty("id").GetString()));
        Assert.InRange(across3, 1, reads[0]);
    }

    [Fact]
    public async Task One_request_answers_each_Diagram_in_the_order_asked_and_keeps_one_named_twice_once()
    {
        var app = await StartAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        int section = await WriteSectionAsync(app, id, root, WithDiagrams);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        var at = MermaidFences.Find(WithDiagrams).Select(f => f.At).ToList();
        object timeline = new { sectionId = section, at = at[2], text = Timeline, title = "Eruptions" };

        var kept = Json(await mcp.CallToolAsync("extract_diagrams", Args(new
        {
            journeyId = id,
            diagrams = new object[]
            {
                timeline,
                new { sectionId = section, at = at[1], text = Undrawn },
                new { sectionId = section, at = at[0], text = Timeline },
                timeline,
                new { sectionId = 99999, at = 0, text = Flowchart },
                new { sectionId = section, at = at[0], text = Flowchart },
            },
        })));

        var diagrams = kept.GetProperty("diagrams").EnumerateArray().ToList();
        Assert.Equal(
            ["saved", "notSupported", "stale", "alreadySaved", "sectionNotFound", "saved"], diagrams.Select(d => d.GetProperty("status").GetString()));
        Assert.Equal((2, 1), (kept.GetProperty("saved").GetInt32(), kept.GetProperty("alreadySaved").GetInt32()));
        Assert.Equal(diagrams[0].GetProperty("asset").GetProperty("id").GetString(), diagrams[3].GetProperty("asset").GetProperty("id").GetString());
        Assert.Equal(
            ["Eruptions", diagrams[5].GetProperty("asset").GetProperty("title").GetString()],
            (await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets")).EnumerateArray().Select(a => a.GetProperty("title").GetString()));
    }

    [Fact]
    public async Task A_lock_taken_once_a_request_is_let_in_keeps_nothing_new_and_still_finds_what_was_kept()
    {
        var app = await StartSignedInAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        int section = await WriteSectionAsync(app, id, root, WithDiagrams);
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        await ShareAsync(app.Client, id, "edit");
        var ada = (await GetJsonAsync(app.Client, "/api/me")).GetProperty("id").GetGuid();
        var at = MermaidFences.Find(WithDiagrams).Select(f => f.At).ToList();
        DiagramOccurrence first = new(section, at[0], Flowchart), last = new(section, at[2], Timeline);
        using var scope = app.Services.CreateScope();
        var writer = scope.ServiceProvider.GetRequiredService<JourneyWriter>();
        async Task<IEnumerable<ExtractionChange>> KeepAsync(bool heedLock, params DiagramOccurrence[] wanted) =>
            (await writer.ExtractDiagramsAsync(Guid.Parse(id), ada, "Ada", wanted, null, heedLock)).Select(r => r.Change);
        Assert.Equal([ExtractionChange.Created], await KeepAsync(true, first));

        // Asked of the writer directly, as the request's own check would refuse it before it came here.
        Assert.Equal(HttpStatusCode.OK, (await bea.PutAsync($"/api/journeys/{id}/lock", null)).StatusCode);
        Assert.Equal([ExtractionChange.Existing, ExtractionChange.Locked], await KeepAsync(true, first, last));
        Assert.Equal(1, (await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets")).GetArrayLength());

        // The Person's own lock stops nothing, and neither does another's stop writing that was under way.
        Assert.Equal(HttpStatusCode.NoContent, (await bea.DeleteAsync($"/api/journeys/{id}/lock")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.Client.PutAsync($"/api/journeys/{id}/lock", null)).StatusCode);
        Assert.Equal([ExtractionChange.Created], await KeepAsync(true, last));
        int more = await WriteSectionAsync(app, id, root, $"More.\n\n{WithDiagrams}");
        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.DeleteAsync($"/api/journeys/{id}/lock")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await bea.PutAsync($"/api/journeys/{id}/lock", null)).StatusCode);
        Assert.Equal([ExtractionChange.Created], await KeepAsync(false, new DiagramOccurrence(more, at[0] + "More.\n\n".Length, Flowchart)));
    }

    [Fact]
    public async Task A_request_for_more_Diagrams_than_there_is_room_for_keeps_the_first_that_fit()
    {
        var app = await StartAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        await WriteSectionAsync(app, id, root, ManyDiagrams(5));
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        for (int i = 0; i < AssetLimits.MaxPerJourney - 3; i++)
        {
            Json(await mcp.CallToolAsync("add_image", Args(new { journeyId = id, title = $"Lava {i}", data = Convert.ToBase64String(Images.Png) })));
        }

        var kept = Json(await mcp.CallToolAsync("extract_diagrams", Args(new { journeyId = id, conceptId = root })));

        Assert.Equal(["saved", "saved", "saved", "full", "full"], kept.GetProperty("diagrams").EnumerateArray().Select(d => d.GetProperty("status").GetString()));
        Assert.Equal(AssetLimits.MaxPerJourney, (await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets")).GetArrayLength());
    }

    [Fact]
    public async Task Nobody_locks_the_journey_between_the_look_for_a_lock_and_the_save()
    {
        var hook = new DatabaseHook();
        var app = await StartSignedInAsync(hook.In);
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        await WriteSectionAsync(app, id, root, WithDiagrams);
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        await ShareAsync(app.Client, id, "edit");
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));

        // Once the writer has seen that the journey isn't locked, Bea asks for the lock, and the writer waits a while.
        var looked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var goOn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        hook.After = command =>
        {
            if (command.Transaction is null || !command.CommandText.Contains("\"LockedUntil\"", StringComparison.Ordinal))
            {
                return Task.CompletedTask;
            }

            hook.After = null;
            looked.SetResult();
            return goOn.Task;
        };
        var keeping = mcp.CallToolAsync("extract_diagrams", Args(new { journeyId = id, conceptId = root })).AsTask();
        await looked.Task.WaitAsync(TimeSpan.FromSeconds(20));
        var locking = bea.PutAsync($"/api/journeys/{id}/lock", null);
        Assert.NotSame(locking, await Task.WhenAny(locking, Task.Delay(500)));
        goOn.SetResult();

        Assert.Equal(["saved", "notSupported", "saved"], Json(await keeping).GetProperty("diagrams").EnumerateArray().Select(d => d.GetProperty("status").GetString()));
        // She gets it once they are saved.
        Assert.Equal(HttpStatusCode.OK, (await locking).StatusCode);
        Assert.Equal(2, (await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets")).GetArrayLength());
    }

    [Fact]
    public async Task When_one_Diagram_of_a_request_cant_be_saved_none_is_and_asking_again_keeps_each_once()
    {
        var hook = new DatabaseHook();
        var app = await StartAsync(hook.In, ["--Mcp:Enabled", "true", "--Mcp:Write", "true"]);
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        int section = await WriteSectionAsync(app, id, root, ManyDiagrams(5));
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        var first = MermaidFences.Find(ManyDiagrams(5))[0];
        Json(await mcp.CallToolAsync("extract_diagrams", Args(new { journeyId = id, diagrams = new[] { new { sectionId = section, at = first.At, text = first.Text } } })));
        async Task<(int Assets, int Associations, DateTime Updated)> StoredAsync()
        {
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var journey = Guid.Parse(id);
            return (await db.Assets.CountAsync(a => a.JourneyId == journey), await db.Set<Association>().CountAsync(),
                await db.Journeys.Where(j => j.Id == journey).Select(j => j.UpdatedAt).SingleAsync());
        }

        var before = await StoredAsync();
        Assert.Equal((1, 1), (before.Assets, before.Associations));

        hook.FailAsset(3);
        Assert.True((await mcp.CallToolAsync("extract_diagrams", Args(new { journeyId = id, conceptId = root }))).IsError);
        Assert.Equal(before, await StoredAsync());

        hook.Before = null;
        var again = Json(await mcp.CallToolAsync("extract_diagrams", Args(new { journeyId = id, conceptId = root })));
        Assert.Equal(["alreadySaved", "saved", "saved", "saved", "saved"], again.GetProperty("diagrams").EnumerateArray().Select(d => d.GetProperty("status").GetString()));
        var (assets, associations, updated) = await StoredAsync();
        Assert.Equal((5, 5), (assets, associations));
        Assert.True(updated > before.Updated);
    }

    [Fact]
    public async Task Once_the_journey_is_full_a_Diagram_kept_before_is_still_answered_already_saved()
    {
        var app = await StartAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        int section = await WriteSectionAsync(app, id, root, WithDiagrams);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        var listed = Json(await mcp.CallToolAsync("list_diagrams", Args(new { journeyId = id, conceptId = root })));
        int timeline = listed[2].GetProperty("at").GetInt32();
        string kept = Json(await mcp.CallToolAsync("extract_diagrams", Args(new
        {
            journeyId = id,
            diagrams = new[] { new { sectionId = section, at = timeline, text = Timeline } },
        }))).GetProperty("diagrams")[0].GetProperty("asset").GetProperty("id").GetString()!;
        for (int i = 1; i < AssetLimits.MaxPerJourney; i++)
        {
            Json(await mcp.CallToolAsync("add_image", Args(new { journeyId = id, title = $"Lava {i}", data = Convert.ToBase64String(Images.Png) })));
        }

        var whole = Json(await mcp.CallToolAsync("extract_diagrams", Args(new { journeyId = id, conceptId = root })));

        Assert.Equal(["full", "notSupported", "alreadySaved"], whole.GetProperty("diagrams").EnumerateArray().Select(d => d.GetProperty("status").GetString()));
        Assert.Equal(kept, whole.GetProperty("diagrams")[2].GetProperty("asset").GetProperty("id").GetString());
    }

    [Fact]
    public async Task A_Concepts_Diagrams_are_listed_100_at_a_time_and_kept_50_at_a_time()
    {
        var app = await StartAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        await WriteSectionAsync(app, id, root, string.Concat(Enumerable.Repeat("```mermaid\n```\n\n", 105)));
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));

        Assert.Equal(100, Json(await mcp.CallToolAsync("list_diagrams", Args(new { journeyId = id, conceptId = root }))).GetArrayLength());
        Assert.Equal(5, Json(await mcp.CallToolAsync("list_diagrams", Args(new { journeyId = id, conceptId = root, skip = 100 }))).GetArrayLength());
        var whole = Json(await mcp.CallToolAsync("extract_diagrams", Args(new { journeyId = id, conceptId = root })));
        Assert.Equal((50, true), (whole.GetProperty("diagrams").GetArrayLength(), whole.GetProperty("more").GetBoolean()));
    }

    [Fact]
    public async Task A_Diagram_kept_is_found_again_once_its_Section_is_carried_into_a_new_Version()
    {
        var app = await StartAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        object diagram = new { text = $"```mermaid\n{Flowchart}\n```", model = "claude-opus", visibility = "public" };
        object other = new { text = "Lava cools into basalt.", model = "claude-opus", visibility = "public" };
        int first = Json(await mcp.CallToolAsync("add_section", Args(new { journeyId = id, conceptId = root, section = diagram })))
            .GetProperty("section").GetProperty("id").GetInt32();
        int second = Json(await mcp.CallToolAsync("add_section", Args(new { journeyId = id, conceptId = root, section = other })))
            .GetProperty("section").GetProperty("id").GetInt32();
        string kept = Json(await mcp.CallToolAsync("extract_diagrams", Args(new { journeyId = id, conceptId = root })))
            .GetProperty("diagrams")[0].GetProperty("asset").GetProperty("id").GetString()!;

        // Revising the other Section carries this one, unchanged, into the new Version under a new id.
        Json(await mcp.CallToolAsync("revise_section", Args(new { journeyId = id, sectionId = second, section = other })));
        var listed = Json(await mcp.CallToolAsync("list_diagrams", Args(new { journeyId = id, conceptId = root })))[0];
        int carried = listed.GetProperty("sectionId").GetInt32();
        Assert.NotEqual(first, carried);
        Assert.Equal(kept, listed.GetProperty("assetId").GetString());

        var again = Json(await mcp.CallToolAsync("extract_diagrams", Args(new { journeyId = id, conceptId = root })));
        Assert.Equal(("alreadySaved", kept), (again.GetProperty("diagrams")[0].GetProperty("status").GetString(),
            again.GetProperty("diagrams")[0].GetProperty("asset").GetProperty("id").GetString()));
        var byHand = await app.Client.PostAsJsonAsync($"/api/journeys/{id}/assets/diagrams", new
        {
            sectionId = carried,
            at = listed.GetProperty("at").GetInt32(),
            text = Flowchart,
        });
        Assert.Equal(HttpStatusCode.OK, byHand.StatusCode);
        Assert.Single((await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets")).EnumerateArray());
        // Where it was first found stays as it was.
        Assert.Equal(first, (await byHand.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("derivation").GetProperty("sectionId").GetInt32());

        // An export names the current copy, as the Section first found in isn't in the file, so an import binds it again.
        var imported = await app.Client.PostAsync("/api/journeys/import", new ByteArrayContent(await app.Client.GetByteArrayAsync($"/api/journeys/{id}/export")));
        string copy = (await imported.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        string copyRoot = (await GetJsonAsync(app.Client, $"/api/journeys/{copy}")).GetProperty("rootId").GetString()!;
        Assert.True(Json(await mcp.CallToolAsync("list_diagrams", Args(new { journeyId = copy, conceptId = copyRoot })))[0].TryGetProperty("assetId", out _));
        Assert.Equal("alreadySaved", Json(await mcp.CallToolAsync("extract_diagrams", Args(new { journeyId = copy, conceptId = copyRoot })))
            .GetProperty("diagrams")[0].GetProperty("status").GetString());
        Assert.Single((await GetJsonAsync(app.Client, $"/api/journeys/{copy}/assets")).EnumerateArray());

        // Written afresh, the text is new, and its Diagram is another occurrence.
        var refreshed = await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/refresh", null);
        Assert.Contains("\"type\":\"refreshed\"", await refreshed.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.DoesNotContain(
            Json(await mcp.CallToolAsync("list_diagrams", Args(new { journeyId = id, conceptId = root }))).EnumerateArray(),
            d => d.TryGetProperty("assetId", out _));
    }

    [Fact]
    public async Task A_Diagram_from_a_personal_Section_can_be_made_public_once_a_copy_carried_from_it_is()
    {
        var app = await StartAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        object diagram = new { text = $"```mermaid\n{Flowchart}\n```", model = "claude-opus", visibility = "personal" };
        object other = new { text = "Lava cools into basalt.", model = "claude-opus", visibility = "public" };
        Json(await mcp.CallToolAsync("add_section", Args(new { journeyId = id, conceptId = root, section = diagram })));
        int second = Json(await mcp.CallToolAsync("add_section", Args(new { journeyId = id, conceptId = root, section = other })))
            .GetProperty("section").GetProperty("id").GetInt32();
        string kept = Json(await mcp.CallToolAsync("extract_diagrams", Args(new { journeyId = id, conceptId = root })))
            .GetProperty("diagrams")[0].GetProperty("asset").GetProperty("id").GetString()!;
        Json(await mcp.CallToolAsync("revise_section", Args(new { journeyId = id, sectionId = second, section = other })));
        int carried = Json(await mcp.CallToolAsync("list_diagrams", Args(new { journeyId = id, conceptId = root })))[0]
            .GetProperty("sectionId").GetInt32();

        var blocked = await app.Client.PutAsJsonAsync($"/api/journeys/{id}/assets/{kept}/visibility", new { visibility = "public" });
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);

        // The Section it was found in is of an earlier Version now, and stays personal: its copy is what the reader publishes.
        Json(await mcp.CallToolAsync("set_visibility", Args(new { journeyId = id, sectionId = carried, visibility = "public" })));
        var published = await app.Client.PutAsJsonAsync($"/api/journeys/{id}/assets/{kept}/visibility", new { visibility = "public" });
        Assert.Equal(HttpStatusCode.OK, published.StatusCode);
        Assert.Equal("public", (await published.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("visibility").GetString());
    }

    [Fact]
    public async Task A_Section_marked_personal_is_so_in_every_Version_that_holds_the_same_text()
    {
        const string Kept = "Kept to myself";
        var app = await StartAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        var plain = await ConnectAsync(app, await TokenAsync(app.Client, "read"));
        object other = new { text = "Lava cools into basalt.", model = "claude-opus", visibility = "public" };
        Json(await mcp.CallToolAsync("add_section", Args(new
        {
            journeyId = id,
            conceptId = root,
            section = new { text = $"{Kept}.\n\n```mermaid\n{Flowchart}\n```", model = "claude-opus", visibility = "public" },
        })));
        int second = Json(await mcp.CallToolAsync("add_section", Args(new { journeyId = id, conceptId = root, section = other })))
            .GetProperty("section").GetProperty("id").GetInt32();
        // The other Section written again carries this one, as it is, into Version 2.
        Json(await mcp.CallToolAsync("revise_section", Args(new { journeyId = id, sectionId = second, section = other })));
        int current = Json(await mcp.CallToolAsync("list_diagrams", Args(new { journeyId = id, conceptId = root })))[0].GetProperty("sectionId").GetInt32();
        Assert.Equal(HttpStatusCode.NoContent,
            (await app.Client.PutAsJsonAsync($"/api/journeys/{id}/sections/{current}/visibility", new { visibility = "personal" })).StatusCode);

        // Neither Version shows it to an agent without personal text, and its Diagram can't be published.
        foreach (int? version in new int?[] { null, 1 })
        {
            Assert.DoesNotContain(Kept, Text(await plain.CallToolAsync("read_concept", Args(new { journeyId = id, conceptId = root, version }))), StringComparison.Ordinal);
        }

        string diagram = Json(await mcp.CallToolAsync("extract_diagrams", Args(new { journeyId = id, conceptId = root })))
            .GetProperty("diagrams")[0].GetProperty("asset").GetProperty("id").GetString()!;
        string visibility = $"/api/journeys/{id}/assets/{diagram}/visibility";
        Assert.Equal(HttpStatusCode.Conflict, (await app.Client.PutAsJsonAsync(visibility, new { visibility = "public" })).StatusCode);

        // Bringing the earlier Version back publishes nothing.
        var link = await app.Client.PutAsync($"/api/journeys/{id}/public", null);
        string token = (await link.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("link").GetString()!.Split('/')[^1];
        string shown = $"/api/public/{token}/concepts/{root}/sections";
        Assert.Equal(HttpStatusCode.OK, (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/versions/1/restore", null)).StatusCode);
        Assert.DoesNotContain(Kept, await app.Client.GetStringAsync(shown), StringComparison.Ordinal);

        // Made public again, it is so in both.
        int restored = Json(await mcp.CallToolAsync("list_diagrams", Args(new { journeyId = id, conceptId = root })))[0].GetProperty("sectionId").GetInt32();
        Json(await mcp.CallToolAsync("set_visibility", Args(new { journeyId = id, sectionId = restored, visibility = "public" })));
        Assert.Contains(Kept, await app.Client.GetStringAsync(shown), StringComparison.Ordinal);
        Assert.Contains(Kept, Text(await plain.CallToolAsync("read_concept", Args(new { journeyId = id, conceptId = root, version = 2 }))), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await app.Client.PutAsJsonAsync(visibility, new { visibility = "public" })).StatusCode);
    }

    [Fact]
    public async Task An_earlier_Version_brought_back_keeps_personal_what_is_personal_now_in_its_place()
    {
        var app = await StartAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        var sections = await GetJsonAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/sections");
        await (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/refresh", null)).Content.ReadAsStringAsync();
        var rewritten = await GetJsonAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/sections");
        Assert.Equal(sections.GetArrayLength(), rewritten.GetArrayLength());
        await app.Client.PutAsJsonAsync($"/api/journeys/{id}/sections/{rewritten[0].GetProperty("id").GetInt32()}/visibility", new { visibility = "personal" });

        Assert.Equal(HttpStatusCode.OK, (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/versions/1/restore", null)).StatusCode);

        var back = await GetJsonAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/sections");
        Assert.Equal(sections[0].GetProperty("id").GetInt32(), back[0].GetProperty("id").GetInt32());
        Assert.Equal("personal", back[0].GetProperty("visibility").GetString());
        Assert.All(back.EnumerateArray().Skip(1), s => Assert.Equal("public", s.GetProperty("visibility").GetString()));
    }

    /// <summary>Two Sections by an agent, the first citing one Passage, and how to change and read them.</summary>
    private sealed record CitedSetup(RunningApp App, string Id, string Root, McpClient Full, McpClient Plain, string Shown)
    {
        public const string Said = "Lava is molten rock", Cited = "Molten rock from the deep";

        public static object Section(string text = Said, string visibility = "public", string passage = "public") => new
        {
            text = $"{text} [1].",
            model = "claude-opus",
            visibility,
            passages = new[] { new { number = 1, source = "wikipedia", title = "Lava", text = Cited, visibility = passage } },
        };

        public async Task<int> CurrentAsync() =>
            (await GetJsonAsync(App.Client, $"/api/journeys/{Id}/concepts/{Root}/sections"))[0].GetProperty("id").GetInt32();

        public Task<CallToolResult> ReviseAsync(McpClient agent, int sectionId, object section) =>
            agent.CallToolAsync("revise_section", Args(new { journeyId = Id, sectionId, section })).AsTask();

        public async Task MarkAsync(int sectionId, string visibility, int? passage = null) =>
            Assert.Equal(HttpStatusCode.NoContent, (await App.Client.PutAsJsonAsync(
                $"/api/journeys/{Id}/sections/{sectionId}/{(passage is { } n ? $"passages/{n}/" : "")}visibility", new { visibility })).StatusCode);

        public async Task RestoreAsync(int version) =>
            Assert.Equal(HttpStatusCode.OK, (await App.Client.PostAsync($"/api/journeys/{Id}/concepts/{Root}/versions/{version}/restore", null)).StatusCode);

        public async Task<string> ReadAsync(int? version = null) =>
            Text(await Plain.CallToolAsync("read_concept", Args(new { journeyId = Id, conceptId = Root, version })));
    }

    private async Task<CitedSetup> CitedAsync()
    {
        var app = await StartAsync();
        var started = await PostJsonAsync(app.Client, "/api/journeys", new { concept = "Lava" });
        string id = started.GetProperty("id").GetString()!, root = started.GetProperty("rootId").GetString()!;
        var full = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        foreach (object section in new[] { CitedSetup.Section(), CitedSetup.Section("Basalt is cool lava") })
        {
            Json(await full.CallToolAsync("add_section", Args(new { journeyId = id, conceptId = root, section })));
        }

        var link = await (await app.Client.PutAsync($"/api/journeys/{id}/public", null)).Content.ReadFromJsonAsync<JsonElement>();
        return new(app, id, root, full, await ConnectAsync(app, await TokenAsync(app.Client, "write")),
            $"/api/public/{link.GetProperty("link").GetString()!.Split('/')[^1]}/concepts/{root}/sections");
    }

    private static async Task<int> SecondAsync(CitedSetup setup) =>
        (await GetJsonAsync(setup.App.Client, $"/api/journeys/{setup.Id}/concepts/{setup.Root}/sections"))[1].GetProperty("id").GetInt32();

    [Fact]
    public async Task A_mark_that_bringing_back_a_Version_gives_a_Section_holds_in_its_copies()
    {
        var setup = await CitedAsync();
        // Versions 1 and 2 share the first Section. Version 3 has another in its place, marked personal.
        Json(await setup.ReviseAsync(setup.Full, await SecondAsync(setup), CitedSetup.Section("Basalt, again")));
        Json(await setup.ReviseAsync(setup.Full, await setup.CurrentAsync(), CitedSetup.Section("Something else", "personal")));

        await setup.RestoreAsync(1);
        Assert.DoesNotContain(CitedSetup.Said, await setup.App.Client.GetStringAsync(setup.Shown), StringComparison.Ordinal);
        await setup.RestoreAsync(3);

        foreach (int version in new[] { 1, 2, 3 })
        {
            Assert.DoesNotContain(CitedSetup.Said, await setup.ReadAsync(version), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_personal_Passage_stays_so_when_its_text_is_written_again_or_brought_back()
    {
        var setup = await CitedAsync();
        Json(await setup.ReviseAsync(setup.Full, await setup.CurrentAsync(), CitedSetup.Section("Lava, said again")));
        int current = await setup.CurrentAsync();
        await setup.MarkAsync(await SecondAsync(setup), "personal");
        await setup.MarkAsync(current, "personal", passage: 1);

        Assert.Equal((403, "personalTextNeeded"), Refusal(await setup.ReviseAsync(setup.Plain, current, CitedSetup.Section("Lava, once more"))));
        Json(await setup.ReviseAsync(setup.Plain, current, CitedSetup.Section("Lava, once more", passage: "personal")));

        await setup.RestoreAsync(1);

        string shown = await setup.App.Client.GetStringAsync(setup.Shown);
        Assert.Contains(CitedSetup.Said, shown, StringComparison.Ordinal);
        Assert.DoesNotContain(CitedSetup.Cited, shown, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Copies_marked_apart_before_they_were_marked_together_stay_personal_to_a_token_without_personal_text()
    {
        var setup = await CitedAsync();
        int first = await setup.CurrentAsync();
        Json(await setup.ReviseAsync(setup.Full, await SecondAsync(setup), CitedSetup.Section("Basalt, again")));
        int copy = await setup.CurrentAsync();
        Assert.NotEqual(first, copy);

        // Only the current copy, and its Passage.
        await StoreAsync(copy, Visibility.Personal, Visibility.Public);
        Assert.DoesNotContain(CitedSetup.Said, await setup.ReadAsync(1), StringComparison.Ordinal);
        await StoreAsync(copy, Visibility.Public, Visibility.Personal);
        var kept = JsonSerializer.Deserialize<JsonElement>(await setup.ReadAsync(1)).GetProperty("sections")[0];
        Assert.Contains(CitedSetup.Said, kept.GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.Equal(("", true), (kept.GetProperty("passages")[0].GetProperty("text").GetString(), kept.GetProperty("passages")[0].GetProperty("textKeptBack").GetBoolean()));

        // Only an earlier one, with the current text written again: every copy left is of an earlier Version.
        await StoreAsync(copy, Visibility.Public, Visibility.Public);
        await StoreAsync(first, Visibility.Personal, Visibility.Personal);
        Assert.Equal((403, "personalTextNeeded"), Refusal(await setup.Plain.CallToolAsync("set_visibility",
            Args(new { journeyId = setup.Id, sectionId = copy, visibility = "public" }))));
        Json(await setup.ReviseAsync(setup.Full, copy, CitedSetup.Section("Something else")));
        foreach (int version in new[] { 1, 2 })
        {
            Assert.DoesNotContain(CitedSetup.Said, await setup.ReadAsync(version), StringComparison.Ordinal);
        }

        // Nor does bringing back the copy marked public publish what the other's mark kept.
        await StoreAsync(first, Visibility.Public, Visibility.Public);
        await StoreAsync(copy, Visibility.Personal, Visibility.Personal);
        await setup.RestoreAsync(1);
        string shown = await setup.App.Client.GetStringAsync(setup.Shown);
        Assert.DoesNotContain(CitedSetup.Said, shown, StringComparison.Ordinal);
        await setup.MarkAsync(await setup.CurrentAsync(), "public");
        shown = await setup.App.Client.GetStringAsync(setup.Shown);
        Assert.Contains(CitedSetup.Said, shown, StringComparison.Ordinal);
        Assert.Equal("", JsonSerializer.Deserialize<JsonElement>(shown)[0].GetProperty("passages")[0].GetProperty("text").GetString());

        async Task StoreAsync(int section, Visibility visibility, Visibility passage)
        {
            using var scope = setup.App.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var stored = await db.Set<Section>().Include(s => s.Passages).SingleAsync(s => s.Id == section);
            stored.Visibility = visibility;
            stored.Passages[0].Visibility = passage;
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task An_agent_makes_public_what_is_personal_only_for_the_owner_through_a_token_with_personal_text()
    {
        var app = await StartSignedInAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        await ShareAsync(app.Client, id, "edit");
        var full = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        var plain = await ConnectAsync(app, await TokenAsync(app.Client, "write"));
        var beas = await ConnectAsync(app, await TokenAsync(bea, "write", includesPersonal: true));
        static object Section(string visibility) => new
        {
            text = "Lava is molten rock [1].",
            model = "claude-opus",
            visibility,
            passages = new[] { new { number = 1, source = "wikipedia", title = "Lava", text = "Molten rock.", visibility = "personal" } },
        };
        async Task<int> AddAsync(McpClient mcp, string visibility) =>
            Json(await mcp.CallToolAsync("add_section", Args(new { journeyId = id, conceptId = root, section = Section(visibility) })))
                .GetProperty("section").GetProperty("id").GetInt32();
        object To(int sectionId, string visibility, int? passage = null) => new { journeyId = id, sectionId, visibility, passage };

        int personal = await AddAsync(full, "personal"), cited = await AddAsync(full, "public");
        foreach (object change in new[] { To(personal, "public"), To(personal, "public", 1), To(cited, "public", 1) })
        {
            Assert.Equal((403, "personalTextNeeded"), Refusal(await plain.CallToolAsync("set_visibility", Args(change))));
        }

        Assert.Equal((403, "personalTextNeeded"), Refusal(await plain.CallToolAsync("revise_section",
            Args(new { journeyId = id, sectionId = personal, section = Section("public") }))));

        // Bea's agent wrote it, and the owner took it off the public link.
        int hers = await AddAsync(beas, "public");
        await app.Client.PutAsJsonAsync($"/api/journeys/{id}/sections/{hers}/visibility", new { visibility = "personal" });
        Assert.Equal((403, "ownerOnly"), Refusal(await beas.CallToolAsync("set_visibility", Args(To(hers, "public")))));
        Assert.Equal((403, "ownerOnly"), Refusal(await beas.CallToolAsync("revise_section",
            Args(new { journeyId = id, sectionId = hers, section = Section("public") }))));

        // Making something personal, or leaving it so, needs neither.
        Json(await plain.CallToolAsync("set_visibility", Args(To(cited, "personal"))));
        Json(await beas.CallToolAsync("revise_section", Args(new { journeyId = id, sectionId = hers, section = Section("personal") })));

        int own = (await GetJsonAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/sections")).EnumerateArray()
            .First(s => s.GetProperty("visibility").GetString() == "personal").GetProperty("id").GetInt32();
        Json(await full.CallToolAsync("set_visibility", Args(To(own, "public", 1))));
        Json(await full.CallToolAsync("set_visibility", Args(To(own, "public"))));
    }

    [Fact]
    public async Task An_agent_keeps_Diagrams_only_where_its_Person_may_change_the_journey()
    {
        var app = await StartSignedInAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        await WriteSectionAsync(app, id, root, WithDiagrams);
        var mcp = await ConnectAsync(app, await TokenAsync(bea, "write", includesPersonal: true));
        object all = new { journeyId = id, conceptId = root };

        Assert.Equal((404, "notFound"), Refusal(await mcp.CallToolAsync("extract_diagrams", Args(all))));

        await ShareAsync(app.Client, id, "read");
        Assert.Equal(3, Json(await mcp.CallToolAsync("list_diagrams", Args(all))).GetArrayLength());
        Assert.Equal(403, Refusal(await mcp.CallToolAsync("extract_diagrams", Args(all))).Status);

        await ShareAsync(app.Client, id, "edit");
        Assert.Equal(HttpStatusCode.OK, (await app.Client.PutAsync($"/api/journeys/{id}/lock", null)).StatusCode);
        Assert.Equal((423, "locked"), Refusal(await mcp.CallToolAsync("extract_diagrams", Args(all))));

        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.DeleteAsync($"/api/journeys/{id}/lock")).StatusCode);
        var kept = Json(await mcp.CallToolAsync("extract_diagrams", Args(all)));
        Assert.Equal(2, kept.GetProperty("saved").GetInt32());
        Assert.Equal("Bea", kept.GetProperty("diagrams")[0].GetProperty("asset").GetProperty("reader").GetString());
    }

    // Setting up.

    /// <summary>A request that has its turn, until it ends.</summary>
    private sealed class HeldTurn : HttpResponseFeature
    {
        private readonly List<(Func<object, Task> Callback, object State)> completed = [];

        public HeldTurn()
        {
            var features = new FeatureCollection();
            features.Set<IHttpRequestFeature>(new HttpRequestFeature());
            features.Set<IHttpResponseFeature>(this);
            Http = new DefaultHttpContext(features);
        }

        public HttpContext Http { get; }

        public override void OnCompleted(Func<object, Task> callback, object state) => completed.Add((callback, state));

        public void End() => completed.ForEach(c => c.Callback(c.State).GetAwaiter().GetResult());
    }

    [Fact]
    public async Task Hop_evidence_follows_the_Agents_Source_grant_and_the_names_of_both_endpoints()
    {
        var app = await StartSignedInAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, _) = await StartAndExploreAsync(app.Client, "Lava", useZotero: false);
        await ShareAsync(app.Client, id, "read");
        string startId;
        string endId;
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var journey = await db.Journeys.Include(j => j.Concepts).ThenInclude(c => c.Sections).SingleAsync(j => j.Id == Guid.Parse(id));
            var now = DateTime.UtcNow;
            var start = journey.AddByAgent(journey.Root, "Granite", "why", now, "Ada", journey.OwnerId);
            var end = journey.AddByAgent(journey.Root, "Stonework", "why", now, "Ada", journey.OwnerId);
            journey.AddSection(start, "Granite.", "agent", now);
            journey.AddSection(end, "Stonework.", "agent", now);
            journey.AddBridgeBetween(new Bridge(BridgeReach.Middling, now) { From = start, To = end, PersonId = journey.OwnerId },
                [new("Quarry", "leads to", "", true, new("zotero", "First", "private incoming", true)),
                 new("Stone carving", "leads to", "", true, new("wikipedia", "Middle", "public middle", false)),
                 new(end.Name, "leads to", "", false, new("zotero", "Last", "private closing", true))], now);
            await db.SaveChangesAsync();
            startId = View.Id(start);
            endId = View.Id(end);
        }

        var owner = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        var reader = await ConnectAsync(app, await TokenAsync(bea, "read", includesPersonal: true));
        var plain = await ConnectAsync(app, await TokenAsync(app.Client, "read"));
        async Task<string> MapAsync(McpClient client) => Text(await client.CallToolAsync("get_journey", Args(new { journeyId = id })));
        foreach (var client in new[] { plain, reader })
        {
            string map = await MapAsync(client);
            Assert.Contains("public middle", map);
            Assert.DoesNotContain("private incoming", map);
            Assert.DoesNotContain("private closing", map);
        }

        string before = await MapAsync(owner);
        Assert.Contains("private incoming", before);
        Assert.Contains("private closing", before);
        await owner.CallToolAsync("revise_concept", Args(new { journeyId = id, conceptId = startId, name = "Marble" }));
        string renamed = await MapAsync(owner);
        Assert.DoesNotContain("private incoming", renamed);
        Assert.Contains("private closing", renamed);
        await owner.CallToolAsync("revise_concept", Args(new { journeyId = id, conceptId = endId, name = "Masonry" }));
        string after = await MapAsync(owner);
        Assert.DoesNotContain("private closing", after);
        Assert.Contains("public middle", after);
    }

    private sealed record PersonalSetup(RunningApp App, string Id, string Root, McpClient Plain, McpClient Personal);

    /// <summary>
    /// A journey explored with Zotero, whose Passages are personal, and a Section an agent marked personal; a write token
    /// without personal text, and a read token with it.
    /// </summary>
    private async Task<PersonalSetup> PersonalAsync()
    {
        var app = await StartAsync(["--Mcp:Enabled", "true", "--Mcp:Write", "true", "--Zotero:Scripted", "true"]);
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava", useZotero: true);
        var plain = await ConnectAsync(app, await TokenAsync(app.Client, "write"));
        var personal = await ConnectAsync(app, await TokenAsync(app.Client, "read", includesPersonal: true));
        Json(await plain.CallToolAsync("add_section", Args(new
        {
            journeyId = id,
            conceptId = root,
            section = new { text = $"Lava, and {Secret}.", model = "claude-opus", visibility = "personal" },
        })));
        return new PersonalSetup(app, id, root, plain, personal);
    }

    private Task<RunningApp> StartAsync() => StartAsync(["--Mcp:Enabled", "true", "--Mcp:Write", "true"]);

    private Task<RunningApp> StartAsync(string[] settings) => StartAsync(null, settings);

    private async Task<RunningApp> StartAsync(Action<IServiceCollection>? services, string[] settings)
    {
        var app = await RunningApp.StartAsync(services, settings);
        apps.Add(app);
        return app;
    }

    private async Task<RunningApp> StartSignedInAsync(Action<IServiceCollection>? services = null)
    {
        var app = await RunningApp.StartAsync(
            s =>
            {
                s.AddSingleton<ILoggerProvider>(logs);
                services?.Invoke(s);
            },
            "--SignIn:Mode", "Links", "--SignIn:PublicUrl", "http://127.0.0.1", "--Mcp:Enabled", "true", "--Mcp:Write", "true");
        apps.Add(app);
        string token = logs.Newest("SetupLink")!.Split('#')[1];
        (await app.Client.PostAsJsonAsync("/api/invites/accept", new { token, name = "Ada", email = "ada@example.com" })).EnsureSuccessStatusCode();
        return app;
    }

    private async Task<HttpClient> AddPersonAsync(RunningApp app, string name, string email)
    {
        var made = await PostJsonAsync(app.Client, "/api/admin/invites", new { role = "reader" });
        var client = new HttpClient { BaseAddress = app.Client.BaseAddress };
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        https.Add(client);
        (await client.PostAsJsonAsync("/api/invites/accept", new { token = made.GetProperty("link").GetString()!.Split('#')[1], name, email }))
            .EnsureSuccessStatusCode();
        return client;
    }

    private static async Task ShareAsync(HttpClient client, string id, string sharing) =>
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync($"/api/journeys/{id}/sharing", new { sharing })).StatusCode);

    /// <summary>Writes the text of the Concept's first Section, as if it had been written so, and gives that Section's id.</summary>
    private static async Task<int> WriteSectionAsync(RunningApp app, string id, string conceptId, string text, Visibility visibility = Visibility.Public)
    {
        int section = (await GetJsonAsync(app.Client, $"/api/journeys/{id}/concepts/{conceptId}/sections"))[0].GetProperty("id").GetInt32();
        using var scope = app.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<LapillosDb>().Set<Section>().Where(s => s.Id == section)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.Text, text).SetProperty(s => s.Visibility, visibility));
        return section;
    }

    private static async Task<string> TokenAsync(HttpClient client, string access, bool includesPersonal = false) =>
        (await PostJsonAsync(client, "/api/me/agent-tokens", new { name = "Claude Code", access, includesPersonal })).GetProperty("token").GetString()!;

    private static async Task<(string Id, string Root)> StartAndExploreAsync(HttpClient client, string concept, bool useZotero)
    {
        var started = await PostJsonAsync(client, "/api/journeys", new { concept, useWikipedia = !useZotero, useZotero });
        string id = started.GetProperty("id").GetString()!, root = started.GetProperty("rootId").GetString()!;
        var response = await client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null);
        Assert.Contains("\"type\":\"done\"", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync($"/api/journeys/{id}/last-read", new { conceptId = root })).StatusCode);
        return (id, root);
    }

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

    /// <summary>A bare request to <c>/mcp</c>, which the door answers before the MCP server reads it.</summary>
    private async Task<HttpResponseMessage> PostRawAsync(RunningApp app, string? authorization, string? origin = null)
    {
        var http = new HttpClient();
        https.Add(http);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(app.Client.BaseAddress!, "/mcp"))
        {
            Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        if (authorization is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        }

        if (origin is not null)
        {
            request.Headers.TryAddWithoutValidation("Origin", origin);
        }

        return await http.SendAsync(request);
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

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string address) =>
        await client.GetFromJsonAsync<JsonElement>(address);

    private static async Task<JsonElement> PostJsonAsync(HttpClient client, string address, object body)
    {
        var response = await client.PostAsJsonAsync(address, body);
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
