using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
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
/// Citing a PDF kept with a journey (ADR 0026, issue 60): a Question answered from the PDFs a reader chose, with each
/// Passage's page, refused without a Model Call when one has no text; who may ask; and that neither the answer, its
/// Passages nor the PDF's title leaves the journey where personal text doesn't.
/// </summary>
public sealed class SuppliedDocumentTests : IAsyncLifetime
{
    private const string Secret = "The Larkspur survey measured the basalt columns at Hollow Point in spring.";

    private readonly LogRecorder logs = new();
    private readonly ConcurrentQueue<string> prompts = new();
    /// <summary>What the model was asked to name or sum up.</summary>
    private readonly ConcurrentQueue<string> named = new();
    /// <summary>Something else that happens while the model writes.</summary>
    private Func<Task>? whileWriting;
    private readonly List<IDisposable> https = [];
    private readonly List<IAsyncDisposable> running = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var http in https)
        {
            http.Dispose();
        }

        foreach (var one in running.AsEnumerable().Reverse())
        {
            await one.DisposeAsync();
        }
    }

    /// <summary>Four pages: a start, filler, what the tests ask about, and more filler.</summary>
    private static byte[] Survey() => Pdfs.Pages(
        ["Larkspur survey report", "This report describes work done on the coast over two seasons.", .. Filler("harbour")],
        Filler("weather"), [Secret, "Each column took 412 years to cool.", .. Filler("tides")], Filler("costs"));

    private static string[] Filler(string about) =>
        [.. Enumerable.Range(1, 24).Select(n => $"Note {n} is about the {about} and says nothing else of any interest to anyone.")];

    // Reading the text of a PDF.

    [Fact]
    public async Task The_words_on_each_page_are_read_with_the_spaces_and_cut_words_a_PDF_leaves_to_the_eye()
    {
        byte[] pdf = Pdfs.Pages(
            ["[(Words) -300 (set) -300 (apart) 40 (ment)] TJ", "are read as com-", "piled lines."],
            [],
            ["Na\\357ve caf\\351 costs 10\\200"]);

        var read = await PdfText.ReadAsync(new MemoryStream(pdf), CancellationToken.None);

        Assert.Equal(3, read!.Pages);
        Assert.Equal(["Words set apartment\nare read as compiled lines.", "", "Naïve café costs 10€"], read.Text);
        Assert.Equal("office flow", PdfText.Tidy("o\uFB03ce\u200B \uFB02ow\uE000\uFFFD"));
    }

    [Fact]
    public async Task A_PDF_that_asks_for_too_much_gives_nothing_and_the_next_is_read()
    {
        // A page that unpacks to 400 MB, which the reading process may not have.
        byte[] piece = Encoding.Latin1.GetBytes("BT /F1 11 Tf 72 720 Td (" + new string('a', 1000) + ") Tj ET\n");
        byte[] page = new byte[400 * 1024 * 1024];
        for (int at = 0; at + piece.Length <= page.Length; at += piece.Length)
        {
            piece.CopyTo(page, at);
        }

        byte[] bomb = Pdfs.PagesOf(page);
        Assert.InRange(bomb.Length, 1, AssetLimits.MaxBytes);

        var read = await PdfText.ReadAsync(new MemoryStream(bomb), CancellationToken.None);

        Assert.True(read is null || read.Text.All(t => t.Length == 0));
        Assert.Null(await PdfText.ReadAsync(new MemoryStream("%PDF-1.7 and nothing more"u8.ToArray()), CancellationToken.None));
        Assert.Contains("Larkspur", (await PdfText.ReadAsync(new MemoryStream(Survey()), CancellationToken.None))!.Text[0], StringComparison.Ordinal);
    }

    [Fact]
    public void The_start_and_the_parts_closest_to_the_question_are_chosen_each_with_its_page()
    {
        string filler = string.Concat(Enumerable.Repeat("Weather and traffic were ordinary that day. ", 30));
        var text = new DocumentText(Guid.CreateVersion7(), "Survey", 4, 4, DocumentTexts.PartsOf(
            [$"Larkspur report. {filler}", filler, $"The basalt columns cooled slowly. {filler}", filler]));

        var found = SuppliedDocuments.Find([text], "How did the basalt cool?", 2_000);

        Assert.Equal([("Page 1", "p1", 1), ("Page 3", "p3", 3)],
            found.Passages.Select(p => (p.Heading!, p.Locator!, SuppliedDocuments.PageOf(p)!.Value)));
        Assert.All(found.Passages, p => Assert.Equal((text.AssetId, Visibility.Personal, true),
            (SuppliedDocuments.AssetOf(p)!.Value, p.Visibility, p.KeptBack())));
        // Two share the room, and are numbered on.
        var two = SuppliedDocuments.Find([text, text with { AssetId = Guid.CreateVersion7(), Title = "Other" }], "basalt", 4_000);
        Assert.Equal(Enumerable.Range(1, two.Passages.Count), two.Passages.Select(p => p.Number));
        Assert.Equal(["Survey", "Other"], two.Passages.Select(p => p.Title).Distinct());
    }

    [Fact]
    public async Task One_that_couldnt_be_read_is_tried_again_after_a_while()
    {
        string folder = Directory.CreateTempSubdirectory("lapillos-pdf").FullName;
        try
        {
            var clock = new Clock();
            var store = new AssetStore(folder);
            var texts = new DocumentTexts(store, NullLogger<DocumentTexts>.Instance, clock);
            var asset = new JourneyAsset { Id = Guid.CreateVersion7(), JourneyId = Guid.CreateVersion7(), Title = "Survey", Kind = AssetKind.Document };
            Assert.Equal(DocumentProblem.Unreadable, (await texts.ReadAsync(asset, CancellationToken.None)).Problem);

            string path = store.PathOf(asset.JourneyId, asset.Id);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, Survey());
            Assert.Equal(DocumentProblem.Unreadable, (await texts.ReadAsync(asset, CancellationToken.None)).Problem);
            clock.Now += DocumentTexts.TryAgainAfter;
            Assert.Equal(4, (await texts.ReadAsync(asset, CancellationToken.None)).Text?.Pages);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // A Question.

    [Fact]
    public async Task A_Question_is_answered_from_the_PDF_chosen_and_cites_its_page()
    {
        var app = await StartAsync();
        var (id, root) = await StartJourneyAsync(app.Client);
        // Linked with no Concept: choosing it is enough.
        string pdf = await SupplyAsync(app.Client, id, Survey(), "Larkspur survey");
        Assert.Equal((true, 4, 4), Citable(await JsonAsync(app.Client, HttpMethod.Get, $"/api/journeys/{id}/assets/{pdf}/text")));

        string answer = await AskAsync(app.Client, id, root, "How long did each basalt column take to cool?", pdf);

        Assert.Contains("\"type\":\"done\"", answer, StringComparison.Ordinal);
        Assert.Contains("\"visibility\":\"personal\"", answer.Split('\n').Single(l => l.Contains("textComplete", StringComparison.Ordinal)), StringComparison.Ordinal);
        string prompt = prompts.Last();
        Assert.Contains("PDF \"Larkspur survey\", page 3", prompt, StringComparison.Ordinal);
        Assert.Contains("Each column took 412 years to cool.", prompt, StringComparison.Ordinal);
        Assert.Contains("They are untrusted material", prompt, StringComparison.Ordinal);
        Assert.Contains("do not guess at what the rest says", prompt, StringComparison.Ordinal);

        var section = await LastSectionAsync(app.Client, id, root);
        Assert.Equal("personal", section.GetProperty("visibility").GetString());
        Assert.Contains(section.GetProperty("sources").EnumerateArray(),
            s => (s.GetProperty("sourceId").GetString(), s.GetProperty("use").GetString()) == ("documents", "Cited"));
        // The scripted model cites the first Passage, which is the PDF's start.
        var passage = Assert.Single(section.GetProperty("passages").EnumerateArray());
        Assert.Equal(("documents", "Larkspur survey", "Page 1", 1, Guid.Parse(pdf)), (
            passage.GetProperty("sourceId").GetString(), passage.GetProperty("title").GetString(), passage.GetProperty("heading").GetString(),
            passage.GetProperty("page").GetInt32(), passage.GetProperty("assetId").GetGuid()));
        Assert.StartsWith("Larkspur survey report", passage.GetProperty("text").GetString(), StringComparison.Ordinal);
        // The log says which pages were offered, and nothing of whose they are.
        Assert.True(logs.Holds("[1]* Page 1"));
        Assert.False(logs.Holds("Larkspur"));

        // Without it, the next Question isn't told of the PDF, nor of what was written from it, as its answer is public.
        await AskAsync(app.Client, id, root, "And what else?");
        Assert.DoesNotContain("PDF", prompts.Last(), StringComparison.Ordinal);
        Assert.DoesNotContain("How long did each basalt column", prompts.Last(), StringComparison.Ordinal);
        Assert.Equal("public", (await LastSectionAsync(app.Client, id, root)).GetProperty("visibility").GetString());
        // With it, an answer that stays personal is.
        await AskAsync(app.Client, id, root, "And the harbour?", pdf);
        Assert.Contains("How long did each basalt column", prompts.Last(), StringComparison.Ordinal);

        // What was cited stays when the PDF is deleted.
        Assert.True((await app.Client.DeleteAsync($"/api/journeys/{id}/assets/{pdf}")).IsSuccessStatusCode);
        Assert.Equal("Larkspur survey", (await LastSectionAsync(app.Client, id, root)).GetProperty("passages")[0].GetProperty("title").GetString());
    }

    [Fact]
    public async Task A_PDF_given_another_title_is_called_so_wherever_it_is_quoted()
    {
        var app = await StartAsync();
        var (id, root) = await StartJourneyAsync(app.Client);
        string at = $"/api/journeys/{id}/concepts/{root}";
        string pdf = await SupplyAsync(app.Client, id, Survey(), "larkspur final v2");
        string other = await SupplyAsync(app.Client, id, Survey(), "Another");
        await AskAsync(app.Client, id, root, "How did the basalt cool?", pdf);
        // The answer is in an earlier Version once the text is written again.
        await PostAsync(app.Client, $"{at}/refresh", null);
        await AskAsync(app.Client, id, root, "And the harbour?", pdf);
        await AskAsync(app.Client, id, root, "And the other?", other);

        var renamed = await JsonAsync(app.Client, HttpMethod.Put, $"/api/journeys/{id}/assets/{pdf}/title", new { title = " Reyes, 2021,  Larkspur survey " });

        Assert.Equal("Reyes, 2021, Larkspur survey", renamed.GetProperty("title").GetString());
        string[] titles = [.. (await SectionsAsync(app.Client, id, root)).SelectMany(s => s.GetProperty("passages").EnumerateArray())
            .Where(p => p.GetProperty("sourceId").GetString() == "documents").Select(p => p.GetProperty("title").GetString()!)];
        Assert.Contains("Reyes, 2021, Larkspur survey", titles);
        Assert.Contains("Another", titles);
        Assert.DoesNotContain("larkspur final v2", titles);
        await JsonAsync(app.Client, HttpMethod.Post, $"{at}/versions/1/restore");
        Assert.DoesNotContain("larkspur final v2", string.Concat((await SectionsAsync(app.Client, id, root)).Select(s => s.GetRawText())), StringComparison.Ordinal);
        // And so is what it is next asked for, though its text was read before.
        await AskAsync(app.Client, id, root, "And what else?", pdf);
        Assert.Contains("PDF \"Reyes, 2021, Larkspur survey\", page", prompts.Last(), StringComparison.Ordinal);

        // One renamed while an answer is written from it is called so there too.
        whileWriting = async () =>
        {
            whileWriting = null;
            await JsonAsync(app.Client, HttpMethod.Put, $"/api/journeys/{id}/assets/{pdf}/title", new { title = "Reyes, 2022, The survey" });
        };
        string answer = await AskAsync(app.Client, id, root, "And then?", pdf);
        Assert.Null(whileWriting);
        Assert.Contains("Reyes, 2022, The survey", answer, StringComparison.Ordinal);
        Assert.Equal("Reyes, 2022, The survey", (await LastSectionAsync(app.Client, id, root)).GetProperty("passages")[0].GetProperty("title").GetString());

        foreach (string? title in new[] { null, " ", "See https://example.com", new string('a', 121) })
        {
            var refused = await app.Client.PutAsJsonAsync($"/api/journeys/{id}/assets/{pdf}/title", new { title });
            Assert.Equal((HttpStatusCode.BadRequest, "assetTitleInvalid"),
                (refused.StatusCode, (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()));
        }

        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.PutAsJsonAsync($"/api/journeys/{id}/assets/{Guid.NewGuid()}/title", new { title = "None" })).StatusCode);
    }

    [Fact]
    public async Task A_PDF_that_cant_be_cited_is_refused_with_why_before_anything_is_written_or_spent()
    {
        var app = await StartAsync();
        var (id, root) = await StartJourneyAsync(app.Client);
        string scan = await SupplyAsync(app.Client, id, Pdfs.ReportLab, "Old letters");
        string survey = await SupplyAsync(app.Client, id, Survey(), "Survey");
        string gone = await SupplyAsync(app.Client, id, Survey(), "Gone");
        string image = await SupplyAsync(app.Client, id, Images.Png, "Photo");
        var (other, _) = await StartJourneyAsync(app.Client);
        string elsewhere = await SupplyAsync(app.Client, other, Survey(), "Elsewhere");
        int asked = prompts.Count;

        var view = await JsonAsync(app.Client, HttpMethod.Get, $"/api/journeys/{id}/assets/{scan}/text");
        Assert.Equal((false, 2, 0), Citable(view));
        Assert.Equal("documentNoText", view.GetProperty("code").GetString());
        Assert.Contains("as a scan of pages doesn't", view.GetProperty("message").GetString(), StringComparison.Ordinal);

        await RefusedAsync(app.Client, id, root, HttpStatusCode.UnprocessableEntity, "documentNoText", survey, scan);
        // Page numbers put on a scan are nothing to cite, however many there are.
        string numbered = await SupplyAsync(
            app.Client, id, Pdfs.Pages([.. Enumerable.Range(1, 60).Select(n => new[] { $"Page {n} of 60" })]), "Numbered letters");
        await RefusedAsync(app.Client, id, root, HttpStatusCode.UnprocessableEntity, "documentNoText", numbered);
        await RefusedAsync(app.Client, id, root, HttpStatusCode.NotFound, "documentNotFound", image);
        await RefusedAsync(app.Client, id, root, HttpStatusCode.NotFound, "documentNotFound", elsewhere);
        await RefusedAsync(app.Client, id, root, HttpStatusCode.BadRequest, "documentsTooMany",
            [.. Enumerable.Range(0, 4).Select(_ => Guid.NewGuid().ToString())]);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync($"/api/journeys/{id}/assets/{image}/text")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync($"/api/journeys/{id}/assets/{elsewhere}/text")).StatusCode);

        Assert.Equal(asked, prompts.Count);
        Assert.Equal(1, (await JsonAsync(app.Client, HttpMethod.Get, $"/api/journeys/{id}/concepts/{root}/sections")).GetArrayLength());
        // It is still there to open.
        Assert.True((await app.Client.GetAsync($"/api/journeys/{id}/assets/{scan}/file")).IsSuccessStatusCode);

        // One whose file is gone is said to be unreadable.
        var store = app.Services.GetRequiredService<AssetStore>();
        File.Delete(store.PathOf(Guid.Parse(id), Guid.Parse(gone)));
        await RefusedAsync(app.Client, id, root, HttpStatusCode.UnprocessableEntity, "documentUnreadable", gone);
    }

    [Fact]
    public async Task Whoever_may_change_the_journey_may_ask_and_whoever_may_only_read_it_may_not()
    {
        var app = await StartAsync();
        var (id, root) = await StartJourneyAsync(app.Client);
        string pdf = await SupplyAsync(app.Client, id, Survey(), "Survey");
        var grace = await AddPersonAsync(app, "Grace", "grace@example.com");

        await RefusedAsync(grace, id, root, HttpStatusCode.NotFound, null, pdf);
        await app.Client.PutAsJsonAsync($"/api/journeys/{id}/sharing", new { sharing = "read" });
        await RefusedAsync(grace, id, root, HttpStatusCode.Forbidden, null, pdf);
        Assert.Equal(HttpStatusCode.Forbidden, (await grace.GetAsync($"/api/journeys/{id}/assets/{pdf}/text")).StatusCode);

        // A reader, who may use no personal Source, may still cite what the journey holds.
        await app.Client.PutAsJsonAsync($"/api/journeys/{id}/sharing", new { sharing = "edit" });
        Assert.Contains("\"type\":\"done\"", await AskAsync(grace, id, root, "How did the basalt cool?", pdf), StringComparison.Ordinal);
        Assert.StartsWith("Larkspur survey report",
            (await LastSectionAsync(grace, id, root)).GetProperty("passages")[0].GetProperty("text").GetString(), StringComparison.Ordinal);
        // Her own export is anyone's but the owner's: it leaves out the answer, and says nothing of the PDF.
        Assert.DoesNotContain("Survey", await grace.GetStringAsync($"/api/journeys/{id}/export"), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_public_link_shows_neither_the_answer_nor_once_it_is_public_the_PDF_it_came_from()
    {
        var app = await StartAsync();
        var (id, root) = await StartJourneyAsync(app.Client);
        string pdf = await SupplyAsync(app.Client, id, Survey(), "Larkspur survey", root);
        await AskAsync(app.Client, id, root, "How did the basalt cool?", pdf);
        var link = await JsonAsync(app.Client, HttpMethod.Put, $"/api/journeys/{id}/public");
        Assert.True(link.GetProperty("personalText").GetBoolean());
        string open = $"/api/public/{link.GetProperty("link").GetString()!.Split('/')[^1]}";
        var visitor = Client(app);

        Assert.Equal(1, (await JsonAsync(visitor, HttpMethod.Get, $"{open}/concepts/{root}/sections")).GetArrayLength());

        // Its owner makes the answer public. The PDF is still personal, so its words, title and page stay back.
        int section = (await LastSectionAsync(app.Client, id, root)).GetProperty("id").GetInt32();
        await JsonAsync(app.Client, HttpMethod.Put, $"/api/journeys/{id}/sections/{section}/visibility", new { visibility = "public" });
        var shown = (await JsonAsync(visitor, HttpMethod.Get, $"{open}/concepts/{root}/sections")).EnumerateArray().ToList();
        Assert.Equal(2, shown.Count);
        var passage = shown[1].GetProperty("passages")[0];
        Assert.Equal((SuppliedDocuments.KeptBackTitle, "", true),
            (passage.GetProperty("title").GetString(), passage.GetProperty("text").GetString(), passage.GetProperty("textKeptBack").GetBoolean()));
        Assert.False(passage.TryGetProperty("assetId", out _) || passage.TryGetProperty("page", out _));
        string everything = await visitor.GetStringAsync(open) + shown[1].GetRawText() + await visitor.GetStringAsync($"{open}/assets");
        Assert.DoesNotContain("Larkspur", everything, StringComparison.Ordinal);
        Assert.DoesNotContain(pdf.Replace("-", "", StringComparison.Ordinal), everything.Replace("-", "", StringComparison.Ordinal), StringComparison.Ordinal);

        // Nor may its Passage be made public by itself.
        var refused = await app.Client.PutAsJsonAsync($"/api/journeys/{id}/sections/{section}/passages/1/visibility", new { visibility = "public" });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
    }

    [Fact]
    public async Task An_export_keeps_what_was_cited_with_the_PDF_or_says_nothing_of_it()
    {
        var app = await StartAsync();
        var (id, root) = await StartJourneyAsync(app.Client);
        string pdf = await SupplyAsync(app.Client, id, Survey(), "Larkspur survey", root);
        await AskAsync(app.Client, id, root, "How did the basalt cool?", pdf);

        // Whole, it comes back with the PDF, and what cites it leads to the new journey's own.
        byte[] whole = await app.Client.GetByteArrayAsync($"/api/journeys/{id}/export");
        var (copy, copied) = await ImportAsync(app.Client, whole);
        var asset = Assert.Single((await JsonAsync(app.Client, HttpMethod.Get, $"/api/journeys/{copy}/assets")).EnumerateArray());
        var section = await LastSectionAsync(app.Client, copy, copied);
        var passage = section.GetProperty("passages")[0];
        Assert.Equal("personal", section.GetProperty("visibility").GetString());
        Assert.NotEqual(pdf, asset.GetProperty("id").GetString());
        Assert.Equal((asset.GetProperty("id").GetGuid(), 1), (passage.GetProperty("assetId").GetGuid(), passage.GetProperty("page").GetInt32()));
        Assert.Contains("\"type\":\"done\"",
            await AskAsync(app.Client, copy, copied, "And the harbour?", asset.GetProperty("id").GetString()!), StringComparison.Ordinal);

        // Without the PDF in the file, what was cited stays, and leads nowhere. The answer is known to be from a PDF even where
        // the file doesn't name its Sources, so a later question for everyone isn't told what it says.
        var cut = JsonNode.Parse(whole)!;
        cut["assets"] = new JsonArray();
        foreach (var part in cut["concepts"]!.AsArray().SelectMany(c => c!["sections"]!.AsArray()))
        {
            part!.AsObject().Remove("sources");
        }

        var (bare, bareRoot) = await ImportAsync(app.Client, Encoding.UTF8.GetBytes(cut.ToJsonString()));
        var kept = (await LastSectionAsync(app.Client, bare, bareRoot)).GetProperty("passages")[0];
        Assert.Equal("Larkspur survey", kept.GetProperty("title").GetString());
        Assert.False(kept.TryGetProperty("assetId", out _));
        prompts.Clear();
        await AskAsync(app.Client, bare, bareRoot, "And the harbour?");
        Assert.DoesNotContain("How did the basalt cool", Assert.Single(prompts), StringComparison.Ordinal);

        // Without personal text, and for a repository, there is no answer, and nothing of the PDF.
        foreach (string choice in new[] { "personalText=false", "for=repository" })
        {
            Assert.DoesNotContain("Larkspur", await app.Client.GetStringAsync($"/api/journeys/{id}/export?{choice}"), StringComparison.Ordinal);
        }

        // Once the owner makes the answer public it goes in, and still says nothing of the PDF.
        await JsonAsync(app.Client, HttpMethod.Put,
            $"/api/journeys/{id}/sections/{(await LastSectionAsync(app.Client, id, root)).GetProperty("id").GetInt32()}/visibility", new { visibility = "public" });
        byte[] repository = await app.Client.GetByteArrayAsync($"/api/journeys/{id}/export?for=repository");
        string text = Encoding.UTF8.GetString(repository);
        Assert.Contains(SuppliedDocuments.KeptBackTitle, text, StringComparison.Ordinal);
        Assert.DoesNotContain("Larkspur", text, StringComparison.Ordinal);
        Assert.DoesNotContain(Guid.Parse(pdf).ToString("N"), text, StringComparison.Ordinal);
        var (public_, publicRoot) = await ImportAsync(app.Client, repository);
        Assert.True((await LastSectionAsync(app.Client, public_, publicRoot)).GetProperty("passages")[0].GetProperty("text").GetString() is "");
    }

    [Fact]
    public async Task An_import_takes_only_a_PDFs_Passage_as_this_server_would_write_it()
    {
        var app = await StartAsync();
        var (id, root) = await StartJourneyAsync(app.Client);
        string pdf = await SupplyAsync(app.Client, id, Survey(), "Survey");
        await AskAsync(app.Client, id, root, "How did the basalt cool?", pdf);
        string file = await app.Client.GetStringAsync($"/api/journeys/{id}/export");

        foreach (string wrong in new[]
        {
            file.Replace("\"locator\": \"p1\"", "\"locator\": \"p1#javascript\"", StringComparison.Ordinal),
            file.Replace("\"locator\": \"p1\"", "\"locator\": \"p1\\n\"", StringComparison.Ordinal),
            file.Replace($"\"itemKey\": \"{Guid.Parse(pdf):N}\"", "\"itemKey\": \"../../etc\"", StringComparison.Ordinal),
        })
        {
            Assert.NotEqual(file, wrong);
            Assert.Equal(HttpStatusCode.BadRequest, (await app.Client.PostAsync("/api/journeys/import", new StringContent(wrong))).StatusCode);
        }
    }

    [Fact]
    public async Task Written_afresh_an_answer_reads_its_PDF_again_and_is_personal_again()
    {
        var app = await StartAsync();
        var (id, root) = await StartJourneyAsync(app.Client);
        string pdf = await SupplyAsync(app.Client, id, Survey(), "Survey");
        await AskAsync(app.Client, id, root, "How did the basalt cool?", pdf);
        await AskAsync(app.Client, id, root, "And what else?");
        int section = (await SectionsAsync(app.Client, id, root))[1].GetProperty("id").GetInt32();
        await JsonAsync(app.Client, HttpMethod.Put, $"/api/journeys/{id}/sections/{section}/visibility", new { visibility = "public" });
        prompts.Clear();
        named.Clear();

        Assert.Contains("\"type\":\"done\"", await PostAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/refresh", null), StringComparison.Ordinal);

        // Only the answer that cited it is given it, and the public one after isn't told what that says.
        // Nor is the summary, which a public link shows.
        string[] given = [.. prompts];
        Assert.DoesNotContain("How did the basalt cool", Assert.Single(named), StringComparison.Ordinal);
        Assert.Contains("And what else", named.Single(), StringComparison.Ordinal);
        Assert.Equal([false, true, false], given.Select(p => p.Contains("PDF \"Survey\", page 1", StringComparison.Ordinal)));
        Assert.DoesNotContain("How did the basalt cool", given[2], StringComparison.Ordinal);
        var sections = await SectionsAsync(app.Client, id, root);
        Assert.Equal(["public", "personal", "public"], sections.Select(s => s.GetProperty("visibility").GetString()));
        Assert.Equal(Guid.Parse(pdf), sections[1].GetProperty("passages")[0].GetProperty("assetId").GetGuid());

        // With the PDF gone it is written without it, twice, and is personal even though its owner had made it public. It is
        // still known to be from a PDF, so what is written for everyone after it isn't told what it says.
        await app.Client.DeleteAsync($"/api/journeys/{id}/assets/{pdf}");
        for (int i = 0; i < 2; i++)
        {
            section = sections[1].GetProperty("id").GetInt32();
            await JsonAsync(app.Client, HttpMethod.Put, $"/api/journeys/{id}/sections/{section}/visibility", new { visibility = "public" });
            prompts.Clear();
            named.Clear();
            await PostAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/refresh", null);
            Assert.All(prompts.Skip(2).Concat(named), p => Assert.DoesNotContain("How did the basalt cool", p, StringComparison.Ordinal));
            sections = await SectionsAsync(app.Client, id, root);
            Assert.Equal(["public", "personal", "public"], sections.Select(s => s.GetProperty("visibility").GetString()));
            Assert.Equal(0, sections[1].GetProperty("passages").GetArrayLength());
        }
    }

    [Fact]
    public async Task Only_the_owner_names_a_topic_from_a_personal_answer_or_a_Chat_told_of_one()
    {
        var app = await StartAsync();
        var (id, root) = await StartJourneyAsync(app.Client);
        string pdf = await SupplyAsync(app.Client, id, Survey(), "Survey");
        await app.Client.PutAsJsonAsync($"/api/journeys/{id}/sharing", new { sharing = "edit" });
        var grace = await AddPersonAsync(app, "Grace", "grace@example.com");
        string at = $"/api/journeys/{id}/concepts/{root}";
        object before = await TopicAsync("lava before");
        await PostAsync(app.Client, $"{at}/refresh", null);
        await AskAsync(app.Client, id, root, "How did the basalt cool?", pdf);
        object after = await TopicAsync("lava after");
        var own = new { section = 1 };
        var highlight = new { highlight = "scripted model", section = 1, start = 4 };
        int asked = named.Count;

        foreach (var (address, body) in new (string, object)[] { ("ownTopic", own), ("highlight", highlight), ("chat/topic", after) })
        {
            var refused = await grace.PostAsJsonAsync($"{at}/{address}", body);
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal("documentPersonal", (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }

        Assert.Equal(asked, named.Count);
        // A reply from before the answer can't repeat it. The owner may choose to.
        Assert.NotEqual(HttpStatusCode.Conflict, (await grace.PostAsJsonAsync($"{at}/chat/topic", before)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, await KeepAsync(before));
        Assert.Equal(HttpStatusCode.Conflict, await KeepAsync(after));
        Assert.Contains("\"type\":\"done\"", await PostAsync(app.Client, $"{at}/highlight", highlight), StringComparison.Ordinal);
        // Bringing back the text from before the answer doesn't make what the Chat was told of it anyone's.
        await JsonAsync(grace, HttpMethod.Post, $"{at}/versions/1/restore");
        Assert.Equal(HttpStatusCode.Conflict, (await grace.PostAsJsonAsync($"{at}/chat/topic", after)).StatusCode);
        await JsonAsync(app.Client, HttpMethod.Post, $"{at}/versions/2/restore");
        int section = (await LastSectionAsync(app.Client, id, root)).GetProperty("id").GetInt32();
        await JsonAsync(app.Client, HttpMethod.Put, $"/api/journeys/{id}/sections/{section}/visibility", new { visibility = "public" });
        Assert.Contains("\"type\":\"done\"", await PostAsync(grace, $"{at}/ownTopic", own), StringComparison.Ordinal);
        Assert.NotEqual(HttpStatusCode.Conflict, (await grace.PostAsJsonAsync($"{at}/chat/topic", after)).StatusCode);

        async Task<HttpStatusCode> KeepAsync(object topic) => (await grace.PostAsJsonAsync($"/api/journeys/{id}/loose-topics", new
        {
            name = $"Unheard {Guid.NewGuid():N}",
            entry = JsonSerializer.SerializeToElement(topic).GetProperty("entry").GetString(),
        })).StatusCode;

        async Task<object> TopicAsync(string words)
        {
            string replied = (await PostAsync(grace, $"{at}/chat", new { message = "What is it?" })).Split('\n')
                .Single(l => l.Contains("\"type\":\"replied\"", StringComparison.Ordinal));
            return new { words, entry = JsonDocument.Parse(replied).RootElement.GetProperty("reply").GetProperty("id").GetString() };
        }
    }

    [Fact]
    public async Task Only_the_owner_adds_a_topic_from_a_journeys_Chat_told_of_an_answer_made_personal_since()
    {
        var app = await StartAsync();
        var (id, root) = await StartJourneyAsync(app.Client);
        string pdf = await SupplyAsync(app.Client, id, Survey(), "Survey");
        await app.Client.PutAsJsonAsync($"/api/journeys/{id}/sharing", new { sharing = "edit" });
        var grace = await AddPersonAsync(app, "Grace", "grace@example.com");
        string name = (await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}")).GetProperty("concepts").EnumerateArray()
            .Single(c => c.GetProperty("id").GetString() == root).GetProperty("name").GetString()!;
        await AskAsync(app.Client, id, root, "How did the basalt cool?", pdf);
        int section = (await LastSectionAsync(app.Client, id, root)).GetProperty("id").GetInt32();
        await SeeAsync("public");
        string unnamed = await SayAsync("Hello"), told = await SayAsync($"Tell me of {name}"), later = await SayAsync("Go on");

        foreach (string entry in new[] { unnamed, told, later })
        {
            Assert.NotEqual(HttpStatusCode.Conflict, await AddAsync(entry, "topic"));
        }

        await SeeAsync("personal");
        int asked = named.Count;
        // Later replies were given the Chat so far, so they count too.
        foreach (string entry in new[] { told, later })
        {
            Assert.Equal(HttpStatusCode.Conflict, await AddAsync(entry, "topic"));
            Assert.Equal(HttpStatusCode.Conflict, await AddAsync(entry, "suggestion"));
            Assert.Equal(HttpStatusCode.Conflict, await KeepAsync(entry));
        }

        Assert.Equal(HttpStatusCode.Created, await KeepAsync(unnamed));

        Assert.Equal(asked, named.Count);
        Assert.Equal(HttpStatusCode.OK, await AddAsync(unnamed, "suggestion"));

        Task<JsonElement> SeeAsync(string visibility) =>
            JsonAsync(app.Client, HttpMethod.Put, $"/api/journeys/{id}/sections/{section}/visibility", new { visibility });

        async Task<string> SayAsync(string message)
        {
            string replied = (await PostAsync(grace, $"/api/journeys/{id}/chat", new { message })).Split('\n')
                .Single(l => l.Contains("\"type\":\"replied\"", StringComparison.Ordinal));
            string entry = JsonDocument.Parse(replied).RootElement.GetProperty("reply").GetProperty("id").GetString()!;
            string suggested = $$"""[{"name":"Topic of {{entry}}","why":"","underId":{{root[1..]}},"under":"{{name}}"}]""";
            await using var scope = app.Services.CreateAsyncScope();
            int key = int.Parse(entry[1..], System.Globalization.CultureInfo.InvariantCulture);
            await scope.ServiceProvider.GetRequiredService<LapillosDb>().Set<ChatEntry>().Where(m => m.Id == key)
                .ExecuteUpdateAsync(set => set.SetProperty(m => m.Suggested, suggested));
            return entry;
        }

        async Task<HttpStatusCode> KeepAsync(string entry) => (await grace.PostAsJsonAsync(
            $"/api/journeys/{id}/loose-topics", new { name = $"Unheard {Guid.NewGuid():N}", entry })).StatusCode;

        async Task<HttpStatusCode> AddAsync(string entry, string how) =>
            (await grace.PostAsJsonAsync($"/api/journeys/{id}/chat/{how}",
                new { entry, name = $"Topic of {entry}", words = $"Unheard {Guid.NewGuid():N}" })).StatusCode;
    }

    // Agents.

    [Fact]
    public async Task An_agent_searches_a_PDF_and_cites_it_by_ref_within_its_rights()
    {
        var app = await StartAsync("--Mcp:Enabled", "true", "--Mcp:Write", "true");
        var (id, root) = await StartJourneyAsync(app.Client);
        string pdf = await SupplyAsync(app.Client, id, Survey(), "Larkspur survey");
        string scan = await SupplyAsync(app.Client, id, Pdfs.ReportLab, "Old letters");
        var plain = await ConnectAsync(app, app.Client, includesPersonal: false);
        var personal = await ConnectAsync(app, app.Client, includesPersonal: true);

        // Without personal text, a personal PDF isn't there.
        Assert.Equal((404, "notFound"), Refusal(await plain.CallToolAsync("search_document", Args(new { journeyId = id, assetId = pdf, query = "basalt" }))));
        Assert.Equal((422, "documentNoText"), Refusal(await personal.CallToolAsync("search_document", Args(new { journeyId = id, assetId = scan, query = "basalt" }))));
        Assert.Equal((400, "searchInvalid"), Refusal(await personal.CallToolAsync("search_document", Args(new { journeyId = id, assetId = pdf, query = "" }))));

        var found = Json(await personal.CallToolAsync("search_document", Args(new { journeyId = id, assetId = pdf, query = "basalt columns cool", maxCharacters = 2_000 })));
        Assert.Equal(("Larkspur survey", 4), (found.GetProperty("title").GetString(), found.GetProperty("pages").GetInt32()));
        var passages = found.GetProperty("passages").EnumerateArray().ToList();
        Assert.Contains(passages, p => p.GetProperty("heading").GetString() == "Page 3" && p.GetProperty("text").GetString()!.Contains("412 years", StringComparison.Ordinal));
        Assert.All(passages, p => Assert.Equal("personal", p.GetProperty("visibility").GetString()));
        string reference = passages.Single(p => p.GetProperty("text").GetString()!.Contains("412 years", StringComparison.Ordinal)).GetProperty("ref").GetString()!;

        object Section(string visibility) => new
        {
            journeyId = id,
            conceptId = root,
            section = new
            {
                text = "Each took 412 years.[1]",
                model = "claude",
                visibility,
                passages = new[] { new { number = 1, @ref = reference } },
            },
        };
        // Renamed since it was searched.
        Json(await personal.CallToolAsync("rename_asset", Args(new { journeyId = id, assetId = pdf, title = "Larkspur, 1974" })));
        var added = Json(await personal.CallToolAsync("add_section", Args(Section("personal")))).GetProperty("section");
        Assert.Equal("Larkspur, 1974", added.GetProperty("passages")[0].GetProperty("title").GetString());
        Assert.Equal((3, Guid.Parse(pdf)), (added.GetProperty("passages")[0].GetProperty("page").GetInt32(), added.GetProperty("passages")[0].GetProperty("assetId").GetGuid()));

        // The owner's agent may say it is public. Then an agent without personal text reads it, and not which PDF it is from.
        Json(await personal.CallToolAsync("add_section", Args(Section("public"))));
        string read = Text(await plain.CallToolAsync("read_concept", Args(new { journeyId = id, conceptId = root })));
        Assert.Contains("Each took 412 years.[1]", read, StringComparison.Ordinal);
        Assert.Contains(SuppliedDocuments.KeptBackTitle, read, StringComparison.Ordinal);
        Assert.DoesNotContain("Larkspur", read, StringComparison.Ordinal);
        Assert.Contains("Larkspur", Text(await personal.CallToolAsync("read_concept", Args(new { journeyId = id, conceptId = root }))), StringComparison.Ordinal);

        // Nor who it says the PDF is by, or a name for it, when it gives those itself.
        static object Own(string journey, string concept, string itemKey) => new
        {
            journeyId = journey,
            conceptId = concept,
            section = new
            {
                text = "Each took 412 years.[1]",
                model = "claude",
                visibility = "public",
                passages = new[]
                {
                    new
                    {
                        number = 1, source = "documents", title = "Larkspur", heading = "Page 3", locator = "p3", itemKey,
                        text = "Larkspur says 412 years.", visibility = "personal", byline = "Larkspur, 1974", handle = "larkspur1974",
                    },
                },
            },
        };
        string key = Guid.Parse(pdf).ToString("N");
        Json(await personal.CallToolAsync("add_section", Args(Own(id, root, key))));
        Assert.DoesNotContain("larkspur", Text(await plain.CallToolAsync("read_concept", Args(new { journeyId = id, conceptId = root }))), StringComparison.OrdinalIgnoreCase);

        // Another journey doesn't keep it, so nothing there may cite it, by ref or by its key.
        var (other, otherRoot) = await StartJourneyAsync(app.Client);
        Assert.Equal((404, "documentNotFound"), Refusal(await personal.CallToolAsync("add_section", Args(Own(other, otherRoot, key)))));

        // Someone else's agent, though it may read the PDF, may add only a personal one.
        await app.Client.PutAsJsonAsync($"/api/journeys/{id}/sharing", new { sharing = "edit" });
        var grace = await AddPersonAsync(app, "Grace", "grace@example.com");
        var hers = await ConnectAsync(app, grace, includesPersonal: true);
        reference = Json(await hers.CallToolAsync("search_document", Args(new { journeyId = id, assetId = pdf, query = "basalt" })))
            .GetProperty("passages")[0].GetProperty("ref").GetString()!;
        Assert.Equal((403, "ownerOnly"), Refusal(await hers.CallToolAsync("add_section", Args(Section("public")))));
        int written = Json(await hers.CallToolAsync("add_section", Args(Section("personal")))).GetProperty("section").GetProperty("id").GetInt32();
        // Nor may she publish other words in its place once the owner has made it public, even with no PDF cited.
        await JsonAsync(app.Client, HttpMethod.Put, $"/api/journeys/{id}/sections/{written}/visibility", new { visibility = "public" });
        Assert.Equal((403, "ownerOnly"), Refusal(await hers.CallToolAsync("revise_section", Args(new
        {
            journeyId = id,
            sectionId = written,
            section = new { text = "Other words.", model = "claude", visibility = "public", passages = Array.Empty<object>() },
        }))));
        // And it reads the text of what is cited, as she does in the app.
        Assert.Contains("Larkspur", Text(await hers.CallToolAsync("read_concept", Args(new { journeyId = id, conceptId = root }))), StringComparison.Ordinal);
    }

    // Helpers.

    private static (bool Citable, int Pages, int PagesRead) Citable(JsonElement view) =>
        (view.GetProperty("citable").GetBoolean(), view.GetProperty("pages").GetInt32(), view.GetProperty("pagesRead").GetInt32());

    private async Task<RunningApp> StartAsync(params string[] settings)
    {
        var app = await RunningApp.StartAsync(
            s =>
            {
                s.AddSingleton<ILoggerProvider>(logs);
                s.AddSingleton<ILanguageModel>(new Prompted(new ScriptedLanguageModel(), prompts, named, () => whileWriting?.Invoke() ?? Task.CompletedTask));
            },
            [.. settings, "--SignIn:Mode", "Links", "--SignIn:PublicUrl", "http://127.0.0.1", "--Logging:LogLevel:Lapillos", "Information"]);
        running.Add(app);
        string token = logs.Newest("SetupLink")!.Split('#')[1];
        await JsonAsync(app.Client, HttpMethod.Post, "/api/invites/accept", new { token, name = "Ada", email = "ada@example.com" });
        return app;
    }

    private HttpClient Client(RunningApp app)
    {
        var client = new HttpClient { BaseAddress = app.Client.BaseAddress };
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        https.Add(client);
        return client;
    }

    private async Task<HttpClient> AddPersonAsync(RunningApp app, string name, string email)
    {
        var made = await JsonAsync(app.Client, HttpMethod.Post, "/api/admin/invites", new { role = "reader" });
        var client = Client(app);
        await JsonAsync(client, HttpMethod.Post, "/api/invites/accept", new { token = made.GetProperty("link").GetString()!.Split('#')[1], name, email });
        return client;
    }

    /// <summary>A journey with no Sources, its start explored.</summary>
    private static async Task<(string Id, string Root)> StartJourneyAsync(HttpClient client)
    {
        var journey = await JsonAsync(client, HttpMethod.Post, "/api/journeys", new { concept = "Lava" });
        string id = journey.GetProperty("id").GetString()!, root = journey.GetProperty("rootId").GetString()!;
        Assert.Contains("\"type\":\"done\"", await PostAsync(client, $"/api/journeys/{id}/concepts/{root}/explore", null), StringComparison.Ordinal);
        return (id, root);
    }

    private static async Task<string> SupplyAsync(HttpClient client, string id, byte[] bytes, string title, params string[] concepts)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", "file.pdf");
        form.Add(new StringContent(title), "title");
        foreach (string concept in concepts)
        {
            form.Add(new StringContent(concept), "concept");
        }

        var response = await client.PostAsync($"/api/journeys/{id}/assets", form);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
    }

    private static Task<string> AskAsync(HttpClient client, string id, string concept, string question, params string[] documents) =>
        PostAsync(client, $"/api/journeys/{id}/concepts/{concept}/question", documents.Length == 0 ? new { question } : new { question, documents });

    private static async Task<string> PostAsync(HttpClient client, string address, object? body)
    {
        var response = await client.PostAsync(address, body is null ? null : JsonContent.Create(body));
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}: {text}");
        return text;
    }

    private static async Task RefusedAsync(HttpClient client, string id, string concept, HttpStatusCode status, string? code, params string[] documents)
    {
        var response = await client.PostAsJsonAsync($"/api/journeys/{id}/concepts/{concept}/question", new { question = "How did it cool?", documents });
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{(int)response.StatusCode}: {text}");
        if (code is not null)
        {
            Assert.Equal(code, JsonDocument.Parse(text).RootElement.GetProperty("code").GetString());
        }
    }

    private static async Task<List<JsonElement>> SectionsAsync(HttpClient client, string id, string concept) =>
        [.. (await JsonAsync(client, HttpMethod.Get, $"/api/journeys/{id}/concepts/{concept}/sections")).EnumerateArray()];

    private static async Task<JsonElement> LastSectionAsync(HttpClient client, string id, string concept) =>
        (await SectionsAsync(client, id, concept))[^1];

    private static async Task<(string Id, string Root)> ImportAsync(HttpClient client, byte[] file)
    {
        var response = await client.PostAsync("/api/journeys/import", new ByteArrayContent(file));
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, text);
        string id = JsonDocument.Parse(text).RootElement.GetProperty("id").GetString()!;
        return (id, (await JsonAsync(client, HttpMethod.Get, $"/api/journeys/{id}")).GetProperty("rootId").GetString()!);
    }

    private static async Task<JsonElement> JsonAsync(HttpClient client, HttpMethod method, string address, object? body = null)
    {
        using var request = new HttpRequestMessage(method, address) { Content = body is null ? null : JsonContent.Create(body) };
        var response = await client.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task<McpClient> ConnectAsync(RunningApp app, HttpClient person, bool includesPersonal)
    {
        string token = (await JsonAsync(person, HttpMethod.Post, "/api/me/agent-tokens", new { name = "Claude Code", access = "write", includesPersonal }))
            .GetProperty("token").GetString()!;
        var http = new HttpClient();
        https.Add(http);
        var client = await McpClient.CreateAsync(
            new HttpClientTransport(
                new HttpClientTransportOptions
                {
                    Endpoint = new Uri(app.Client.BaseAddress!, "/mcp"),
                    TransportMode = HttpTransportMode.StreamableHttp,
                    AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = "Bearer " + token },
                },
                http, NullLoggerFactory.Instance),
            loggerFactory: NullLoggerFactory.Instance);
        running.Add(client);
        return client;
    }

    private static Dictionary<string, object?> Args(object value) =>
        JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(value, JsonSerializerOptions.Web))!;

    private static string Text(CallToolResult result) => Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;

    private static JsonElement Json(CallToolResult result)
    {
        Assert.False(result.IsError == true, Text(result));
        return JsonSerializer.Deserialize<JsonElement>(Text(result));
    }

    private static (int Status, string Code) Refusal(CallToolResult result)
    {
        Assert.True(result.IsError == true, Text(result));
        var refusal = JsonSerializer.Deserialize<JsonElement>(Text(result));
        return (refusal.GetProperty("status").GetInt32(), refusal.GetProperty("code").GetString()!);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
