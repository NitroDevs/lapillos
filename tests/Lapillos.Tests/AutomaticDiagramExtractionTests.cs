using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;

namespace Lapillos.Tests;

/// <summary>
/// Keeping Inline Diagrams as Assets as they are written (issue 58): each Person's own choice, off until they turn it on,
/// applied to their new writing and their agents', by the same operation as Save as Asset, never to what was written
/// before, imported or brought back, and never at the cost of the writing.
/// </summary>
public sealed class AutomaticDiagramExtractionTests : IAsyncDisposable
{
    private const string Flowchart = "flowchart LR\nA[Lava] --> B[Pumice]";
    private const string Fenced = $"\n\n```mermaid\n{Flowchart}\n```\n";
    private const string Timeline = "timeline\ntitle Eruptions\n79 : Vesuvius";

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

    [Fact]
    public async Task The_setting_is_off_until_the_Person_turns_it_on_and_is_kept()
    {
        var app = await StartAsync();

        Assert.False((await SettingAsync(app.Client)).GetProperty("enabled").GetBoolean());
        var set = await app.Client.PutAsJsonAsync(Setting, new { enabled = true });
        Assert.True((await set.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("enabled").GetBoolean());
        Assert.True((await SettingAsync(app.Client)).GetProperty("enabled").GetBoolean());
        using (var scope = app.Services.CreateScope())
        {
            Assert.True(await scope.ServiceProvider.GetRequiredService<LapillosDb>().People.AnyAsync(p => p.AutomaticDiagramExtraction));
        }

        var missing = await app.Client.PutAsJsonAsync(Setting, new { });
        Assert.Equal((HttpStatusCode.BadRequest, "extractionSettingInvalid"), (missing.StatusCode, await CodeAsync(missing)));
        foreach (object wrong in new object[] { new { enabled = "yes" }, new { enabled = 1 }, new { enabled = (bool?)null } })
        {
            var refused = await app.Client.PutAsJsonAsync(Setting, wrong);
            Assert.Equal((HttpStatusCode.BadRequest, "extractionSettingInvalid"), (refused.StatusCode, await CodeAsync(refused)));
        }

        Assert.True((await SettingAsync(app.Client)).GetProperty("enabled").GetBoolean());

        await TurnAsync(app.Client, false);
        Assert.False((await SettingAsync(app.Client)).GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public async Task New_writing_keeps_its_Diagrams_only_while_the_writer_has_it_on_and_nothing_written_before()
    {
        var app = await StartAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava");
        Assert.Empty(await AssetsAsync(app.Client, id));
        int first = (await SectionsAsync(app.Client, id, root))[0];

        // Turning it on keeps nothing that was already written.
        await TurnAsync(app.Client, true);
        Assert.Empty(await AssetsAsync(app.Client, id));

        await WriteAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/tellMeMore");
        var sections = await SectionsAsync(app.Client, id, root);
        var kept = Assert.Single(await AssetsAsync(app.Client, id));
        Assert.Equal(
            ("Diagram", "Extraction", "personal", Flowchart),
            (kept.GetProperty("kind").GetString(), kept.GetProperty("origin").GetString(), kept.GetProperty("visibility").GetString(),
                kept.GetProperty("text").GetString()));
        Assert.Equal(sections[^1], kept.GetProperty("derivation").GetProperty("sectionId").GetInt32());
        Assert.NotEqual(first, sections[^1]);
        Assert.Equal([root], kept.GetProperty("concepts").EnumerateArray().Select(c => c.GetProperty("id").GetString()));

        // Saving it by hand again finds the Asset it became.
        string text = (await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/concepts/{root}/sections")).EnumerateArray().Last().GetProperty("text").GetString()!;
        int at = MermaidFences.Find(text).Single().At;
        var again = await app.Client.PostAsJsonAsync($"/api/journeys/{id}/assets/diagrams", new { sectionId = sections[^1], at, text = Flowchart });
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(kept.GetProperty("id").GetString(), (await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString());

        // Writing it all afresh is new writing; bringing the earlier text back is not.
        await WriteAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/refresh");
        Assert.Equal(1 + sections.Count, (await AssetsAsync(app.Client, id)).Count);
        var restored = await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/versions/1/restore", null);
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        Assert.Equal(1 + sections.Count, (await AssetsAsync(app.Client, id)).Count);

        // Turned off, new writing keeps nothing.
        await TurnAsync(app.Client, false);
        await WriteAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/tellMeMore");
        Assert.Equal(1 + sections.Count, (await AssetsAsync(app.Client, id)).Count);
    }

    [Fact]
    public async Task On_a_shared_journey_each_writer_brings_their_own_setting()
    {
        var app = await StartSignedInAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava");
        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.PutAsJsonAsync($"/api/journeys/{id}/sharing", new { sharing = "edit" })).StatusCode);
        var related = (await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}")).GetProperty("concepts").EnumerateArray()
            .Where(c => c.GetProperty("id").GetString() != root).Select(c => c.GetProperty("id").GetString()!).ToList();

        // Only the collaborator has it on: only their writing keeps its Diagrams.
        await TurnAsync(bea, true);
        await WriteAsync(app.Client, $"/api/journeys/{id}/concepts/{related[0]}/explore");
        Assert.Empty(await AssetsAsync(app.Client, id));
        await WriteAsync(bea, $"/api/journeys/{id}/concepts/{related[1]}/explore");
        var kept = Assert.Single(await AssetsAsync(app.Client, id));
        Assert.Equal(("Bea", related[1]), (kept.GetProperty("reader").GetString(), kept.GetProperty("concepts")[0].GetProperty("id").GetString()));

        // Only the owner has it on: only theirs does.
        await TurnAsync(bea, false);
        await TurnAsync(app.Client, true);
        await WriteAsync(bea, $"/api/journeys/{id}/concepts/{related[2]}/explore");
        Assert.Single(await AssetsAsync(app.Client, id));
        await WriteAsync(app.Client, $"/api/journeys/{id}/concepts/{related[3]}/explore");
        Assert.Equal(["Bea", "Ada"], (await AssetsAsync(app.Client, id)).Select(a => a.GetProperty("reader").GetString()));
    }

    [Fact]
    public async Task An_agents_writing_follows_its_Persons_setting_and_keeps_only_the_Section_it_wrote()
    {
        var app = await StartSignedInAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava");
        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.PutAsJsonAsync($"/api/journeys/{id}/sharing", new { sharing = "edit" })).StatusCode);
        await TurnAsync(app.Client, true);
        // Bea's agent, with a token that doesn't include personal text, writes for Bea, who has it off.
        var agent = await ConnectAsync(app, await TokenAsync(bea, "write", includesPersonal: false));
        object section = new { text = $"Lava flows.{Fenced}", model = "claude-opus", visibility = "public" };

        int written = Json(await agent.CallToolAsync("add_section", Args(new { journeyId = id, conceptId = root, section })))
            .GetProperty("section").GetProperty("id").GetInt32();
        Assert.Empty(await AssetsAsync(app.Client, id));

        await TurnAsync(bea, true);
        int second = Json(await agent.CallToolAsync("add_section", Args(new { journeyId = id, conceptId = root, section })))
            .GetProperty("section").GetProperty("id").GetInt32();
        var kept = Assert.Single(await AssetsAsync(app.Client, id));
        Assert.Equal(
            ("personal", "Bea", "Claude Code", second),
            (kept.GetProperty("visibility").GetString(), kept.GetProperty("reader").GetString(), kept.GetProperty("agent").GetString(),
                kept.GetProperty("derivation").GetProperty("sectionId").GetInt32()));
        // The agent's token, without personal text, can't read what was kept for its Person.
        Assert.Empty(Json(await agent.CallToolAsync("list_assets", Args(new { journeyId = id }))).EnumerateArray());

        // Revising one Section keeps only that one's Diagrams: the others are carried into the new Version as they were.
        var revised = Json(await agent.CallToolAsync("revise_section", Args(new { journeyId = id, sectionId = written, section })));
        int now = revised.GetProperty("section").GetProperty("id").GetInt32();
        var assets = await AssetsAsync(app.Client, id);
        Assert.Equal([second, now], assets.Select(a => a.GetProperty("derivation").GetProperty("sectionId").GetInt32()));
    }

    [Fact]
    public async Task Writing_that_fails_keeps_nothing_and_a_full_journey_keeps_the_writing()
    {
        var failing = await StartAsync(new Diagrammed(new ScriptedLanguageModel(), fail: true));
        await TurnAsync(failing.Client, true);
        var started = await PostJsonAsync(failing.Client, "/api/journeys", new { concept = "Lava", useWikipedia = true });
        string failed = started.GetProperty("id").GetString()!;
        string body = await (await failing.Client.PostAsync($"/api/journeys/{failed}/concepts/{started.GetProperty("rootId").GetString()}/explore", null))
            .Content.ReadAsStringAsync();
        Assert.Contains("\"type\":\"error\"", body, StringComparison.Ordinal);
        Assert.Empty(await AssetsAsync(failing.Client, failed));

        var app = await StartAsync();
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava");
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        for (int i = 0; i < AssetLimits.MaxPerJourney; i++)
        {
            Json(await mcp.CallToolAsync("add_image", Args(new { journeyId = id, title = $"Lava {i}", data = Convert.ToBase64String(Images.Png) })));
        }

        await TurnAsync(app.Client, true);
        int before = (await SectionsAsync(app.Client, id, root)).Count;
        string done = await WriteAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/tellMeMore");
        Assert.DoesNotContain("\"type\":\"error\"", done, StringComparison.Ordinal);
        Assert.Equal(before + 1, (await SectionsAsync(app.Client, id, root)).Count);
        Assert.Equal(AssetLimits.MaxPerJourney, (await AssetsAsync(app.Client, id)).Count);
    }

    [Fact]
    public async Task Writing_cancelled_after_its_Diagram_keeps_nothing_and_writing_it_again_keeps_one()
    {
        var app = await StartAsync(new Diagrammed(new ScriptedLanguageModel(), cancels: new Failures(1)));
        await TurnAsync(app.Client, true);
        var started = await PostJsonAsync(app.Client, "/api/journeys", new { concept = "Lava", useWikipedia = true });
        string id = started.GetProperty("id").GetString()!, root = started.GetProperty("rootId").GetString()!;

        string cancelled = await WriteAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/explore");
        Assert.Contains("\"type\":\"error\"", cancelled, StringComparison.Ordinal);
        Assert.Empty(await SectionsAsync(app.Client, id, root));
        Assert.Empty(await AssetsAsync(app.Client, id));

        string done = await WriteAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/explore");
        Assert.DoesNotContain("\"type\":\"error\"", done, StringComparison.Ordinal);
        int section = Assert.Single(await SectionsAsync(app.Client, id, root));
        var kept = Assert.Single(await AssetsAsync(app.Client, id));
        Assert.Equal(section, kept.GetProperty("derivation").GetProperty("sectionId").GetInt32());
    }

    [Fact]
    public async Task Diagrams_that_cant_be_saved_leave_the_writing_and_none_of_them()
    {
        var hook = new DatabaseHook();
        var app = await RunningApp.StartAsync(s =>
        {
            s.AddSingleton<ILanguageModel>(new Diagrammed(new ScriptedLanguageModel(), $"{Fenced}\n```mermaid\n{Timeline}\n```\n"));
            hook.In(s);
        });
        apps.Add(app);
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava");
        await TurnAsync(app.Client, true);
        int before = (await SectionsAsync(app.Client, id, root)).Count;

        hook.FailAsset(2);
        string done = await WriteAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/tellMeMore");

        Assert.DoesNotContain("\"type\":\"error\"", done, StringComparison.Ordinal);
        Assert.Equal(before + 1, (await SectionsAsync(app.Client, id, root)).Count);
        Assert.Empty(await AssetsAsync(app.Client, id));
    }

    [Theory]
    [InlineData("tellMeMore")]
    [InlineData("refresh")]
    public async Task A_Concept_whose_writing_couldnt_start_can_be_asked_again(string kind)
    {
        var hook = new DatabaseHook();
        var app = await RunningApp.StartAsync(hook.In);
        apps.Add(app);
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava");

        // Putting it in search is the first thing written to the disk.
        hook.Before = command =>
        {
            if (command.CommandText.Contains("ConceptSearch", StringComparison.Ordinal))
            {
                throw new IOException("The disk is full.");
            }
        };
        using var failed = await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/{kind}", null);
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);

        hook.Before = null;
        string done = await WriteAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/{kind}");
        Assert.Contains("\"type\":\"done\"", done, StringComparison.Ordinal);
        Assert.DoesNotContain("\"type\":\"error\"", done, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Once_the_journey_is_full_the_rest_of_the_writings_Diagrams_wait_to_be_saved_by_hand()
    {
        var app = await StartAsync(new Diagrammed(new ScriptedLanguageModel(), $"{Fenced}\n```mermaid\n{Timeline}\n```\n"));
        var (id, root) = await StartAndExploreAsync(app.Client, "Lava");
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        var images = new List<string>();
        for (int i = 1; i < AssetLimits.MaxPerJourney; i++)
        {
            images.Add(Json(await mcp.CallToolAsync("add_image", Args(new { journeyId = id, title = $"Lava {i}", data = Convert.ToBase64String(Images.Png) })))
                .GetProperty("id").GetString()!);
        }

        await TurnAsync(app.Client, true);
        string done = await WriteAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/tellMeMore");

        // The writing and its first Diagram are kept; the second didn't fit, and nothing went wrong for the reader.
        Assert.DoesNotContain("\"type\":\"error\"", done, StringComparison.Ordinal);
        var assets = await AssetsAsync(app.Client, id);
        Assert.Equal(AssetLimits.MaxPerJourney, assets.Count);
        Assert.Equal(Flowchart, assets[^1].GetProperty("text").GetString());
        var section = (await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/concepts/{root}/sections")).EnumerateArray().Last();
        string text = section.GetProperty("text").GetString()!;
        Assert.Contains(Timeline, text, StringComparison.Ordinal);

        // Once there is room, it is saved by hand.
        Assert.Equal(HttpStatusCode.OK, (await app.Client.DeleteAsync($"/api/journeys/{id}/assets/{images[0]}")).StatusCode);
        var saved = await app.Client.PostAsJsonAsync($"/api/journeys/{id}/assets/diagrams", new
        {
            sectionId = section.GetProperty("id").GetInt32(),
            at = MermaidFences.Find(text).Single(f => f.Text == Timeline).At,
            text = Timeline,
        });
        Assert.Equal(HttpStatusCode.Created, saved.StatusCode);
    }

    [Fact]
    public async Task An_imported_journey_keeps_no_Diagram_on_its_way_in()
    {
        var app = await StartAsync();
        var (id, _) = await StartAndExploreAsync(app.Client, "Lava");
        await TurnAsync(app.Client, true);
        string file = await app.Client.GetStringAsync($"/api/journeys/{id}/export");

        var imported = await app.Client.PostAsync("/api/journeys/import", new StringContent(file, System.Text.Encoding.UTF8, "application/json"));
        Assert.True(imported.IsSuccessStatusCode, await imported.Content.ReadAsStringAsync());
        string copy = (await imported.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        Assert.Empty(await AssetsAsync(app.Client, copy));
    }

    // Setting up.

    private const string Setting = "/api/me/automatic-diagram-extraction";

    private async Task<RunningApp> StartAsync(ILanguageModel? model = null)
    {
        var app = await RunningApp.StartAsync(
            s => s.AddSingleton(model ?? new Diagrammed(new ScriptedLanguageModel())), "--Mcp:Enabled", "true", "--Mcp:Write", "true");
        apps.Add(app);
        return app;
    }

    private async Task<RunningApp> StartSignedInAsync()
    {
        var app = await RunningApp.StartAsync(
            s =>
            {
                s.AddSingleton<ILoggerProvider>(logs);
                s.AddSingleton<ILanguageModel>(new Diagrammed(new ScriptedLanguageModel()));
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

    private static async Task<string> TokenAsync(HttpClient client, string access, bool includesPersonal) =>
        (await PostJsonAsync(client, "/api/me/agent-tokens", new { name = "Claude Code", access, includesPersonal })).GetProperty("token").GetString()!;

    private static async Task TurnAsync(HttpClient client, bool enabled) =>
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(Setting, new { enabled })).StatusCode);

    private static async Task<JsonElement> SettingAsync(HttpClient client) => await client.GetFromJsonAsync<JsonElement>(Setting);

    private static async Task<(string Id, string Root)> StartAndExploreAsync(HttpClient client, string concept)
    {
        var started = await PostJsonAsync(client, "/api/journeys", new { concept, useWikipedia = true });
        string id = started.GetProperty("id").GetString()!, root = started.GetProperty("rootId").GetString()!;
        await WriteAsync(client, $"/api/journeys/{id}/concepts/{root}/explore");
        return (id, root);
    }

    /// <summary>Asks for writing and reads it to the end, as the reader's page does.</summary>
    private static async Task<string> WriteAsync(HttpClient client, string address)
    {
        var response = await client.PostAsync(address, null);
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}: {body}");
        Assert.Contains("\"type\":\"", body, StringComparison.Ordinal);
        return body;
    }

    private static async Task<List<int>> SectionsAsync(HttpClient client, string id, string concept) =>
        [.. (await client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/concepts/{concept}/sections")).EnumerateArray().Select(s => s.GetProperty("id").GetInt32())];

    private static async Task<List<JsonElement>> AssetsAsync(HttpClient client, string id) =>
        [.. (await client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/assets")).EnumerateArray()];

    private static async Task<JsonElement> PostJsonAsync(HttpClient client, string address, object body)
    {
        var response = await client.PostAsJsonAsync(address, body);
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();

    private static Dictionary<string, object?> Args(object value) =>
        JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(value, JsonSerializerOptions.Web))!;

    private static JsonElement Json(ModelContextProtocol.Protocol.CallToolResult result)
    {
        string text = Assert.IsType<ModelContextProtocol.Protocol.TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.False(result.IsError == true, text);
        return JsonSerializer.Deserialize<JsonElement>(text);
    }

    /// <summary>How many more times the model is cancelled before it completes its text.</summary>
    private sealed class Failures(int left)
    {
        public int Left = left;
    }

    /// <summary>
    /// The scripted model, ending each text it writes with an Inline Diagram, or failing once the Diagram is written, before
    /// the text is complete.
    /// </summary>
    private sealed class Diagrammed(ILanguageModel inner, string tail = Fenced, bool fail = false, Failures? cancels = null) : ILanguageModel
    {
        public string Name => inner.Name;

        public ILanguageModel ForRequest(Action<ModelUsage>? used = null) => new Diagrammed(inner.ForRequest(used), tail, fail, cancels);

        public async IAsyncEnumerable<string> StreamTextAsync(string instructions, string input, [EnumeratorCancellation] CancellationToken ct)
        {
            await foreach (string chunk in inner.StreamTextAsync(instructions, input, ct))
            {
                yield return chunk;
            }

            yield return tail;
            if (fail)
            {
                throw new LanguageModelException("The scripted model stopped.");
            }

            // Cancelled, as when writing runs out of time, after the Diagram and before the text is complete.
            if (cancels is not null && Interlocked.Decrement(ref cancels.Left) >= 0)
            {
                throw new OperationCanceledException();
            }
        }

        public Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, CancellationToken ct) =>
            inner.GetJsonAsync(instructions, input, jsonSchema, ct);

        public Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, Thinking thinking, CancellationToken ct) =>
            inner.GetJsonAsync(instructions, input, jsonSchema, thinking, ct);
    }
}
