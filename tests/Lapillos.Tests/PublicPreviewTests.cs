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
    private const string Checked = "Type could be moved, and used again.";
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
        Assert.Equal((5, 1, 1), (Int(preview, "topics"), Int(preview, "events"), Int(preview, "eras")));
        Assert.Equal(
        [
            // The journey came without these words, so that nothing says whether two are the same.
            new("zotero", "A lost paper", "Jones, 2021", true, true, 3, 3, 1, 0, false),
            // Both of its quotes are kept back, as today every quote from Zotero is.
            new("zotero", "A survey of readers", "Smith et al., 2024", true, true, 2, 2, 1, 0, false),
            // Cited by two topics, in the same words.
            new("wikipedia", "Newspaper", null, true, false, 1, 0, 2, Shared.Length, false),
            // Quoted only where the map shows what a Hop rests on.
            new("wikipedia", "Movable type", null, true, false, 1, 0, 1, Checked.Length, false),
            // A public repository's, and not the folder of the owner's own that has a file called the same.
            new("git", "README.md", null, true, false, 1, 0, 1, 12, false),
            new("pages", "On trust", "example.org", true, false, 1, 0, 1, 7, false),
            new("zotero", "No one's paper", "Proceedings of the 2024 Trust Conference", true, true, 1, 1, 1, 0, true),
            new("git", "README.md", "my-notes", true, true, 1, 1, 1, 0, false),
        ], Works(preview));
        Assert.Equal([("Claude Code", 1, 0), ("Dating agent", 0, 1)],
            preview.GetProperty("agents").EnumerateArray().Select(a => (Str(a, "name"), Int(a, "sections"), Int(a, "dates"))));
        // The one that two topics show is there once.
        Assert.Equal([("Presses", "Image"), ("A press at work", "Audio")],
            preview.GetProperty("pictures").EnumerateArray().Select(p => (Str(p, "article"), Str(p, "kind"))));
        var files = preview.GetProperty("files").EnumerateArray().ToList();
        // A Diagram isn't named for the topic it was found in, as the link doesn't show that one.
        Assert.Equal([("Front page", "Image"), ("Timeline", "Diagram")], files.Select(f => (Str(f, "title"), Str(f, "kind"))).Order());
        var file = files.Find(f => Str(f, "title") == "Front page");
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
        // The one of a Hop to Printing is personal, and the one that closes a Bridge never shows.
        Assert.Equal(2, Int(hidden, "hopChecks"));
        Assert.Equal(["Printing"], hidden.GetProperty("startedFrom").EnumerateArray().Select(c => Str(c, "name")));
    }

    [Theory]
    [InlineData("personal")]
    [InlineData("public")]
    public async Task A_PDF_that_is_cited_but_linked_with_no_topic_is_said_to_be_left_out(string visibility)
    {
        // Cited by a personal part alone, and then by one that shows.
        string id = await ImportAsync(pdfLinked: false, pdfVisibility: visibility);
        foreach (var hidden in new[] { (await MatchesAsync(id)).GetProperty("hidden"), await ShowAnswerAsync() })
        {
            var pdf = Assert.Single(hidden.GetProperty("files").EnumerateArray());
            Assert.Equal(("The survey", "Document", 0), (Str(pdf, "title"), Str(pdf, "kind"), pdf.GetProperty("concepts").GetArrayLength()));
        }

        async Task<JsonElement> ShowAnswerAsync()
        {
            int section = Int((await PreviewAsync(id)).GetProperty("hidden").GetProperty("sections")[0], "id");
            await PutAsync($"/api/journeys/{id}/sections/{section}/visibility", new { visibility = "public" });
            return (await MatchesAsync(id)).GetProperty("hidden");
        }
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
        Assert.Equal(3, after.GetProperty("files").GetArrayLength());
        // The answer shows now, and what it cites from the PDF still without its words. Its title is that of the file, shown too.
        Assert.Contains(new("documents", "The survey", null, true, true, 1, 1, 1, 0, false), Works(after));

        await PutAsync($"/api/journeys/{id}/assets/{Str(before.GetProperty("hidden").GetProperty("files")[0], "id")}/visibility", new { visibility = "personal" });
        Assert.Contains(new("documents", "The survey", null, false, true, 1, 1, 1, 0, false), Works(await MatchesAsync(id)));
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
        string? SourceId, string? Title, string? Byline, bool Named, bool Personal, int Quotes, int KeptBack, int Topics, int Characters, bool Unattributed);

    private static List<Work> Works(JsonElement preview) => [.. preview.GetProperty("works").EnumerateArray().Select(w => new Work(
        Str(w, "sourceId"), Str(w, "title"), Str(w, "byline"), w.GetProperty("named").GetBoolean(), w.GetProperty("personal").GetBoolean(), Int(w, "quotes"), Int(w, "keptBack"),
        Int(w, "topics"), Int(w, "characters"), w.GetProperty("unattributed").GetBoolean()))];

    /// <summary>Turns the link on, and checks the preview against each of the public routes.</summary>
    private async Task<JsonElement> MatchesAsync(string id)
    {
        var preview = await PreviewAsync(id);
        string open = "/api/public/" + Str(await PutAsync($"/api/journeys/{id}/public"), "link")!.Split('/')[^1];
        var map = await GetAsync(open);
        var concepts = map.GetProperty("concepts").EnumerateArray().ToList();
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
        var agents = preview.GetProperty("agents").EnumerateArray().ToList();
        var dates = timeline.GetProperty("events").EnumerateArray().Concat(timeline.GetProperty("eras").EnumerateArray());
        Assert.Equal((sections.Count(Agent), dates.Count(Agent)), (agents.Sum(a => Int(a, "sections")), agents.Sum(a => Int(a, "dates"))));
        Assert.Equal(
            sections.SelectMany(s => new[] { s.GetProperty("asset") }.Concat(Parts(s, "media"))).Where(a => a.ValueKind == JsonValueKind.Object)
                .Select(a => a.GetRawText()).Distinct(),
            preview.GetProperty("pictures").EnumerateArray().Select(p => p.GetRawText()));
        var passages = sections.SelectMany(s => s.GetProperty("passages").EnumerateArray()).ToList();
        var checks = concepts.Select(c => c.GetProperty("hopEvidence")).Where(e => e.ValueKind == JsonValueKind.Object).ToList();
        // Every title the public page gives is named, and no other.
        Assert.Equal(passages.Concat(checks).Concat(files.Where(f => Str(f, "kind") == "Document")).Select(p => Str(p, "title")).Where(t => t != SuppliedDocuments.KeptBackTitle).Distinct().Order(),
            Works(preview).Where(w => w.Named).Select(w => w.Title).Distinct().Order());
        Assert.Equal(passages.Where(p => !p.GetProperty("textKeptBack").GetBoolean()).Select(p => Str(p, "text"))
                .Concat(checks.Select(c => Str(c, "quote"))).Distinct().Sum(t => t!.Length),
            Works(preview).Sum(w => w.Characters));
        Assert.Equal(passages.Count(p => p.GetProperty("textKeptBack").GetBoolean()), Works(preview).Sum(w => w.KeptBack));
        // Nothing that is left out is there after all.
        string all = map.GetRawText() + string.Concat(sections.Concat(files).Select(s => s.GetRawText())) + timeline.GetRawText();
        Assert.DoesNotContain(Private, all);
        Assert.All(preview.GetProperty("hidden").GetProperty("events").EnumerateArray(), e => Assert.DoesNotContain(Str(e, "name")!, all));
        return preview;

        static bool Agent(JsonElement part) => part.TryGetProperty("agent", out var agent) && agent.ValueKind == JsonValueKind.Object;
        static IEnumerable<JsonElement> Parts(JsonElement of, string name) =>
            of.TryGetProperty(name, out var parts) && parts.ValueKind == JsonValueKind.Array ? parts.EnumerateArray() : [];
    }

    /// <summary>
    /// A journey with something of each kind that a public link shows and leaves out. Its topics: the start, a Bridge to
    /// Printing with one Hop, Newspapers, another way there by Movable type and Letterpress, and Radio, which nobody has explored.
    /// </summary>
    private async Task<string> ImportAsync(bool pdfLinked = true, string pdfVisibility = "personal")
    {
        var at = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        const string Loose = "t0198a0000000700080000000000000a1", Bridge = "b0198a0000000700080000000000000b1", Way = "b0198a0000000700080000000000000b2";
        static object File(string article, string name, string kind, int size, string? mediaType = null) => new
        {
            article,
            url = $"https://upload.wikimedia.org/wikipedia/commons/1/1a/{name}",
            width = size,
            height = size,
            author = "A. Printer",
            licence = "CC BY-SA 4.0",
            pageUrl = WikipediaClient.ArticleUrl($"File:{name}"),
            source = "wikipedia",
            kind,
            mediaType,
        };
        object presses = File("Presses", "Presses.jpg", "Image", 640);
        object Passage(int number, string source, string title, string text, string? itemKey = null, string? byline = null, string visibility = "public", string? locator = null) =>
            new { number, source, title, heading = (string?)null, text, textKeptBack = text.Length == 0, retrievedAt = at, locator, itemKey, byline, visibility };
        object Section(int position, string text, object[] passages, string visibility = "public", object? agent = null, object[]? sources = null,
            object? asset = null, object[]? media = null) =>
            new
            {
                position,
                text,
                model = "scripted",
                writtenAt = at,
                wikipedia = "Off",
                zotero = "Off",
                topicId = (string?)null,
                asset,
                media,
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
                origin = parentId is null ? "Start" : bridgeId is null ? "Suggested" : looseTopicId is null ? "Bridge" : "Loose",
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
                    ], asset: presses, media: [File("A press at work", "Press.ogg", "Audio", 0, "audio/ogg")]),
                    Section(1, "Others agree.[1][2]",
                        [Passage(1, "zotero", "No one's paper", "It fell.", "NOBODY20", "Proceedings of the 2024 Trust Conference"), Passage(2, "pages", "On trust", "It did.", "https://example.org/trust", "example.org")],
                        agent: new { name = "Claude Code", readerId = (Guid?)null, reader = (string?)null }),
                    Section(2, "The survey asked 400.[1]", [Passage(1, "documents", "The survey", "We asked 400 readers.", Pdf, visibility: "personal")],
                        "personal", sources: [new { sourceId = "documents", use = "Cited" }]),
                ],
                [
                    Event("In print", Shared), Event("Only Zotero says so", Private), Event("Marked personal", visibility: "personal"),
                    Event("Said nowhere now", "Words of a text that was written again."),
                ]),
                Concept("c2", "Newspapers", "c1", [Section(0, "They print.[1][2][3][4]",
                    [Passage(1, "wikipedia", "Newspaper", Shared), .. Enumerable.Range(2, 3).Select(n => Passage(n, "zotero", "A lost paper", "", "JONES021", "Jones, 2021"))],
                    asset: presses)]),
                Concept("c3", "Radio", "c1", []),
                Concept("c4", "Printing", "c1", [Section(0, "It spread.", [])], anchor: new { sourceId = "plex", itemKey = "item/12" },
                    bridgeId: Bridge, hopLabel: "began with", looseTopicId: Loose,
                    hopEvidence: new { sourceId = "zotero", title = "A survey of readers", quote = "Readers said so.", personal = true }),
                Concept("c5", "Movable type", "c1", [Section(0, "It moved.[1]",
                    [Passage(1, "git", "README.md", "My own notes.", "~/my-notes:file:README.md", "my-notes", locator: new string('a', 40))])], bridgeId: Way, hopLabel: "needed",
                    hopEvidence: new { sourceId = "wikipedia", title = "Movable type", quote = Checked, personal = false }),
                Concept("c6", "Letterpress", "c5", [], bridgeId: Way, hopLabel: "led to",
                    hopEvidence: new { sourceId = "git", title = "README.md", quote = "Letters move", personal = false }),
            },
            crossLinks = new[] { new { id = "x1", @from = "c6", to = "c2", label = "made possible", reads = "Letterpress made possible Newspapers", createdAt = at } },
            visits = Array.Empty<object>(),
            looseTopics = new[] { new { id = Loose, name = "Printing", why = (string?)null, reader = (string?)null, createdAt = at } },
            bridges = new object[]
            {
                new { id = Bridge, fromId = "c1", reach = "Close", reader = (string?)null, createdAt = at },
                new { id = Way, fromId = "c1", toId = "c2", reach = "Close", reader = (string?)null, createdAt = at,
                    closingEvidence = new { sourceId = "wikipedia", title = "Newspaper", quote = Shared, personal = false } },
            },
            assets = new object[]
            {
                Asset("a0198a0000000700080000000000000c1", "Image", "Front page", "image/png", Images.Png, "public", "c1", "c3"),
                Asset("a" + Pdf, "Document", "The survey", "application/pdf", Pdfs.Plain(), pdfVisibility, pdfLinked ? ["c1"] : []),
                Asset("a0198a0000000700080000000000000c3", "Image", "A radio", "image/gif", Images.Gif, "personal", "c3"),
                new
                {
                    id = "a0198a0000000700080000000000000c4", kind = "Diagram", origin = "Extraction", title = "Timeline from Radio", mediaType = DiagramTitles.MediaType,
                    width = 0, height = 0, addedAt = at, conceptIds = new[] { "c1" }, data = (string?)null, visibility = "public", text = "timeline\n  1998 : It fell",
                    derivation = new { conceptId = "c3", conceptName = "Radio", sectionId = (int?)null, at = 0, version = 1, model = "scripted", provider = (string?)null, agent = (string?)null, writtenAt = at, personal = false },
                },
            },
            eras = new[] { new { name = "The fall", date = "1990/2010", writtenAt = at, agent = new { name = "Dating agent", readerId = (Guid?)null, reader = (string?)null } } },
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
