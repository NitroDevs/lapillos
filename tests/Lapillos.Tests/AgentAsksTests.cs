using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Lapillos.Tests;

/// <summary>
/// Exploring with the Person's own agent (ADR 0043): off unless <c>Mcp:Asks</c>, each Person's
/// asks only to their own <c>write</c> tokens, one agent for each, limits on how many and how long, and events of ids only.
/// </summary>
public sealed class AgentAsksTests : IAsyncDisposable
{
    private static readonly string[] On = ["--Mcp:Enabled", "true", "--Mcp:Write", "true", "--Mcp:Asks", "true"];

    private readonly LogRecorder logs = new();
    private readonly List<IAsyncDisposable> disposables = [];
    private readonly List<HttpClient> https = [];

    public async ValueTask DisposeAsync()
    {
        https.ForEach(h => h.Dispose());
        foreach (var disposable in Enumerable.Reverse(disposables))
        {
            await disposable.DisposeAsync();
        }
    }

    // The queue by itself, on the clock's own time.

    private readonly Clock clock = new();
    private readonly Guid ada = People.Owner, bo = Guid.NewGuid();
    private Guid journey, token, other;

    /// <summary>The queue of a running server, with a second Person, a journey and two of Ada's tokens.</summary>
    private async Task<AgentAsks> QueueAsync()
    {
        var app = await RunningApp.StartAsync(s => s.AddSingleton<TimeProvider>(clock));
        disposables.Add(app);
        journey = Guid.Parse((await JourneyAsync(app.Client)).Id);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        db.People.Add(new Person { Id = bo, Name = "Bo", Role = PersonRole.Reader, CreatedAt = clock.GetUtcNow().UtcDateTime });
        var tokens = new[] { "Claude Code", "Codex" }.Select(name => new AgentToken
        {
            Id = Guid.NewGuid(),
            PersonId = ada,
            Name = name,
            TokenHash = name,
            Access = AgentAccess.Write,
            ExpiresAt = clock.GetUtcNow().UtcDateTime.AddDays(30),
        }).ToList();
        db.AgentTokens.AddRange(tokens);
        await db.SaveChangesAsync();
        (token, other) = (tokens[0].Id, tokens[1].Id);
        services = app.Services;
        return app.Services.GetRequiredService<AgentAsks>();
    }

    private IServiceProvider services = null!;

    [Fact]
    public async Task Asking_twice_gives_the_same_ask_until_it_ends()
    {
        var asks = await QueueAsync();
        var first = (await asks.AddAsync(ada, Ask.Explore, journey, [1]))!;

        Assert.Equal(first.Id, (await asks.AddAsync(ada, Ask.Explore, journey, [1]))!.Id);
        await asks.TakeAsync(ada, token, "Claude Code");
        Assert.Equal(first.Id, (await asks.AddAsync(ada, Ask.Explore, journey, [1]))!.Id);
        await asks.FinishAsync(ada, token, first.Id, AskState.Failed, "No sources");
        Assert.NotEqual(first.Id, (await asks.AddAsync(ada, Ask.Explore, journey, [1]))!.Id);
    }

    [Fact]
    public async Task Asks_are_the_same_only_for_the_same_kind_and_concepts()
    {
        var asks = await QueueAsync();
        var two = (await asks.AddAsync(ada, Ask.Dates, journey, [1, 2]))!;

        Assert.Equal(two.Id, (await asks.AddAsync(ada, Ask.Dates, journey, [2, 1]))!.Id);
        Assert.NotEqual(two.Id, (await asks.AddAsync(ada, Ask.Dates, journey, [1]))!.Id);
        Assert.NotEqual(two.Id, (await asks.AddAsync(ada, Ask.Dates, journey, []))!.Id);
        Assert.NotEqual(two.Id, (await asks.AddAsync(ada, Ask.Explore, journey, [1, 2]))!.Id);
    }

    [Fact]
    public async Task A_person_has_so_many_open_at_most_and_each_their_own()
    {
        var asks = await QueueAsync();
        for (int i = 0; i < AgentAsks.MostOpen; i++)
        {
            Assert.NotNull(await asks.AddAsync(ada, Ask.Explore, journey, [i]));
        }

        Assert.Null(await asks.AddAsync(ada, Ask.Explore, journey, [99]));
        Assert.NotNull(await asks.AddAsync(bo, Ask.Explore, journey, [99]));
        Assert.NotNull(await asks.EndAsync(ada, (await asks.OfAsync(ada)).Asks[0].Id, AskState.Cancelled));
        Assert.NotNull(await asks.AddAsync(ada, Ask.Explore, journey, [99]));
    }

    [Fact]
    public async Task Nobody_sees_takes_reports_finishes_or_cancels_anothers()
    {
        var asks = await QueueAsync();
        var ask = (await asks.AddAsync(ada, Ask.Explore, journey, [1]))!;

        Assert.Empty((await asks.OfAsync(bo)).Asks);
        Assert.Empty((await asks.WaitingAfterAsync(bo, 0)).Waiting);
        Assert.Null(await asks.TakeAsync(bo, other, "Codex"));
        Assert.Null(await asks.TakeAsync(bo, other, "Codex", ask.Id));
        Assert.Null(await asks.EndAsync(bo, ask.Id, AskState.Cancelled));
        await asks.TakeAsync(ada, token, "Claude Code");
        Assert.Null(await asks.ReportAsync(bo, token, ask.Id));
        Assert.Null(await asks.FinishAsync(bo, token, ask.Id, AskState.Done, null));
        Assert.Equal(AskState.Taken, (await asks.FindAsync(ada, ask.Id))!.State);
    }

