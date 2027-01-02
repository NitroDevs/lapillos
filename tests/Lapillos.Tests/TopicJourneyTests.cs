using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lapillos.Tests;

/// <summary>
/// A reader starts a journey of their own from a topic on the map, as from words in a Chat (ADR 0014), each time a new
/// one, written in the background and knowing where it came from when they choose.
/// </summary>
public sealed class TopicJourneyTests : IAsyncDisposable
{
    private readonly LogRecorder logs = new();
    private readonly ConcurrentQueue<string> prompts = new();
    private readonly List<RunningApp> apps = [];
    private readonly List<HttpClient> clients = [];

    public async ValueTask DisposeAsync()
    {
        foreach (var client in clients)
        {
            client.Dispose();
        }

        foreach (var app in apps)
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_topic_starts_a_new_journey_of_the_readers_own_each_time_written_and_linked_both_ways()
    {
        var app = await StartAsync();
        var client = app.Client;
        var (id, _) = await StartAndExploreAsync(client, "Lava", "How eruptions start");
        var (topic, topicName) = await FirstTopicAsync(client, id);
        string at = $"/api/journeys/{id}/concepts/{topic}/journey";

        // The form starts with the topic's name and the journey's Sources; the topic is tied to no item.
        var form = await client.GetFromJsonAsync<JsonElement>(at);
        Assert.Equal(topicName, form.GetProperty("name").GetString());
        Assert.Equal(["wikipedia"], form.GetProperty("sources").EnumerateArray().Select(s => s.GetString()));
        Assert.Equal(JsonValueKind.Null, form.GetProperty("item").ValueKind);

        var started = await JsonAsync(await client.PostAsJsonAsync(at, new { name = " Pillow lava ", goal = "How lava cools" }));
        var link = started.GetProperty("link");
        Assert.Equal(("started", topic, "Pillow lava", "Pillow lava"),
            (link.GetProperty("way").GetString(), link.GetProperty("concept").GetString(), link.GetProperty("name").GetString(),
            link.GetProperty("journeyName").GetString()));
        string first = link.GetProperty("journey").GetString()!;
        // Its Start is written without anyone asking, from the journey's Sources, with the goal given for it.
        var made = await WrittenAsync(client, first);
        Assert.Equal(["wikipedia"], made.GetProperty("sources").EnumerateArray().Select(s => s.GetString()));
        Assert.Equal("How lava cools", made.GetProperty("goal").GetString());
        Assert.Equal(link.GetProperty("journeyConcept").GetString(), made.GetProperty("rootId").GetString());
        var back = Assert.Single(made.GetProperty("journeys").EnumerateArray());
        Assert.Equal(("startedFrom", id, topic, topicName),
            (back.GetProperty("way").GetString(), back.GetProperty("journey").GetString(), back.GetProperty("journeyConcept").GetString(),
            back.GetProperty("name").GetString()));

        // Starting again makes another journey, with the topic's name when none is given, and no Sources when none are chosen.
        var again = (await JsonAsync(await client.PostAsJsonAsync(at, new { name = "", sources = Array.Empty<string>() }))).GetProperty("link");
        string second = again.GetProperty("journey").GetString()!;
        Assert.NotEqual(first, second);
        var other = await WrittenAsync(client, second);
        Assert.Equal(topicName, again.GetProperty("name").GetString());
        Assert.Equal(0, other.GetProperty("sources").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, other.GetProperty("goal").ValueKind);
        Assert.Equal(2, (await client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}")).GetProperty("journeys")
            .EnumerateArray().Count(l => l.GetProperty("concept").GetString() == topic));

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        // Writing each Start is costed in its own journey, and nothing in the first journey was written.
        Assert.True(await db.ModelCalls.AnyAsync(c => c.JourneyId == Guid.Parse(first) && c.Kind == RequestKind.Explore));
        Assert.Equal(2, await db.JourneyLinks.CountAsync(l => l.FromJourneyId == Guid.Parse(id)));
    }

    [Fact]
    public async Task Knowing_where_it_came_from_the_Start_is_given_the_topic_and_only_its_owners_goal()
    {
        var app = await StartAsync();
        var (id, _) = await StartAndExploreAsync(app.Client, "Lava", "How eruptions start");
        var (topic, topicName) = await FirstTopicAsync(app.Client, id);
        string at = $"/api/journeys/{id}/concepts/{topic}/journey";
        string summary = (await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}")).GetProperty("concepts").EnumerateArray()
            .Single(c => c.GetProperty("id").GetString() == topic).GetProperty("summary").GetString()!;

        string owners = await StartPromptAsync(app.Client, at, "Owner's start", knows: true);
        Assert.Contains("<from>", owners);
        Assert.Contains($"Topic: {topicName}", owners);
        Assert.Contains(summary, owners);
        Assert.Contains("How eruptions start", owners);

        // Off, it is written as from the home screen.
        Assert.DoesNotContain("<from>", await StartPromptAsync(app.Client, at, "Plain start", knows: false));

        // Another reader of a shared journey is given the topic, never the owner's goal for it.
        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.PutAsJsonAsync($"/api/journeys/{id}/sharing", new { sharing = "read" })).StatusCode);
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        string theirs = await StartPromptAsync(bea, at, "Bea's start", knows: true);
        Assert.Contains($"Topic: {topicName}", theirs);
        Assert.DoesNotContain("How eruptions start", theirs);
    }

    [Fact]
    public async Task A_start_the_server_wont_take_is_refused_in_its_words()
    {
        var app = await StartAsync();
        var (id, _) = await StartAndExploreAsync(app.Client, "Lava", null);
        var (topic, _) = await FirstTopicAsync(app.Client, id);
        string at = $"/api/journeys/{id}/concepts/{topic}/journey";

        var goal = await app.Client.PostAsJsonAsync(at, new { goal = "See https://example.com" });
        Assert.Equal((HttpStatusCode.BadRequest, "goalInvalid"), (goal.StatusCode, await CodeAsync(goal)));
        foreach (string unfit in new[] { new string('a', MapLimits.StartName + 1), "Lava at https://example.com" })
        {
            var name = await app.Client.PostAsJsonAsync(at, new { name = unfit });
            Assert.Equal((HttpStatusCode.BadRequest, "startNameInvalid"), (name.StatusCode, await CodeAsync(name)));
        }
        foreach (var gone in new[] { await app.Client.GetAsync($"/api/journeys/{id}/concepts/c999/journey"),
            await app.Client.PostAsJsonAsync($"/api/journeys/{id}/concepts/c999/journey", new { name = "Basalt" }) })
        {
            Assert.Equal((HttpStatusCode.NotFound, "topicGone"), (gone.StatusCode, await CodeAsync(gone)));
        }

        await using var scope = app.Services.CreateAsyncScope();
        Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<LapillosDb>().Journeys.CountAsync());
    }

    [Fact]
    public async Task A_lock_on_the_topics_journey_doesnt_stop_another_reader_starting_one()
    {
        var app = await StartAsync();
        var (id, _) = await StartAndExploreAsync(app.Client, "Lava", null);
        var (topic, _) = await FirstTopicAsync(app.Client, id);
        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.PutAsJsonAsync($"/api/journeys/{id}/sharing", new { sharing = "edit" })).StatusCode);
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        Assert.True((await app.Client.PutAsync($"/api/journeys/{id}/lock", null)).IsSuccessStatusCode);

        var started = await bea.PostAsJsonAsync($"/api/journeys/{id}/concepts/{topic}/journey", new { name = "Basalt" });

        Assert.Equal(HttpStatusCode.OK, started.StatusCode);
        string theirs = (await JsonAsync(started)).GetProperty("link").GetProperty("journey").GetString()!;
        var made = await WrittenAsync(bea, theirs);
        Assert.Equal(("owner", "private"), (made.GetProperty("access").GetString(), made.GetProperty("sharing").GetString()));
    }

    private async Task<string> StartPromptAsync(HttpClient client, string at, string name, bool knows)
    {
        string started = (await JsonAsync(await client.PostAsJsonAsync(at, new { name, knowsWhereItCameFrom = knows })))
            .GetProperty("link").GetProperty("journey").GetString()!;
        await WrittenAsync(client, started);
        // Its overview says it began at the topic, whether it knew where it came from, and links back.
        var began = (await client.GetFromJsonAsync<JsonElement>($"/api/journeys/{started}/overview")).GetProperty("setup").GetProperty("began");
        Assert.Equal(("topic", knows, "startedFrom"),
            (began.GetProperty("way").GetString(), began.GetProperty("knowsWhereItCameFrom").GetBoolean(),
            began.GetProperty("link").GetProperty("way").GetString()));
        return prompts.Last(p => p.Contains($"Concept: {name}"));
    }

    private async Task<RunningApp> StartAsync()
    {
        var app = await RunningApp.StartAsync(
            s =>
            {
                s.AddSingleton<ILoggerProvider>(logs);
                s.AddSingleton<ILanguageModel>(new Prompted(new ScriptedLanguageModel(), prompts));
            },
            "--SignIn:Mode", "Links", "--SignIn:PublicUrl", "http://127.0.0.1");
        apps.Add(app);
        string token = logs.Newest("SetupLink")!.Split('#')[1];
        (await app.Client.PostAsJsonAsync("/api/invites/accept", new { token, name = "Ada", email = "ada@example.com" })).EnsureSuccessStatusCode();
        return app;
    }

    private async Task<HttpClient> AddPersonAsync(RunningApp app, string name, string email)
    {
        var made = await JsonAsync(await app.Client.PostAsJsonAsync("/api/admin/invites", new { role = "reader" }));
        var client = new HttpClient { BaseAddress = app.Client.BaseAddress };
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        clients.Add(client);
        (await client.PostAsJsonAsync("/api/invites/accept",
            new { token = made.GetProperty("link").GetString()!.Split('#')[1], name, email })).EnsureSuccessStatusCode();
        return client;
    }

    private static async Task<(string Id, string Root)> StartAndExploreAsync(HttpClient client, string concept, string? goal)
    {
        var journey = await JsonAsync(await client.PostAsJsonAsync("/api/journeys", new { concept, sources = new[] { "wikipedia" }, goal }));
        string id = journey.GetProperty("id").GetString()!, root = journey.GetProperty("rootId").GetString()!;
        Assert.Contains("\"type\":\"done\"", await (await client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null)).Content.ReadAsStringAsync());
        return (id, root);
    }

    private static async Task<(string Id, string Name)> FirstTopicAsync(HttpClient client, string id) =>
        (await client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}")).GetProperty("concepts").EnumerateArray()
            .First(c => c.GetProperty("status").GetString() == "Unexplored") is var topic
            ? (topic.GetProperty("id").GetString()!, topic.GetProperty("name").GetString()!)
            : default;

    /// <summary>The journey once its Start has been written, as it is in the background.</summary>
    private static async Task<JsonElement> WrittenAsync(HttpClient client, string id)
    {
        for (int i = 0; i < 200; i++)
        {
            var journey = await client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}");
            string root = journey.GetProperty("rootId").GetString()!;
            if (journey.GetProperty("concepts").EnumerateArray().Single(c => c.GetProperty("id").GetString() == root) is var start
                && start.GetProperty("status").GetString() != "Unexplored" && !start.GetProperty("writing").GetBoolean())
            {
                return journey;
            }

            await Task.Delay(50);
        }

        throw new TimeoutException("The journey's Start was never written.");
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();
}

/// <summary>A model that keeps what it is asked to write from, to see what the writing was given.</summary>
internal sealed class Prompted(ILanguageModel inner, ConcurrentQueue<string> prompts, ConcurrentQueue<string>? named = null, Func<Task>? whileWriting = null) : ILanguageModel
{
    public string Name => inner.Name;

    public ILanguageModel ForRequest(Action<ModelUsage>? used = null) => new Prompted(inner.ForRequest(used), prompts, named, whileWriting);

    public async IAsyncEnumerable<string> StreamTextAsync(
        string instructions, string input, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        prompts.Enqueue(input);
        if (whileWriting is not null)
        {
            await whileWriting();
        }

        await foreach (string chunk in inner.StreamTextAsync(instructions, input, ct))
        {
            yield return chunk;
        }
    }

    public Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, CancellationToken ct)
    {
        named?.Enqueue(input);
        return inner.GetJsonAsync(instructions, input, jsonSchema, ct);
    }

    public Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, Thinking thinks, CancellationToken ct)
    {
        named?.Enqueue(input);
        return inner.GetJsonAsync(instructions, input, jsonSchema, thinks, ct);
    }
}
