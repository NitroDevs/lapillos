using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lapillos.Tests;

/// <summary>
/// Assets kept with a journey (ADR 0024, issue 55): an image supplied through the api, linked with Concepts and unlinked,
/// kept when a branch goes, deleted only once the reader has been told what it supports, gone with its journey, held to the
/// journey's access and to its own visibility on a public link, and carried through export and import.
/// </summary>
public sealed class JourneyAssetTests : IAsyncDisposable
{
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
    public async Task One_image_is_listed_opened_and_linked_with_two_Concepts_then_unlinked_from_one()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        string obsidian = await IdOfAsync(app.Client, id, "Obsidian");

        var added = await UploadAsync(app.Client, id, Images.Png, "lava_flow-at-night.png", concepts: [root]);
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        var asset = await added.Content.ReadFromJsonAsync<JsonElement>();
        string assetId = asset.GetProperty("id").GetString()!;
        Assert.Equal("lava flow at night", asset.GetProperty("title").GetString());
        Assert.Equal(("image/png", 1, 1, "personal", "Image", "Upload"), (
            asset.GetProperty("mediaType").GetString(), asset.GetProperty("width").GetInt32(), asset.GetProperty("height").GetInt32(),
            asset.GetProperty("visibility").GetString(), asset.GetProperty("kind").GetString(), asset.GetProperty("origin").GetString()));
        Assert.Equal("Ada", asset.GetProperty("reader").GetString());
        Assert.Equal([root], Uses(asset));

