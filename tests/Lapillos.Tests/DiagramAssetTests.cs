using System.Net;
using System.Text;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lapillos.Tests;

/// <summary>
/// Keeping an Inline Diagram as a Diagram Asset (ADR 0024, issue 77): one occurrence of a completed Mermaid fence in a
/// stored Section, found by the server, kept once however often it is asked for, linked with its Concept, without a Model
/// Call, a Section edit or a new Version; refused when stale; held to the journey's access, locks and visibility; carried
/// through export and import; and kept when its Section is written afresh, brought back or deleted.
/// </summary>
public sealed class DiagramAssetTests : IAsyncDisposable
{
    private const string Flowchart = "flowchart LR\nA[Lava] --> B[Pumice]";
    private const string Timeline = "timeline\ntitle Eruptions\n79 : Vesuvius";
    private static readonly string Fence = $"```mermaid\n{Flowchart}\n```";
    /// <summary>Two identical Diagrams, another kind, a Diagram not drawn and one never closed.</summary>
    private static readonly string Text =
        $"Lava cools.\n\n{Fence}\n\nAgain:\n\n{Fence}\n\n```mermaid\n{Timeline}\n```\n\n```mermaid\ngraph TD\nA-->B\n```\n\n```mermaid\nflowchart LR\nA --> C";

