using System.Net;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lapillos.Tests;

/// <summary>
/// Asking for a Diagram in a Chat or a Question, and keeping one from a Chat as an Asset of the Concept the Chat is
/// about: only the Diagram leaves the Chat, once however often it is asked for, by those who may change the journey, and
/// it says it came from a Chat through export and import.
/// </summary>
public sealed class ChatDiagramTests : IAsyncDisposable
{
    private const string Flowchart = "flowchart LR\nA[Magma rises] --> B[Gas escapes]";
    private const string Timeline = "timeline\n79 : Vesuvius\n1883 : Krakatoa";

    private readonly LogRecorder logs = new();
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

    [Fact]
    public void What_the_model_is_told_to_draw_is_what_Lapillos_draws()
    {
        var fences = MermaidFences.Find(Diagrams.DrawingRules);

        Assert.Equal(3, fences.Count);
        Assert.All(fences, f => Assert.True(JourneyWriter.Keepable(f.Text), f.Text));
    }

    [Fact]
    public async Task Only_the_chosen_Diagram_leaves_the_Chat_and_it_is_kept_once()
    {
        var app = await StartAsync();
        var (id, root) = await StartJourneyAsync(app.Client);
        await SayAsync(app.Client, id, root, "Why does it glow?");
        await SayAsync(app.Client, id, root, "Draw me a diagram of my secret plan");
        var (entry, at) = await SayAsync(app.Client, id, root, "No, a timeline");
        string sections = await app.Client.GetStringAsync($"/api/journeys/{id}/concepts/{root}/sections");
        string chat = await app.Client.GetStringAsync($"/api/journeys/{id}/concepts/{root}/chat");

        var kept = await KeepAsync(app.Client, id, root, entry, at, Timeline);

        Assert.Equal(HttpStatusCode.Created, kept.StatusCode);
        var asset = await kept.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(("Diagram", "Chat", "Timeline from Lava", Timeline, "personal"), (
            asset.GetProperty("kind").GetString(), asset.GetProperty("origin").GetString(), asset.GetProperty("title").GetString(),
            asset.GetProperty("text").GetString(), asset.GetProperty("visibility").GetString()));
        Assert.Equal(root, Assert.Single(asset.GetProperty("concepts").EnumerateArray()).GetProperty("id").GetString());
        var from = asset.GetProperty("derivation");
        Assert.Equal(("Lava", JsonValueKind.Null, "scripted", 1), (
            from.GetProperty("conceptName").GetString(), from.GetProperty("sectionId").ValueKind, from.GetProperty("model").GetString(),
            from.GetProperty("version").GetInt32()));
        Assert.DoesNotContain("secret", asset.GetRawText(), StringComparison.Ordinal);

        // Nothing joins the text, and the Chat stays as it was.
        Assert.Equal(sections, await app.Client.GetStringAsync($"/api/journeys/{id}/concepts/{root}/sections"));
        Assert.Equal(chat, await app.Client.GetStringAsync($"/api/journeys/{id}/concepts/{root}/chat"));

        var again = await KeepAsync(app.Client, id, root, entry, at, Timeline);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        string assetId = asset.GetProperty("id").GetString()!;
        Assert.Equal(assetId, (await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString());

        // Kept again after it was unlinked, it is linked with the Concept again.
        await JsonAsync(app.Client, HttpMethod.Delete, $"/api/journeys/{id}/assets/{assetId}/concepts/{root}");
        var relinked = await (await KeepAsync(app.Client, id, root, entry, at, Timeline)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(assetId, relinked.GetProperty("id").GetString());
        Assert.Single(relinked.GetProperty("concepts").EnumerateArray());

        // The same Diagram in another reply is another one.
        var (later, laterAt) = await SayAsync(app.Client, id, root, "The timeline again");
        Assert.Equal(HttpStatusCode.Created, (await KeepAsync(app.Client, id, root, later, laterAt, Timeline)).StatusCode);

        // It stays when the Chat is cleared.
        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.DeleteAsync($"/api/journeys/{id}/concepts/{root}/chat")).StatusCode);
        Assert.Equal(2, (await JsonAsync(app.Client, HttpMethod.Get, $"/api/journeys/{id}/assets?concept={root}")).GetArrayLength());
    }

