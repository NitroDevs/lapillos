using System.Globalization;
using System.Net;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Lapillos.Tests;

/// <summary>
/// The Chat about a whole journey: what its replies lead to on the map, what the model is given, and what is kept. What it
/// shares with a Concept's Chat is in <see cref="ChatTests"/>, and who may read it in <see cref="JourneySharingTests"/>.
/// </summary>
public sealed class JourneyChatTests : IAsyncDisposable
{
    private static readonly DateTime Now = new(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc);

    private RunningApp? app;

    public async ValueTask DisposeAsync()
    {
        if (app is not null)
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_reply_links_the_topics_it_names_and_is_kept_and_costed_at_no_Concept()
    {
        var (client, id, root) = await StartAsync();
        string chat = $"/api/journeys/{id}/chat";
        Assert.Equal(0, (await GetAsync(client, chat)).GetProperty("messages").GetArrayLength());

        var reply = await SayAsync(client, chat, "How does it hang together?");

        Assert.Equal("The scripted model chats about the whole journey, from Lava on, whatever was said.", reply.GetProperty("text").GetString());
        var topic = Assert.Single(reply.GetProperty("topics").EnumerateArray());
        Assert.Equal(("Lava", root), (topic.GetProperty("words").GetString(), topic.GetProperty("id").GetString()));
        Assert.Equal(JsonValueKind.Null, reply.GetProperty("suggested").ValueKind);
        Assert.Equal(0, reply.GetProperty("leftOut").GetInt32());
        Assert.Equal(reply.GetRawText(), (await GetAsync(client, chat)).GetProperty("messages")[1].GetRawText());
        // The Start's own Chat is another.
        Assert.Equal(0, (await GetAsync(client, $"/api/journeys/{id}/concepts/{root}/chat")).GetProperty("messages").GetArrayLength());

        await using var scope = app!.Services.CreateAsyncScope();
        var call = await scope.ServiceProvider.GetRequiredService<LapillosDb>().ModelCalls.SingleAsync(c => c.Kind == RequestKind.Chat);
        Assert.Equal((id, null), (call.JourneyId.ToString(), call.ConceptId));
    }

    [Fact]
    public async Task A_suggested_topic_joins_the_map_with_a_click_and_one_already_there_is_only_led_to()
    {
        var (client, id, root) = await StartAsync();
        string chat = $"/api/journeys/{id}/chat";

        var reply = await SayAsync(client, chat, "What would you suggest?");

        Assert.DoesNotContain("suggest>", reply.GetProperty("text").GetString());
        var suggested = reply.GetProperty("suggested").EnumerateArray().ToList();
        Assert.Equal([ScriptedLanguageModel.Topics[0], "Magma chamber"], suggested.Select(s => s.GetProperty("name").GetString()));
        Assert.All(suggested, s => Assert.Equal(root, s.GetProperty("under").GetProperty("id").GetString()));
        Assert.NotNull(suggested[0].GetProperty("onMap").GetString());
        Assert.Equal(JsonValueKind.Null, suggested[1].GetProperty("onMap").ValueKind);

        int before = await ConceptsAsync(client, id);
        string entry = reply.GetProperty("id").GetString()!;
        var added = await PostAsync(client, $"{chat}/suggestion", new { entry, name = "Magma chamber" });
        Assert.True(added.GetProperty("isNew").GetBoolean());
        var made = added.GetProperty("topic");
        Assert.Equal(("Magma chamber", root, "Unexplored", "Chat", "Where it all begins"), (made.GetProperty("name").GetString(),
            made.GetProperty("parentId").GetString(), made.GetProperty("status").GetString(), made.GetProperty("origin").GetString(),
            made.GetProperty("why").GetString()));
        Assert.Equal(before + 1, await ConceptsAsync(client, id));

        // The Chat knows it is there now, and adding it again adds nothing.
        Assert.Equal(made.GetProperty("id").GetString(),
            (await GetAsync(client, chat)).GetProperty("messages")[1].GetProperty("suggested")[1].GetProperty("onMap").GetString());
        var again = await PostAsync(client, $"{chat}/suggestion", new { entry, name = "Magma chamber" });
        Assert.False(again.GetProperty("isNew").GetBoolean());
        Assert.Equal(before + 1, await ConceptsAsync(client, id));

        // Only what the reply suggested can be added so.
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync($"{chat}/suggestion", new { entry, name = "Anything" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"{chat}/suggestion", new { entry = "12", name = "Magma chamber" })).StatusCode);
    }