        var linked = await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/{assetId}/concepts/{obsidian}", method: HttpMethod.Put);
        Assert.Equal([root, obsidian], Uses(linked));
        // Linking again changes nothing.
        Assert.Equal([root, obsidian], Uses(await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/{assetId}/concepts/{obsidian}", method: HttpMethod.Put)));

        var listed = await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets");
        Assert.Equal([assetId], listed.EnumerateArray().Select(a => a.GetProperty("id").GetString()));
        Assert.Single((await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets?concept={obsidian}")).EnumerateArray());
        string pumice = await IdOfAsync(app.Client, id, "Pumice");
        Assert.Empty((await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets?concept={pumice}")).EnumerateArray());

        var file = await app.Client.GetAsync(listed[0].GetProperty("url").GetString());
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.Equal("image/png", file.Content.Headers.ContentType!.MediaType);
        Assert.Equal("nosniff", file.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal(Images.Png, await file.Content.ReadAsByteArrayAsync());
        using (var again = new HttpRequestMessage(HttpMethod.Get, listed[0].GetProperty("url").GetString()))
        {
            again.Headers.IfNoneMatch.Add(file.Headers.ETag!);
            Assert.Equal(HttpStatusCode.NotModified, (await app.Client.SendAsync(again)).StatusCode);
        }

        var unlinked = await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/{assetId}/concepts/{root}", method: HttpMethod.Delete);
        Assert.Equal([obsidian], Uses(unlinked));
        Assert.Equal([obsidian], Uses(await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/{assetId}")));
        // Unlinking again changes nothing, and a Concept not in the journey isn't found.
        Assert.Equal([obsidian], Uses(await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/{assetId}/concepts/{root}", method: HttpMethod.Delete)));
        var unknown = await app.Client.DeleteAsync($"/api/journeys/{id}/assets/{assetId}/concepts/c99999");
        Assert.Equal((HttpStatusCode.NotFound, "conceptNotFound"), (unknown.StatusCode, await CodeAsync(unknown)));
    }

    [Fact]
    public async Task What_isnt_a_real_image_or_is_too_large_is_refused_and_nothing_is_kept()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");

        var svg = await UploadAsync(app.Client, id, Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>"), "lava.png");
        Assert.Equal((HttpStatusCode.BadRequest, "notAnImage"), (svg.StatusCode, await CodeAsync(svg)));
        // A PNG's start with nothing after it.
        var cut = await UploadAsync(app.Client, id, Images.Png[..40]);
        Assert.Equal((HttpStatusCode.BadRequest, "notAnImage"), (cut.StatusCode, await CodeAsync(cut)));
        var large = await UploadAsync(app.Client, id, Images.PngOf(AssetLimits.MaxBytes + 1));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, large.StatusCode);
        var titled = await UploadAsync(app.Client, id, Images.Png, title: "See https://example.com/lava");
        Assert.Equal((HttpStatusCode.BadRequest, "assetTitleInvalid"), (titled.StatusCode, await CodeAsync(titled)));
        var nowhere = await UploadAsync(app.Client, id, Images.Png, concepts: [root, "c99999"]);
        Assert.Equal((HttpStatusCode.NotFound, "conceptNotFound"), (nowhere.StatusCode, await CodeAsync(nowhere)));
        var json = await app.Client.PostAsJsonAsync($"/api/journeys/{id}/assets", new { file = "lava" });
        Assert.Equal((HttpStatusCode.BadRequest, "assetFileMissing"), (json.StatusCode, await CodeAsync(json)));
        // A form cut short of its last boundary, and one that doesn't say its boundary.
        foreach (string type in new[] { "multipart/form-data; boundary=b", "multipart/form-data", "multipart/form-data; boundary=\"\"" })
        {
            using var form = new StringContent("--b\r\nContent-Disposition: form-data; name=\"file\"; filename=\"a.png\"\r\n\r\nlava");
            form.Headers.Remove("Content-Type");
            Assert.True(form.Headers.TryAddWithoutValidation("Content-Type", type));
            var cutShort = await app.Client.PostAsync($"/api/journeys/{id}/assets", form);
            Assert.Equal((HttpStatusCode.BadRequest, "assetFileMissing"), (cutShort.StatusCode, await CodeAsync(cutShort)));
        }

        Assert.Empty((await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets")).EnumerateArray());
        Assert.False(Directory.Exists(app.Services.GetRequiredService<AssetStore>().Folder)
            && Directory.EnumerateFiles(app.Services.GetRequiredService<AssetStore>().Folder, "*", SearchOption.AllDirectories).Any());
    }

    [Fact]
    public async Task A_PDF_is_kept_as_a_Document_by_its_bytes_and_sent_only_as_a_PDF()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        byte[] pdf = Pdfs.Plain();

        // Named as an image and sent as one: what it is comes from its bytes.
        var added = await UploadAsync(app.Client, id, pdf, "field_notes-2026.png", concepts: [root]);
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        var asset = await added.Content.ReadFromJsonAsync<JsonElement>();
        string assetId = asset.GetProperty("id").GetString()!;
        Assert.Equal(("Document", "application/pdf", pdf.Length, 0, 0, "personal", "field notes 2026"), (
            asset.GetProperty("kind").GetString(), asset.GetProperty("mediaType").GetString(), asset.GetProperty("size").GetInt64(),
            asset.GetProperty("width").GetInt32(), asset.GetProperty("height").GetInt32(), asset.GetProperty("visibility").GetString(),
            asset.GetProperty("title").GetString()));
        Assert.Equal([root], Uses(asset));
        Assert.Equal($"/api/journeys/{id}/assets/{assetId}/file", asset.GetProperty("url").GetString());

        var file = await app.Client.GetAsync(asset.GetProperty("url").GetString());
        Assert.Equal((HttpStatusCode.OK, "application/pdf"), (file.StatusCode, file.Content.Headers.ContentType!.MediaType));
        Assert.Equal("nosniff", file.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Contains("sandbox", file.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
        Assert.Equal(("inline", $"{Guid.Parse(assetId):N}.pdf"), (file.Content.Headers.ContentDisposition!.DispositionType,
            file.Content.Headers.ContentDisposition.FileNameStar));
        Assert.Equal(pdf, await file.Content.ReadAsByteArrayAsync());
        // Its file is kept outside the web root, named by its id alone.
        string path = app.Services.GetRequiredService<AssetStore>().PathOf(Guid.Parse(id), Guid.Parse(assetId));
        Assert.Equal(pdf, await File.ReadAllBytesAsync(path));

        // An image named as a PDF stays an image, and one with no name or title is called for its kind.
        var image = await UploadAsync(app.Client, id, Images.Png, "lava.pdf");
        Assert.Equal("Image", (await image.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("kind").GetString());
        var unnamed = await (await UploadAsync(app.Client, id, Pdfs.Compressed(), ".pdf")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(("Document", "Document"), (unnamed.GetProperty("kind").GetString(), unnamed.GetProperty("title").GetString()));

        // Deleting it deletes its file.
        Assert.Equal(HttpStatusCode.OK, (await app.Client.DeleteAsync($"/api/journeys/{id}/assets/{assetId}?uses=1")).StatusCode);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task A_damaged_encrypted_or_too_large_PDF_is_refused_saying_why_and_nothing_is_kept()
    {
        var app = await StartWithAdminAsync();
        var (id, _) = await StartJourneyAsync(app.Client, "Lava");

        var cut = await UploadAsync(app.Client, id, Pdfs.Plain()[..200], "notes.pdf");
        Assert.Equal((HttpStatusCode.BadRequest, "documentInvalid"), (cut.StatusCode, await CodeAsync(cut)));
        var locked = await UploadAsync(app.Client, id, Pdfs.Plain(trailer: "/Encrypt 9 0 R"), "notes.pdf");
        Assert.Equal((HttpStatusCode.BadRequest, "documentEncrypted"), (locked.StatusCode, await CodeAsync(locked)));
        var large = await UploadAsync(app.Client, id, Pdfs.OfSize(AssetLimits.MaxBytes + 1), "notes.pdf");
        Assert.Equal((HttpStatusCode.RequestEntityTooLarge, "assetTooLarge"), (large.StatusCode, await CodeAsync(large)));
        var text = await UploadAsync(app.Client, id, "Notes on lava"u8.ToArray(), "notes.pdf");
        Assert.Equal((HttpStatusCode.BadRequest, "notAnImage"), (text.StatusCode, await CodeAsync(text)));

        Assert.Empty((await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets")).EnumerateArray());
        Assert.False(Directory.Exists(app.Services.GetRequiredService<AssetStore>().Folder)
            && Directory.EnumerateFiles(app.Services.GetRequiredService<AssetStore>().Folder, "*", SearchOption.AllDirectories).Any());

        // One of exactly the most a file may be is kept.
        Assert.Equal(HttpStatusCode.Created, (await UploadAsync(app.Client, id, Pdfs.OfSize(AssetLimits.MaxBytes), "notes.pdf")).StatusCode);
    }

    [Fact]
    public async Task A_PDF_is_read_supplied_and_shown_publicly_only_as_the_journey_and_its_owner_allow()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        string pdf = await AddAsync(app.Client, id, Pdfs.Plain(), "Field notes", [root]);

        Assert.Equal(HttpStatusCode.NotFound, (await bea.GetAsync($"/api/journeys/{id}/assets/{pdf}/file")).StatusCode);
        await ShareAsync(app.Client, id, "read");
        Assert.Equal(HttpStatusCode.OK, (await bea.GetAsync($"/api/journeys/{id}/assets/{pdf}/file")).StatusCode);
        var readOnly = await UploadAsync(bea, id, Pdfs.Plain(), "hers.pdf");
        Assert.Equal((HttpStatusCode.Forbidden, "readOnly"), (readOnly.StatusCode, await CodeAsync(readOnly)));

        // A lock keeps others from adding one while it holds.
        await ShareAsync(app.Client, id, "edit");
        await GetJsonAsync(app.Client, $"/api/journeys/{id}/lock", new { }, HttpMethod.Put);
        var locked = await UploadAsync(bea, id, Pdfs.Plain(), "hers.pdf");
        Assert.Equal(HttpStatusCode.Locked, locked.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.DeleteAsync($"/api/journeys/{id}/lock")).StatusCode);
        string hers = await AddAsync(bea, id, Pdfs.Compressed(), "Her notes", [root]);
        Assert.Equal("Bea", (await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/{hers}")).GetProperty("reader").GetString());

        string link = (await GetJsonAsync(app.Client, $"/api/journeys/{id}/public", method: HttpMethod.Put)).GetProperty("link").GetString()!;
        string token = link[(link.LastIndexOf('/') + 1)..];
        var anyone = Anyone(app);
        Assert.Empty((await GetJsonAsync(anyone, $"/api/public/{token}/assets")).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await anyone.GetAsync($"/api/public/{token}/assets/{pdf}/file")).StatusCode);
        await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/{pdf}/visibility", new { visibility = "public" }, HttpMethod.Put);
        var shown = Assert.Single((await GetJsonAsync(anyone, $"/api/public/{token}/assets")).EnumerateArray());
        Assert.Equal((pdf, "Document", JsonValueKind.Null), (shown.GetProperty("id").GetString(), shown.GetProperty("kind").GetString(),
            shown.GetProperty("reader").ValueKind));
        var file = await anyone.GetAsync(shown.GetProperty("url").GetString());
        Assert.Equal((HttpStatusCode.OK, "application/pdf"), (file.StatusCode, file.Content.Headers.ContentType!.MediaType));
        Assert.Equal(HttpStatusCode.NotFound, (await anyone.GetAsync($"/api/public/{token}/assets/{hers}/file")).StatusCode);
    }

    [Fact]
    public async Task A_deleted_branch_leaves_the_Asset_and_deleting_it_first_says_what_it_supports()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        string obsidian = await IdOfAsync(app.Client, id, "Obsidian");
        string pumice = await IdOfAsync(app.Client, id, "Pumice");
        string assetId = await AddAsync(app.Client, id, concepts: [obsidian, pumice]);
        var store = app.Services.GetRequiredService<AssetStore>();

        Assert.Equal(HttpStatusCode.OK, (await app.Client.DeleteAsync($"/api/journeys/{id}/concepts/{obsidian}")).StatusCode);
        Assert.Equal([pumice], Uses(await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/{assetId}")));

        var asked = await app.Client.DeleteAsync($"/api/journeys/{id}/assets/{assetId}");
        var told = await asked.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal((HttpStatusCode.Conflict, "assetInUse"), (asked.StatusCode, told.GetProperty("code").GetString()));
        Assert.Equal(["Pumice"], told.GetProperty("concepts").EnumerateArray().Select(c => c.GetProperty("name").GetString()));
        // A count the reader was given before something changed isn't enough.
        Assert.Equal(HttpStatusCode.Conflict, (await app.Client.DeleteAsync($"/api/journeys/{id}/assets/{assetId}?uses=2")).StatusCode);
        Assert.True(File.Exists(store.PathOf(Guid.Parse(id), Guid.Parse(assetId))));

        var deleted = await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/{assetId}?uses=1", method: HttpMethod.Delete);
        Assert.Equal([pumice], deleted.GetProperty("unlinked").EnumerateArray().Select(c => c.GetProperty("id").GetString()));
        Assert.False(File.Exists(store.PathOf(Guid.Parse(id), Guid.Parse(assetId))));
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync($"/api/journeys/{id}/assets/{assetId}")).StatusCode);

        // One that supports nothing goes at once.
        string loose = await AddAsync(app.Client, id);
        Assert.Equal(HttpStatusCode.OK, (await app.Client.DeleteAsync($"/api/journeys/{id}/assets/{loose}")).StatusCode);
    }

    [Fact]
    public async Task Deleting_the_journey_deletes_its_Assets_and_their_files()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        var (other, _) = await StartJourneyAsync(app.Client, "Basalt");
        string assetId = await AddAsync(app.Client, id, concepts: [root]);
        string kept = await AddAsync(app.Client, other);
        var store = app.Services.GetRequiredService<AssetStore>();

        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.DeleteAsync($"/api/journeys/{id}")).StatusCode);

        Assert.False(File.Exists(store.PathOf(Guid.Parse(id), Guid.Parse(assetId))));
        Assert.False(Directory.Exists(Path.GetDirectoryName(store.PathOf(Guid.Parse(id), Guid.Parse(assetId)))));
        Assert.True(File.Exists(store.PathOf(Guid.Parse(other), Guid.Parse(kept))));
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        Assert.Equal([Guid.Parse(kept)], await db.Assets.Select(a => a.Id).ToListAsync());
        Assert.Empty(await db.Set<Association>().ToListAsync());
    }

    [Fact]
    public async Task Others_read_Assets_as_they_read_the_journey_and_change_them_only_where_they_may()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        string ada = await AddAsync(app.Client, id, concepts: [root]);

        Assert.Equal(HttpStatusCode.NotFound, (await bea.GetAsync($"/api/journeys/{id}/assets")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bea.GetAsync($"/api/journeys/{id}/assets/{ada}/file")).StatusCode);

        await ShareAsync(app.Client, id, "read");
        Assert.Single((await GetJsonAsync(bea, $"/api/journeys/{id}/assets")).EnumerateArray());
        Assert.Equal(HttpStatusCode.OK, (await bea.GetAsync($"/api/journeys/{id}/assets/{ada}/file")).StatusCode);
        var readOnly = await UploadAsync(bea, id, Images.Png);
        Assert.Equal((HttpStatusCode.Forbidden, "readOnly"), (readOnly.StatusCode, await CodeAsync(readOnly)));
        Assert.Equal(HttpStatusCode.Forbidden, (await bea.PutAsync($"/api/journeys/{id}/assets/{ada}/concepts/{root}", null)).StatusCode);

        await ShareAsync(app.Client, id, "edit");
        string hers = await AddAsync(bea, id, concepts: [root]);
        Assert.Equal("Bea", (await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/{hers}")).GetProperty("reader").GetString());
        var notHers = await bea.DeleteAsync($"/api/journeys/{id}/assets/{ada}?uses=1");
        Assert.Equal((HttpStatusCode.Forbidden, "assetNotYours"), (notHers.StatusCode, await CodeAsync(notHers)));
        var notHersToName = await bea.PutAsJsonAsync($"/api/journeys/{id}/assets/{ada}/title", new { title = "Mine" });
        Assert.Equal((HttpStatusCode.Forbidden, "assetNotYours"), (notHersToName.StatusCode, await CodeAsync(notHersToName)));
        // Whoever supplied it may name it, and so may the owner.
        Assert.Equal(HttpStatusCode.OK, (await bea.PutAsJsonAsync($"/api/journeys/{id}/assets/{hers}/title", new { title = "Bea's" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.Client.PutAsJsonAsync($"/api/journeys/{id}/assets/{hers}/title", new { title = "A crater" })).StatusCode);
        Assert.Equal("A crater", (await GetJsonAsync(bea, $"/api/journeys/{id}/assets/{hers}")).GetProperty("title").GetString());
        var visibility = await bea.PutAsJsonAsync($"/api/journeys/{id}/assets/{hers}/visibility", new { visibility = "public" });
        Assert.Equal((HttpStatusCode.Forbidden, "ownerOnly"), (visibility.StatusCode, await CodeAsync(visibility)));
        Assert.Equal(HttpStatusCode.OK, (await bea.DeleteAsync($"/api/journeys/{id}/assets/{hers}?uses=1")).StatusCode);
        // The owner may delete what anyone supplied.
        string again = await AddAsync(bea, id);
        Assert.Equal(HttpStatusCode.OK, (await app.Client.DeleteAsync($"/api/journeys/{id}/assets/{again}")).StatusCode);
        // An Asset of one journey isn't found through another.
        var (other, _) = await StartJourneyAsync(app.Client, "Basalt");
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync($"/api/journeys/{other}/assets/{ada}/file")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.PutAsync($"/api/journeys/{other}/assets/{ada}/concepts/{root}", null)).StatusCode);
    }

    [Fact]
    public async Task A_public_link_shows_only_public_Assets_with_only_the_Concepts_it_shows()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        string obsidian = await IdOfAsync(app.Client, id, "Obsidian");
        string shown = await AddAsync(app.Client, id, concepts: [root, obsidian]);
        // Linked only with an unexplored Concept, which the public map doesn't show.
        string hidden = await AddAsync(app.Client, id, concepts: [obsidian]);
        string link = (await GetJsonAsync(app.Client, $"/api/journeys/{id}/public", method: HttpMethod.Put)).GetProperty("link").GetString()!;
        string token = link[(link.LastIndexOf('/') + 1)..];
        var anyone = Anyone(app);

        Assert.Empty((await GetJsonAsync(anyone, $"/api/public/{token}/assets")).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await anyone.GetAsync($"/api/public/{token}/assets/{shown}/file")).StatusCode);

        foreach (string asset in new[] { shown, hidden })
        {
            Assert.Equal("public", (await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/{asset}/visibility", new { visibility = "public" }, HttpMethod.Put))
                .GetProperty("visibility").GetString());
        }

        var listed = await GetJsonAsync(anyone, $"/api/public/{token}/assets");
        var only = Assert.Single(listed.EnumerateArray());
        Assert.Equal(shown, only.GetProperty("id").GetString());
        Assert.Equal([root], Uses(only));
        Assert.Equal(JsonValueKind.Null, only.GetProperty("reader").ValueKind);
        Assert.Equal($"/api/public/{token}/assets/{shown}/file", only.GetProperty("url").GetString());
        var file = await anyone.GetAsync(only.GetProperty("url").GetString());
        Assert.Equal((HttpStatusCode.OK, "image/png"), (file.StatusCode, file.Content.Headers.ContentType!.MediaType));
        Assert.Equal(HttpStatusCode.NotFound, (await anyone.GetAsync($"/api/public/{token}/assets/{hidden}/file")).StatusCode);
        // The app's own address needs a signed-in Person who may read the journey.
        Assert.NotEqual(HttpStatusCode.OK, (await anyone.GetAsync($"/api/journeys/{id}/assets/{shown}/file")).StatusCode);

        // The journey's address on the Public list shows the same Asset and file, at an address of its own that ends with
        // the listing, while the public link's goes on.
        await GetJsonAsync(app.Client, $"/api/journeys/{id}/public/listed", method: HttpMethod.Put);
        string address = Assert.Single((await GetJsonAsync(anyone, "/api/public/journeys")).GetProperty("journeys").EnumerateArray()).GetProperty("link").GetString()!;
        var onList = Assert.Single((await GetJsonAsync(anyone, $"/api/public/{address[(address.LastIndexOf('/') + 1)..]}/assets")).EnumerateArray());
        Assert.Equal(shown, onList.GetProperty("id").GetString());
        string listedFile = onList.GetProperty("url").GetString()!, linkedFile = only.GetProperty("url").GetString()!;
        Assert.DoesNotContain(token, listedFile);
        Assert.Equal(await anyone.GetByteArrayAsync(linkedFile), await anyone.GetByteArrayAsync(listedFile));
        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.DeleteAsync($"/api/journeys/{id}/public/listed")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anyone.GetAsync(listedFile)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anyone.GetAsync(linkedFile)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.DeleteAsync($"/api/journeys/{id}/public")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anyone.GetAsync($"/api/public/{token}/assets")).StatusCode);
    }

    [Fact]
    public async Task An_export_carries_permitted_Assets_with_their_links_and_an_import_keeps_them()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        string obsidian = await IdOfAsync(app.Client, id, "Obsidian");
        string personal = await AddAsync(app.Client, id, Images.Gif, "Night flow", [root, obsidian]);
        string shared = await AddAsync(app.Client, id, Images.WebP, "Cooled flow", [root]);
        await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/{shared}/visibility", new { visibility = "public" }, HttpMethod.Put);

        byte[] file = await app.Client.GetByteArrayAsync($"/api/journeys/{id}/export");
        using (var document = JsonDocument.Parse(file))
        {
            var assets = document.RootElement.GetProperty("assets");
            Assert.Equal(DataVersion.Current, document.RootElement.GetProperty("version").GetInt32());
            Assert.Equal(["Night flow", "Cooled flow"], assets.EnumerateArray().Select(a => a.GetProperty("title").GetString()));
            Assert.Equal(Images.Gif, Convert.FromBase64String(assets[0].GetProperty("data").GetString()!));
            Assert.Equal(2, assets[0].GetProperty("conceptIds").GetArrayLength());
        }

        using (var without = JsonDocument.Parse(await app.Client.GetByteArrayAsync($"/api/journeys/{id}/export?personalText=false")))
        {
            Assert.Equal(["Cooled flow"], without.RootElement.GetProperty("assets").EnumerateArray().Select(a => a.GetProperty("title").GetString()));
        }

        var imported = await app.Client.PostAsync("/api/journeys/import", new ByteArrayContent(file));
        Assert.Equal(HttpStatusCode.OK, imported.StatusCode);
        string copy = (await imported.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        var copied = await GetJsonAsync(app.Client, $"/api/journeys/{copy}/assets");
        Assert.Equal(["Night flow", "Cooled flow"], copied.EnumerateArray().Select(a => a.GetProperty("title").GetString()));
        Assert.Equal(["Lava", "Obsidian"], copied[0].GetProperty("concepts").EnumerateArray().Select(c => c.GetProperty("name").GetString()));
        Assert.Equal(["personal", "public"], copied.EnumerateArray().Select(a => a.GetProperty("visibility").GetString()));
        Assert.Equal(Images.Gif, await app.Client.GetByteArrayAsync(copied[0].GetProperty("url").GetString()));
        Assert.NotEqual(personal, copied[0].GetProperty("id").GetString());

        // An image that isn't one is refused, whatever the file says it is.
        string tampered = Encoding.UTF8.GetString(file).Replace(Convert.ToBase64String(Images.Gif), Convert.ToBase64String(Encoding.UTF8.GetBytes("<svg/>")), StringComparison.Ordinal);
        var refused = await app.Client.PostAsync("/api/journeys/import", new ByteArrayContent(Encoding.UTF8.GetBytes(tampered)));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("$.assets[0]", await refused.Content.ReadAsStringAsync());
        var nothing = await app.Client.PostAsync("/api/journeys/import", new ByteArrayContent(Encoding.UTF8.GetBytes(
            Encoding.UTF8.GetString(file).Replace("\"assets\": [", "\"assets\": [null, ", StringComparison.Ordinal))));
        Assert.Equal(HttpStatusCode.BadRequest, nothing.StatusCode);
        Assert.Contains("$.assets[0]", await nothing.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task An_export_carries_a_PDF_whole_and_an_import_takes_it_only_as_the_server_would()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        byte[] pdf = Pdfs.Compressed();
        await AddAsync(app.Client, id, pdf, "Field notes", [root]);

        byte[] file = await app.Client.GetByteArrayAsync($"/api/journeys/{id}/export");
        using (var document = JsonDocument.Parse(file))
        {
            var exported = Assert.Single(document.RootElement.GetProperty("assets").EnumerateArray());
            Assert.Equal(("Document", "application/pdf"), (exported.GetProperty("kind").GetString(), exported.GetProperty("mediaType").GetString()));
            Assert.Equal(pdf, Convert.FromBase64String(exported.GetProperty("data").GetString()!));
        }

        Assert.Empty(JsonDocument.Parse(await app.Client.GetByteArrayAsync($"/api/journeys/{id}/export?personalText=false"))
            .RootElement.GetProperty("assets").EnumerateArray());

        var imported = await app.Client.PostAsync("/api/journeys/import", new ByteArrayContent(file));
        Assert.Equal(HttpStatusCode.OK, imported.StatusCode);
        string copy = (await imported.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        var copied = Assert.Single((await GetJsonAsync(app.Client, $"/api/journeys/{copy}/assets")).EnumerateArray());
        Assert.Equal(("Document", "application/pdf", "personal", "Lava"), (copied.GetProperty("kind").GetString(),
            copied.GetProperty("mediaType").GetString(), copied.GetProperty("visibility").GetString(),
            copied.GetProperty("concepts")[0].GetProperty("name").GetString()));
        Assert.Equal(pdf, await app.Client.GetByteArrayAsync(copied.GetProperty("url").GetString()));

        // Its bytes are checked again, whatever the file says: damaged, encrypted, or an image said to be a Document.
        string text = Encoding.UTF8.GetString(file);
        foreach (byte[] instead in new[] { pdf[..100], Pdfs.Plain(trailer: "/Encrypt 9 0 R"), Images.Png })
        {
            var refused = await app.Client.PostAsync("/api/journeys/import", new ByteArrayContent(Encoding.UTF8.GetBytes(
                text.Replace(Convert.ToBase64String(pdf), Convert.ToBase64String(instead), StringComparison.Ordinal))));
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("$.assets[0]", await refused.Content.ReadAsStringAsync());
        }

        // Nor is a PDF taken as an image.
        var said = await app.Client.PostAsync("/api/journeys/import", new ByteArrayContent(Encoding.UTF8.GetBytes(
            text.Replace("\"kind\": \"Document\"", "\"kind\": \"Image\"", StringComparison.Ordinal))));
        Assert.Equal(HttpStatusCode.BadRequest, said.StatusCode);
    }

    [Fact]
    public async Task An_Asset_whose_file_is_missing_says_so_is_exported_without_it_and_is_named_when_an_import_leaves_it_out()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        string kept = await AddAsync(app.Client, id, Images.Png, "Kept", [root]);
        string lost = await AddAsync(app.Client, id, Images.Gif, "Lost", [root]);
        File.Delete(app.Services.GetRequiredService<AssetStore>().PathOf(Guid.Parse(id), Guid.Parse(lost)));
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync($"/api/journeys/{id}/assets/{lost}/file")).StatusCode);

        var listed = await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets");
        Assert.False(listed[0].TryGetProperty("fileMissing", out _));
        Assert.True(listed[1].GetProperty("fileMissing").GetBoolean());
        Assert.True((await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/{lost}")).GetProperty("fileMissing").GetBoolean());

        byte[] file = await app.Client.GetByteArrayAsync($"/api/journeys/{id}/export");
        using (var document = JsonDocument.Parse(file))
        {
            var assets = document.RootElement.GetProperty("assets");
            Assert.Equal(["Kept", "Lost"], assets.EnumerateArray().Select(a => a.GetProperty("title").GetString()));
            Assert.Equal(JsonValueKind.Null, assets[1].GetProperty("data").ValueKind);
        }

        var imported = await app.Client.PostAsync("/api/journeys/import", new ByteArrayContent(file));
        Assert.Equal(HttpStatusCode.OK, imported.StatusCode);
        var answer = await imported.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(["Lost"], answer.GetProperty("assetsLeftOut").EnumerateArray().Select(t => t.GetString()));
        string copy = answer.GetProperty("id").GetString()!;
        Assert.Equal(["Kept"], (await GetJsonAsync(app.Client, $"/api/journeys/{copy}/assets")).EnumerateArray().Select(a => a.GetProperty("title").GetString()));
        Assert.NotEqual(kept, (await GetJsonAsync(app.Client, $"/api/journeys/{copy}/assets"))[0].GetProperty("id").GetString());

        // One cut short, as by a full disk, is as good as missing: its export still imports.
        await File.WriteAllBytesAsync(app.Services.GetRequiredService<AssetStore>().PathOf(Guid.Parse(id), Guid.Parse(kept)), Images.Png[..20]);
        var cut = await app.Client.PostAsync("/api/journeys/import", new ByteArrayContent(await app.Client.GetByteArrayAsync($"/api/journeys/{id}/export")));
        Assert.Equal(["Kept", "Lost"], (await cut.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("assetsLeftOut").EnumerateArray().Select(t => t.GetString()));
    }

    [Fact]
    public async Task The_servers_room_for_Assets_is_kept_to()
    {
        var app = await StartWithAdminAsync("--Assets:TotalMegabytes", "1");
        var (id, _) = await StartJourneyAsync(app.Client, "Lava");

        Assert.Equal(HttpStatusCode.Created, (await UploadAsync(app.Client, id, Images.PngOf(700 * 1024))).StatusCode);
        var full = await UploadAsync(app.Client, id, Images.PngOf(400 * 1024));
        Assert.Equal((HttpStatusCode.Conflict, "assetsFull"), (full.StatusCode, await CodeAsync(full)));
        Assert.Single((await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets")).EnumerateArray());
    }

    [Fact]
    public async Task A_file_left_behind_still_counts_toward_the_servers_room()
    {
        var app = await StartWithAdminAsync("--Assets:TotalMegabytes", "1");
        var (id, _) = await StartJourneyAsync(app.Client, "Lava");
        var store = app.Services.GetRequiredService<AssetStore>();
        string left = Path.Combine(store.Folder, Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.GetDirectoryName(left)!);
        await File.WriteAllBytesAsync(left, new byte[700 * 1024]);

        var full = await UploadAsync(app.Client, id, Images.PngOf(400 * 1024));
        Assert.Equal((HttpStatusCode.Conflict, "assetsFull"), (full.StatusCode, await CodeAsync(full)));
    }

    [Fact]
    public async Task A_server_wont_start_with_room_for_Assets_it_cant_use()
    {
        var refused = await Assert.ThrowsAsync<SettingsException>(() => RunningApp.StartAsync("--Assets:TotalMegabytes", "lots"));
        Assert.Contains("Assets:TotalMegabytes", refused.Message);
    }

    // Helpers.

    private static List<string?> Uses(JsonElement asset) =>
        [.. asset.GetProperty("concepts").EnumerateArray().Select(c => c.GetProperty("id").GetString())];

    private static async Task<string> AddAsync(
        HttpClient client, string id, byte[]? image = null, string? title = null, string[]? concepts = null)
    {
        var added = await UploadAsync(client, id, image ?? Images.Png, title: title, concepts: concepts ?? []);
        Assert.True(added.StatusCode == HttpStatusCode.Created, await added.Content.ReadAsStringAsync());
        return (await added.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
    }

    private static async Task<HttpResponseMessage> UploadAsync(
        HttpClient client, string id, byte[] bytes, string fileName = "lava.png", string? title = null, string[]? concepts = null)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        // What the browser says it is counts for nothing.
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(file, "file", fileName);
        if (title is not null)
        {
            form.Add(new StringContent(title), "title");
        }

        foreach (string concept in concepts ?? [])
        {
            form.Add(new StringContent(concept), "concept");
        }

        var response = await client.PostAsync($"/api/journeys/{id}/assets", form);
        await response.Content.LoadIntoBufferAsync();
        return response;
    }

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
        Assert.Contains("\"type\":\"done\"", text);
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

/// <summary>Small real images of each kind taken, and a PNG of any size.</summary>
internal static class Images
{
    public static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    /// <summary>The rest, 2 by 1 pixels each, as an image library writes them.</summary>
    public static readonly byte[] Gif = Convert.FromBase64String("R0lGODdhAgABAIEAAMg8FAAAAAAAAAAAACwAAAAAAgABAAAIBQABAAgIADs=");

    public static readonly byte[] WebP = Convert.FromBase64String("UklGRh4AAABXRUJQVlA4TBEAAAAvAQAAAAdQniKXov+BiOh/AAA=");

    public static readonly byte[] WebPLossy = Convert.FromBase64String(
        "UklGRjoAAABXRUJQVlA4IC4AAADQAQCdASoCAAEAAUAmJaACdLoB+AADsAD+7tPf/mwK5rn3+//bQ/rQ/rQ/6UAA");

    /// <summary>With an extended header and transparency.</summary>
    public static readonly byte[] WebPExtended = Convert.FromBase64String(
        "UklGRlgAAABXRUJQVlA4WAoAAAAQAAAAAQAAAAAAQUxQSAMAAAAAgIAAVlA4IC4AAADQAQCdASoCAAEAAUAmJaACdLoB+AADsAD+7tPf/mwK5rn3+//bQ/rQ/rQ/6UAA");

    public static readonly byte[] Jpeg = Convert.FromBase64String(
        "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAYEBQYFBAYGBQYHBwYIChAKCgkJChQODwwQFxQYGBcUFhYaHSUfGhsjHBYWICwgIyYnKSopGR8tMC0oMCUoKSj/" +
        "2wBDAQcHBwoIChMKChMoGhYaKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCgoKCj/wAARCAABAAIDASIAAhEBAxEB/8QA" +
        "HwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkK" +
        "FhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXG" +
        "x8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAEC" +
        "AxEEBSExBhJBUQdhcRMiMoEIFEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOE" +
        "hYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwDlqKKK+NP1" +
        "M//Z");

    /// <summary>A 1 by 1 PNG of exactly this many bytes, padded with an image data chunk that no checker reads into.</summary>
    public static byte[] PngOf(int size)
    {
        // The signature, the header chunk, an image data chunk and the end chunk: 8 + 25 + 12 + 12 bytes besides the data.
        int data = size - 57;
        byte[] bytes = new byte[size];
        Png.AsSpan(0, 33).CopyTo(bytes);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(33), data);
        "IDAT"u8.CopyTo(bytes.AsSpan(37));
        Png.AsSpan(Png.Length - 12).CopyTo(bytes.AsSpan(size - 12));
        return bytes;
    }
}