    [Fact]
    public async Task What_isnt_a_Diagram_in_the_reply_is_refused()
    {
        var app = await StartAsync();
        var (id, root) = await StartJourneyAsync(app.Client);
        var (entry, at) = await SayAsync(app.Client, id, root, "Draw a diagram");
        string said = (await JsonAsync(app.Client, HttpMethod.Get, $"/api/journeys/{id}/concepts/{root}/chat"))
            .GetProperty("messages")[0].GetProperty("id").GetString()!;

        async Task Refused(HttpStatusCode status, string code, string? reply, int? where, string? text, string? title = null)
        {
            var response = await KeepAsync(app.Client, id, root, reply, where, text, title);
            Assert.Equal((status, code), (response.StatusCode, await CodeAsync(response)));
        }

        await Refused(HttpStatusCode.Conflict, "diagramStale", entry, at + 1, Flowchart);
        await Refused(HttpStatusCode.Conflict, "diagramStale", entry, at, Timeline);
        await Refused(HttpStatusCode.NotFound, "chatReplyNotFound", "m999", at, Flowchart);
        // What the reader said is no reply.
        await Refused(HttpStatusCode.NotFound, "chatReplyNotFound", said, at, Flowchart);
        await Refused(HttpStatusCode.BadRequest, "diagramRequestInvalid", "12", at, Flowchart);
        await Refused(HttpStatusCode.BadRequest, "diagramRequestInvalid", entry, null, Flowchart);
        await Refused(HttpStatusCode.BadRequest, "diagramRequestInvalid", entry, at, null);
        await Refused(HttpStatusCode.BadRequest, "assetTitleInvalid", entry, at, Flowchart, " ");

        const string unsupported = "pie\n\"Ash\" : 3";
        await using (var scope = app.Services.CreateAsyncScope())
        {
            int number = int.Parse(entry[1..], System.Globalization.CultureInfo.InvariantCulture);
            await scope.ServiceProvider.GetRequiredService<LapillosDb>().Set<ChatEntry>().Where(m => m.Id == number)
                .ExecuteUpdateAsync(u => u.SetProperty(m => m.Text, $"```mermaid\n{unsupported}\n```"));
        }

        await Refused(HttpStatusCode.BadRequest, "diagramNotSupported", entry, 0, unsupported);
        Assert.Equal(0, (await JsonAsync(app.Client, HttpMethod.Get, $"/api/journeys/{id}/assets")).GetArrayLength());
    }

