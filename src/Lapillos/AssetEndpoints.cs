using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;

namespace Lapillos;

/// <summary>
/// A journey's Assets in the api (ADR 0024): listing and opening them, for anyone who may read the journey; supplying an
/// image or a PDF, linking and unlinking, for anyone who may change it; making one public, for its owner; and renaming or
/// deleting one, for its owner or whoever supplied it. A public link shows only public Assets, with only the Concepts it shows.
/// </summary>
public static class AssetEndpoints
{
    /// <summary>What a form may hold besides its file: its title and the Concepts it is linked with.</summary>
    private const int FormMargin = 64 * 1024;

    /// <summary>
    /// The number an <see cref="IOException"/> has when code makes one itself, as the form's reader does for a form that ends
    /// before its last boundary. One from the disk, where a form waits while it is read, has the system's own number.
    /// </summary>
    private const int FormCutShort = unchecked((int)0x80131620);

    public static void MapAssets(this IEndpointRouteBuilder app)
    {
        // Whether the reader's own new writing keeps its Inline Diagrams as Assets as it is written (issue 58). Off until
        // they turn it on. Each Person sets only their own.
        app.MapGet("/api/me/automatic-diagram-extraction", async (CurrentPerson me, LapillosDb db, CancellationToken ct) =>
            Results.Json(new AutomaticExtractionView(
                await db.People.Where(p => p.Id == me.Id).Select(p => p.AutomaticDiagramExtraction).FirstOrDefaultAsync(ct)),
                JourneyEndpoints.Json));

        app.MapPut("/api/me/automatic-diagram-extraction", async (
            System.Text.Json.JsonElement request, CurrentPerson me, LapillosDb db, CancellationToken ct) =>
        {
            // Read by hand, so that "yes" or 1 gets the same answer as nothing.
            if (request.ValueKind != System.Text.Json.JsonValueKind.Object || !request.TryGetProperty("enabled", out var value)
                || value.ValueKind is not (System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False))
            {
                return SignIn.Problem(StatusCodes.Status400BadRequest, AssetCodes.ExtractionSettingInvalid, "Say enabled: true or false.");
            }

            bool enabled = value.GetBoolean();

            var person = await db.People.SingleAsync(p => p.Id == me.Id, ct);
            person.AutomaticDiagramExtraction = enabled;
            await db.SaveChangesAsync(ct);
            return Results.Json(new AutomaticExtractionView(enabled), JourneyEndpoints.Json);
        });

        var journeys = app.MapGroup("/api/journeys");

        // Every Asset of the journey, oldest first, or only those that support one Concept (concept=c12).
        journeys.MapGet("{id:guid}/assets", async (Guid id, LapillosDb db, AssetStore store, CancellationToken ct, string? concept = null) =>
        {
            int? conceptId = concept is null ? null : JourneyEndpoints.IdOf(concept);
            var found = await ListAsync(db, id, conceptId, ct);
            return Results.Json(found.Select(a => JourneyAssetView.Of(a, JourneyAssetView.UrlOf(id, a.Id), store)), JourneyEndpoints.Json);
        }).RequireJourney(JourneyAccess.Read);

        // One Asset, with the Concepts it supports: what to tell the reader before it is deleted.
        journeys.MapGet("{id:guid}/assets/{assetId:guid}", async (Guid id, Guid assetId, LapillosDb db, AssetStore store) =>
            await JourneyWriter.FindAssetAsync(db, id, assetId) is { } asset
                ? Results.Json(JourneyAssetView.Of(asset, JourneyAssetView.UrlOf(id, asset.Id), store), JourneyEndpoints.Json)
                : Results.NotFound())
            .RequireJourney(JourneyAccess.Read);

        // The Asset's file, as the server found it to be. A Map has none.
        journeys.MapGet("{id:guid}/assets/{assetId:guid}/file", async (
            Guid id, Guid assetId, LapillosDb db, AssetStore store, HttpContext http, CancellationToken ct) =>
            await db.Assets.AsNoTracking().SingleOrDefaultAsync(a => a.Id == assetId && a.JourneyId == id, ct) is { } asset
                ? File(http, store, asset, "private, no-cache")
                : Results.NotFound())
            .RequireJourney(JourneyAccess.Read);

        // Whether a PDF has text to cite, for the app to say before a Question is asked of it. Reading it takes the server a
        // moment the first time, and calls no AI.
        journeys.MapGet("{id:guid}/assets/{assetId:guid}/text", async (
            Guid id, Guid assetId, LapillosDb db, DocumentTexts texts, CancellationToken ct) =>
        {
            if (await db.Assets.AsNoTracking().SingleOrDefaultAsync(
                a => a.Id == assetId && a.JourneyId == id && a.Kind == AssetKind.Document, ct) is not { } asset)
            {
                return Results.NotFound();
            }

            var view = DocumentTextView.Of(await texts.ReadAsync(asset, ct), asset.Title);
            return view.Code == DocumentCodes.Busy
                ? SignIn.Problem(StatusCodes.Status503ServiceUnavailable, view.Code, view.Message!)
                : Results.Json(view, JourneyEndpoints.Json);
        }).RequireJourney(JourneyAccess.Edit);

        // Supplies an image or a PDF, as multipart/form-data: file, and optionally title and any number of concept. What it
        // is comes from its bytes, never its name or the type the browser gave. It starts personal.
        journeys.MapPost("{id:guid}/assets", UploadAsync)
            .RequireJourney(JourneyAccess.Edit)
            .WithMetadata(new RequestSizeLimitAttribute(AssetLimits.MaxBytes + FormMargin));

        // Keeps an Inline Diagram from a stored Section as a Diagram Asset: 201 with a new one, 200 with the one this
        // occurrence became before. The Section stays as it is.
        journeys.MapPost("{id:guid}/assets/diagrams", ExtractAsync)
            .RequireJourney(JourneyAccess.Edit)
            .WithMetadata(new RequestSizeLimitAttribute(AssetLimits.MaxDiagramRequestBytes));

        // What a map would be kept as, and the link that would open it, for the reader to see and try first. It keeps nothing,
        // and asks Google nothing.
        app.MapPost("/api/maps", (System.Text.Json.JsonElement body) =>
        {
            var given = MapIn(body, out _);
            return given.Map is { } map
                ? Results.Json(new MapView(map, GoogleMaps.UrlOf(map), map.DefaultTitle()), JourneyEndpoints.Json)
                : SignIn.Problem(StatusCodes.Status400BadRequest, given.Code, given.Message);
        }).WithMetadata(new RequestSizeLimitAttribute(AssetLimits.MaxMapRequestBytes));

        // Keeps a place, a point or an area to open in Google Maps, from its definition or a pasted link. It starts personal.
        journeys.MapPost("{id:guid}/assets/maps", AddMapAsync)
            .RequireJourney(JourneyAccess.Edit)
            .WithMetadata(new RequestSizeLimitAttribute(AssetLimits.MaxMapRequestBytes));

        // Keeps a Diagram from a reply in the Person's own Chat at a Concept as an Asset linked with that Concept: 201 with a
        // new one, 200 with the one it became before. Nothing else said in the Chat goes with it.
        journeys.MapPost("{id:guid}/concepts/{conceptId}/chat/diagram", (
            Guid id, string conceptId, ChatDiagramRequest? request, JourneyWriter writer, CurrentPerson me, CancellationToken ct) =>
            KeepFromChatAsync(id, JourneyEndpoints.IdOf(conceptId), request, writer, me, ct))
            .RequireJourney(JourneyAccess.Edit)
            .WithMetadata(new RequestSizeLimitAttribute(AssetLimits.MaxDiagramRequestBytes));

        // The same from their Chat about the whole journey, linked with its Start.
        journeys.MapPost("{id:guid}/chat/diagram", (
            Guid id, ChatDiagramRequest? request, JourneyWriter writer, CurrentPerson me, CancellationToken ct) =>
            KeepFromChatAsync(id, null, request, writer, me, ct))
            .RequireJourney(JourneyAccess.Edit)
            .WithMetadata(new RequestSizeLimitAttribute(AssetLimits.MaxDiagramRequestBytes));

        journeys.MapPut("{id:guid}/assets/{assetId:guid}/concepts/{conceptId}", async (
            Guid id, Guid assetId, string conceptId, JourneyWriter writer) =>
            Answer(id, JourneyEndpoints.IdOf(conceptId) is var cid and > 0
                ? await writer.LinkAssetAsync(id, assetId, cid)
                : new AssetResult(AssetChange.ConceptNotFound)))
            .RequireJourney(JourneyAccess.Edit);

        journeys.MapDelete("{id:guid}/assets/{assetId:guid}/concepts/{conceptId}", async (
            Guid id, Guid assetId, string conceptId, JourneyWriter writer) =>
            Answer(id, await writer.UnlinkAssetAsync(id, assetId, JourneyEndpoints.IdOf(conceptId))))
            .RequireJourney(JourneyAccess.Edit);

        // Public lets a public link show it, beside the Concepts that link shows; personal keeps it off again.
        journeys.MapPut("{id:guid}/assets/{assetId:guid}/visibility", async (
            Guid id, Guid assetId, VisibilityRequest request, JourneyWriter writer) =>
            request.Visibility is not { } visibility
                ? SignIn.Problem(StatusCodes.Status400BadRequest, JourneyAccessCodes.VisibilityInvalid, "Say visibility: public or personal.")
                : Answer(id, await writer.SetAssetVisibilityAsync(id, assetId, visibility)))
            .RequireJourney(JourneyAccess.Owner, heedLock: true);

        // Calls it something else, and so every quote from it, for one named by its file or without who wrote it.
        journeys.MapPut("{id:guid}/assets/{assetId:guid}/title", async (
            Guid id, Guid assetId, TitleRequest request, JourneyWriter writer, CurrentPerson me) =>
            !TitleOf(request.Title, out string? title) || title is null
                ? TitleInvalid()
                : Answer(id, await writer.RenameAssetAsync(id, assetId, me.Id, title)))
            .RequireJourney(JourneyAccess.Edit, heedLock: true);

        // Deletes it for good. One that supports Concepts goes only with uses, the number of them the reader was shown.
        journeys.MapDelete("{id:guid}/assets/{assetId:guid}", async (
            Guid id, Guid assetId, JourneyWriter writer, CurrentPerson me, HttpContext http, int? uses = null) =>
            Answer(id, await writer.DeleteAssetAsync(
                id, assetId, me.Id, JourneyAccessRules.Found(http) == JourneyAccess.Owner, uses), deleted: true))
            .RequireJourney(JourneyAccess.Edit);

        var open = app.MapGroup(PublicLinks.Api).OpenToAll();

        // The journey's public Assets that support a Concept its public map shows, with only those Concepts.
        open.MapGet("{token}/assets", async (string token, HttpContext http, LapillosDb db, AssetStore store, CancellationToken ct) =>
            await PublicAsync(db, token, ct) is { } shown
                ? PublicLinks.Tagged(http, shown.Select(s => PublicView(token, s.Asset, s.Uses, store)).ToList())
                : PublicLinks.Unknown());

        open.MapGet("{token}/assets/{assetId:guid}/file", async (
            string token, Guid assetId, HttpContext http, LapillosDb db, AssetStore store, CancellationToken ct) =>
            await PublicAsync(db, token, ct) is not { } shown
                ? PublicLinks.Unknown()
                : shown.Select(s => s.Asset).FirstOrDefault(a => a.Id == assetId) is { } found
                    ? File(http, store, found, "private, no-cache")
                    : Results.NotFound());
    }

