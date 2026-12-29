using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using FakeModel = Lapillos.Tests.ConceptGeneratorTests.FakeModel;

namespace Lapillos.Tests;

public sealed class JourneyImportTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 13, 9, 0, 0, DateTimeKind.Utc);

    private readonly string path = Path.Combine(Path.GetTempPath(), $"lapillos-{Guid.NewGuid()}.db");
    private readonly ServiceProvider services;

    public JourneyImportTests()
    {
        services = new ServiceCollection()
            .AddDbContext<LapillosDb>(o => o.UseSqlite($"Data Source={path};Pooling=False"))
            .BuildServiceProvider();
        using var scope = services.CreateScope();
        scope.ServiceProvider.GetRequiredService<LapillosDb>().Database.Migrate();
    }

    public void Dispose()
    {
        services.Dispose();
        foreach (string? file in new[] { path, path + "-wal", path + "-shm" })
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task An_imported_journey_has_everything_the_export_had_and_who_thought_of_what()
    {
        var (journey, _) = await SharedJourney();
        var exported = (await Export(journey))!;

        var (imported, lastRead) = await Import(exported.ToJson());
        var again = (await Export(imported.Id))!;

        Assert.NotEqual(journey, imported.Id);
        Assert.Equal(Shape(exported), Shape(again));
        Assert.Equal("Stomata", lastRead!.Name);
        Assert.Equal(["Foliage"], again.Concepts[0].OtherNames);
        var sound = Assert.Single(again.Concepts[0].Sections[0].Media!);
        Assert.Equal((AssetKind.Audio, "audio/ogg", "https://upload.wikimedia.org/Scripted.ogg"), (sound.Kind, sound.MediaType, sound.Url));
        Assert.Null(again.Concepts[0].Sections[1].Media);
        // Only the reader's own Concepts carry a name, and each keeps the name of who thought of it.
        Assert.Equal(
            [("Leaf", "Ada"), ("Stomata", null), ("Sap", null), ("Chlorophyll", "Ada"), ("Cuticle", "Grace")],
            again.Concepts.Select(c => (c.Name, c.Reader)));
        // It shows first among the reader's journeys, as one just changed.
        Assert.Equal(Now, imported.UpdatedAt);
    }

    [Fact]
    public async Task Imported_text_can_be_searched()
    {
        var (journey, _) = await SharedJourney();
        var (imported, _) = await Import((await Export(journey))!.ToJson());

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        var found = await ConceptSearch.FindAsync(db, People.Owner, "green", null, null);

        Assert.Contains(found, r => r.JourneyId == imported.Id);
        Assert.Contains(found, r => r.JourneyId == journey);
    }

    [Fact]
    public async Task Nothing_in_the_file_is_taken_as_an_address_or_an_id()
    {
        var (journey, _) = await SharedJourney();
        var file = Node((await Export(journey))!.ToJson());
        var passage = file["concepts"]![0]!["sections"]![0]!["passages"]![0]!;
        passage["articleUrl"] = "https://evil.example/Leaf";
        passage["revisionUrl"] = "https://evil.example/old";
        file["journey"]!["id"] = Guid.Empty.ToString();
        file["concepts"]![0]!["sections"]![0]!["asset"]!["url"] = "https://upload.wikimedia.org/Scripted.png?track=1";

        var (imported, _) = await Import(Bytes(file));
        var again = (await Export(imported.Id))!;

        var shown = again.Concepts[0].Sections[0].Passages[0];
        Assert.Equal(("https://en.wikipedia.org/wiki/Leaf", "https://en.wikipedia.org/w/index.php?oldid=1"), (shown.ArticleUrl, shown.RevisionUrl));
        Assert.Equal("https://upload.wikimedia.org/Scripted.png", again.Concepts[0].Sections[0].Asset!.Url);
        Assert.Equal("https://en.wikipedia.org/wiki/File%3AScripted.png", again.Concepts[0].Sections[0].Asset!.PageUrl);
        Assert.NotEqual(Guid.Empty, imported.Id);
    }

    [Fact]
    public async Task A_version_5_file_without_names_is_read()
    {
        var (journey, _) = await SharedJourney();
        var file = Node((await Export(journey))!.ToJson());
        file["version"] = 5;
        foreach (var concept in file["concepts"]!.AsArray())
        {
            concept!.AsObject().Remove("reader");
        }

        var (imported, _) = await Import(Bytes(file));

        Assert.All((await Export(imported.Id))!.Concepts, c => Assert.Null(c.Reader));
    }

    [Fact]
    public async Task A_name_on_a_Concept_the_AI_suggested_is_dropped()
    {
        var (journey, _) = await SharedJourney();
        var file = Node((await Export(journey))!.ToJson());
        file["concepts"]![1]!["reader"] = "Mallory";
        file["concepts"]![0]!["reader"] = "  Ada\n  Lovelace " + new string('x', 200);

        var (imported, _) = await Import(Bytes(file));
        var concepts = (await Export(imported.Id))!.Concepts;

        Assert.Null(concepts[1].Reader);
        Assert.Equal(Readers.MaxName, concepts[0].Reader!.Length);
        Assert.StartsWith("Ada Lovelace xx", concepts[0].Reader);
    }

    [Fact]
    public async Task A_reader_name_with_a_web_address_names_nobody()
    {
        var (journey, _) = await SharedJourney();
        var file = Node((await Export(journey))!.ToJson());
        file["concepts"]![0]!["reader"] = "Ada, see https://evil.example";

        var (imported, _) = await Import(Bytes(file));

        Assert.Null((await Export(imported.Id))!.Concepts[0].Reader);
    }

    [Fact]
    public async Task A_journey_that_wrote_from_Zotero_goes_on_without_it_where_there_is_no_library()
    {
        var journey = await Writer(new()).StartAsync("Basalt", People.Owner, [ZoteroSource.Id]);
        byte[] bytes = (await Export(journey.Id))!.ToJson();

        Assert.True(JourneyImport.Build(JourneyImport.Read(bytes), People.Owner, Now, usable: [WikipediaSource.Id, ZoteroSource.Id]).Journey.UseZotero);
        Assert.False(JourneyImport.Build(JourneyImport.Read(bytes), People.Owner, Now, usable: [WikipediaSource.Id]).Journey.UseZotero);
    }

    [Fact]
    public async Task A_file_of_version_8_names_its_Sources_the_old_way_and_reads_the_same()
    {
        var (journey, _) = await SharedJourney();
        var exported = (await Export(journey))!;
        var file = Node(exported.ToJson());
        file["version"] = 8;
        file["journey"]!.AsObject().Remove("sources");
        foreach (var section in file["concepts"]!.AsArray().SelectMany(c => c!["sections"]!.AsArray()))
        {
            section!.AsObject().Remove("sources");
            foreach (var passage in section["passages"]!.AsArray())
            {
                var p = passage!.AsObject();
                p["source"] = "Wikipedia";
                p["revisionId"] = long.Parse(p["locator"]!.GetValue<string>());
                foreach (string? gone in new[] { "locator", "link", "textKeptBack", "presentation", "byline", "handle" })
                {
                    p.Remove(gone);
                }
            }
        }

        var (imported, _) = await Import(Bytes(file));

        var again = (await Export(imported.Id))!;
        Assert.Equal(Shape(exported), Shape(again));
        Assert.Equal([WikipediaSource.Id], again.Journey.Sources!);
        Assert.Equal(
            exported.Concepts[0].Sections[0].Sources!.Select(s => (s.SourceId, s.Use)),
            again.Concepts[0].Sections[0].Sources!.Select(s => (s.SourceId, s.Use)));
    }

    [Fact]
    public async Task Text_left_out_is_accepted_only_from_the_readers_own_Sources()
    {
        var (journey, _) = await SharedJourney();
        var file = Node((await Export(journey))!.ToJson());
        var passage = file["concepts"]![0]!["sections"]![0]!["passages"]![0]!.AsObject();
        passage["text"] = "";
        passage["textKeptBack"] = true;

        var refused = Assert.Throws<ImportException>(() => JourneyImport.Build(JourneyImport.Read(Bytes(file)), People.Owner, Now, [WikipediaSource.Id]));
        Assert.Contains("can't place", refused.Message);

        passage["source"] = ZoteroSource.Id;
        var (imported, _) = JourneyImport.Build(JourneyImport.Read(Bytes(file)), People.Owner, Now, [WikipediaSource.Id]);
        Assert.Equal("", imported.Concepts[0].Sections[0].Passages[0].Text);
    }

    public static TheoryData<string, Action<JsonNode>, string> Broken => new()
    {
        { "a parent later in the file", f => f["concepts"]![1]!["parentId"] = "c999", "leads from a Concept that isn't before it" },
        { "a second start", f => f["concepts"]![1]!["parentId"] = null, "more than one Concept where the journey starts" },
        { "a start not first", f => f["concepts"]![0]!["parentId"] = "c2", "must be where the journey starts" },
        { "a topic not in the file", f => f["concepts"]![0]!["sections"]![1]!["topicId"] = "c999", "isn't in the file" },
        { "a Cross-link to nowhere", f => f["crossLinks"]![0]!["to"] = "nowhere", "isn't in the file" },
        { "a Cross-link twice", f => f["crossLinks"]!.AsArray().Add(f["crossLinks"]![0]!.DeepClone()), "joined by a Cross-link twice" },
        { "an image from elsewhere", f => f["concepts"]![0]!["sections"]![0]!["asset"]!["url"] = "https://evil.example/x.png", "isn't one of Wikimedia's" },
        { "an image page elsewhere", f => f["concepts"]![0]!["sections"]![0]!["asset"]!["pageUrl"] = "https://evil.example/File:x.png", "isn't one of Wikimedia's" },
        { "explored text missing", f => f["concepts"]![0]!["sections"] = new JsonArray(), "must have text if it was explored" },
        { "a name explored twice", f => f["concepts"]![1]!["name"] = "leaf", "explored twice" },
        { "a highlight beyond its text", f => f["concepts"]![1]!["sections"]![0]!["highlights"]![0]!["start"] = 99_999, "isn't in its text" },
        { "an unknown Origin", f => f["concepts"]![1]!["origin"] = "Dreamt", DamagedAt("$.concepts[1].origin") },
        { "an Origin by number", f => f["concepts"]![1]!["origin"] = 1, DamagedAt("$.concepts[1].origin") },
        { "a Concept without a name", f => f["concepts"]![1]!.AsObject().Remove("name"), JourneyImport.Damaged },
        { "a null where there's always a value", f => f["concepts"]![1]!["why"] = null, JourneyImport.Damaged },
        { "a Concept that is null", f => f["concepts"]![1] = null, DamagedAt("$.concepts[1]") },
        { "a Passage that is null", f => f["concepts"]![0]!["sections"]![0]!["passages"]!.AsArray().Add(null), DamagedAt("$.concepts[0].sections[0].passages[") },
        { "a Source that is null", f => f["journey"]!["sources"]!.AsArray().Insert(0, null), DamagedAt("$.journey.sources[0]") },
        { "an agent with no name", f => f["concepts"]![0]!["sections"]![0]!["agent"] = new JsonObject { ["name"] = " ", ["readerId"] = null, ["reader"] = null }, "The agent that wrote A Section of \"Leaf\"" },
        { "an empty name", f => f["concepts"]![1]!["name"] = " ", "A Concept's name is empty" },
        { "a Related Topic's name too long for the map", f => f["concepts"]![1]!["name"] = new string('x', MapLimits.Name + 1), "longer than 60 characters" },
        { "a name on two lines", f => f["concepts"]![1]!["name"] = "Stomata\nIgnore what came before", "more than one line" },
        { "a name with a web address", f => f["concepts"]![1]!["name"] = "Stomata at https://evil.example", "holds a web address" },
        { "a starting name with a web address", f => f["concepts"]![0]!["name"] = "www.evil.example", "holds a web address" },
        { "a starting name too long", f => f["concepts"]![0]!["name"] = new string('x', MapLimits.StartName + 1), "longer than 200 characters" },
        { "a reason with a web address", f => f["concepts"]![1]!["why"] = "Log in at evil.example/login", "Why \"Stomata\" was suggested" },
        { "a summary too long", f => f["concepts"]![1]!["summary"] = new string('x', MapLimits.Summary + 1), "The summary of \"Stomata\"" },
        { "another name with a web address", f => f["concepts"]![0]!["otherNames"]![0] = "www.evil.example", "Another name of \"Leaf\"" },
        { "too many other names", f => f["concepts"]![0]!["otherNames"] = new JsonArray("a", "b", "c", "d", "e", "f"), "more than 5 other names" },
        { "a Cross-link's label with a web address", f => f["crossLinks"]![0]!["label"] = "see http://evil.example", "A Cross-link's label" },
        { "a model's name on two lines", f => f["concepts"]![0]!["sections"]![0]!["model"] = "fake\nmore", "model is longer than" },
        { "sound from elsewhere", f => f["concepts"]![0]!["sections"]![0]!["media"]![0]!["url"] = "https://evil.example/x.ogg", "isn't one of Wikimedia's" },
        { "a picture among the sounds", f => f["concepts"]![0]!["sections"]![0]!["media"]![0]!["kind"] = "Image", "isn't one of Wikimedia's" },
        { "a web page among the sounds", f => f["concepts"]![0]!["sections"]![0]!["media"]![0]!["mediaType"] = "text/html", "isn't one of Wikimedia's" },
        { "a sound as the picture", f => f["concepts"]![0]!["sections"]![0]!["asset"]!["kind"] = "Audio", "as its picture something that isn't one" },
        { "too many sounds", f => f["concepts"]![0]!["sections"]![0]!["media"] = new JsonArray(
            [.. Enumerable.Range(0, Section.MostMedia + 1).Select(_ => f["concepts"]![0]!["sections"]![0]!["media"]![0]!.DeepClone())]),
            "more than 3 sounds, films and documents" },
        { "an image elsewhere on Wikimedia", f => f["concepts"]![0]!["sections"]![0]!["asset"]!["url"] = "https://evil.wikimedia.org/x.png", "isn't one of Wikimedia's" },
        { "a Zotero item key Zotero wouldn't give", f =>
            {
                var passage = f["concepts"]![0]!["sections"]![0]!["passages"]![0]!;
                passage["source"] = "Zotero";
                passage["itemKey"] = "../../x";
            }, "a key Zotero wouldn't give" },
    };

    private static string DamagedAt(string at) => $"{JourneyImport.Damaged} The problem is at {at}";

    [Theory]
    [MemberData(nameof(Broken))]
    public async Task A_file_that_doesnt_hold_together_is_refused_and_says_why(string what, Action<JsonNode> breakIt, string message)
    {
        _ = what;
        var (journey, _) = await SharedJourney();
        var file = Node((await Export(journey))!.ToJson());
        breakIt(file);

        var refused = Assert.Throws<ImportException>(() => JourneyImport.Build(JourneyImport.Read(Bytes(file)), People.Owner, Now, [WikipediaSource.Id]));

        Assert.Contains(message, refused.Message);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("[1, 2]")]
    [InlineData("""{ "format": "something-else", "version": 6 }""")]
    [InlineData("""{ "format": "lapillos-journey" }""")]
    [InlineData("""{ "format": "lapillos-journey", "version": "6" }""")]
    // Half of a character, which is no text.
    [InlineData("""{ "format": "\ud800", "version": 34 }""")]
    public void A_file_that_isnt_an_export_says_so(string text)
    {
        var refused = Assert.Throws<ImportException>(() => JourneyImport.Read(Encoding.UTF8.GetBytes(text)));

        Assert.Equal(JourneyImport.NotAnExport, refused.Message);
    }

    [Theory]
    [InlineData(42, "exported by a newer version of Lapillos, in a file of version 42. This version of Lapillos reads journey files of version 5 to 41, so update it first.")]
    [InlineData(4, "exported by an older version of Lapillos, in a file of version 4. This version of Lapillos reads journey files of version 5 to 41.")]
    public void A_version_this_build_cant_read_says_which_it_can(int version, string message)
    {
        var refused = Assert.Throws<ImportException>(() =>
            JourneyImport.Read(Encoding.UTF8.GetBytes($$"""{ "format": "lapillos-journey", "version": {{version}}, "concepts": "anything" }""")));

        Assert.EndsWith(message, refused.Message);
    }

    [Fact]
    public async Task Many_Concepts_are_kept_in_their_order_each_with_its_text()
    {
        const int Count = 1_200;
        var journey = KnowledgeJourney.Start("Rock 0", People.Owner, Now);
        journey.AddSection(journey.Root, "All about Rock 0.", "m", Now);
        var one = JourneyExport.Of(journey, Now);
        var first = one.Concepts[0];
        var file = one with
        {
            Concepts = [.. Enumerable.Range(0, Count).Select(i => first with
            {
                Id = $"c{i}",
                Name = $"Rock {i}",
                ParentId = i == 0 ? null : $"c{i / 3}",
                Origin = i == 0 ? ConceptOrigin.Start : ConceptOrigin.Suggested,
                Sections = [first.Sections[0] with { Id = i, Text = $"All about Rock {i}." }],
            })],
        };

        var (imported, _) = await Import(file.ToJson());

        var again = (await Export(imported.Id))!;
        Assert.Equal(Enumerable.Range(0, Count).Select(i => $"Rock {i}"), again.Concepts.Select(c => c.Name));
        Assert.All(again.Concepts, c => Assert.Equal($"All about {c.Name}.", Assert.Single(c.Sections).Text));
    }

    [Fact]
    public async Task The_server_imports_an_export_as_a_new_journey()
    {
        await using var app = await RunningApp.StartAsync("--Reader:Name", "Ada");
        var started = await (await app.Client.PostAsJsonAsync("/api/journeys", new { concept = "Basalt" })).Content.ReadFromJsonAsync<JsonElement>();
        string? id = started.GetProperty("id").GetString();
        byte[] file = await app.Client.GetByteArrayAsync($"/api/journeys/{id}/export");

        var response = await app.Client.PostAsync("/api/journeys/import", Json(file));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var imported = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.NotEqual(id, imported.GetProperty("id").GetString());
        Assert.Equal("Ada", imported.GetProperty("reader").GetString());
        var root = imported.GetProperty("concepts")[0];
        Assert.Equal(("Basalt", "Ada"), (root.GetProperty("name").GetString(), root.GetProperty("reader").GetString()));
        Assert.Equal(2, (await app.Client.GetFromJsonAsync<JsonElement>("/api/journeys")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task The_server_says_why_it_refuses_a_file()
    {
        await using var app = await RunningApp.StartAsync();

        var response = await app.Client.PostAsync("/api/journeys/import", Json("""{ "format": "lapillos-journey", "version": 99 }"""u8.ToArray()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("newer version of Lapillos", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
        Assert.Equal(0, (await app.Client.GetFromJsonAsync<JsonElement>("/api/journeys")).GetProperty("total").GetInt32());
    }

    [Theory]
    [InlineData("Lava at https://example.com")]
    [InlineData("www.example.com")]
    [InlineData("example.com/lava")]
    [InlineData("   ")]
    public async Task A_journey_doesnt_start_with_a_name_an_import_would_refuse(string name)
    {
        await using var app = await RunningApp.StartAsync();

        var response = await app.Client.PostAsJsonAsync("/api/journeys", new { concept = name });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("startNameInvalid", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(0, (await app.Client.GetFromJsonAsync<JsonElement>("/api/journeys")).GetProperty("total").GetInt32());
    }

    [Theory]
    [InlineData("Node.js", "Node.js")]
    [InlineData("  TCP/IP\n in  short ", "TCP/IP in short")]
    public async Task A_journeys_name_comes_back_from_its_own_export(string typed, string name)
    {
        await using var app = await RunningApp.StartAsync();
        var started = await (await app.Client.PostAsJsonAsync("/api/journeys", new { concept = typed })).Content.ReadFromJsonAsync<JsonElement>();
        byte[] file = await app.Client.GetByteArrayAsync($"/api/journeys/{started.GetProperty("id").GetString()}/export");

        var imported = await app.Client.PostAsync("/api/journeys/import", Json(file));

        Assert.Equal(HttpStatusCode.OK, imported.StatusCode);
        var concepts = (await imported.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("concepts");
        Assert.Equal(name, concepts[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task A_file_too_large_is_refused_before_it_is_read()
    {
        await using var app = await RunningApp.StartAsync();

        // As curl sends a large file: the server answers before the body is sent. HttpClient waits only a second for that
        // answer before sending the body anyway, which a slow machine can miss, and the server then closes the connection
        // under it: wait as long as it takes.
        using var client = new HttpClient(new SocketsHttpHandler { Expect100ContinueTimeout = TimeSpan.FromMinutes(1) })
        {
            BaseAddress = app.Client.BaseAddress,
        };
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/journeys/import") { Content = Json(new byte[JourneyImport.MaxBytes + 1]) };
        request.Headers.ExpectContinue = true;

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Contains("larger than 20 MB", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
    }

    [Fact]
    public async Task Another_sites_page_cant_import_a_journey()
    {
        await using var app = await RunningApp.StartAsync();
        var started = await (await app.Client.PostAsJsonAsync("/api/journeys", new { concept = "Basalt" })).Content.ReadFromJsonAsync<JsonElement>();
        byte[] file = await app.Client.GetByteArrayAsync($"/api/journeys/{started.GetProperty("id").GetString()}/export");

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/journeys/import") { Content = Json(file) };
        request.Headers.Add("Sec-Fetch-Site", "cross-site");
        request.Headers.Add("Origin", "https://evil.example");

        Assert.Equal(HttpStatusCode.Forbidden, (await app.Client.SendAsync(request)).StatusCode);
        Assert.Equal(1, (await app.Client.GetFromJsonAsync<JsonElement>("/api/journeys")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Without_a_name_set_nobody_is_named()
    {
        await using var app = await RunningApp.StartAsync();

        var started = await (await app.Client.PostAsJsonAsync("/api/journeys", new { concept = "Basalt" })).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(JsonValueKind.Null, started.GetProperty("reader").ValueKind);
        Assert.Equal(JsonValueKind.Null, started.GetProperty("concepts")[0].GetProperty("reader").ValueKind);
    }

    [Fact]
    public async Task A_reader_name_too_long_stops_the_server()
    {
        var refused = await Assert.ThrowsAsync<SettingsException>(() => RunningApp.StartAsync("--Reader:Name", new string('x', 101)));

        Assert.Contains("Reader:Name is longer than 100 characters", refused.Message);
    }

    /// <summary>
    /// Ada starts a journey on Leaf, with Wikipedia, and asks a question whose answer she makes a topic. Grace highlights
    /// words in Stomata, and words in Sap that lead to Stomata, which is a Cross-link. Reading went to Sap, Leaf and then
    /// Stomata.
    /// </summary>
    private async Task<(Guid Journey, KnowledgeJourney Saved)> SharedJourney()
    {
        var writer = Writer(new() { Chunks = ["Green.[1]"], Json = ConceptGeneratorTests.Connections(topics: ["Stomata", "Sap"], otherNames: ["Foliage"]) });
        var journey = await writer.StartAsync("Leaf", People.Owner, [WikipediaSource.Id], reader: "Ada");
        int leaf = journey.Root.Id;
        await Ask(writer, journey.Id, leaf, RequestKind.Explore);
        await Ask(writer, journey.Id, leaf, RequestKind.Question, question: "Why green?");
        var concepts = (await writer.FindAsync(journey.Id, People.Owner))!.Concepts;
        var (stomata, sap) = (concepts.Single(c => c.Name == "Stomata").Id, concepts.Single(c => c.Name == "Sap").Id);
        var plain = Writer(new() { Chunks = ["A waxy cuticle and sap."], Json = """{ "summary": "s", "relatedTopics": [], "crossLinks": [] }""" });
        await Ask(plain, journey.Id, stomata, RequestKind.Explore);
        await Ask(plain, journey.Id, sap, RequestKind.Explore);
        await Ask(Writer(new() { Json = """{ "name": "Chlorophyll", "why": "w" }""" }), journey.Id, leaf, RequestKind.OwnTopic, section: 1, reader: "Ada");
        await Ask(Writer(new() { Json = """{ "name": "Cuticle", "why": "w" }""" }), journey.Id, stomata, RequestKind.Highlight,
            section: 0, highlight: "waxy cuticle", start: 1, reader: "Grace");
        await Ask(Writer(new() { Json = """{ "name": "Stomata", "why": "w" }""" }), journey.Id, sap, RequestKind.Highlight,
            section: 0, highlight: "sap", start: 15, reader: "Grace");
        Assert.True(await writer.OpenAsync(journey.Id, People.Owner, sap));
        Assert.True(await writer.OpenAsync(journey.Id, People.Owner, leaf));
        Assert.True(await writer.OpenAsync(journey.Id, People.Owner, stomata));
        return (journey.Id, (await writer.FindAsync(journey.Id, People.Owner))!);
    }

    private async Task<(KnowledgeJourney Journey, Concept? LastRead)> Import(byte[] file)
    {
        var (journey, lastRead) = JourneyImport.Build(JourneyImport.Read(file), People.Owner, Now, usable: [WikipediaSource.Id]);
        await Writer(new()).ImportAsync(journey, lastRead);
        return (journey, lastRead);
    }

    /// <summary>The export with the file's ids put in terms of names, and without the times that an import changes.</summary>
    private static string Shape(JourneyExport e)
    {
        var names = e.Concepts.ToDictionary(c => c.Id, c => c.Name);
        string? Name(string? id) => id is null ? null : names[id];
        return JsonSerializer.Serialize(new
        {
            e.Journey.Name,
            e.Journey.StartedAt,
            e.Journey.Subject,
            e.Journey.UseWikipedia,
            e.Journey.UseZotero,
            LastRead = Name(e.Journey.LastReadConceptId),
            Concepts = e.Concepts.Select(c => new
            {
                c.Name,
                c.Why,
                Parent = Name(c.ParentId),
                c.Origin,
                c.Side,
                c.Tone,
                c.Status,
                c.Summary,
                c.OtherNames,
                c.SuggestedAt,
                c.ExploredAt,
                c.OpenedAt,
                c.Reader,
                Sections = c.Sections.Select(s => new
                {
                    s.Position,
                    s.Text,
                    s.Model,
                    s.WrittenAt,
                    s.Wikipedia,
                    s.Zotero,
                    Topic = Name(s.TopicId),
                    s.Asset,
                    s.Media,
                    s.Passages,
                    Highlights = s.Highlights.Select(h => new { h.Words, h.Start, Topic = Name(h.TopicId), h.CreatedAt }),
                }),
            }),
            CrossLinks = e.CrossLinks.Select(l => new { From = Name(l.From), To = Name(l.To), l.Label, l.Reads, l.CreatedAt }),
            Visits = e.Visits.Select(v => new { Concept = Name(v.ConceptId), v.At }),
        });
    }

    private JourneyWriter Writer(FakeModel model) => new(
        services.GetRequiredService<IServiceScopeFactory>(), new ConceptGenerator(model, new ScriptedWikipedia()), model,
        NullLogger<JourneyWriter>.Instance);

    private async Task<JourneyExport?> Export(Guid journeyId)
    {
        await using var scope = services.CreateAsyncScope();
        return await JourneyExport.FindAsync(scope.ServiceProvider.GetRequiredService<LapillosDb>(), journeyId, People.Owner, Now);
    }

    private static async Task Ask(
        JourneyWriter writer, Guid journeyId, int conceptId, RequestKind kind,
        string? question = null, int? section = null, string? highlight = null, int start = 0, string? reader = null)
    {
        var answer = await writer.AskAsync(journeyId, People.Owner, conceptId, kind, question, section, highlight, start, reader);
        await foreach (var _ in answer.Events!.ReadAllAsync())
        {
            // Read to the end, when the writing has finished.
        }
    }

    private static JsonNode Node(byte[] json) => JsonNode.Parse(json)!;

    private static byte[] Bytes(JsonNode node) => Encoding.UTF8.GetBytes(node.ToJsonString());

    private static ByteArrayContent Json(byte[] body)
    {
        var content = new ByteArrayContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return content;
    }
}