    [Fact]
    public async Task Each_Person_keeps_only_from_their_own_Chat_and_only_where_they_may_change_the_journey()
    {
        var app = await StartAsync();
        var (id, root) = await StartJourneyAsync(app.Client);
        var (entry, at) = await SayAsync(app.Client, id, root, "Draw a diagram");
        var other = await AddPersonAsync(app, "Grace", "grace@example.com");

        await ShareAsync(app.Client, id, "read");
        var (theirs, theirAt) = await SayAsync(other, id, root, "Draw a diagram");
        Assert.Equal(HttpStatusCode.Forbidden, (await KeepAsync(other, id, root, theirs, theirAt, Flowchart)).StatusCode);

        await ShareAsync(app.Client, id, "edit");
        var refused = await KeepAsync(other, id, root, entry, at, Flowchart);
        Assert.Equal((HttpStatusCode.NotFound, "chatReplyNotFound"), (refused.StatusCode, await CodeAsync(refused)));
        var kept = await KeepAsync(other, id, root, theirs, theirAt, Flowchart);
        Assert.Equal(HttpStatusCode.Created, kept.StatusCode);
        Assert.Equal("Grace", (await kept.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reader").GetString());

        // The same Diagram in two People's Chats is two Assets, even from replies written at the same moment.
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            int number = int.Parse(theirs[1..], System.Globalization.CultureInfo.InvariantCulture);
            var written = await db.Set<ChatEntry>().Where(m => m.Id == number).Select(m => m.At).SingleAsync();
            await db.Set<ChatEntry>().ExecuteUpdateAsync(u => u.SetProperty(m => m.At, written));
        }

        var mine = await KeepAsync(app.Client, id, root, entry, at, Flowchart);
        Assert.Equal(HttpStatusCode.Created, mine.StatusCode);
        Assert.Equal("Ada", (await mine.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reader").GetString());
    }

    [Fact]
    public async Task A_Diagram_from_a_Chat_goes_through_export_and_import_and_can_be_made_public()
    {
        var app = await StartAsync();
        var (id, root) = await StartJourneyAsync(app.Client);
        var (entry, at) = await SayAsync(app.Client, id, root, "Draw a diagram");
        var asset = await (await KeepAsync(app.Client, id, root, entry, at, Flowchart)).Content.ReadFromJsonAsync<JsonElement>();

        byte[] file = await app.Client.GetByteArrayAsync($"/api/journeys/{id}/export");
        var journey = JourneyImport.Read(file);

        var imported = Assert.Single(journey.Assets!);
        Assert.Equal((AssetOrigin.Chat, Flowchart, "Lava"), (imported.Origin, imported.Text, imported.Derivation!.ConceptName));

        // It started personal, as anything kept does, and the owner may publish it: no Section holds it back.
        var shown = await JsonAsync(app.Client, HttpMethod.Put, $"/api/journeys/{id}/assets/{asset.GetProperty("id").GetString()}/visibility",
            new { visibility = "public" });
        Assert.Equal("public", shown.GetProperty("visibility").GetString());
    }

    [Fact]
    public async Task A_Question_can_ask_for_a_Diagram_too()
    {
        var app = await StartAsync();
        var (id, root) = await StartJourneyAsync(app.Client);

        var response = await app.Client.PostAsJsonAsync($"/api/journeys/{id}/concepts/{root}/question", new { question = "Show a diagram of it" });

        Assert.Contains("\"type\":\"done\"", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var sections = await JsonAsync(app.Client, HttpMethod.Get, $"/api/journeys/{id}/concepts/{root}/sections");
        string text = sections.EnumerateArray().Last().GetProperty("text").GetString()!;
        Assert.Equal(Flowchart, Assert.Single(MermaidFences.Find(text)).Text);
    }

    private async Task<RunningApp> StartAsync()
    {
        running = await RunningApp.StartAsync(
            s => s.AddSingleton<ILoggerProvider>(logs), "--SignIn:Mode", "Links", "--SignIn:PublicUrl", "http://127.0.0.1");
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
        var journey = await JsonAsync(client, HttpMethod.Post, "/api/journeys", new { concept = "Lava" });
        string id = journey.GetProperty("id").GetString()!, root = journey.GetProperty("rootId").GetString()!;
        Assert.Contains("\"type\":\"done\"",
            await (await client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null)).Content.ReadAsStringAsync(), StringComparison.Ordinal);
        return (id, root);
    }

    private static async Task ShareAsync(HttpClient client, string id, string sharing) =>
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync($"/api/journeys/{id}/sharing", new { sharing })).StatusCode);

    /// <summary>Says it, and gives the reply's id and where its Diagram starts, or -1 when it has none.</summary>
    private static async Task<(string Entry, int At)> SayAsync(HttpClient client, string id, string root, string message)
    {
        var response = await client.PostAsJsonAsync($"/api/journeys/{id}/concepts/{root}/chat", new { message });
        Assert.Contains("\"type\":\"done\"", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var reply = (await JsonAsync(client, HttpMethod.Get, $"/api/journeys/{id}/concepts/{root}/chat")).GetProperty("messages").EnumerateArray().Last();
        return (reply.GetProperty("id").GetString()!, reply.GetProperty("text").GetString()!.IndexOf("```mermaid", StringComparison.Ordinal));
    }

    private static Task<HttpResponseMessage> KeepAsync(
        HttpClient client, string id, string root, string? entry, int? at, string? text, string? title = null) =>
        client.PostAsJsonAsync($"/api/journeys/{id}/concepts/{root}/chat/diagram", new { entry, at, text, title });

    private static async Task<JsonElement> JsonAsync(HttpClient client, HttpMethod method, string address, object? body = null)
    {
        using var request = new HttpRequestMessage(method, address) { Content = body is null ? null : JsonContent.Create(body) };
        var response = await client.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();
}