    /// <summary>
    /// An Asset as a public link shows it: with nobody's name, the link's own address for its file, and nothing of where it
    /// was found, which may be a Concept or Section the link doesn't show.
    /// </summary>
    private static JourneyAssetView PublicView(string token, JourneyAsset asset, IReadOnlyList<AssetUseView> uses, AssetStore store) =>
        JourneyAssetView.Of(asset, JourneyAssetView.PublicUrlOf(token, asset.Id), store, uses)
            with
        { Title = PublicTitle(asset, uses), Reader = null, Agent = null, Derivation = null };

    /// <summary>What a public link calls the Asset.</summary>
    /// <param name="uses">The Concepts the link shows it beside.</param>
    /// <remarks>
    /// A Diagram still named for the Concept it was found in, as it was named for it when nobody gave it a title, is named
    /// only for its kind when that Concept isn't among those the link shows it beside.
    /// </remarks>
    internal static string PublicTitle(JourneyAsset asset, IReadOnlyList<AssetUseView> uses) =>
        asset is { Text: { } text, Derivation: { } from } && asset.Title == DiagramTitles.Of(text, from.ConceptName)
            && (asset.FromConceptId is not { } source || !uses.Any(u => u.Id == View.Id(source)))
            ? DiagramTitles.KindOf(text)
            : asset.Title;