    [Fact]
    public async Task Words_in_a_reply_become_a_topic_or_lead_to_one_waiting_without_a_new_Cross_link()
    {
        var (client, id, root) = await StartAsync();
        string chat = $"/api/journeys/{id}/chat";
        string entry = (await SayAsync(client, chat, "Go on")).GetProperty("id").GetString()!;

        var waiting = await PostAsync(client, $"{chat}/topic", new { words = ScriptedLanguageModel.Topics[0], entry });
        Assert.False(waiting.GetProperty("isNew").GetBoolean());
        var made = await PostAsync(client, $"{chat}/topic", new { words = "Pele's hair", entry });
        Assert.True(made.GetProperty("isNew").GetBoolean());
        Assert.Equal(root, made.GetProperty("under").GetProperty("id").GetString());

        Assert.Equal(0, (await GetAsync(client, $"/api/journeys/{id}")).GetProperty("crossLinks").GetArrayLength());
        await using var scope = app!.Services.CreateAsyncScope();
        // Naming the new one cost a call, at no Concept.
        Assert.Null((await scope.ServiceProvider.GetRequiredService<LapillosDb>().ModelCalls.SingleAsync(c => c.Kind == RequestKind.ChatTopic)).ConceptId);
    }

    [Fact]
    public async Task Words_in_a_reply_start_a_journey_linked_from_the_Start()
    {
        var (client, id, root) = await StartAsync();
        string chat = $"/api/journeys/{id}/chat";
        string entry = (await SayAsync(client, chat, "Go on")).GetProperty("id").GetString()!;

        var started = await PostAsync(client, $"{chat}/journey", new { words = "Pillow lava", entry });

        Assert.True(started.GetProperty("started").GetBoolean());
        Assert.Equal(root, started.GetProperty("link").GetProperty("concept").GetString());
    }