    private readonly LogRecorder logs = new();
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
    public async Task A_Diagram_is_kept_once_linked_with_its_Concept_and_its_Section_stays_as_it_was()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        int section = await WriteAsync(app, id, root, Text);
        var fences = MermaidFences.Find(Text);
        int calls = await ModelCallsAsync(app);
        int versions = (await GetJsonAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/versions")).GetArrayLength();

        var saved = await ExtractAsync(app.Client, id, section, fences[0].At, Flowchart);

        Assert.Equal(HttpStatusCode.Created, saved.StatusCode);
        var asset = await saved.Content.ReadFromJsonAsync<JsonElement>();
        string assetId = asset.GetProperty("id").GetString()!;
        Assert.Equal(("Diagram", "Extraction", "text/vnd.mermaid", "personal", "Ada"), (
            asset.GetProperty("kind").GetString(), asset.GetProperty("origin").GetString(), asset.GetProperty("mediaType").GetString(),
            asset.GetProperty("visibility").GetString(), asset.GetProperty("reader").GetString()));
        Assert.Equal(("Flowchart from Lava", Flowchart), (asset.GetProperty("title").GetString(), asset.GetProperty("text").GetString()));
        Assert.Equal([root], Uses(asset));
        var from = asset.GetProperty("derivation");
        Assert.Equal((root, "Lava", section, fences[0].At, 1, "scripted", false), (
            from.GetProperty("conceptId").GetString(), from.GetProperty("conceptName").GetString(), from.GetProperty("sectionId").GetInt32(),
            from.GetProperty("at").GetInt32(), from.GetProperty("version").GetInt32(), from.GetProperty("model").GetString(),
            from.GetProperty("personal").GetBoolean()));

        // The same occurrence again finds it.
        var again = await ExtractAsync(app.Client, id, section, fences[0].At, Flowchart);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(assetId, (await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString());
        // An identical fence elsewhere is another occurrence.
        var other = await ExtractAsync(app.Client, id, section, fences[1].At, Flowchart, "The flow again");
        Assert.Equal(HttpStatusCode.Created, other.StatusCode);
        Assert.Equal("The flow again", (await other.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
        var timeline = await ExtractAsync(app.Client, id, section, fences[2].At, Timeline);
        Assert.Equal("Timeline from Lava", (await timeline.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
        Assert.Equal(3, (await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets?concept={root}")).GetArrayLength());

        var file = await app.Client.GetAsync(asset.GetProperty("url").GetString());
        Assert.Equal((HttpStatusCode.OK, "text/vnd.mermaid", "utf-8"), (
            file.StatusCode, file.Content.Headers.ContentType!.MediaType, file.Content.Headers.ContentType.CharSet));
        Assert.Equal("nosniff", file.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal(Flowchart, await file.Content.ReadAsStringAsync());

        // Nothing was written: no Model Call, no change to the Section and no Version.
        Assert.Equal(calls, await ModelCallsAsync(app));
        var sections = await GetJsonAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/sections");
        Assert.Equal((section, Text), (sections[0].GetProperty("id").GetInt32(), sections[0].GetProperty("text").GetString()));
        Assert.Equal(versions, (await GetJsonAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/versions")).GetArrayLength());

        // It is deleted as any Asset is, once the reader knows what it supports, and has no file to delete.
        Assert.Equal(HttpStatusCode.Conflict, (await app.Client.DeleteAsync($"/api/journeys/{id}/assets/{assetId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.Client.DeleteAsync($"/api/journeys/{id}/assets/{assetId}?uses=1")).StatusCode);
        // Once deleted, the occurrence can be kept again.
        Assert.Equal(HttpStatusCode.Created, (await ExtractAsync(app.Client, id, section, fences[0].At, Flowchart)).StatusCode);
    }

    [Fact]
    public async Task A_stale_or_mismatched_choice_is_refused_and_nothing_is_kept()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        int section = await WriteAsync(app, id, root, Text);
        var fences = MermaidFences.Find(Text);
        int unclosed = Text.LastIndexOf("```mermaid", StringComparison.Ordinal);

        foreach (var (at, text) in new[]
        {
            (fences[0].At, "flowchart LR\nA --> B"),
            (fences[0].At + 1, Flowchart),
            (0, Flowchart),
            (unclosed, "flowchart LR\nA --> C"),
            (fences[0].At, Timeline),
            (Text.Length + 10, Flowchart),
        })
        {
            var stale = await ExtractAsync(app.Client, id, section, at, text);
            Assert.Equal((HttpStatusCode.Conflict, "diagramStale"), (stale.StatusCode, await CodeAsync(stale)));
        }

        var notDrawn = await ExtractAsync(app.Client, id, section, fences[3].At, "graph TD\nA-->B");
        Assert.Equal((HttpStatusCode.BadRequest, "diagramNotSupported"), (notDrawn.StatusCode, await CodeAsync(notDrawn)));
        foreach (object request in new object[] { new { at = 0, text = Flowchart }, new { sectionId = section, text = Flowchart }, new { sectionId = section, at = 0 } })
        {
            var incomplete = await app.Client.PostAsJsonAsync($"/api/journeys/{id}/assets/diagrams", request);
            Assert.Equal((HttpStatusCode.BadRequest, "diagramRequestInvalid"), (incomplete.StatusCode, await CodeAsync(incomplete)));
        }

        var tooLong = await ExtractAsync(app.Client, id, section, fences[0].At, new string('A', AssetLimits.MaxDiagramText + 1));
        Assert.Equal((HttpStatusCode.BadRequest, "diagramRequestInvalid"), (tooLong.StatusCode, await CodeAsync(tooLong)));
        // The request itself is held to a size: room for the longest text with every character escaped, and no more.
        var escaped = await ExtractAsync(app.Client, id, section, fences[0].At, new string('<', AssetLimits.MaxDiagramText));
        Assert.Equal((HttpStatusCode.Conflict, "diagramStale"), (escaped.StatusCode, await CodeAsync(escaped)));
        // Sent once the server says it may be, as it closes the connection on one that is too large while it still comes.
        using var tooMuch = new HttpRequestMessage(HttpMethod.Post, $"/api/journeys/{id}/assets/diagrams")
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new { sectionId = section, at = fences[0].At, text = new string('A', AssetLimits.MaxDiagramRequestBytes) }),
                Encoding.UTF8, "application/json"),
        };
        tooMuch.Headers.ExpectContinue = true;
        var huge = await app.Client.SendAsync(tooMuch);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, huge.StatusCode);
        var titled = await ExtractAsync(app.Client, id, section, fences[0].At, Flowchart, "See https://example.com");
        Assert.Equal((HttpStatusCode.BadRequest, "assetTitleInvalid"), (titled.StatusCode, await CodeAsync(titled)));
        var nowhere = await ExtractAsync(app.Client, id, 999_999, 0, Flowchart);
        Assert.Equal((HttpStatusCode.NotFound, "sectionNotFound"), (nowhere.StatusCode, await CodeAsync(nowhere)));
        // A Section of another journey isn't found through this one.
        var (other, _) = await StartJourneyAsync(app.Client, "Basalt");
        var elsewhere = await ExtractAsync(app.Client, other, section, fences[0].At, Flowchart);
        Assert.Equal((HttpStatusCode.NotFound, "sectionNotFound"), (elsewhere.StatusCode, await CodeAsync(elsewhere)));

        // Once the Section's text changes, a choice made from the text before is stale.
        await SetTextAsync(app, section, "Rewritten.\n\n" + Text);
        var moved = await ExtractAsync(app.Client, id, section, fences[0].At, Flowchart);
        Assert.Equal((HttpStatusCode.Conflict, "diagramStale"), (moved.StatusCode, await CodeAsync(moved)));

        Assert.Equal(0, (await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets")).GetArrayLength());
    }

    [Fact]
    public async Task Only_those_who_may_change_the_journey_keep_a_Diagram_and_a_lock_holds()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        int section = await WriteAsync(app, id, root, Text);
        var fences = MermaidFences.Find(Text);

        Assert.Equal(HttpStatusCode.NotFound, (await ExtractAsync(bea, id, section, fences[0].At, Flowchart)).StatusCode);
        await ShareAsync(app.Client, id, "read");
        var readOnly = await ExtractAsync(bea, id, section, fences[0].At, Flowchart);
        Assert.Equal((HttpStatusCode.Forbidden, "readOnly"), (readOnly.StatusCode, await CodeAsync(readOnly)));

        await ShareAsync(app.Client, id, "edit");
        var hers = await (await ExtractAsync(bea, id, section, fences[0].At, Flowchart)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Bea", hers.GetProperty("reader").GetString());
        // The same occurrence is the same Asset, whoever asks.
        Assert.Equal(HttpStatusCode.OK, (await ExtractAsync(app.Client, id, section, fences[0].At, Flowchart)).StatusCode);

        await GetJsonAsync(bea, $"/api/journeys/{id}/lock", method: HttpMethod.Put);
        var locked = await ExtractAsync(app.Client, id, section, fences[1].At, Flowchart);
        Assert.Equal((HttpStatusCode.Locked, "locked"), (locked.StatusCode, await CodeAsync(locked)));
        Assert.Equal(HttpStatusCode.Created, (await ExtractAsync(bea, id, section, fences[1].At, Flowchart)).StatusCode);
    }

    [Fact]
    public async Task A_Diagram_from_a_personal_Section_stays_personal_until_the_Section_is_public()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        int section = await WriteAsync(app, id, root, Text);
        var fences = MermaidFences.Find(Text);
        await SetVisibilityAsync(app.Client, id, section, "personal");
        string personal = (await (await ExtractAsync(app.Client, id, section, fences[0].At, Flowchart)).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetString()!;
        string other = (await (await ExtractAsync(app.Client, id, section, fences[1].At, Flowchart)).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetString()!;
        string link = (await GetJsonAsync(app.Client, $"/api/journeys/{id}/public", method: HttpMethod.Put)).GetProperty("link").GetString()!;
        string token = link[(link.LastIndexOf('/') + 1)..];
        var anyone = Anyone(app);

        var refused = await app.Client.PutAsJsonAsync($"/api/journeys/{id}/assets/{personal}/visibility", new { visibility = "public" });
        Assert.Equal((HttpStatusCode.Conflict, "assetPersonalSource"), (refused.StatusCode, await CodeAsync(refused)));
        Assert.Equal(0, (await GetJsonAsync(anyone, $"/api/public/{token}/assets")).GetArrayLength());
        // An export without personal text leaves it out, with the Section.
        using (var without = JsonDocument.Parse(await app.Client.GetByteArrayAsync($"/api/journeys/{id}/export?personalText=false")))
        {
            Assert.Equal(0, without.RootElement.GetProperty("assets").GetArrayLength());
        }

        await SetVisibilityAsync(app.Client, id, section, "public");
        await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/{personal}/visibility", new { visibility = "public" }, HttpMethod.Put);
        var shown = Assert.Single((await GetJsonAsync(anyone, $"/api/public/{token}/assets")).EnumerateArray());
        Assert.Equal((Flowchart, JsonValueKind.Null), (shown.GetProperty("text").GetString(), shown.GetProperty("reader").ValueKind));
        // Where it was found may be a Concept the link doesn't show.
        Assert.False(shown.TryGetProperty("derivation", out _));
        Assert.Equal("Flowchart from Lava", shown.GetProperty("title").GetString());
        Assert.Equal(Flowchart, await anyone.GetStringAsync(shown.GetProperty("url").GetString()));

        // Once other text has taken the Section's place, being public in an earlier Version doesn't say it for the other.
        var refreshed = await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/refresh", null);
        Assert.Contains("\"type\":\"done\"", await refreshed.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        refused = await app.Client.PutAsJsonAsync($"/api/journeys/{id}/assets/{other}/visibility", new { visibility = "public" });
        Assert.Equal((HttpStatusCode.Conflict, "assetPersonalSource"), (refused.StatusCode, await CodeAsync(refused)));
    }

    [Fact]
    public async Task A_Diagram_from_an_earlier_copy_is_as_personal_as_the_Section_is_now()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        int earlier = await WriteAsync(app, id, root, Text);
        var refreshed = await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/refresh", null);
        Assert.Contains("\"type\":\"done\"", await refreshed.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        int current = await WriteAsync(app, id, root, Text);
        // The current text holds a copy of the earlier Section, marked apart from it, as before copies were marked together.
        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<LapillosDb>().Set<Section>().Where(s => s.Id == current)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.CarriedFromId, earlier).SetProperty(s => s.Visibility, Visibility.Personal));
        }

        var kept = await ExtractAsync(app.Client, id, earlier, MermaidFences.Find(Text)[0].At, Flowchart);
        Assert.Equal(HttpStatusCode.Created, kept.StatusCode);
        string asset = (await kept.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        var refused = await app.Client.PutAsJsonAsync($"/api/journeys/{id}/assets/{asset}/visibility", new { visibility = "public" });
        Assert.Equal((HttpStatusCode.Conflict, "assetPersonalSource"), (refused.StatusCode, await CodeAsync(refused)));

        await SetVisibilityAsync(app.Client, id, current, "public");
        await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/{asset}/visibility", new { visibility = "public" }, HttpMethod.Put);
    }

    [Fact]
    public async Task An_imported_Diagram_from_a_personal_Section_stays_personal_whatever_its_file_says()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        int section = await WriteAsync(app, id, root, Text);
        await SetVisibilityAsync(app.Client, id, section, "personal");
        await ExtractAsync(app.Client, id, section, MermaidFences.Find(Text)[0].At, Flowchart);
        var file = System.Text.Json.Nodes.JsonNode.Parse(await app.Client.GetByteArrayAsync($"/api/journeys/{id}/export"))!;
        file["assets"]![0]!["visibility"] = "public";

        var imported = await app.Client.PostAsync("/api/journeys/import", new ByteArrayContent(Encoding.UTF8.GetBytes(file.ToJsonString())));

        Assert.Equal(HttpStatusCode.OK, imported.StatusCode);
        string copy = (await imported.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        Assert.Equal("personal", (await GetJsonAsync(app.Client, $"/api/journeys/{copy}/assets"))[0].GetProperty("visibility").GetString());
    }

    [Fact]
    public async Task An_export_carries_a_Diagram_with_where_it_was_found_and_an_import_keeps_both()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        int section = await WriteAsync(app, id, root, Text);
        var fences = MermaidFences.Find(Text);
        await ExtractAsync(app.Client, id, section, fences[1].At, Flowchart);
        await UploadAsync(app.Client, id, Images.Png);

        byte[] file = await app.Client.GetByteArrayAsync($"/api/journeys/{id}/export");
        using (var exported = JsonDocument.Parse(file))
        {
            Assert.Equal(DataVersion.Current, exported.RootElement.GetProperty("version").GetInt32());
            var part = exported.RootElement.GetProperty("assets").EnumerateArray().Single(a => a.GetProperty("kind").GetString() == "Diagram");
            Assert.Equal((Flowchart, JsonValueKind.Null), (part.GetProperty("text").GetString(), part.GetProperty("data").ValueKind));
            Assert.Equal((root, section, fences[1].At), (
                part.GetProperty("derivation").GetProperty("conceptId").GetString(), part.GetProperty("derivation").GetProperty("sectionId").GetInt32(),
                part.GetProperty("derivation").GetProperty("at").GetInt32()));
        }

        var imported = await app.Client.PostAsync("/api/journeys/import", new ByteArrayContent(file));
        Assert.Equal(HttpStatusCode.OK, imported.StatusCode);
        string copy = (await imported.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        string copyRoot = (await GetJsonAsync(app.Client, $"/api/journeys/{copy}")).GetProperty("rootId").GetString()!;
        var assets = await GetJsonAsync(app.Client, $"/api/journeys/{copy}/assets");
        Assert.Equal(["Diagram", "Image"], assets.EnumerateArray().Select(a => a.GetProperty("kind").GetString()));
        var diagram = assets[0];
        int copySection = (await GetJsonAsync(app.Client, $"/api/journeys/{copy}/concepts/{copyRoot}/sections"))[0].GetProperty("id").GetInt32();
        Assert.Equal((Flowchart, copyRoot, copySection, "Lava"), (
            diagram.GetProperty("text").GetString(), diagram.GetProperty("derivation").GetProperty("conceptId").GetString(),
            diagram.GetProperty("derivation").GetProperty("sectionId").GetInt32(), diagram.GetProperty("derivation").GetProperty("conceptName").GetString()));
        Assert.Equal([copyRoot], Uses(diagram));
        // The imported Section's occurrence is the Diagram already there.
        var again = await ExtractAsync(app.Client, copy, copySection, fences[1].At, Flowchart);
        Assert.Equal((HttpStatusCode.OK, diagram.GetProperty("id").GetString()), (again.StatusCode, (await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()));

        // A Diagram the server wouldn't draw isn't taken from a file.
        var tampered = System.Text.Json.Nodes.JsonNode.Parse(file)!;
        tampered["assets"]![0]!["text"] = "graph TD\nA-->B";
        var refused = await app.Client.PostAsync("/api/journeys/import", new ByteArrayContent(Encoding.UTF8.GetBytes(tampered.ToJsonString())));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("Mermaid", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_Diagram_stays_when_its_Section_is_written_afresh_brought_back_or_deleted()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        string obsidian = await IdOfAsync(app.Client, id, "Obsidian");
        int section = await WriteAsync(app, id, obsidian, Text);
        var fences = MermaidFences.Find(Text);
        string assetId = (await (await ExtractAsync(app.Client, id, section, fences[0].At, Flowchart)).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetString()!;
        await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/{assetId}/concepts/{root}", method: HttpMethod.Put);
        string concept = $"/api/journeys/{id}/concepts/{obsidian}";

        var refreshed = await app.Client.PostAsync($"{concept}/refresh", null);
        Assert.Contains("\"type\":\"done\"", await refreshed.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await app.Client.PostAsync($"{concept}/versions/1/restore", null)).StatusCode);
        var kept = await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/{assetId}");
        Assert.Equal([obsidian, root], Uses(kept));
        Assert.Equal(Flowchart, kept.GetProperty("text").GetString());
        Assert.Equal(Flowchart, await app.Client.GetStringAsync(kept.GetProperty("url").GetString()));

        Assert.Equal(HttpStatusCode.OK, (await app.Client.DeleteAsync(concept)).StatusCode);
        var left = await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/{assetId}");
        Assert.Equal([root], Uses(left));
        var from = left.GetProperty("derivation");
        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null, "Obsidian", 1), (
            from.GetProperty("conceptId").ValueKind, from.GetProperty("sectionId").ValueKind, from.GetProperty("conceptName").GetString(),
            from.GetProperty("version").GetInt32()));
        Assert.Equal(Flowchart, await app.Client.GetStringAsync(left.GetProperty("url").GetString()));

        // On a public link, a title named for a Concept the link doesn't show names only the Diagram's kind.
        await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/{assetId}/visibility", new { visibility = "public" }, HttpMethod.Put);
        string link = (await GetJsonAsync(app.Client, $"/api/journeys/{id}/public", method: HttpMethod.Put)).GetProperty("link").GetString()!;
        var shown = Assert.Single((await GetJsonAsync(Anyone(app), $"/api/public/{link[(link.LastIndexOf('/') + 1)..]}/assets")).EnumerateArray());
        Assert.Equal("Flowchart", shown.GetProperty("title").GetString());
    }

    [Fact]
    public async Task A_journey_with_as_many_Assets_as_it_may_keep_refuses_another_but_still_finds_those_kept()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        int section = await WriteAsync(app, id, root, Text);
        var fences = MermaidFences.Find(Text);
        string kept = (await (await ExtractAsync(app.Client, id, section, fences[0].At, Flowchart)).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetString()!;
        await AddDiagramsAsync(app, id, AssetLimits.MaxPerJourney - 1);

        var full = await ExtractAsync(app.Client, id, section, fences[1].At, Flowchart);
        Assert.Equal((HttpStatusCode.Conflict, "assetsFull"), (full.StatusCode, await CodeAsync(full)));
        // The occurrence already kept is still found, as often as it is asked for.
        for (int i = 0; i < 2; i++)
        {
            var again = await ExtractAsync(app.Client, id, section, fences[0].At, Flowchart);
            Assert.Equal((HttpStatusCode.OK, kept), (again.StatusCode, (await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()));
        }

        Assert.Equal(AssetLimits.MaxPerJourney, (await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets")).GetArrayLength());
    }

    [Fact]
    public async Task Diagrams_text_and_files_left_behind_count_toward_the_servers_room()
    {
        var app = await StartWithAdminAsync("--Assets:TotalMegabytes", "1");
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        int section = await WriteAsync(app, id, root, Text);
        var fences = MermaidFences.Find(Text);
        Assert.Equal(HttpStatusCode.Created, (await ExtractAsync(app.Client, id, section, fences[0].At, Flowchart)).StatusCode);
        int size = Encoding.UTF8.GetByteCount(Flowchart);
        // A file left behind fills the disk to one byte short of room for both Diagrams; only the kept Diagram's text,
        // which isn't on the disk, leaves no room for the second.
        var store = app.Services.GetRequiredService<AssetStore>();
        string left = Path.Combine(store.Folder, Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.GetDirectoryName(left)!);
        await File.WriteAllBytesAsync(left, new byte[store.TotalBytes - (2 * size) + 1]);

        var full = await ExtractAsync(app.Client, id, section, fences[1].At, Flowchart);
        Assert.Equal((HttpStatusCode.Conflict, "assetsFull"), (full.StatusCode, await CodeAsync(full)));
        Assert.Equal(HttpStatusCode.OK, (await ExtractAsync(app.Client, id, section, fences[0].At, Flowchart)).StatusCode);
        Assert.Single((await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets")).EnumerateArray());

        // With one byte more room, it is kept.
        await File.WriteAllBytesAsync(left, new byte[store.TotalBytes - (2 * size)]);
        Assert.Equal(HttpStatusCode.Created, (await ExtractAsync(app.Client, id, section, fences[1].At, Flowchart)).StatusCode);
    }

    [Fact]
    public async Task A_Diagram_whose_personal_Section_is_gone_stays_personal()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        string obsidian = await IdOfAsync(app.Client, id, "Obsidian");
        int section = await WriteAsync(app, id, obsidian, Text);
        await SetVisibilityAsync(app.Client, id, section, "personal");
        string assetId = (await (await ExtractAsync(app.Client, id, section, MermaidFences.Find(Text)[0].At, Flowchart)).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetString()!;
        await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/{assetId}/concepts/{root}", method: HttpMethod.Put);
        Assert.Equal(HttpStatusCode.OK, (await app.Client.DeleteAsync($"/api/journeys/{id}/concepts/{obsidian}")).StatusCode);

        var refused = await app.Client.PutAsJsonAsync($"/api/journeys/{id}/assets/{assetId}/visibility", new { visibility = "public" });

        Assert.Equal((HttpStatusCode.Conflict, "assetPersonalSource"), (refused.StatusCode, await CodeAsync(refused)));
        Assert.Equal("personal", (await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/{assetId}")).GetProperty("visibility").GetString());
    }

    [Fact]
    public async Task Where_an_imported_Diagram_was_found_is_held_to_the_rules_for_a_Sections_writer()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        int section = await WriteAsync(app, id, root, Text);
        await ExtractAsync(app.Client, id, section, MermaidFences.Find(Text)[0].At, Flowchart);
        byte[] file = await app.Client.GetByteArrayAsync($"/api/journeys/{id}/export");

        foreach (var (field, value) in new[] { ("model", "scripted\nmore"), ("model", "https://example.com"), ("provider", "a\u0007b"), ("model", new string('m', 101)) })
        {
            var tampered = System.Text.Json.Nodes.JsonNode.Parse(file)!;
            tampered["assets"]![0]!["derivation"]![field] = value;
            var refused = await app.Client.PostAsync("/api/journeys/import", new ByteArrayContent(Encoding.UTF8.GetBytes(tampered.ToJsonString())));
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        // An agent's name is tidied as an Asset's is, and the Version is the imported Section's.
        var tidied = System.Text.Json.Nodes.JsonNode.Parse(file)!;
        tidied["assets"]![0]!["derivation"]!["agent"] = "Field\u0007 notes";
        tidied["assets"]![0]!["derivation"]!["version"] = 7;
        var imported = await app.Client.PostAsync("/api/journeys/import", new ByteArrayContent(Encoding.UTF8.GetBytes(tidied.ToJsonString())));
        Assert.Equal(HttpStatusCode.OK, imported.StatusCode);
        string copy = (await imported.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        var from = (await GetJsonAsync(app.Client, $"/api/journeys/{copy}/assets"))[0].GetProperty("derivation");
        Assert.Equal(("Field notes", 1), (from.GetProperty("agent").GetString(), from.GetProperty("version").GetInt32()));
    }

    /// <summary>Gives the Concept a Section with this text, as if the model had written it, and says its id.</summary>
    private static async Task<int> WriteAsync(RunningApp app, string id, string conceptId, string text)
    {
        var sections = await GetJsonAsync(app.Client, $"/api/journeys/{id}/concepts/{conceptId}/sections");
        if (sections.GetArrayLength() == 0)
        {
            await ExploreAsync(app.Client, id, conceptId);
            sections = await GetJsonAsync(app.Client, $"/api/journeys/{id}/concepts/{conceptId}/sections");
        }

        int section = sections[0].GetProperty("id").GetInt32();
        await SetTextAsync(app, section, text);
        return section;
    }

    private static async Task SetTextAsync(RunningApp app, int section, string text)
    {
        using var scope = app.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<LapillosDb>().Set<Section>().Where(s => s.Id == section)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.Text, text));
    }

    /// <summary>Keeps this many more Diagrams in the journey, each with its own text.</summary>
    private static async Task AddDiagramsAsync(RunningApp app, string id, int count)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        var journey = Guid.Parse(id);
        var person = await db.Assets.Where(a => a.JourneyId == journey).Select(a => a.PersonId).FirstAsync();
        for (int i = 0; i < count; i++)
        {
            string text = $"flowchart LR\nA --> N{i}";
            db.Assets.Add(new JourneyAsset
            {
                JourneyId = journey,
                Kind = AssetKind.Diagram,
                Origin = AssetOrigin.Extraction,
                Title = $"Flowchart {i}",
                MediaType = DiagramTitles.MediaType,
                Size = Encoding.UTF8.GetByteCount(text),
                Sha256 = AssetStore.Hash(Encoding.UTF8.GetBytes(text)),
                Text = text,
                PersonId = person,
                AddedAt = DateTime.UtcNow,
            });
        }

        await db.SaveChangesAsync();
    }

    private static async Task<int> ModelCallsAsync(RunningApp app)
    {
        using var scope = app.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<LapillosDb>().ModelCalls.CountAsync();
    }

    private static Task<HttpResponseMessage> ExtractAsync(HttpClient client, string id, int sectionId, int at, string text, string? title = null) =>
        client.PostAsJsonAsync($"/api/journeys/{id}/assets/diagrams", new { sectionId, at, text, title });

    private static async Task SetVisibilityAsync(HttpClient client, string id, int section, string visibility) =>
        Assert.True((await client.PutAsJsonAsync($"/api/journeys/{id}/sections/{section}/visibility", new { visibility })).IsSuccessStatusCode);

    private static async Task UploadAsync(HttpClient client, string id, byte[] bytes)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new("image/png");
        form.Add(file, "file", "lava.png");
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsync($"/api/journeys/{id}/assets", form)).StatusCode);
    }

    private static List<string?> Uses(JsonElement asset) =>
        [.. asset.GetProperty("concepts").EnumerateArray().Select(c => c.GetProperty("id").GetString())];

    private static async Task<string> IdOfAsync(HttpClient client, string id, string name) =>
        (await GetJsonAsync(client, $"/api/journeys/{id}")).GetProperty("concepts").EnumerateArray()
            .First(c => c.GetProperty("name").GetString() == name).GetProperty("id").GetString()!;

    private async Task<RunningApp> StartWithAdminAsync(params string[] settings)
    {
        var app = await RunningApp.StartAsync(
            s => s.AddSingleton<ILoggerProvider>(logs),
            ["--SignIn:Mode", "Links", "--SignIn:PublicUrl", "http://127.0.0.1", .. settings]);
        apps.Add(app);
        string token = logs.Newest("SetupLink")!.Split('#')[1];
        await GetJsonAsync(app.Client, "/api/invites/accept", new { token, name = "Ada", email = "ada@example.com" });
        return app;
    }

    private async Task<HttpClient> AddPersonAsync(RunningApp app, string name, string email)
    {
        var made = await GetJsonAsync(app.Client, "/api/admin/invites", new { role = "reader" });
        var client = new HttpClient { BaseAddress = app.Client.BaseAddress };
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        clients.Add(client);
        await GetJsonAsync(client, "/api/invites/accept", new { token = made.GetProperty("link").GetString()!.Split('#')[1], name, email });
        return client;
    }

    private HttpClient Anyone(RunningApp app)
    {
        var client = new HttpClient { BaseAddress = app.Client.BaseAddress };
        clients.Add(client);
        return client;
    }

    private static async Task<(string Id, string Root)> StartJourneyAsync(HttpClient client, string concept)
    {
        var journey = await GetJsonAsync(client, "/api/journeys", new { concept });
        return (journey.GetProperty("id").GetString()!, journey.GetProperty("rootId").GetString()!);
    }

    private static async Task ShareAsync(HttpClient client, string id, string sharing) =>
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync($"/api/journeys/{id}/sharing", new { sharing })).StatusCode);

    private static async Task ExploreAsync(HttpClient client, string id, string concept)
    {
        var response = await client.PostAsync($"/api/journeys/{id}/concepts/{concept}/explore", null);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        Assert.Contains("\"type\":\"done\"", text, StringComparison.Ordinal);
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string address, object? body = null, HttpMethod? method = null)
    {
        using var request = new HttpRequestMessage(method ?? (body is null ? HttpMethod.Get : HttpMethod.Post), address);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        var response = await client.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}: {text}");
        return response.StatusCode == HttpStatusCode.NoContent ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();
}