    private static async Task<IResult> UploadAsync(
        Guid id, HttpRequest request, JourneyWriter writer, CurrentPerson me, CancellationToken ct)
    {
        // A form that doesn't say its boundary has no parts to read.
        if (!request.HasFormContentType || !MediaTypeHeaderValue.TryParse(request.ContentType, out var type)
            || HeaderUtilities.RemoveQuotes(type.Boundary).Length == 0)
        {
            return FileMissing();
        }

        IFormCollection form;
        try
        {
            form = await request.ReadFormAsync(new FormOptions { MultipartBodyLengthLimit = AssetLimits.MaxBytes + FormMargin }, ct);
        }
        catch (Exception e) when (e is InvalidDataException
            || (e is BadHttpRequestException bad && bad.StatusCode == StatusCodes.Status413PayloadTooLarge))
        {
            return TooLarge();
        }
        catch (IOException e) when (e is not BadHttpRequestException && e.HResult == FormCutShort)
        {
            return FileMissing();
        }

        if (form.Files is not [{ Name: "file" } file])
        {
            return FileMissing();
        }

        if (file.Length > AssetLimits.MaxBytes)
        {
            return TooLarge();
        }

        byte[] bytes = new byte[file.Length];
        await using (var read = file.OpenReadStream())
        {
            await read.ReadExactlyAsync(bytes, ct);
        }

        if (AssetFile.Read(bytes, out var problem) is not { } kept)
        {
            return problem switch
            {
                PdfProblem.Encrypted => DocumentEncrypted(),
                PdfProblem.Malformed => DocumentInvalid(),
                _ => SignIn.Problem(StatusCodes.Status400BadRequest, AssetCodes.NotAnImage,
                    "This isn't a JPEG, PNG, GIF or WebP image or a PDF Lapillos can keep: it may be another kind, damaged, or too large to show."),
            };
        }

        if (AssetTitles.From(form["title"], file.FileName, kept.Kind == AssetKind.Document ? "Document" : "Image") is not { } title)
        {
            return TitleInvalid();
        }

        var concepts = form["concept"].Select(c => JourneyEndpoints.IdOf(c ?? "")).ToList();
        if (concepts.Contains(0))
        {
            return Refused(AssetChange.ConceptNotFound);
        }

        var result = await writer.AddAssetAsync(id, me.Id, new(bytes, kept, title, concepts, Visibility.Personal, me.ReaderName), ct);
        return result is { Change: AssetChange.Done, Asset: { } asset }
            ? Results.Json(JourneyAssetView.Of(asset, JourneyAssetView.UrlOf(id, asset.Id)), JourneyEndpoints.Json,
                statusCode: StatusCodes.Status201Created)
            : Refused(result.Change);
    }