    [Fact]
    public async Task A_Loose_topic_keeps_the_reply_it_came_from_until_the_Chat_is_cleared()
    {
        var (client, id, _) = await StartAsync();
        string chat = $"/api/journeys/{id}/chat";
        string entry = (await SayAsync(client, chat, "Go on")).GetProperty("id").GetString()!;
        string said = (await GetAsync(client, chat)).GetProperty("messages")[0].GetProperty("id").GetString()!;

        await PostAsync(client, $"/api/journeys/{id}/loose-topics", new { name = "Magma chamber", entry });
        // What the reader said themselves isn't a reply.
        await PostAsync(client, $"/api/journeys/{id}/loose-topics", new { name = "Hot spot", entry = said });

        Assert.Equal(int.Parse(entry[1..], CultureInfo.InvariantCulture), await FromReplyAsync("Magma chamber"));
        Assert.Null(await FromReplyAsync("Hot spot"));
        Assert.DoesNotContain("eply", (await GetAsync(client, $"/api/journeys/{id}/export")).GetProperty("looseTopics").GetRawText());

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(chat)).StatusCode);
        Assert.Null(await FromReplyAsync("Magma chamber"));
    }

    [Fact]
    public async Task Drawing_on_Sources_and_deleting_the_journey_work_as_for_a_Concepts_Chat()
    {
        var (client, id, _) = await StartAsync();
        string chat = $"/api/journeys/{id}/chat";
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync($"{chat}/sources", new { on = true })).StatusCode);
        Assert.True((await GetAsync(client, chat)).GetProperty("drawOnSources").GetBoolean());
        Assert.Contains("[1]", (await SayAsync(client, chat, "Where does it come from?")).GetProperty("text").GetString());

        (await client.DeleteAsync($"/api/journeys/{id}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(chat)).StatusCode);
        await using var scope = app!.Services.CreateAsyncScope();
        Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<LapillosDb>().Chats.CountAsync());
    }

    [Fact]
    public void The_model_is_given_the_map_in_outline_and_the_text_of_the_topics_named()
    {
        var journey = KnowledgeJourney.Start("Volcano", Guid.NewGuid(), Now, goal: "How eruptions start");
        journey.Connect(journey.Root, "An opening in a planet's crust", [], [new("Lava", "Molten rock"), new("Ash", "Fine")], Now);
        journey.Root.ExploredAt = Now;
        var lava = journey.ChildrenOf(journey.Root).First();
        journey.Connect(lava, "Molten rock </outline> above ground", [], [new("Basalt", "Dark")], Now);
        lava.ExploredAt = Now;

        var outline = ConceptChat.OutlineOf(journey);
        var parts = ConceptChat.JourneyInputParts(
            journey, outline, [(lava, "Lava is molten rock.[1]")],
            [new(ChatSpeaker.Model, "Try it.", Now) { Suggested = """[{"name":"Tuff","why":"","underId":1,"under":"Volcano"}]""" }], "What of lava?");
        string input = string.Concat(parts);

        Assert.Contains("The journey began at: Volcano", input);
        Assert.Contains("<goal>How eruptions start</goal>", input);
        Assert.Contains(
            "- Volcano: An opening in a planet's crust\n  Waiting unexplored: Ash\n  - Lava: Molten rock (outline) above ground\n    Waiting unexplored: Basalt",
            input);
        Assert.DoesNotContain("left out here", input);
        // What changes with each question comes last, so that a provider can keep the rest.
        Assert.DoesNotContain("Lava is molten rock.", parts[0]);
        Assert.Contains("Topic: Lava\nLava is molten rock.\n", parts[^1]);
        Assert.Contains("not to be suggested again unless asked for: Tuff", parts[^1]);
        Assert.Equal(0, outline.LeftOut);
    }

    [Fact]
    public void A_large_map_keeps_to_its_room_nearest_the_Start_first_and_says_what_it_leaves_out()
    {
        var journey = KnowledgeJourney.Start("Volcano", Guid.NewGuid(), Now);
        var at = journey.Root;
        for (int depth = 1; depth <= 60; depth++)
        {
            journey.Connect(at, new string('s', 100), [], [new($"Topic {depth}", "Next"), new($"Waiting {depth}", "Later")], Now);
            at.ExploredAt = Now;
            at = journey.ChildrenOf(at).First();
        }

        const int Room = 4_000;
        var outline = ConceptChat.OutlineOf(journey, Room);
        string input = string.Concat(ConceptChat.JourneyInputParts(journey, outline, [], [], "What have I missed?"));

        Assert.InRange(outline.Text.Length + outline.Links.Length, Room / 2, Room);
        Assert.Contains("- Topic 1:", outline.Text);
        Assert.DoesNotContain("Topic 59", outline.Text);
        Assert.Equal(journey.Concepts.Count - outline.Shown.Count, outline.LeftOut);
        Assert.Contains($"{outline.LeftOut} more of its topics are left out here", input);
    }

    [Fact]
    public void Cross_links_with_no_room_are_said_to_be_left_out()
    {
        var journey = KnowledgeJourney.Start("Volcano", Guid.NewGuid(), Now);
        journey.Connect(journey.Root, "", [], [.. Enumerable.Range(1, 12).Select(i => new RelatedTopic($"Topic {i}", ""))], Now);
        journey.Concepts.ForEach(c => c.ExploredAt = Now);
        var topics = journey.ChildrenOf(journey.Root).ToList();
        foreach (var (from, to) in topics.Zip(topics.Skip(1)))
        {
            journey.LinkByAgent(from, new string('l', 60), to, Now);
        }

        var outline = ConceptChat.OutlineOf(journey, 500);

        Assert.Equal(0, outline.LeftOut);
        Assert.NotEmpty(outline.Links);
        Assert.NotEmpty(outline.Unlinked);
        Assert.Contains("Some of the ways topics relate are left out",
            string.Concat(ConceptChat.JourneyInputParts(journey, outline, [], [], "Hi")));
    }

    [Fact]
    public async Task A_journey_whose_Start_is_unexplored_can_be_chatted_about_once_another_topic_is_explored()
    {
        var (client, id, root) = await StartAsync();
        string chat = $"/api/journeys/{id}/chat";
        async Task ExploreAsync(bool start, bool others)
        {
            await using var scope = app!.Services.CreateAsyncScope();
            var concepts = scope.ServiceProvider.GetRequiredService<LapillosDb>().Set<Concept>();
            await concepts.Where(c => c.Parent == null).ExecuteUpdateAsync(set => set.SetProperty(c => c.ExploredAt, start ? Now : null));
            await concepts.Where(c => c.Parent != null).ExecuteUpdateAsync(set => set.SetProperty(c => c.ExploredAt, others ? Now : null));
        }

        await ExploreAsync(start: false, others: false);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(chat, new { message = "Hi" })).StatusCode);
        await ExploreAsync(start: false, others: true);
        Assert.NotEmpty((await SayAsync(client, chat, "Hi")).GetProperty("text").GetString()!);
        Assert.False((await GetAsync(client, chat)).GetProperty("replying").GetBoolean());

        // What a reply gives can be kept too, under an explored topic.
        string entry = (await SayAsync(client, chat, "What would you suggest?")).GetProperty("id").GetString()!;
        var suggested = await PostAsync(client, $"{chat}/suggestion", new { entry, name = "Magma chamber" });
        var topic = await PostAsync(client, $"{chat}/topic", new { words = "Pele's hair", entry });
        Assert.All([suggested, topic], made => Assert.NotEqual(root, made.GetProperty("under").GetProperty("id").GetString()));
        var started = await PostAsync(client, $"{chat}/journey", new { words = "Pillow lava", entry });
        Assert.Equal(root, started.GetProperty("link").GetProperty("concept").GetString());
    }

    [Fact]
    public void A_Cross_link_to_a_topic_that_waits_is_in_the_outline()
    {
        var journey = KnowledgeJourney.Start("Lava", Guid.NewGuid(), Now);
        journey.Connect(journey.Root, "", [], [new("Basalt", ""), new("Tuff", "")], Now);
        var topics = journey.ChildrenOf(journey.Root).ToList();
        (journey.Root.ExploredAt, topics[0].ExploredAt) = (Now, Now);
        journey.LinkByAgent(topics[1], "is lighter than", topics[0], Now);

        Assert.Equal("Tuff — is lighter than — Basalt", ConceptChat.OutlineOf(journey).Links);
        // With room for the topics alone, it is said to be left out.
        Assert.Single(ConceptChat.OutlineOf(journey, 60).Unlinked);
    }

    [Fact]
    public void C_sharp_and_C_plus_plus_are_topics_of_their_own()
    {
        var journey = KnowledgeJourney.Start("C", Guid.NewGuid(), Now);
        journey.Root.ExploredAt = Now;
        Assert.Empty(new TopicNames(journey).In("Is C++ faster than C#?"));
        Assert.Single(new TopicNames(journey).In("Is C fast?"));

        journey.Connect(journey.Root, "", [], [new("C++", "")], Now);
        Assert.Null(journey.FindAnyOnMap("C#"));
        Assert.Equal("C++", journey.FindAnyOnMap("c++")?.Name);
        Assert.Equal("C++", Assert.Single(new TopicNames(journey).In("Is C++ faster than C#?")).Words);
    }

    [Fact]
    public async Task Personal_text_of_a_topic_named_is_left_out()
    {
        var (client, id, root) = await StartAsync();
        await using (var scope = app!.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<LapillosDb>().Set<Section>()
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.Visibility, Visibility.Personal));
        }

        async Task<long> SentAsync(string message)
        {
            await SayAsync(client, $"/api/journeys/{id}/chat", message);
            await using var scope = app.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<LapillosDb>().ModelCalls
                .Where(c => c.Kind == RequestKind.Chat).OrderByDescending(c => c.Id).Select(c => c.InputTokens).FirstAsync();
        }

        long hidden = await SentAsync("Tell me of Lava");
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/journeys/{id}/chat")).StatusCode);
        await using (var scope = app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<LapillosDb>().Set<Section>()
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.Visibility, Visibility.Public));
        }

        Assert.True(await SentAsync("Tell me of Lava") > hidden + 30);
        Assert.NotEmpty(root);
    }

    [Theory]
    [InlineData("It began with the big bang, as Hoyle's Big Bang.", "big bang")]
    [InlineData("Basaltic rock isn't basalt, but Basalt is.", "basalt")]
    [InlineData("So it goes on.", "")]
    [InlineData("IT is work.", "IT")]
    [InlineData("The Giant’s Causeway cooled.", "Giant’s Causeway")]
    [InlineData("In `basalt` code\n```mermaid\nA[Basalt]\n```", "")]
    [InlineData("In ``a ` basalt`` code, and basalt", "basalt")]
    [InlineData("~~~\nBasalt\n```\nIT\n~~~\nThe Big Bang", "Big Bang")]
    [InlineData("A stray ` and basalt", "basalt")]
    [InlineData("Molten rock cools.", "Molten rock")]
    [InlineData("The Lava tube is longer than Lava.", "Lava tube, Lava")]
    public void Names_of_topics_are_found_as_whole_words_the_longest_first(string text, string found)
    {
        var journey = KnowledgeJourney.Start("Lava", Guid.NewGuid(), Now);
        journey.Connect(journey.Root, "", [],
            [.. new[] { "Big Bang", "Basalt", "IT", "Giant's Causeway", "Lava tube" }.Select(n => new RelatedTopic(n, ""))], Now);
        journey.Root.ExploredAt = Now;
        journey.Root.OtherNames.Add("Molten rock");

        Assert.Equal(found, string.Join(", ", new TopicNames(journey).In(text).Select(n => n.Words)));
    }

    [Theory]
    [InlineData("Read on.\n\n<suggest>\na | b | c\n</suggest>", "Read on.\n\n", "\na | b | c\n")]
    [InlineData("Where 1 < 2, and <sugar> too <", "Where 1 < 2, and <sugar> too <", "")]
    [InlineData("Cut short <SUGGEST>a | b | c", "Cut short ", "a | b | c")]
    [InlineData("Write `<suggest>` so.\n<suggest>a", "Write `<suggest>` so.\n", "a")]
    [InlineData("Write ``a ` <suggest>`` so. <suggest>a", "Write ``a ` <suggest>`` so. ", "a")]
    [InlineData("~~~\n```\n<suggest>\n~~~\n<suggest>a", "~~~\n```\n<suggest>\n~~~\n", "a")]
    [InlineData("```html\n<suggest>\n```\nThen <suggest>a", "```html\n<suggest>\n```\nThen ", "a")]
    public void What_a_reply_suggests_is_taken_out_however_it_is_cut(string written, string passed, string taken)
    {
        foreach (int size in new[] { 1, 2, 5, 100 })
        {
            var filter = new SuggestionFilter();
            string text = string.Concat(written.Chunk(size).Select(c => filter.Add(new string(c)))) + filter.Finish();
            Assert.Equal((passed, taken), (text, filter.Taken));
        }
    }

    [Fact]
    public void Lines_the_map_cant_take_arent_suggested_and_one_with_no_place_goes_under_the_Start()
    {
        var journey = KnowledgeJourney.Start("Lava", Guid.NewGuid(), Now);
        journey.Root.ExploredAt = Now;

        var suggested = ConceptChat.SuggestionsIn(
            """
            - Tuff | Ash made stone | Nowhere
            Only a name
            https://example.com/x | An address | Lava
            tuff | Twice | Lava
            Obsidian | Glass | lava
            Pumice | Floats | Lava
            Scoria | One too many | Lava
            """, journey);

        Assert.Equal(["Tuff", "Obsidian", "Pumice"], suggested.Select(s => s.Name));
        Assert.All(suggested, s => Assert.Equal("Lava", s.Under));
    }

    private async Task<(HttpClient Client, string Id, string Root)> StartAsync()
    {
        app = await RunningApp.StartAsync();
        var journey = await PostAsync(app.Client, "/api/journeys", new { concept = "Lava", sources = new[] { "wikipedia" } });
        string id = journey.GetProperty("id").GetString()!, root = journey.GetProperty("rootId").GetString()!;
        Assert.Contains("\"type\":\"done\"", await (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null)).Content.ReadAsStringAsync());
        return (app.Client, id, root);
    }

    private static Task<JsonElement> GetAsync(HttpClient client, string path) => client.GetFromJsonAsync<JsonElement>(path);

    private static async Task<int> ConceptsAsync(HttpClient client, string id) =>
        (await GetAsync(client, $"/api/journeys/{id}")).GetProperty("concepts").GetArrayLength();

    private static async Task<JsonElement> PostAsync(HttpClient client, string path, object body)
    {
        var response = await client.PostAsJsonAsync(path, body);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<int?> FromReplyAsync(string name)
    {
        await using var scope = app!.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<LapillosDb>().Set<LooseTopic>().Where(l => l.Name == name).Select(l => l.FromReplyId).SingleAsync();
    }

    private static async Task<JsonElement> SayAsync(HttpClient client, string chat, string message)
    {
        var response = await client.PostAsJsonAsync(chat, new { message });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadAsStringAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonDocument.Parse(line).RootElement)
            .Single(e => e.GetProperty("type").GetString() == "replied").GetProperty("reply");
    }
}