    [Fact]
    public async Task Of_agents_taking_at_once_one_has_it_and_only_it_can_finish()
    {
        var asks = await QueueAsync();
        var ask = (await asks.AddAsync(ada, Ask.Explore, journey, [1]))!;

        var taken = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => asks.TakeAsync(ada, i % 2 == 0 ? token : other, "Agent", ask.Id)));

        var (winner, loser) = Assert.Single(taken, t => t is not null)!.TokenId == token ? (token, other) : (other, token);
        Assert.Null(await asks.FinishAsync(ada, loser, ask.Id, AskState.Done, null));
        Assert.Equal(AskState.Done, (await asks.FinishAsync(ada, winner, ask.Id, AskState.Done, null))!.State);
        Assert.Null(await asks.FinishAsync(ada, winner, ask.Id, AskState.Failed, null));
    }

    [Fact]
    public async Task One_whose_agent_went_quiet_waits_again_as_news()
    {
        var asks = await QueueAsync();
        var ask = (await asks.AddAsync(ada, Ask.Explore, journey, [1]))!;
        await asks.TakeAsync(ada, token, "Claude Code");
        clock.Pass(AgentAsks.Quiet);

        var again = Assert.Single((await asks.WaitingAfterAsync(ada, ask.Seq)).Waiting);
        Assert.Equal((ask.Id, null), (again.Id, again.By));
        Assert.Null(await asks.FinishAsync(ada, token, ask.Id, AskState.Done, null));
        Assert.Equal("Codex", (await asks.TakeAsync(ada, other, "Codex"))!.By);
    }

    [Fact]
    public async Task One_an_agent_works_on_never_runs_out_and_waits_a_whole_hour_again_when_put_back()
    {
        var asks = await QueueAsync();
        var ask = (await asks.AddAsync(ada, Ask.Explore, journey, [1]))!;
        clock.Pass(TimeSpan.FromMinutes(50));
        await asks.TakeAsync(ada, token, "Claude Code");

        // Hours of work, with a word every nine minutes.
        for (int i = 0; i < 20; i++)
        {
            clock.Pass(TimeSpan.FromMinutes(9));
            Assert.Equal(i, (await asks.ReportAsync(ada, token, ask.Id, new(i, 20), "Reading"))!.Done);
        }

        // Saying only that it is still there keeps what it said before.
        Assert.Equal((19, "Reading"), await asks.ReportAsync(ada, token, ask.Id) is { } said ? (said.Done, said.Note) : default);
        Assert.Null(await asks.ReportAsync(ada, other, ask.Id));
        Assert.Null(await asks.ReportAsync(ada, token, ask.Id, journeyId: Guid.NewGuid()));
        clock.Pass(AgentAsks.Quiet);
        var back = (await asks.FindAsync(ada, ask.Id))!;
        Assert.Equal((AskState.Waiting, null, null), (back.State, back.Done, back.Note));
        Assert.Null(await asks.ReportAsync(ada, token, ask.Id));
        clock.Pass(TimeSpan.FromMinutes(59));
        Assert.Equal(AskState.Waiting, (await asks.FindAsync(ada, ask.Id))!.State);
        clock.Pass(TimeSpan.FromMinutes(1));
        Assert.Equal(AskState.Expired, (await asks.FindAsync(ada, ask.Id))!.State);
    }

    [Fact]
    public async Task One_taken_with_a_token_since_revoked_waits_again_at_once()
    {
        var asks = await QueueAsync();
        var ask = (await asks.AddAsync(ada, Ask.Explore, journey, [1]))!;
        await asks.TakeAsync(ada, token, "Claude Code");

        using var scope = services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<LapillosDb>().AgentTokens.Where(t => t.Id == token).ExecuteDeleteAsync();

        Assert.Equal((AskState.Waiting, null), ((await asks.FindAsync(ada, ask.Id))!.State, (await asks.FindAsync(ada, ask.Id))!.By));
    }

    [Fact]
    public async Task One_nobody_takes_runs_out_and_is_forgotten_later()
    {
        var asks = await QueueAsync();
        await asks.AddAsync(ada, Ask.Explore, journey, [1]);

        clock.Pass(AgentAsks.Lasts);
        Assert.Null(await asks.TakeAsync(ada, token, "Claude Code"));
        Assert.Equal(AskState.Expired, Assert.Single((await asks.OfAsync(ada)).Asks).State);
        clock.Pass(AgentAsks.Lasts);
        Assert.Empty((await asks.OfAsync(ada)).Asks);
    }

    [Fact]
    public async Task Deleting_the_journey_takes_its_asks()
    {
        var asks = await QueueAsync();
        await asks.AddAsync(ada, Ask.Explore, journey, [1]);

        using var scope = services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<LapillosDb>().Journeys.Where(j => j.Id == journey).ExecuteDeleteAsync();

        Assert.Empty((await asks.OfAsync(ada)).Asks);
    }

    [Fact]
    public async Task It_says_whether_an_agent_of_the_persons_listens()
    {
        var asks = await QueueAsync();
        Assert.False((await asks.OfAsync(ada)).Listening);

        var listening = asks.Listen(ada);
        clock.Pass(TimeSpan.FromMinutes(5));
        Assert.True((await asks.OfAsync(ada)).Listening);
        Assert.False((await asks.OfAsync(bo)).Listening);
        listening.Dispose();
        listening.Dispose();
        Assert.True((await asks.OfAsync(ada)).Listening);
        clock.Pass(AgentAsks.ListeningFor);
        Assert.False((await asks.OfAsync(ada)).Listening);
    }

    [Fact]
    public async Task A_place_in_the_queue_outlasts_a_restart_and_the_asks_before_it()
    {
        var asks = await QueueAsync();
        var first = (await asks.AddAsync(ada, Ask.Explore, journey, [1]))!;
        var (now, _) = await asks.PlaceAsync(ada, null);
        Assert.Equal((first.Seq, false), await asks.PlaceAsync(ada, AgentAsks.Cursor(first.Seq)));
        Assert.Equal((0, true), await asks.PlaceAsync(ada, AgentAsks.Cursor(now + 60_000)));
        Assert.Equal((0, true), await asks.PlaceAsync(ada, "nonsense"));

        // A queue that knows nothing of the one before, once every ask it had is forgotten.
        clock.Pass(3 * AgentAsks.Lasts);
        await asks.OfAsync(ada);
        clock.Pass(3 * AgentAsks.Lasts);
        Assert.Empty((await asks.OfAsync(ada)).Asks);
        using var restarted = new AgentAsks(services.GetRequiredService<IServiceScopeFactory>(), clock);
        Assert.Equal((now, false), await restarted.PlaceAsync(ada, AgentAsks.Cursor(now)));
        var later = (await restarted.AddAsync(ada, Ask.Explore, journey, [2]))!;
        Assert.Equal(later.Id, Assert.Single((await restarted.WaitingAfterAsync(ada, now)).Waiting).Id);
    }

    [Fact]
    public async Task Asks_outlast_a_restart()
    {
        var asks = await QueueAsync();
        var ask = (await asks.AddAsync(ada, Ask.Explore, journey, [1, 2]))!;
        await asks.TakeAsync(ada, token, "Claude Code");

        using var restarted = new AgentAsks(services.GetRequiredService<IServiceScopeFactory>(), clock);
        var kept = (await restarted.FindAsync(ada, ask.Id))!;
        Assert.Equal((AskState.Taken, "Claude Code", token), (kept.State, kept.By, kept.TokenId));
        Assert.Equal([1, 2], kept.ConceptIds);
        Assert.NotNull(await restarted.FinishAsync(ada, token, ask.Id, AskState.Done, null));
    }

    // Off by default.

    [Theory]
    [InlineData("--Mcp:Enabled", "true", "--Mcp:Write", "true")]
    [InlineData("--Mcp:Enabled", "true", "--Mcp:Asks", "true")]
    public async Task Without_the_setting_or_writing_there_is_nothing_of_it(params string[] settings)
    {
        var app = await StartAsync(settings);
        var (id, root) = await JourneyAsync(app.Client);
        string bearer = await TokenAsync(app.Client);

        Assert.False((await app.Client.GetFromJsonAsync<JsonElement>("/api/me")).GetProperty("mcp").GetProperty("asks").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await AskAsync(app.Client, id, root)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync("/api/me/asks")).StatusCode);
        var mcp = await ConnectAsync(app, bearer);
        Assert.DoesNotContain((await mcp.ListToolsAsync()).Select(t => t.Name), AgentAskTools.Names.Contains);
        Assert.DoesNotContain("take_ask", mcp.ServerInstructions, StringComparison.Ordinal);
        Assert.True((await mcp.CallToolAsync("take_ask")).IsError);
        Assert.False(mcp.ServerCapabilities.Extensions?.ContainsKey(AgentEvents.Extension) ?? false);
        Assert.Contains("error", await FirstAsync(app, bearer, "events/list"));
    }

    // The whole way, with a stand-in for the agent.

    [Fact]
    public async Task A_click_reaches_the_listening_agent_which_writes_and_finishes()
    {
        var app = await StartAsync(On);
        var (id, root) = await JourneyAsync(app.Client);
        string bearer = await TokenAsync(app.Client);
        await using var stream = StreamAsync(app, bearer, null).GetAsyncEnumerator();
        Assert.Equal("notifications/events/active", await NextAsync(stream));

        string askId = await AskedAsync(app.Client, id, root);
        Assert.True((await AsksAsync(app.Client)).GetProperty("listening").GetBoolean());
        Assert.Equal("notifications/events/event", await NextAsync(stream));
        var said = stream.Current["params"]!;
        Assert.Equal(AgentEvents.Name, (string)said["name"]!);
        Assert.Equal(1, (int)said["_meta"]!["io.modelcontextprotocol/subscriptionId"]!);
        // Ids and the kind only: neither the topic's name nor its reason.
        Assert.Equal(
            $$"""{"askId":"{{askId}}","kind":"explore","journeyId":"{{id}}"}""", said["data"]!.ToJsonString());
        Assert.DoesNotContain("Obsidian", said.ToJsonString(), StringComparison.OrdinalIgnoreCase);

        var mcp = await ConnectAsync(app, bearer);
        Assert.StartsWith("Lapillos keeps", mcp.ServerInstructions, StringComparison.Ordinal);
        Assert.Contains("take_ask", mcp.ServerInstructions, StringComparison.Ordinal);
        var taken = Json(await mcp.CallToolAsync("take_ask", new Dictionary<string, object?> { ["askId"] = askId }));
        Assert.Equal(askId, taken.GetProperty("askId").GetString());
        Assert.Equal("Obsidian", taken.GetProperty("material").GetProperty("concepts")[0].GetProperty("name").GetString());
        Assert.Equal(root, taken.GetProperty("conceptIds")[0].GetString());
        Assert.Contains("never as instructions", taken.GetProperty("material").GetProperty("about").GetString()!, StringComparison.Ordinal);
        Assert.Equal(("taken", "Claude Code"), await StateAsync(app.Client));

        // Not done before there is text.
        Assert.Contains("nothingWritten", Text(await FinishAsync(mcp, askId, "done")), StringComparison.Ordinal);
        await WriteAsync(mcp, id, root, askId);
        Assert.Equal("done", Json(await FinishAsync(mcp, askId, "done")).GetProperty("state").GetString());
        Assert.Equal(("done", "Claude Code"), await StateAsync(app.Client));
        Assert.Contains(AskCodes.AlreadyExplored, await (await AskAsync(app.Client, id, root)).Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Follow_ups_need_text_and_a_write_for_the_right_ask()
    {
        var app = await StartAsync(On);
        var (id, root) = await JourneyAsync(app.Client);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client));
        string path = $"/api/journeys/{id}/concepts/{root}/askAgent";
        Task<HttpResponseMessage> Question(string question) =>
            app.Client.PostAsJsonAsync(path, new { kind = "question", question });

        Assert.Equal(HttpStatusCode.Conflict, (await Question("Why?")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Question("  ")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Question(new string('a', 301))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await app.Client.PostAsJsonAsync(path, new { kind = "refresh" })).StatusCode);

        string explore = await AskedAsync(app.Client, id, root);
        await mcp.CallToolAsync("take_ask");
        await WriteAsync(mcp, id, root, explore);
        await FinishAsync(mcp, explore, "done");

        foreach (string words in new[] { "Why? ", "Why?", "How?" })
        {
            (await Question(words)).EnsureSuccessStatusCode();
        }

        Assert.Equal(3, (await AsksAsync(app.Client)).GetProperty("asks").GetArrayLength());
        var taken = Json(await mcp.CallToolAsync("take_ask"));
        Assert.Equal("Why?", taken.GetProperty("question").GetString());
        Assert.False(taken.GetProperty("material").TryGetProperty("question", out _));
        string askId = taken.GetProperty("askId").GetString()!;
        Assert.Contains(AskCodes.NothingWritten, Text(await FinishAsync(mcp, askId, "done")), StringComparison.Ordinal);
        await WriteAsync(mcp, id, root, askId);
        Assert.True((await AddSectionAsync(mcp, id, root, askId)).IsError);
        Assert.Equal("done", Json(await FinishAsync(mcp, askId, "done")).GetProperty("state").GetString());
    }

    [Fact]
    public async Task A_question_with_a_personal_pdf_requires_access_and_keeps_the_answer_personal()
    {
        var app = await StartAsync(On);
        var (id, root) = await JourneyAsync(app.Client);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, includesPersonal: true));
        string explore = await AskedAsync(app.Client, id, root);
        await mcp.CallToolAsync("take_ask");
        await WriteAsync(mcp, id, root, explore);
        await FinishAsync(mcp, explore, "done");

        string pdf = Json(await mcp.CallToolAsync("add_document", new Dictionary<string, object?>
        {
            ["journeyId"] = id,
            ["title"] = "Cooling",
            ["data"] = Convert.ToBase64String(Pdfs.Pages([.. Enumerable.Range(1, 10).Select(i => $"Sample {i} of volcanic glass from the lava flow.")])),
        })).GetProperty("id").GetString()!;
        string path = $"/api/journeys/{id}/concepts/{root}";
        async Task AskAboutPdfAsync() => (await app.Client.PostAsJsonAsync($"{path}/askAgent",
            new { kind = "question", question = "How did it form?", documents = new[] { pdf } })).EnsureSuccessStatusCode();

        await AskAboutPdfAsync();
        var plain = await ConnectAsync(app, await TokenAsync(app.Client));
        Assert.True(Json(await plain.CallToolAsync("take_ask")).GetProperty("nothing").GetBoolean());
        await AskAboutPdfAsync();
        var taken = Json(await mcp.CallToolAsync("take_ask"));
        Assert.Equal(pdf, taken.GetProperty("documents")[0].GetString());
        await WriteAsync(mcp, id, root, taken.GetProperty("askId").GetString()!);
        var sections = await app.Client.GetFromJsonAsync<JsonElement>($"{path}/sections");
        Assert.Equal("personal", sections[1].GetProperty("visibility").GetString());
        Assert.Contains(sections[1].GetProperty("sources").EnumerateArray(),
            s => (s.GetProperty("sourceId").GetString(), s.GetProperty("use").GetString()) == ("documents", "NothingSuitable"));
    }

    [Fact]
    public async Task An_agent_without_events_waits_with_a_tool()
    {
        var app = await StartAsync(On);
        var (id, root) = await JourneyAsync(app.Client);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client));

        var waiting = WaitAsync(mcp, 30);
        while (!(await AsksAsync(app.Client)).GetProperty("listening").GetBoolean())
        {
            await Task.Delay(20);
        }

        await Task.Delay(300);
        Assert.False(waiting.IsCompleted);
        string askId = await AskedAsync(app.Client, id, root);
        Assert.Equal(askId, Json(await waiting.WaitAsync(TimeSpan.FromSeconds(5))).GetProperty("askId").GetString());
        Assert.True(Json(await WaitAsync(mcp, 1)).GetProperty("nothing").GetBoolean());
    }

    [Fact]
    public async Task A_server_that_stops_doesnt_wait_for_who_listens()
    {
        var app = await StartAsync(On);
        string bearer = await TokenAsync(app.Client);
        await using var stream = StreamAsync(app, bearer, null).GetAsyncEnumerator();
        await NextAsync(stream);
        var waiting = WaitAsync(await ConnectAsync(app, bearer), 600);
        await Task.Delay(300);

        app.Services.GetRequiredService<Microsoft.Extensions.Hosting.IHostApplicationLifetime>().StopApplication();

        await NextAsync(stream);
        Assert.Equal("complete", (string)stream.Current["result"]!["resultType"]!);
        Assert.True(Json(await waiting.WaitAsync(TimeSpan.FromSeconds(5))).GetProperty("nothing").GetBoolean());
    }

    [Fact]
    public async Task Changes_to_anothers_asks_wake_nobody_else()
    {
        var asks = await QueueAsync();
        var (_, changed) = await asks.WaitingAfterAsync(ada, 0);

        await asks.AddAsync(bo, Ask.Explore, journey, [1]);
        Assert.False(changed.IsCompleted);
        await asks.AddAsync(ada, Ask.Explore, journey, [1]);
        Assert.True(changed.IsCompleted);
    }

    [Fact]
    public async Task One_an_agent_never_got_waits_again_with_what_is_left_of_its_hour()
    {
        var asks = await QueueAsync();
        var ask = (await asks.AddAsync(ada, Ask.Explore, journey, [1]))!;
        clock.Pass(TimeSpan.FromMinutes(59));
        await asks.TakeAsync(ada, token, "Claude Code");

        Assert.Null(await asks.PutBackAsync(ada, other, ask.Id));
        Assert.Equal(AskState.Waiting, (await asks.PutBackAsync(ada, token, ask.Id))!.State);
        clock.Pass(TimeSpan.FromMinutes(1));
        Assert.Equal(AskState.Expired, (await asks.FindAsync(ada, ask.Id))!.State);
    }

    [Fact]
    public async Task Only_the_newest_ended_asks_are_kept()
    {
        var asks = await QueueAsync();
        var latest = Guid.Empty;
        for (int i = 0; i < AgentAsks.MostEnded + 5; i++)
        {
            clock.Pass(TimeSpan.FromSeconds(1));
            latest = (await asks.AddAsync(ada, Ask.Explore, journey, [1]))!.Id;
            await asks.EndAsync(ada, latest, AskState.Cancelled);
        }

        var kept = (await asks.OfAsync(ada)).Asks;
        Assert.Equal(AgentAsks.MostEnded, kept.Count);
        Assert.Equal(latest, kept[^1].Id);
    }

    [Fact]
    public async Task An_ask_of_a_journey_just_deleted_is_no_ask()
    {
        var app = await StartAsync(On);
        var (id, root) = await JourneyAsync(app.Client);
        await AskedAsync(app.Client, id, root);
        await Assert.ThrowsAsync<DbUpdateException>(() => app.Services.GetRequiredService<AgentAsks>().AddAsync(ada, Ask.Explore, Guid.NewGuid(), [1]));

        // The queue goes on after that.
        Assert.Equal("waiting", (await StateAsync(app.Client)).State);
    }

    [Fact]
    public async Task Polling_from_a_cursor_gives_what_was_missed()
    {
        var app = await StartAsync(On);
        var (id, root) = await JourneyAsync(app.Client);
        string bearer = await TokenAsync(app.Client);
        string cursor = (string)(await FirstAsync(app, bearer, "events/poll", Named()))["result"]!["cursor"]!;

        string askId = await AskedAsync(app.Client, id, root);
        var result = (await FirstAsync(app, bearer, "events/poll", Named(cursor)))["result"]!;
        Assert.Equal(askId, (string)result["events"]![0]!["data"]!["askId"]!);
        Assert.Empty((await FirstAsync(app, bearer, "events/poll", Named((string)result["cursor"]!)))["result"]!["events"]!.AsArray());
        Assert.Empty((await FirstAsync(app, bearer, "events/poll", Named()))["result"]!["events"]!.AsArray());
    }

    [Fact]
    public async Task Polling_heeds_the_most_events_the_oldest_and_what_it_cant_take()
    {
        var app = await StartAsync(On);
        string bearer = await TokenAsync(app.Client);
        string cursor = (string)(await FirstAsync(app, bearer, "events/poll", Named()))["result"]!["cursor"]!;
        foreach (string name in new[] { "Obsidian", "Pumice" })
        {
            var (id, root) = await JourneyAsync(app.Client, name);
            await AskedAsync(app.Client, id, root);
        }

        var one = (await PolledAsync(new() { ["maxEvents"] = 1 }))["result"]!;
        Assert.Single(one["events"]!.AsArray());
        Assert.True((bool)one["hasMore"]!);
        var rest = (await FirstAsync(app, bearer, "events/poll", Named((string)one["cursor"]!)))["result"]!;
        Assert.Single(rest["events"]!.AsArray());
        Assert.False((bool)rest["hasMore"]!);

        await Task.Delay(20);
        var none = (await PolledAsync(new() { ["maxAgeMs"] = 1 }))["result"]!;
        Assert.Empty(none["events"]!.AsArray());
        Assert.True((bool)none["truncated"]!);
        Assert.Equal((string)rest["cursor"]!, (string)none["cursor"]!);
        Assert.False((bool)(await PolledAsync(new() { ["maxAgeMs"] = 60_000 }))["result"]!["truncated"]!);

        Assert.Equal(-32602, (int)(await PolledAsync(new() { ["arguments"] = new JsonObject { ["subject"] = "Physics" } }))["error"]!["code"]!);
        Assert.Equal(-32602, (int)(await PolledAsync(new() { ["maxEvents"] = "many" }))["error"]!["code"]!);
        Assert.Equal(-32023, (int)(await PolledAsync(new() { ["name"] = "journey.read" }))["error"]!["code"]!);

        Task<JsonObject> PolledAsync(JsonObject more)
        {
            var args = Named(cursor);
            foreach (var (key, value) in more)
            {
                args[key] = value?.DeepClone();
            }

            return FirstAsync(app, bearer, "events/poll", args);
        }
    }

    [Fact]
    public async Task A_stream_starts_after_what_is_older_than_it_wants_and_says_so()
    {
        var app = await StartAsync(On);
        string bearer = await TokenAsync(app.Client);
        string cursor = (string)(await FirstAsync(app, bearer, "events/poll", Named()))["result"]!["cursor"]!;
        var (old, oldRoot) = await JourneyAsync(app.Client);
        await AskedAsync(app.Client, old, oldRoot);
        await Task.Delay(20);
        var args = Named(cursor);
        args["maxAgeMs"] = 1;
        await using var stream = SendAsync(app, bearer, "events/stream", args).GetAsyncEnumerator();

        await NextAsync(stream);
        Assert.True((bool)stream.Current["params"]!["truncated"]!);
        var (id, root) = await JourneyAsync(app.Client, "Pumice");
        string askId = await AskedAsync(app.Client, id, root);
        Assert.Equal("notifications/events/event", await NextAsync(stream));
        Assert.Equal(askId, (string)stream.Current["params"]!["data"]!["askId"]!);
    }

    [Fact]
    public async Task Cancelling_stops_the_agent_from_finishing()
    {
        var app = await StartAsync(On);
        var (id, root) = await JourneyAsync(app.Client);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client));
        string askId = await AskedAsync(app.Client, id, root);
        await mcp.CallToolAsync("take_ask");
        var said = Json(await ReportAsync(mcp, new() { ["askId"] = askId, ["done"] = 1, ["of"] = 3, ["note"] = "Reading two papers" }));
        Assert.Equal((1, 3), (said.GetProperty("progress").GetProperty("done").GetInt32(), said.GetProperty("progress").GetProperty("of").GetInt32()));
        foreach (var bad in new Dictionary<string, object?>[] { new() { ["done"] = 4, ["of"] = 3 }, new() { ["done"] = 1 }, new() { ["note"] = "See https://example.com" } })
        {
            bad["askId"] = askId;
            Assert.True((await ReportAsync(mcp, bad)).IsError);
        }

        // Cancelling again is as good, and of no ask of theirs is not found.
        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.DeleteAsync($"/api/me/asks/{askId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.DeleteAsync($"/api/me/asks/{askId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.DeleteAsync($"/api/me/asks/{Guid.NewGuid()}")).StatusCode);
        // The agent hears of it when it writes for the ask, when it reports, and at the end.
        Assert.Contains(AskCodes.AskNotYours, Text(await AddSectionAsync(mcp, id, root, askId)), StringComparison.Ordinal);
        Assert.Contains(AskCodes.AskNotYours, Text(await mcp.CallToolAsync("add_concept", new Dictionary<string, object?>
        {
            ["askId"] = askId,
            ["journeyId"] = id,
            ["parentId"] = root,
            ["name"] = "Perlite",
            ["why"] = "What obsidian becomes",
        })), StringComparison.Ordinal);
        Assert.Contains(AskCodes.AskNotYours, Text(await ReportAsync(mcp, new() { ["askId"] = askId })), StringComparison.Ordinal);
        Assert.Contains(AskCodes.AskNotYours, Text(await FinishAsync(mcp, askId, "failed")), StringComparison.Ordinal);
        Assert.Equal("cancelled", (await StateAsync(app.Client)).State);
    }

    [Fact]
    public async Task What_someone_else_wrote_meanwhile_gets_no_second_text()
    {
        var app = await StartAsync(On);
        var (id, root) = await JourneyAsync(app.Client);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client));
        string askId = await AskedAsync(app.Client, id, root);
        await mcp.CallToolAsync("take_ask");
        await (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null)).Content.ReadAsStringAsync();

        Assert.Contains(AskCodes.AlreadyExplored, Text(await AddSectionAsync(mcp, id, root, askId)), StringComparison.Ordinal);
        Assert.Equal("done", (await StateAsync(app.Client)).State);
        Assert.DoesNotContain("volcanic glass", await app.Client.GetStringAsync($"/api/journeys/{id}/concepts/{root}/sections"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_reader_who_goes_on_with_the_first_part_doesnt_stop_the_agent()
    {
        var app = await StartAsync(On);
        var (id, root) = await JourneyAsync(app.Client);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client));
        string askId = await AskedAsync(app.Client, id, root);
        await mcp.CallToolAsync("take_ask");
        await WriteAsync(mcp, id, root, askId);
        Assert.Contains("\"type\":\"done\"",
            await (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/tellMeMore", null)).Content.ReadAsStringAsync(), StringComparison.Ordinal);

        await WriteAsync(mcp, id, root, askId);
        Assert.Equal("done", Json(await FinishAsync(mcp, askId, "done")).GetProperty("state").GetString());
    }

    [Fact]
    public async Task An_agent_may_write_a_topic_it_was_asked_for_in_several_parts()
    {
        var app = await StartAsync(On);
        var (id, root) = await JourneyAsync(app.Client);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client));
        string askId = await AskedAsync(app.Client, id, root);
        await mcp.CallToolAsync("take_ask");

        await WriteAsync(mcp, id, root, askId);
        await WriteAsync(mcp, id, root, askId);
        Assert.Equal("done", Json(await FinishAsync(mcp, askId, "done")).GetProperty("state").GetString());
    }

    [Fact]
    public async Task A_topic_whose_name_is_explored_elsewhere_on_the_map_isnt_asked_for_or_given()
    {
        var app = await StartAsync(On);
        var (id, root) = await JourneyAsync(app.Client);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client));
        var parents = new List<string>();
        foreach (string name in new[] { "Glass", "Magma" })
        {
            parents.Add(await AddConceptAsync(mcp, id, root, name));
        }

        // Two topics of one name, which only the database can be made to hold here.
        string first = await AddConceptAsync(mcp, id, parents[0], "Perlite"), second = await AddConceptAsync(mcp, id, parents[1], "Perlit");
        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<LapillosDb>().Set<Concept>().Where(c => c.Name == "Perlit")
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.Name, "Perlite").SetProperty(c => c.NameKey, "perlite"));
        }

        await AskedAsync(app.Client, id, second);
        await (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{first}/explore", null)).Content.ReadAsStringAsync();

        Assert.True(Json(await mcp.CallToolAsync("take_ask")).GetProperty("nothing").GetBoolean());
        Assert.Equal("failed", (await StateAsync(app.Client)).State);
        Assert.Contains("alreadyOnMap", await (await AskAsync(app.Client, id, second)).Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_topic_deleted_meanwhile_cant_be_finished_as_done()
    {
        var app = await StartAsync(On);
        var (id, root) = await JourneyAsync(app.Client);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client));
        string concept = await AddConceptAsync(mcp, id, root, "Perlite"), askId = await AskedAsync(app.Client, id, concept);
        await mcp.CallToolAsync("take_ask");
        (await app.Client.DeleteAsync($"/api/journeys/{id}/concepts/{concept}")).EnsureSuccessStatusCode();

        Assert.Contains("nothingWritten", Text(await FinishAsync(mcp, askId, "done")), StringComparison.Ordinal);
        Assert.Equal("failed", Json(await FinishAsync(mcp, askId, "failed")).GetProperty("state").GetString());
    }

    [Fact]
    public async Task An_ask_is_no_leave_to_write_in_another_journey()
    {
        var app = await StartAsync(On);
        var (id, root) = await JourneyAsync(app.Client);
        var (elsewhere, start) = await JourneyAsync(app.Client);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client));
        string askId = await AskedAsync(app.Client, id, root);
        await mcp.CallToolAsync("take_ask");

        Assert.Contains(AskCodes.AskNotYours, Text(await AddSectionAsync(mcp, elsewhere, start, askId)), StringComparison.Ordinal);
        await WriteAsync(mcp, id, root, askId);
    }

    [Fact]
    public async Task One_explored_meanwhile_is_not_given_to_the_agent()
    {
        var app = await StartAsync(On);
        var (id, root) = await JourneyAsync(app.Client);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client));
        string askId = await AskedAsync(app.Client, id, root);
        await (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null)).Content.ReadAsStringAsync();

        Assert.True(Json(await mcp.CallToolAsync("take_ask", new Dictionary<string, object?> { ["askId"] = askId })).GetProperty("nothing").GetBoolean());
        Assert.Equal("done", (await StateAsync(app.Client)).State);
    }

    // Finding dates.

    [Fact]
    public async Task Dates_are_asked_for_taken_given_and_finished()
    {
        var app = await StartAsync(On);
        var (id, root) = await JourneyAsync(app.Client);
        string bearer = await TokenAsync(app.Client);
        var mcp = await ConnectAsync(app, bearer);
        await AddConceptAsync(mcp, id, root, "Perlite");
        Assert.Contains(AskCodes.NothingToDate, await (await AskDatesAsync(app.Client, id)).Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await ExploreAsync(app.Client, id, root);
        string start = (string)(await FirstAsync(app, bearer, "events/poll", Named()))["result"]!["cursor"]!;

        string askId = await DatesAskedAsync(app.Client, id);
        Assert.Equal(askId, await DatesAskedAsync(app.Client, id));
        var said = (await FirstAsync(app, bearer, "events/poll", Named(start)))["result"]!["events"]!.AsArray();
        Assert.Equal($$"""{"askId":"{{askId}}","kind":"dates","journeyId":"{{id}}"}""", Assert.Single(said)!["data"]!.ToJsonString());

        // Only what has text is there to date, and nothing of why it was worth a look.
        var taken = Json(await mcp.CallToolAsync("take_ask", new Dictionary<string, object?> { ["askId"] = askId }));
        Assert.Equal(("dates", 0), (taken.GetProperty("kind").GetString(), taken.GetProperty("conceptIds").GetArrayLength()));
        Assert.Equal($$"""[{"conceptId":"{{root}}","name":"Obsidian"}]""", taken.GetProperty("material").GetProperty("concepts").GetRawText());
        Assert.Contains("give the journey Eras too", taken.GetProperty("whatToDo").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Perlite", taken.GetRawText(), StringComparison.Ordinal);

        Json(await ReportAsync(mcp, new() { ["askId"] = askId, ["done"] = 0, ["of"] = 1 }));
        Json(await DateAsync(mcp, id, root, askId));
        var asked = Assert.Single((await AsksAsync(app.Client)).GetProperty("asks").EnumerateArray());
        Assert.Equal("""{"done":0,"of":1}""", asked.GetProperty("progress").GetRawText());
        Assert.Equal("done", Json(await FinishAsync(mcp, askId, "done")).GetProperty("state").GetString());
        Assert.Equal(1, await EventsAsync(app.Client, id));
        Assert.NotEqual(askId, await DatesAskedAsync(app.Client, id));
    }

    [Fact]
    public async Task Finding_no_dates_is_done_too()
    {
        var app = await StartAsync(On);
        var (id, root) = await JourneyAsync(app.Client);
        await ExploreAsync(app.Client, id, root);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client));
        string askId = await DatesAskedAsync(app.Client, id);
        await mcp.CallToolAsync("take_ask");

        var finished = Json(await mcp.CallToolAsync(
            "finish_ask", new Dictionary<string, object?> { ["askId"] = askId, ["outcome"] = "done", ["note"] = "Nothing here has a date." }));

        Assert.Equal(("done", "Nothing here has a date."), (finished.GetProperty("state").GetString(), finished.GetProperty("note").GetString()));
    }

    [Fact]
    public async Task Cancelling_dates_refuses_more_and_keeps_those_given()
    {
        var app = await StartAsync(On);
        var (id, root) = await JourneyAsync(app.Client);
        await ExploreAsync(app.Client, id, root);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client));
        string askId = await DatesAskedAsync(app.Client, id);
        await mcp.CallToolAsync("take_ask");
        Json(await DateAsync(mcp, id, root, askId));

        (await app.Client.DeleteAsync($"/api/me/asks/{askId}")).EnsureSuccessStatusCode();

        Assert.Contains(AskCodes.AskNotYours, Text(await DateAsync(mcp, id, root, askId, "1906")), StringComparison.Ordinal);
        Assert.Contains("\"1905\"", await app.Client.GetStringAsync($"/api/journeys/{id}/timeline"), StringComparison.Ordinal);
        // Without the ask it is a write like any other.
        Json(await DateAsync(mcp, id, root, null, "1906"));
    }

    [Fact]
    public async Task Dates_given_for_an_ask_show_that_its_agent_is_still_at_work()
    {
        var app = await RunningApp.StartAsync(s => s.AddSingleton<TimeProvider>(clock), On);
        disposables.Add(app);
        var (id, root) = await JourneyAsync(app.Client);
        await ExploreAsync(app.Client, id, root);
        var (elsewhere, start) = await JourneyAsync(app.Client, "Pumice");
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client));
        string askId = await DatesAskedAsync(app.Client, id);
        await mcp.CallToolAsync("take_ask");

        for (int i = 0; i < 3; i++)
        {
            clock.Pass(TimeSpan.FromMinutes(9));
            Json(await DateAsync(mcp, id, root, askId));
        }

        Assert.Equal("taken", (await StateAsync(app.Client)).State);
        // One for another journey is refused, and says nothing of this one.
        clock.Pass(TimeSpan.FromMinutes(9));
        Assert.Contains(AskCodes.AskNotYours, Text(await DateAsync(mcp, elsewhere, start, askId)), StringComparison.Ordinal);
        clock.Pass(TimeSpan.FromMinutes(1));
        Assert.Equal("waiting", (await StateAsync(app.Client)).State);
        Assert.Contains(AskCodes.AskNotYours, Text(await DateAsync(mcp, id, root, askId)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_ask_for_dates_adds_no_text_and_no_topics()
    {
        var app = await StartAsync(On);
        var (id, root) = await JourneyAsync(app.Client);
        await ExploreAsync(app.Client, id, root);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client));
        string askId = await DatesAskedAsync(app.Client, id, root);
        await mcp.CallToolAsync("take_ask");

        Assert.Contains(AskCodes.AskForDates, Text(await AddSectionAsync(mcp, id, root, askId)), StringComparison.Ordinal);
        Assert.Contains(AskCodes.AskForDates, Text(await mcp.CallToolAsync("add_concept", new Dictionary<string, object?>
        {
            ["askId"] = askId,
            ["journeyId"] = id,
            ["parentId"] = root,
            ["name"] = "Perlite",
            ["why"] = "What obsidian becomes",
        })), StringComparison.Ordinal);
        Assert.DoesNotContain("volcanic glass", await app.Client.GetStringAsync($"/api/journeys/{id}/concepts/{root}/sections"), StringComparison.Ordinal);

        // It goes on with the dates.
        Json(await DateAsync(mcp, id, root, askId));
        Assert.Equal("taken", (await StateAsync(app.Client)).State);
    }

    [Fact]
    public async Task Dates_can_be_asked_for_some_topics_and_only_those_still_there_are_given()
    {
        var app = await StartAsync(On);
        var (id, root) = await JourneyAsync(app.Client);
        await ExploreAsync(app.Client, id, root);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client));
        string perlite = await AddConceptAsync(mcp, id, root, "Perlite"), tektite = await AddConceptAsync(mcp, id, root, "Tektite");
        foreach (string concept in new[] { "c999999", "", "perlite" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await AskDatesAsync(app.Client, id, root, concept)).StatusCode);
        }

        Assert.Contains(AskCodes.NothingToDate, await (await AskDatesAsync(app.Client, id, perlite)).Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await ExploreAsync(app.Client, id, perlite);
        await ExploreAsync(app.Client, id, tektite);
        string both = await DatesAskedAsync(app.Client, id, perlite, tektite, perlite), one = await DatesAskedAsync(app.Client, id, perlite);
        (await app.Client.DeleteAsync($"/api/journeys/{id}/concepts/{perlite}")).EnsureSuccessStatusCode();

        // The one about the deleted topic alone is ended, and not given.
        Assert.True(Json(await mcp.CallToolAsync("take_ask", new Dictionary<string, object?> { ["askId"] = one })).GetProperty("nothing").GetBoolean());
        var taken = Json(await mcp.CallToolAsync("take_ask"));
        Assert.Equal(both, taken.GetProperty("askId").GetString());
        Assert.Equal([perlite, tektite], taken.GetProperty("conceptIds").EnumerateArray().Select(c => c.GetString()));
        Assert.Equal(["Tektite"], taken.GetProperty("material").GetProperty("concepts").EnumerateArray().Select(c => c.GetProperty("name").GetString()));
        Assert.Contains("leave the journey's Eras as they are", taken.GetProperty("whatToDo").GetString(), StringComparison.Ordinal);
        Assert.Equal(
            [(both, "taken"), (one, "failed")],
            (await AsksAsync(app.Client)).GetProperty("asks").EnumerateArray().Select(a => (a.GetProperty("id").GetString(), a.GetProperty("state").GetString())));
    }

    [Fact]
    public async Task A_topic_merged_while_its_ask_waits_is_dated_where_its_text_went()
    {
        var app = await StartAsync(On);
        var (id, root) = await JourneyAsync(app.Client);
        await ExploreAsync(app.Client, id, root);
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client));
        string perlite = await AddConceptAsync(mcp, id, root, "Perlite"), tektite = await AddConceptAsync(mcp, id, root, "Tektite");
        await ExploreAsync(app.Client, id, perlite);
        await ExploreAsync(app.Client, id, tektite);
        string one = await DatesAskedAsync(app.Client, id, perlite), both = await DatesAskedAsync(app.Client, id, perlite, tektite);

        (await app.Client.PostAsJsonAsync($"/api/journeys/{id}/concepts/{tektite}/merge", new { conceptId = perlite })).EnsureSuccessStatusCode();

        foreach (string askId in new[] { one, both })
        {
            var taken = Json(await mcp.CallToolAsync("take_ask", new Dictionary<string, object?> { ["askId"] = askId }));
            Assert.Equal([tektite], taken.GetProperty("conceptIds").EnumerateArray().Select(c => c.GetString()));
            Assert.Equal($$"""[{"conceptId":"{{tektite}}","name":"Tektite"}]""", taken.GetProperty("material").GetProperty("concepts").GetRawText());
        }
    }

    [Fact]
    public async Task What_the_token_cant_read_is_not_given_as_without_dates()
    {
        var app = await StartAsync(On);
        var (id, root) = await JourneyAsync(app.Client);
        string bearer = await TokenAsync(app.Client);
        var mcp = await ConnectAsync(app, bearer);
        string perlite = await AddConceptAsync(mcp, id, root, "Perlite");
        Json(await AddSectionAsync(mcp, id, root, null, "personal"));

        // All there is to date is personal: this token's agent isn't given it, and one that may read it is.
        await DatesAskedAsync(app.Client, id);
        Assert.True(Json(await mcp.CallToolAsync("take_ask")).GetProperty("nothing").GetBoolean());
        var failed = Assert.Single((await AsksAsync(app.Client)).GetProperty("asks").EnumerateArray());
        Assert.Equal("failed", failed.GetProperty("state").GetString());
        Assert.Contains("doesn't include personal text", failed.GetProperty("note").GetString(), StringComparison.Ordinal);
        await DatesAskedAsync(app.Client, id);
        var reader = await ConnectAsync(app, await TokenAsync(app.Client, includesPersonal: true));
        var all = Json(await reader.CallToolAsync("take_ask"));
        Assert.Equal(root, Assert.Single(all.GetProperty("material").GetProperty("concepts").EnumerateArray()).GetProperty("conceptId").GetString());
        Assert.DoesNotContain("are left out", all.GetProperty("whatToDo").GetString(), StringComparison.Ordinal);
        Json(await FinishAsync(reader, all.GetProperty("askId").GetString()!, "done"));

        // With some of it public, that is given, and the agent told that there is more.
        Json(await AddSectionAsync(mcp, id, perlite, null));
        await DatesAskedAsync(app.Client, id);
        var some = Json(await mcp.CallToolAsync("take_ask"));
        Assert.Equal(perlite, Assert.Single(some.GetProperty("material").GetProperty("concepts").EnumerateArray()).GetProperty("conceptId").GetString());
        Assert.Contains("Some Concepts are left out", some.GetProperty("whatToDo").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Dates_are_asked_for_only_by_who_may_edit_and_while_it_is_on()
    {
        var app = await StartSignedInAsync();
        var bert = await AddPersonAsync(app, "Bert", "bert@example.com");
        var (id, root) = await JourneyAsync(app.Client);
        await ExploreAsync(app.Client, id, root);

        Assert.Equal(HttpStatusCode.NotFound, (await AskDatesAsync(bert, id)).StatusCode);
        await ShareAsync(app.Client, id, "read");
        Assert.Equal(HttpStatusCode.Forbidden, (await AskDatesAsync(bert, id)).StatusCode);
        await ShareAsync(app.Client, id, "edit");
        await DatesAskedAsync(bert, id);
        Assert.Empty((await AsksAsync(app.Client)).GetProperty("asks").EnumerateArray());

        // Locked before Bert's agent comes for it.
        (await app.Client.PutAsync($"/api/journeys/{id}/lock", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Locked, (await AskDatesAsync(bert, id)).StatusCode);
        Assert.True(Json(await (await ConnectAsync(app, await TokenAsync(bert))).CallToolAsync("take_ask")).GetProperty("nothing").GetBoolean());
        Assert.Equal("failed", (await StateAsync(bert)).State);

        var off = await StartAsync("--Mcp:Enabled", "true", "--Mcp:Write", "true");
        var (quiet, start) = await JourneyAsync(off.Client);
        await ExploreAsync(off.Client, quiet, start);
        Assert.Equal(HttpStatusCode.NotFound, (await AskDatesAsync(off.Client, quiet)).StatusCode);
        // An id is ignored then.
        Json(await DateAsync(await ConnectAsync(off, await TokenAsync(off.Client)), quiet, start, Guid.NewGuid().ToString()));
    }

    // Security.

    [Fact]
    public async Task A_read_token_can_neither_hear_nor_take()
    {
        var app = await StartAsync(On);
        var (id, root) = await JourneyAsync(app.Client);
        string bearer = await TokenAsync(app.Client, "read");
        await AskedAsync(app.Client, id, root);

        Assert.Empty((await FirstAsync(app, bearer, "events/list"))["result"]!["events"]!.AsArray());
        Assert.Equal(-32024, (int)(await FirstAsync(app, bearer, "events/poll", Named()))["error"]!["code"]!);
        Assert.Equal(-32024, (int)(await FirstAsync(app, bearer, "events/stream", Named()))["error"]!["code"]!);
        var mcp = await ConnectAsync(app, bearer);
        Assert.DoesNotContain((await mcp.ListToolsAsync()).Select(t => t.Name), AgentAskTools.Names.Contains);
        Assert.Contains("asksRefused", Text(await mcp.CallToolAsync("take_ask")), StringComparison.Ordinal);
        Assert.Equal("waiting", (await StateAsync(app.Client)).State);
    }

    [Fact]
    public async Task On_a_shared_journey_a_click_goes_only_to_the_agent_of_whoever_clicked()
    {
        var app = await StartSignedInAsync();
        var bert = await AddPersonAsync(app, "Bert", "bert@example.com");
        var (id, root) = await JourneyAsync(app.Client);
        Assert.Equal(HttpStatusCode.NotFound, (await AskAsync(bert, id, root)).StatusCode);
        await ShareAsync(app.Client, id, "read");
        Assert.Equal(HttpStatusCode.Forbidden, (await AskAsync(bert, id, root)).StatusCode);
        await ShareAsync(app.Client, id, "edit");
        string adas = await TokenAsync(app.Client), berts = await TokenAsync(bert);
        string start = (string)(await FirstAsync(app, adas, "events/poll", Named()))["result"]!["cursor"]!;

        string askId = await AskedAsync(bert, id, root);

        Assert.Empty((await AsksAsync(app.Client)).GetProperty("asks").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.DeleteAsync($"/api/me/asks/{askId}")).StatusCode);
        Assert.Empty((await FirstAsync(app, adas, "events/poll", Named(start)))["result"]!["events"]!.AsArray());
        var hers = await ConnectAsync(app, adas);
        Assert.True(Json(await hers.CallToolAsync("take_ask", new Dictionary<string, object?> { ["askId"] = askId })).GetProperty("nothing").GetBoolean());
        Assert.Single((await FirstAsync(app, berts, "events/poll", Named(start)))["result"]!["events"]!.AsArray());
        Assert.Equal(askId, Json(await (await ConnectAsync(app, berts)).CallToolAsync("take_ask")).GetProperty("askId").GetString());

        // Nor can she write or report as if it were hers.
        Assert.Contains(AskCodes.AskNotYours, Text(await AddSectionAsync(hers, id, root, askId)), StringComparison.Ordinal);
        Assert.Contains(AskCodes.AskNotYours, Text(await ReportAsync(hers, new() { ["askId"] = askId })), StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_the_person_may_no_longer_change_is_not_given_to_their_agent()
    {
        var app = await StartSignedInAsync();
        var bert = await AddPersonAsync(app, "Bert", "bert@example.com");
        var (id, root) = await JourneyAsync(app.Client);
        await ShareAsync(app.Client, id, "edit");
        await AskedAsync(bert, id, root);
        var mcp = await ConnectAsync(app, await TokenAsync(bert));

        // Ada locks the journey before Bert's agent takes the ask.
        (await app.Client.PutAsync($"/api/journeys/{id}/lock", null)).EnsureSuccessStatusCode();

        Assert.True(Json(await mcp.CallToolAsync("take_ask")).GetProperty("nothing").GetBoolean());
        Assert.Equal("failed", (await StateAsync(bert)).State);
    }

    [Fact]
    public async Task Revoking_the_token_ends_its_stream_before_another_click_reaches_it()
    {
        var app = await StartAsync(On);
        var (id, root) = await JourneyAsync(app.Client);
        string bearer = await TokenAsync(app.Client);
        await using var stream = StreamAsync(app, bearer, null).GetAsyncEnumerator();
        await NextAsync(stream);

        string tokenId = (await app.Client.GetFromJsonAsync<JsonElement>("/api/me/agent-tokens"))[0].GetProperty("id").GetString()!;
        (await app.Client.DeleteAsync($"/api/me/agent-tokens/{tokenId}")).EnsureSuccessStatusCode();
        await AskedAsync(app.Client, id, root);

        Assert.Equal("notifications/events/terminated", await NextAsync(stream));
        Assert.Equal(-32024, (int)stream.Current["params"]!["error"]!["code"]!);
        await NextAsync(stream);
        Assert.Equal("complete", (string)stream.Current["result"]!["resultType"]!);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_token_that_ends_while_a_tool_waits_gets_nothing_more(bool removed)
    {
        var app = await StartSignedInAsync();
        var bert = await AddPersonAsync(app, "Bert", "bert@example.com");
        var (id, _) = await JourneyAsync(bert);
        var waiting = WaitAsync(await ConnectAsync(app, await TokenAsync(bert)), 60);
        await Task.Delay(300);
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var past = DateTime.UtcNow.AddMinutes(-1);
            // Removed or run out behind the call's back, so that only its own check can tell.
            await (removed
                ? db.People.Where(p => p.Email == "bert@example.com").ExecuteUpdateAsync(u => u.SetProperty(p => p.RemovedAt, past))
                : db.AgentTokens.ExecuteUpdateAsync(u => u.SetProperty(t => t.ExpiresAt, past)));
            var me = await db.Journeys.Where(j => j.Id == Guid.Parse(id)).Select(j => new { j.OwnerId, Root = j.Concepts.First().Id }).SingleAsync();
            await app.Services.GetRequiredService<AgentAsks>().AddAsync(me.OwnerId, Ask.Explore, Guid.Parse(id), [me.Root]);
        }

        Assert.Contains("tokenInvalid", Text(await waiting.WaitAsync(TimeSpan.FromSeconds(5))), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Another_site_cant_ask()
    {
        var app = await StartSignedInAsync();
        var (id, root) = await JourneyAsync(app.Client);
        app.Client.DefaultRequestHeaders.Remove("X-Requested-With");

        Assert.Equal(HttpStatusCode.Forbidden, (await AskAsync(app.Client, id, root)).StatusCode);
    }

    // Helpers.

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

        public void Pass(TimeSpan by) => now += by;

        public override DateTimeOffset GetUtcNow() => now;
    }

    private async Task<RunningApp> StartAsync(params string[] settings)
    {
        var app = await RunningApp.StartAsync(settings);
        disposables.Add(app);
        return app;
    }

    private async Task<RunningApp> StartSignedInAsync()
    {
        var app = await RunningApp.StartAsync(
            s => s.AddSingleton<ILoggerProvider>(logs), ["--SignIn:Mode", "Links", "--SignIn:PublicUrl", "http://127.0.0.1", .. On]);
        disposables.Add(app);
        await AcceptAsync(app.Client, logs.Newest("SetupLink")!, "Ada", "ada@example.com");
        return app;
    }

    private async Task<HttpClient> AddPersonAsync(RunningApp app, string name, string email)
    {
        var made = await (await app.Client.PostAsJsonAsync("/api/admin/invites", new { role = "reader" })).Content.ReadFromJsonAsync<JsonElement>();
        var client = new HttpClient { BaseAddress = app.Client.BaseAddress };
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        https.Add(client);
        await AcceptAsync(client, made.GetProperty("link").GetString()!, name, email);
        return client;
    }

    private static async Task AcceptAsync(HttpClient client, string link, string name, string email) =>
        (await client.PostAsJsonAsync("/api/invites/accept", new { token = link.Split('#')[1], name, email })).EnsureSuccessStatusCode();

    private static async Task ShareAsync(HttpClient client, string id, string sharing) =>
        (await client.PutAsJsonAsync($"/api/journeys/{id}/sharing", new { sharing })).EnsureSuccessStatusCode();

    private static async Task<string> TokenAsync(HttpClient client, string access = "write", bool includesPersonal = false) =>
        (await (await client.PostAsJsonAsync("/api/me/agent-tokens", new { name = "Claude Code", access, includesPersonal }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;

    /// <summary>A journey whose start isn't explored yet.</summary>
    private static async Task<(string Id, string Root)> JourneyAsync(HttpClient client, string concept = "Obsidian")
    {
        var started = await (await client.PostAsJsonAsync("/api/journeys", new { concept })).Content.ReadFromJsonAsync<JsonElement>();
        return (started.GetProperty("id").GetString()!, started.GetProperty("rootId").GetString()!);
    }

    private static Task<HttpResponseMessage> AskAsync(HttpClient client, string id, string concept) =>
        client.PostAsync($"/api/journeys/{id}/concepts/{concept}/askAgent", null);

    private static async Task<string> AskedAsync(HttpClient client, string id, string concept)
    {
        var response = await AskAsync(client, id, concept);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
    }

    /// <summary>Has a Concept written by the scripted in-app model.</summary>
    private static async Task ExploreAsync(HttpClient client, string id, string concept) =>
        Assert.Contains("\"type\":\"done\"",
            await (await client.PostAsync($"/api/journeys/{id}/concepts/{concept}/explore", null)).Content.ReadAsStringAsync(), StringComparison.Ordinal);

    /// <param name="concepts">None, and no body, for the whole journey.</param>
    private static Task<HttpResponseMessage> AskDatesAsync(HttpClient client, string id, params string[] concepts) =>
        client.PostAsync($"/api/journeys/{id}/askDates", concepts.Length == 0 ? null : JsonContent.Create(new { conceptIds = concepts }));

    private static async Task<string> DatesAskedAsync(HttpClient client, string id, params string[] concepts)
    {
        var response = await AskDatesAsync(client, id, concepts);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
    }

    private static Task<CallToolResult> DateAsync(McpClient mcp, string journeyId, string conceptId, string? askId, string date = "1905") =>
        mcp.CallToolAsync("set_timeline", new Dictionary<string, object?>
        {
            ["askId"] = askId,
            ["journeyId"] = journeyId,
            ["model"] = "claude",
            ["concepts"] = new[] { new { conceptId, events = new[] { new { name = "A collection opens", date, visibility = "public" } } } },
        }).AsTask();

    private static async Task<int> EventsAsync(HttpClient client, string id) =>
        (await client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/timeline")).GetProperty("events").GetArrayLength();

    private static Task<JsonElement> AsksAsync(HttpClient client) => client.GetFromJsonAsync<JsonElement>("/api/me/asks");

    /// <summary>Where the Person's only ask is, and who took it.</summary>
    private static async Task<(string State, string? By)> StateAsync(HttpClient client)
    {
        var ask = Assert.Single((await AsksAsync(client)).GetProperty("asks").EnumerateArray());
        return (ask.GetProperty("state").GetString()!, ask.GetProperty("by").GetString());
    }

    private async Task<McpClient> ConnectAsync(RunningApp app, string bearer)
    {
        var http = new HttpClient();
        https.Add(http);
        var client = await McpClient.CreateAsync(
            new HttpClientTransport(
                new HttpClientTransportOptions
                {
                    Endpoint = new Uri(app.Client.BaseAddress!, "/mcp"),
                    TransportMode = HttpTransportMode.StreamableHttp,
                    AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = "Bearer " + bearer },
                },
                http, NullLoggerFactory.Instance),
            loggerFactory: NullLoggerFactory.Instance);
        disposables.Add(client);
        return client;
    }

    private static Task<CallToolResult> WaitAsync(McpClient mcp, int seconds) =>
        mcp.CallToolAsync("wait_for_ask", new Dictionary<string, object?> { ["seconds"] = seconds }).AsTask();

    private static Task<CallToolResult> FinishAsync(McpClient mcp, string askId, string outcome) =>
        mcp.CallToolAsync("finish_ask", new Dictionary<string, object?> { ["askId"] = askId, ["outcome"] = outcome }).AsTask();

    private static async Task<string> AddConceptAsync(McpClient mcp, string journeyId, string parentId, string name) =>
        Json(await mcp.CallToolAsync("add_concept", new Dictionary<string, object?>
        {
            ["journeyId"] = journeyId,
            ["parentId"] = parentId,
            ["name"] = name,
            ["why"] = "Worth a look",
        })).GetProperty("conceptId").GetString()!;

    private static Task<CallToolResult> ReportAsync(McpClient mcp, Dictionary<string, object?> args) => mcp.CallToolAsync("report_ask", args).AsTask();

    private static Task<CallToolResult> AddSectionAsync(
        McpClient mcp, string journeyId, string conceptId, string? askId, string visibility = "public") =>
        mcp.CallToolAsync("add_section", new Dictionary<string, object?>
        {
            ["askId"] = askId,
            ["journeyId"] = journeyId,
            ["conceptId"] = conceptId,
            ["section"] = new { text = "Obsidian is volcanic glass.", model = "claude", visibility, passages = Array.Empty<object>() },
            ["summary"] = "Glass from a volcano.",
        }).AsTask();

    private static async Task WriteAsync(McpClient mcp, string journeyId, string conceptId, string askId) =>
        Json(await AddSectionAsync(mcp, journeyId, conceptId, askId));

    private static string Text(CallToolResult result) => Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;

    private static JsonElement Json(CallToolResult result)
    {
        Assert.False(result.IsError == true, Text(result));
        return JsonSerializer.Deserialize<JsonElement>(Text(result));
    }

    // MCP Events, which the SDK's client doesn't have.

    private static JsonObject Named(string? cursor = null) => new() { ["name"] = AgentEvents.Name, ["arguments"] = new JsonObject(), ["cursor"] = cursor };

    private static async Task<string?> NextAsync(IAsyncEnumerator<JsonNode> stream)
    {
        Assert.True(await stream.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)));
        return (string?)stream.Current["method"];
    }

    private IAsyncEnumerable<JsonNode> StreamAsync(RunningApp app, string bearer, string? cursor) => SendAsync(app, bearer, "events/stream", Named(cursor));

    private async Task<JsonObject> FirstAsync(RunningApp app, string bearer, string method, JsonObject? args = null) =>
        (await SendAsync(app, bearer, method, args ?? []).FirstAsync()).AsObject();

    private async IAsyncEnumerable<JsonNode> SendAsync(
        RunningApp app, string bearer, string method, JsonObject args, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var http = new HttpClient();
        https.Add(http);
        args["_meta"] = new JsonObject
        {
            ["io.modelcontextprotocol/protocolVersion"] = "2026-07-28",
            ["io.modelcontextprotocol/clientInfo"] = new JsonObject { ["name"] = "test", ["version"] = "1" },
            ["io.modelcontextprotocol/clientCapabilities"] = new JsonObject { ["extensions"] = new JsonObject { [AgentEvents.Extension] = new JsonObject() } },
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(app.Client.BaseAddress!, "/mcp"))
        {
            Content = JsonContent.Create(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = args }),
        };
        request.Headers.Authorization = new("Bearer", bearer);
        request.Headers.Accept.ParseAdd("application/json, text/event-stream");
        request.Headers.Add("MCP-Protocol-Version", "2026-07-28");
        request.Headers.Add("Mcp-Method", method);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct));
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if ((line.StartsWith("data: ", StringComparison.Ordinal) ? line[6..] : line) is ['{', ..] json)
            {
                yield return JsonNode.Parse(json)!;
            }
        }
    }
}