    private static async Task<IResult> ExtractAsync(
        Guid id, DiagramRequest? request, JourneyWriter writer, CurrentPerson me, CancellationToken ct)
    {
        if (request is not { SectionId: { } sectionId, At: { } at and >= 0, Text: { Length: > 0 and <= AssetLimits.MaxDiagramText } text })
        {
            return SignIn.Problem(StatusCodes.Status400BadRequest, AssetCodes.DiagramRequestInvalid,
                $"Say which Diagram: the Section's sectionId, where its fence starts as at, and its text, of at most {AssetLimits.MaxDiagramText} characters.");
        }

        if (!TitleOf(request.Title, out string? title))
        {
            return TitleInvalid();
        }

        return Answer(id, await writer.ExtractDiagramAsync(id, me.Id, me.ReaderName, new(sectionId, at, text, title), ct: ct),
            "The Section has no completed Mermaid Diagram there with that text now. Read the Section again and choose the Diagram again.",
            SignIn.Problem(StatusCodes.Status404NotFound, AssetCodes.SectionNotFound, "There is no such Section in this journey."));
    }

    /// <summary>
    /// The map in a request's body, read by hand so that a zoom of 12.5, or words for a number, gets an answer the reader can
    /// be shown.
    /// </summary>
    private static GivenMap MapIn(System.Text.Json.JsonElement body, out MapRequest? request)
    {
        try
        {
            request = System.Text.Json.JsonSerializer.Deserialize<MapRequest>(body, JourneyEndpoints.Json);
        }
        catch (System.Text.Json.JsonException)
        {
            request = null;
            return new(null, AssetCodes.MapInvalid,
                $"This map can't be read. Its latitude and longitude are numbers, and its zoom a whole number from 0 to {MapDefinition.MaxZoom}.");
        }

        return GivenMap.Of(request?.Map, request?.Link);
    }

