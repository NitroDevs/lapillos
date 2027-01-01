using System.Net;
using System.Text.Json;

namespace Lapillos.Tests;

/// <summary>
/// The public preview: what the owner reads of their public link before turning it on is what anyone then gets, and it
/// says what is left out.
/// </summary>
public sealed class PublicPreviewTests : IAsyncLifetime
{
    private const string Shared = "Newspapers were the first to print it.";
    private const string Private = "Trust in the news fell in 1998.";
    private const string Pdf = "0198a0000000700080000000000000d1";

    private RunningApp app = null!;

    public async Task InitializeAsync() => app = await RunningApp.StartAsync();

    public async Task DisposeAsync() => await app.DisposeAsync();

    [Fact]
    public async Task It_says_what_the_public_link_shows_before_there_is_one()
    {
        string id = await ImportAsync();

        var preview = await PreviewAsync(id);

        Assert.Equal(("Trust in the news", "Why it fell"), (Str(preview, "name"), Str(preview, "goal")));
        Assert.Equal((3, 1, 1), (Int(preview, "topics"), Int(preview, "events"), Int(preview, "eras")));
        Assert.Equal(
        [
            // Both of its quotes are kept back, as today every quote from Zotero is.
            new("zotero", "A survey of readers", "Smith et al., 2024", true, 2, 2, 1, 0, false),
            // Cited by two topics, in the same words.
            new("wikipedia", "Newspaper", null, false, 1, 0, 2, Shared.Length, false),
            new("pages", "On trust", "example.org", false, 1, 0, 1, 7, false),
            new("zotero", "No one's paper", "2020", true, 1, 1, 1, 0, true),
        ], Works(preview));
        Assert.Equal([("Claude Code", 1)], preview.GetProperty("agents").EnumerateArray().Select(a => (Str(a, "name"), Int(a, "sections"))));
        var file = Assert.Single(preview.GetProperty("files").EnumerateArray());
        Assert.Equal(("Front page", "Image"), (Str(file, "title"), Str(file, "kind")));
        Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync(Str(file, "url"))).StatusCode);
        // Asking turns nothing on.
        Assert.Equal(JsonValueKind.Null, (await GetAsync($"/api/journeys/{id}")).GetProperty("publicLink").ValueKind);
    }

    [Fact]
    public async Task It_says_what_is_left_out_of_the_topics_shown()
    {
        var hidden = (await PreviewAsync(await ImportAsync())).GetProperty("hidden");

        var section = Assert.Single(hidden.GetProperty("sections").EnumerateArray());
        Assert.Equal(("Trust in the news", true, 1, null), (Str(section.GetProperty("concept"), "name"),
            section.GetProperty("fromDocuments").GetBoolean(), Int(section, "quotes"), Str(section, "agent")));
        // The image that only an unexplored topic has is no more hidden than the topic is.
        Assert.Equal(["The survey"], hidden.GetProperty("files").EnumerateArray().Select(f => Str(f, "title")));
        Assert.Equal([("Marked personal", false), ("Only Zotero says so", false), ("Said nowhere now", true)],
            hidden.GetProperty("events").EnumerateArray().Select(e => (Str(e, "name"), e.GetProperty("uncited").GetBoolean())).Order());
        Assert.Equal(1, Int(hidden, "hopChecks"));
        Assert.Equal(["Printing"], hidden.GetProperty("startedFrom").EnumerateArray().Select(c => Str(c, "name")));
    }

    [Fact]
    public async Task What_it_counts_is_what_anyone_with_the_link_gets()
    {
        string id = await ImportAsync();
        await MatchesAsync(id);

        // And still is when everything that can be made public has been.
        var before = await PreviewAsync(id);
        foreach (var section in before.GetProperty("hidden").GetProperty("sections").EnumerateArray())
        {
            await PutAsync($"/api/journeys/{id}/sections/{Int(section, "id")}/visibility", new { visibility = "public" });
        }

        foreach (var file in before.GetProperty("hidden").GetProperty("files").EnumerateArray())
        {
            await PutAsync($"/api/journeys/{id}/assets/{Str(file, "id")}/visibility", new { visibility = "public" });
        }

        var after = await MatchesAsync(id);
        Assert.Empty(after.GetProperty("hidden").GetProperty("sections").EnumerateArray());
        Assert.Empty(after.GetProperty("hidden").GetProperty("files").EnumerateArray());
        Assert.Equal(2, after.GetProperty("files").GetArrayLength());
        // The answer shows now, and what it cites from the PDF still without its words.
        Assert.Contains(new("documents", "The survey", null, true, 1, 1, 1, 0, false), Works(after));
    }

    [Fact]
    public async Task A_journey_nobody_has_explored_shows_its_start_alone()
    {
        string id = Str(await PostAsync("/api/journeys", new { concept = "Lava" }), "id")!;

        var preview = await PreviewAsync(id);

        Assert.Equal((1, 0, 0), (Int(preview, "topics"), preview.GetProperty("works").GetArrayLength(), preview.GetProperty("files").GetArrayLength()));
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync($"/api/journeys/{Guid.NewGuid()}/public/preview")).StatusCode);
    }

    private sealed record Work(
        string? SourceId, string? Title, string? Byline, bool Personal, int Quotes, int KeptBack, int Topics, int Characters, bool Unattributed);

    private static List<Work> Works(JsonElement preview) => [.. preview.GetProperty("works").EnumerateArray().Select(w => new Work(
        Str(w, "sourceId"), Str(w, "title"), Str(w, "byline"), w.GetProperty("personal").GetBoolean(), Int(w, "quotes"), Int(w, "keptBack"),
        Int(w, "topics"), Int(w, "characters"), w.GetProperty("unattributed").GetBoolean()))];

    /// <summary>Turns the link on, and checks the preview against each of the public routes.</summary>
    private async Task<JsonElement> MatchesAsync(string id)
    {
        var preview = await PreviewAsync(id);
        string open = "/api/public/" + Str(await PutAsync($"/api/journeys/{id}/public"), "link")!.Split('/')[^1];
        var concepts = (await GetAsync(open)).GetProperty("concepts").EnumerateArray().ToList();
        var timeline = await GetAsync($"{open}/timeline");
        var files = (await GetAsync($"{open}/assets")).EnumerateArray().ToList();
        List<JsonElement> sections = [];
        foreach (var concept in concepts)
        {
            sections.AddRange((await GetAsync($"{open}/concepts/{Str(concept, "id")}/sections")).EnumerateArray());
        }

        Assert.Equal(concepts.Count, Int(preview, "topics"));
        Assert.Equal((timeline.GetProperty("events").GetArrayLength(), timeline.GetProperty("eras").GetArrayLength()),
            (Int(preview, "events"), Int(preview, "eras")));
        Assert.Equal(files.Select(f => (Str(f, "id"), Str(f, "title"))),
            preview.GetProperty("files").EnumerateArray().Select(f => (Str(f, "id"), Str(f, "title"))));
        Assert.Equal(sections.Count(s => s.GetProperty("agent").ValueKind != JsonValueKind.Null),
            preview.GetProperty("agents").EnumerateArray().Sum(a => Int(a, "sections")));
        var passages = sections.SelectMany(s => s.GetProperty("passages").EnumerateArray()).ToList();
        Assert.Equal(passages.Where(p => !p.GetProperty("textKeptBack").GetBoolean()).Select(p => Str(p, "text")).Distinct().Sum(t => t!.Length),
            Works(preview).Sum(w => w.Characters));
        Assert.Equal(passages.Count(p => p.GetProperty("textKeptBack").GetBoolean()), Works(preview).Sum(w => w.KeptBack));
        // Nothing that is left out is there after all.
        string all = string.Concat(sections.Select(s => s.GetRawText())) + timeline.GetRawText();
        Assert.DoesNotContain(Private, all);
        Assert.All(preview.GetProperty("hidden").GetProperty("events").EnumerateArray(), e => Assert.DoesNotContain(Str(e, "name")!, all));
        return preview;
    }

    /// <summary>
    /// A journey with something of each kind that a public link shows and leaves out. Its topics: the start, a Bridge to
    /// Printing with one Hop, Newspapers, and Radio, which nobody has explored.
    /// </summary>
    private async Task<string> ImportAsync()
    {
        var at = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        const string Loose = "t0198a0000000700080000000000000a1", Bridge = "b0198a0000000700080000000000000b1";
        object Passage(int number, string source, string title, string text, string? itemKey = null, string? byline = null, string visibility = "public") =>
            new { number, source, title, heading = (string?)null, text, retrievedAt = at, itemKey, byline, visibility };
        object Section(int position, string text, object[] passages, string visibility = "public", object? agent = null, object[]? sources = null) =>
            new
            {
                position,
                text,
                model = "scripted",
                writtenAt = at,
                wikipedia = "Off",
                zotero = "Off",
                topicId = (string?)null,
                asset = (object?)null,
                highlights = Array.Empty<object>(),
                passages,
                visibility,
                agent,
                sources,
            };
        object Concept(string conceptId, string name, string? parentId, object[] sections, object[]? events = null, object? anchor = null,
            string? bridgeId = null, string? hopLabel = null, string? looseTopicId = null, object? hopEvidence = null) => new
            {
                id = conceptId,
                name,
                why = "",
                parentId,
                origin = parentId is null ? "Start" : bridgeId is null ? "Suggested" : "Loose",
                side = 1,
                tone = 0,
                status = sections.Length > 0 ? "Reading" : "Unexplored",
                summary = "",
                suggestedAt = at,
                exploredAt = sections.Length > 0 ? at : (DateTime?)null,
                openedAt = (DateTime?)null,
                sections,
                events,
                anchor,
                bridgeId,
                hopLabel,
                looseTopicId,
                hopEvidence,
            };
        object Event(string name, string? quote = null, string visibility = "public") => new { name, date = "1998", writtenAt = at, quote, visibility };
        object Asset(string assetId, string kind, string title, string mediaType, byte[] data, string visibility, params string[] conceptIds) => new
        {
            id = assetId,
            kind,
            origin = "Upload",
            title,
            mediaType,
            width = kind == "Image" ? 1 : 0,
            height = kind == "Image" ? 1 : 0,
            addedAt = at,
            conceptIds,
            data = Convert.ToBase64String(data),
            visibility,
        };

        var made = await PostAsync("/api/journeys/import", new
        {
            format = JourneyExport.FormatName,
            version = JourneyExport.CurrentVersion,
            exportedAt = at,
            journey = new { id = Guid.NewGuid(), name = "Trust in the news", startedAt = at, updatedAt = at, subject = (string?)null, lastReadConceptId = (string?)null, useWikipedia = true, useZotero = false, goal = "Why it fell" },
            concepts = new[]
            {
                Concept("c1", "Trust in the news", null,
                [
                    Section(0, "It fell.[1][2][3]",
                    [
                        Passage(1, "zotero", "A survey of readers", Private, "SMITH024", "Smith et al., 2024"),
                        Passage(2, "zotero", "A survey of readers", "Readers said so.", "SMITH024", "Smith et al., 2024"),
                        Passage(3, "wikipedia", "Newspaper", Shared),
                    ]),
                    Section(1, "Others agree.[1][2]",
                        [Passage(1, "zotero", "No one's paper", "It fell.", "NOBODY20", "2020"), Passage(2, "pages", "On trust", "It did.", "https://example.org/trust", "example.org")],
                        agent: new { name = "Claude Code", readerId = (Guid?)null, reader = (string?)null }),
                    Section(2, "The survey asked 400.[1]", [Passage(1, "documents", "The survey", "We asked 400 readers.", Pdf, visibility: "personal")],
                        "personal", sources: [new { sourceId = "documents", use = "Cited" }]),
                ],
                [
                    Event("In print", Shared), Event("Only Zotero says so", Private), Event("Marked personal", visibility: "personal"),
                    Event("Said nowhere now", "Words of a text that was written again."),
                ]),
                Concept("c2", "Newspapers", "c1", [Section(0, "They print.[1]", [Passage(1, "wikipedia", "Newspaper", Shared)])]),
                Concept("c3", "Radio", "c1", []),
                Concept("c4", "Printing", "c1", [Section(0, "It spread.", [])], anchor: new { sourceId = "plex", itemKey = "item/12" },
                    bridgeId: Bridge, hopLabel: "began with", looseTopicId: Loose,
                    hopEvidence: new { sourceId = "zotero", title = "A survey of readers", quote = "Readers said so.", personal = true }),
            },
            crossLinks = Array.Empty<object>(),
            visits = Array.Empty<object>(),
            looseTopics = new[] { new { id = Loose, name = "Printing", why = (string?)null, reader = (string?)null, createdAt = at } },
            bridges = new[] { new { id = Bridge, fromId = "c1", reach = "Close", reader = (string?)null, createdAt = at } },
            assets = new[]
            {
                Asset("a0198a0000000700080000000000000c1", "Image", "Front page", "image/png", Images.Png, "public", "c1", "c3"),
                Asset("a" + Pdf, "Document", "The survey", "application/pdf", Pdfs.Plain(), "personal", "c1"),
                Asset("a0198a0000000700080000000000000c3", "Image", "A radio", "image/gif", Images.Gif, "personal", "c3"),
            },
            eras = new[] { new { name = "The fall", date = "1990/2010", writtenAt = at } },
        });
        return Str(made, "id")!;
    }

    private Task<JsonElement> PreviewAsync(string id) => GetAsync($"/api/journeys/{id}/public/preview");

    private Task<JsonElement> GetAsync(string address) => SendAsync(HttpMethod.Get, address);

    private Task<JsonElement> PostAsync(string address, object body) => SendAsync(HttpMethod.Post, address, body);

    private Task<JsonElement> PutAsync(string address, object? body = null) => SendAsync(HttpMethod.Put, address, body);

    private async Task<JsonElement> SendAsync(HttpMethod method, string address, object? body = null)
    {
        using var request = new HttpRequestMessage(method, address) { Content = body is null ? null : JsonContent.Create(body) };
        var response = await app.Client.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static string? Str(JsonElement of, string name) => of.GetProperty(name).GetString();

    private static int Int(JsonElement of, string name) => of.GetProperty(name).GetInt32();
}