    private static async Task<IResult> AddMapAsync(
        Guid id, System.Text.Json.JsonElement body, JourneyWriter writer, CurrentPerson me, CancellationToken ct)
    {
        var given = MapIn(body, out var request);
        if (given.Map is not { } map)
        {
            return SignIn.Problem(StatusCodes.Status400BadRequest, given.Code, given.Message);
        }

        // Left blank, as a form sends it, it is named for its place.
        if (!TitleOf(string.IsNullOrWhiteSpace(request!.Title) ? null : request.Title, out string? title))
        {
            return TitleInvalid();
        }

        var concepts = (request.Concepts ?? []).Select(c => JourneyEndpoints.IdOf(c ?? "")).ToList();
        if (concepts.Contains(0))
        {
            return Refused(AssetChange.ConceptNotFound);
        }

        var result = await writer.AddMapAsync(id, me.Id, new(map, title ?? map.DefaultTitle(), concepts, me.ReaderName), ct);
        return result is { Change: AssetChange.Done, Asset: { } asset }
            ? Results.Json(JourneyAssetView.Of(asset, JourneyAssetView.UrlOf(id, asset.Id)), JourneyEndpoints.Json,
                statusCode: StatusCodes.Status201Created)
            : Refused(result.Change);
    }

    private static async Task<IResult> KeepFromChatAsync(
        Guid id, int? conceptId, ChatDiagramRequest? request, JourneyWriter writer, CurrentPerson me, CancellationToken ct)
    {
        if (request is not { Entry: ['m', .. var number], At: { } at and >= 0, Text: { Length: > 0 and <= AssetLimits.MaxDiagramText } text }
            || !int.TryParse(number, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int entry))
        {
            return SignIn.Problem(StatusCodes.Status400BadRequest, AssetCodes.DiagramRequestInvalid,
                $"Say which Diagram: the reply's id as entry, where its fence starts as at, and its text, of at most {AssetLimits.MaxDiagramText} characters.");
        }

        if (!TitleOf(request.Title, out string? title))
        {
            return TitleInvalid();
        }

        return Answer(id, await writer.KeepChatDiagramAsync(
                id, me.Id, me.ReaderName, conceptId, entry, at, text, title, ct),
            "The reply has no completed Mermaid Diagram there with that text. Open the Chat again and choose the Diagram again.",
            SignIn.Problem(StatusCodes.Status404NotFound, AssetCodes.ReplyNotFound, "That reply isn't in your Chat here now."));
    }

    /// <summary>The title a Diagram or a Map is given, or none when nothing was sent. False when what was sent won't do.</summary>
    private static bool TitleOf(string? sent, out string? title)
    {
        title = string.IsNullOrWhiteSpace(sent) ? null : AssetTitles.From(sent, null);
        return sent is null || title is not null;
    }

    /// <summary>What became of a request to keep one Diagram.</summary>
    /// <param name="stale">What to say when the Diagram isn't there as it was read.</param>
    /// <param name="notFound">The answer when what holds it isn't there.</param>
    private static IResult Answer(Guid id, ExtractionResult result, string stale, IResult notFound) =>
        result switch
        {
            { Change: ExtractionChange.Created, Asset: { } asset } => Results.Json(
                JourneyAssetView.Of(asset, JourneyAssetView.UrlOf(id, asset.Id)), JourneyEndpoints.Json,
                statusCode: StatusCodes.Status201Created),
            { Change: ExtractionChange.Existing, Asset: { } asset } => Results.Json(
                JourneyAssetView.Of(asset, JourneyAssetView.UrlOf(id, asset.Id)), JourneyEndpoints.Json),
            { Change: ExtractionChange.Stale } => SignIn.Problem(StatusCodes.Status409Conflict, AssetCodes.DiagramStale, stale),
            { Change: ExtractionChange.NotSupported } => SignIn.Problem(StatusCodes.Status400BadRequest, AssetCodes.DiagramNotSupported,
                "This Diagram isn't one Lapillos can draw, so it isn't kept as an Asset."),
            { Change: ExtractionChange.Full } => Refused(AssetChange.Full),
            _ => notFound,
        };

    /// <summary>Whether the reader's new writing keeps its Inline Diagrams as Assets as it is written.</summary>
    public record AutomaticExtractionView(bool Enabled);

    /// <summary>What a map would be kept as.</summary>
    /// <param name="MapUrl">The link that opens it.</param>
    /// <param name="Title">What it would be called if nobody named it.</param>
    public record MapView(MapDefinition Map, string MapUrl, string Title);

    /// <summary>A map to keep as an Asset, or only to read first: its definition or a pasted link, one of the two.</summary>
    /// <param name="Map">What it is, as the reader typed or changed it.</param>
    /// <param name="Link">A Google Maps link, as pasted.</param>
    /// <param name="Title">What to call it, one line. Named for its place or coordinates when left out.</param>
    /// <param name="Concepts">The Concepts it supports, such as c12.</param>
    public record MapRequest(MapDefinition? Map = null, string? Link = null, string? Title = null, string?[]? Concepts = null);

    /// <param name="Title">What to call the Asset, one line.</param>
    public record TitleRequest(string? Title);

    /// <summary>Which Inline Diagram to keep as an Asset.</summary>
    /// <param name="SectionId">The Section's id, as the journey's view gives it.</param>
    /// <param name="At">Where the Diagram's opening fence starts in the Section's text, in UTF-16 code units.</param>
    /// <param name="Text">The Diagram's text as it was read, without its fences.</param>
    /// <param name="Title">What to call it, one line. Named for its kind and Concept when left out.</param>
    public record DiagramRequest(int? SectionId, int? At, string? Text, string? Title = null);

    /// <summary>Which Diagram in the Person's own Chat to keep as an Asset.</summary>
    /// <param name="Entry">The reply's id, such as m12.</param>
    /// <param name="At">Where the Diagram's opening fence starts in the reply, in UTF-16 code units.</param>
    /// <param name="Text">The Diagram's text as it was read, without its fences.</param>
    /// <param name="Title">What to call it, one line. Named for its kind and Concept when left out.</param>
    public record ChatDiagramRequest(string? Entry, int? At, string? Text, string? Title = null);

    /// <summary>The journey's Assets, oldest first, with the Concepts each supports, or those that support one Concept.</summary>
    internal static Task<List<JourneyAsset>> ListAsync(LapillosDb db, Guid journeyId, int? conceptId, CancellationToken ct)
    {
        var assets = db.Assets.AsNoTracking().Where(a => a.JourneyId == journeyId);
        if (conceptId is { } supporting)
        {
            assets = assets.Where(a => a.Associations.Any(x => x.Concept.Id == supporting));
        }

        return assets.Include(a => a.Associations.OrderBy(x => x.Id)).ThenInclude(x => x.Concept)
            .OrderBy(a => a.AddedAt).ThenBy(a => a.Id).AsSplitQuery().ToListAsync(ct);
    }

    /// <summary>
    /// What a public link shows of the journey's Assets: those marked public that support at least one Concept its map shows,
    /// each with only those Concepts. Nothing when there is no such link.
    /// </summary>
    internal static async Task<List<(JourneyAsset Asset, IReadOnlyList<AssetUseView> Uses)>?> PublicAsync(
        LapillosDb db, string token, CancellationToken ct)
    {
        if (await PublicLinks.MapAsync(db, token, ct) is not { } map)
        {
            return null;
        }

        // The link may have been turned off since the map was read.
        if (await PublicLinks.Find(db, token).Select(j => (Guid?)j.Id).SingleOrDefaultAsync(ct) is not { } journeyId)
        {
            return null;
        }

        return [.. (await BesideAsync(db, journeyId, map, ct)).Where(a => ShownPublicly(a.Asset))];
    }

    /// <summary>Whether a public link may show the Asset, beside a Concept its map shows.</summary>
    internal static bool ShownPublicly(JourneyAsset asset) => asset.Visibility == Visibility.Public;

    /// <summary>The journey's Assets that support a Concept its public map shows, personal ones too, each with only those Concepts.</summary>
    internal static async Task<List<(JourneyAsset Asset, IReadOnlyList<AssetUseView> Uses)>> BesideAsync(
        LapillosDb db, Guid journeyId, PublicJourneyView map, CancellationToken ct)
    {
        var shown = map.Concepts.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        return [.. (await ListAsync(db, journeyId, null, ct))
            .Select(a => (Asset: a, Uses: (IReadOnlyList<AssetUseView>)[.. JourneyWriter.UsesOf(a).Where(u => shown.Contains(u.Id))]))
            .Where(a => a.Uses.Count > 0)];
    }

    /// <summary>
    /// The file, as its own media type, never sniffed as another, shown rather than run, and tagged with its hash, so that
    /// a browser that has it already is answered 304.
    /// </summary>
    private static IResult File(HttpContext http, AssetStore store, JourneyAsset asset, string caching)
    {
        // A Diagram is its Mermaid text, sent as text: the web app draws it through the preview.
        Stream? file = asset.Text is { } text ? new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text))
            : asset.Kind.HasFile() ? store.Open(asset.JourneyId, asset.Id)
            : null;
        if (file is null)
        {
            return Results.NotFound();
        }

        http.Response.Headers.CacheControl = caching;
        http.Response.Headers.XContentTypeOptions = "nosniff";
        http.Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
        http.Response.Headers.ContentDisposition = new ContentDispositionHeaderValue("inline")
        {
            FileNameStar = $"{asset.Id:N}{Extension(asset.MediaType)}",
        }.ToString();
        return Results.Stream(file, asset.Text is null ? asset.MediaType : $"{asset.MediaType}; charset=utf-8",
            entityTag: new EntityTagHeaderValue($"\"{asset.Sha256}\""));
    }

    private static string Extension(string mediaType) => mediaType switch
    {
        "image/jpeg" => ".jpg",
        "image/png" => ".png",
        "image/gif" => ".gif",
        "image/webp" => ".webp",
        PdfCheck.MediaType => ".pdf",
        DiagramTitles.MediaType => ".mmd",
        _ => "",
    };

    private static IResult Answer(Guid journeyId, AssetResult result, bool deleted = false) => result switch
    {
        { Change: AssetChange.Done, Asset: { } asset } when deleted => Results.Json(
            new { deleted = asset.Id, unlinked = JourneyWriter.UsesOf(asset) }, JourneyEndpoints.Json),
        { Change: AssetChange.Done, Asset: { } asset } => Results.Json(
            JourneyAssetView.Of(asset, JourneyAssetView.UrlOf(journeyId, asset.Id)), JourneyEndpoints.Json),
        { Change: AssetChange.InUse } => Results.Json(
            new
            {
                code = AssetCodes.InUse,
                message = $"This Asset supports {Count(result.Uses!.Count)}. Say how many with uses={result.Uses.Count} to delete it anyway.",
                concepts = result.Uses,
            }, JourneyEndpoints.Json, statusCode: StatusCodes.Status409Conflict),
        _ => Refused(result.Change),
    };

    private static string Count(int concepts) => concepts == 1 ? "1 Concept" : $"{concepts} Concepts";

    internal static IResult Refused(AssetChange change) => change switch
    {
        AssetChange.ConceptNotFound => SignIn.Problem(StatusCodes.Status404NotFound, AssetCodes.ConceptNotFound,
            "There is no such Concept in this journey."),
        AssetChange.Full => SignIn.Problem(StatusCodes.Status409Conflict, AssetCodes.Full,
            $"This journey keeps as many Assets as it may: {AssetLimits.MaxPerJourney}, or {AssetLimits.MaxJourneyBytes / 1024 / 1024} MB " +
            "together, or the server has no more room for them."),
        AssetChange.NotYours => SignIn.Problem(StatusCodes.Status403Forbidden, AssetCodes.NotYours,
            "Only the journey's owner, or whoever supplied this Asset, may rename or delete it."),
        AssetChange.PersonalSource => SignIn.Problem(StatusCodes.Status409Conflict, AssetCodes.PersonalSource,
            "This Diagram was copied from a personal Section, so it stays personal until that Section is made public."),
        _ => Results.NotFound(),
    };

    private static IResult FileMissing() => SignIn.Problem(StatusCodes.Status400BadRequest, AssetCodes.FileMissing,
        "Send the image or PDF as multipart/form-data, as one file named file.");

    internal static IResult TooLarge() => SignIn.Problem(StatusCodes.Status413PayloadTooLarge, AssetCodes.TooLarge,
        $"This file is larger than {AssetLimits.MaxBytes / 1024 / 1024} MB, the most one may be.");

    internal static IResult DocumentInvalid() => SignIn.Problem(StatusCodes.Status400BadRequest, AssetCodes.DocumentInvalid,
        "This PDF is damaged or cut short: Lapillos can't follow it to its pages, so it isn't kept.");

    internal static IResult DocumentEncrypted() => SignIn.Problem(StatusCodes.Status400BadRequest, AssetCodes.DocumentEncrypted,
        "This PDF is encrypted or protected by a password, so it isn't kept. Save a copy without protection and supply that.");

    internal static IResult NotAnImage() => SignIn.Problem(StatusCodes.Status400BadRequest, AssetCodes.NotAnImage,
        "This isn't a JPEG, PNG, GIF or WebP image Lapillos can keep: it may be another kind, damaged, or too large to show.");

    internal static IResult TitleInvalid() => SignIn.Problem(StatusCodes.Status400BadRequest, AssetCodes.TitleInvalid,
        $"Give the title as one line of at most {AssetLimits.Title} characters, with no web address.");
}
