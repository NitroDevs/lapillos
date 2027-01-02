using System.Buffers.Text;
using System.ComponentModel;
using System.Text.Json;

using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Lapillos;

/// <summary>
/// The tools agents use for a journey's Assets (ADR 0024): reading them, supplying an image, a PDF or a map and linking it
/// with Concepts.
/// An Asset is personal until the journey's owner makes it public in the app, and an agent reads a personal one only through
/// a token that includes personal text. Deleting one, and making it public, are the app's.
/// </summary>
[McpServerToolType]
public static partial class AgentAssetTools
{
    private const string Journey = "The journey's id, a GUID.";
    private const string AssetIdIs = "The Asset's id, a GUID, as list_assets gives it.";
    private const string ConceptIdIs = "A Concept's id, such as c12.";

    /// <summary>The tools here that change a journey.</summary>
    public static readonly IReadOnlySet<string> WriteTools = new HashSet<string>(StringComparer.Ordinal) { "add_image", "add_document", "add_map", "rename_asset", "link_asset", "unlink_asset", "extract_diagrams" };

    [McpServerTool(Name = "list_assets", ReadOnly = true, Idempotent = true)]
    [Description(
        "The journey's Assets, such as images, PDFs and maps a reader or agent supplied, each with the Concepts it supports, oldest " +
        "first. A map has its place or coordinates as map, and mapUrl, which opens it in Google Maps. " +
        "Personal ones only through a token that includes personal text. fileMissing says that an image's or PDF's file isn't " +
        "on the server any more.")]
    public static async Task<CallToolResult> ListAssets(
        IHttpContextAccessor accessor, AssetStore store,
        [Description(Journey)] Guid journeyId,
        [Description("Only the Assets that support this Concept, such as c12.")] string? conceptId = null,
        CancellationToken ct = default)
    {
        var (http, me) = AgentTools.Caller(accessor);
        if (await AgentTools.CheckAsync(http, me, journeyId, JourneyAccess.Read, ct) is { } refused)
        {
            return refused;
        }

        var found = await AssetEndpoints.ListAsync(AgentTools.Db(http), journeyId, conceptId is null ? null : JourneyEndpoints.IdOf(conceptId), ct);
        return AgentTools.Answer(
            found.Where(a => Shows(me, a)).Select(a => JourneyAssetView.Of(a, JourneyAssetView.UrlOf(journeyId, a.Id), store)).ToList(),
            JourneyEndpoints.Json);
    }

    [McpServerTool(Name = "get_asset", ReadOnly = true, Idempotent = true)]
    [Description(
        "One Asset: what it is and the Concepts it supports, then its file: an image as an image, a PDF as an embedded " +
        "resource of type application/pdf, in base64. A Diagram's Mermaid text is in what it is, as text, and a " +
        "map's place or coordinates as map, with mapUrl, which opens it in Google Maps.")]
    public static async Task<CallToolResult> GetAsset(
        IHttpContextAccessor accessor, AssetStore store,
        [Description(Journey)] Guid journeyId,
        [Description(AssetIdIs)] Guid assetId,
        CancellationToken ct = default)
    {
        var (http, me) = AgentTools.Caller(accessor);
        if (await AgentTools.CheckAsync(http, me, journeyId, JourneyAccess.Read, ct) is { } refused)
        {
            return refused;
        }

        if (await JourneyWriter.FindAssetAsync(AgentTools.Db(http), journeyId, assetId) is not { } asset || !Shows(me, asset))
        {
            return AgentTools.NotFound();
        }

        var described = new TextContentBlock
        {
            Text = JsonSerializer.Serialize(JourneyAssetView.Of(asset, JourneyAssetView.UrlOf(journeyId, asset.Id), store), JourneyEndpoints.Json),
        };
        // A Diagram is its Mermaid text and a Map its definition, which the description holds: there is no file to send. Nor
        // is there one when it is missing from the server or cut short, as the description then says.
        if (!asset.Kind.HasFile() || !store.Has(journeyId, assetId, asset.Size) || store.Open(journeyId, assetId) is not { } kept)
        {
            return new() { Content = [described] };
        }

        // Read and sent piece by piece: the MCP library would hold it several times over, and keep the room it took.
        http.Response.RegisterForDispose(kept);
        byte[] data = System.Text.Encoding.ASCII.GetBytes(AnswerFile.Of(http, (to, stop) => WriteBase64Async(kept, to, stop)));
        // A PDF goes as the file it is, never read or drawn here.
        ContentBlock file = asset.Kind == AssetKind.Document
            ? new EmbeddedResourceBlock
            {
                Resource = new BlobResourceContents { Blob = data, Uri = AssetUri(journeyId, asset.Id), MimeType = asset.MediaType },
            }
            : new ImageContentBlock { Data = data, MimeType = asset.MediaType };
        return new() { Content = [described, file] };
    }

    [McpServerTool(Name = "search_document", ReadOnly = true, Idempotent = true)]
    [Description(
        "Searches the text of a PDF kept with the journey, by the Asset's id, and gives Passages from it: its start, and the " +
        "parts closest to the query, in the PDF's order, each with its page and a ref. Cite one in add_section or " +
        "revise_section as { ref, number }, within the hour. Their text is personal, and so is a Section that cites one, " +
        "until the journey's owner makes it public. A scan has no text to search. Calls no model and spends nothing.")]
    public static async Task<CallToolResult> SearchDocument(
        IHttpContextAccessor accessor, DocumentTexts texts, AgentPassageRefs refs,
        [Description(Journey)] Guid journeyId,
        [Description(AssetIdIs)] Guid assetId,
        [Description("What to look for, in a few words or a question. At most 500 characters.")] string query,
        [Description("How many characters of Passages to give, from 2,000 to 24,000. 12,000 when left out.")] int? maxCharacters = null,
        CancellationToken ct = default)
    {
        var (http, me) = AgentTools.Caller(accessor);
        if (AgentSourceTools.ProblemsOf(query, maxCharacters) is { Count: > 0 } problems)
        {
            return AgentTools.Refused(StatusCodes.Status400BadRequest, "searchInvalid", problems[0].Message, problems);
        }

        if (await AgentTools.CheckAsync(http, me, journeyId, JourneyAccess.Read, ct) is { } refused)
        {
            return refused;
        }

        if (await JourneyWriter.FindAssetAsync(AgentTools.Db(http), journeyId, assetId) is not { Kind: AssetKind.Document } asset || !Shows(me, asset))
        {
            return AgentTools.NotFound();
        }

        var reading = await texts.ReadAsync(asset, ct);
        if (reading.Problem is { } problem)
        {
            return AgentTools.Refused(DocumentCodes.StatusOf(problem), DocumentCodes.Of(problem), DocumentCodes.MessageOf(problem, asset.Title));
        }

        var text = reading.Text!;
        var found = SuppliedDocuments.Find([text], query, maxCharacters ?? AgentSourceTools.DefaultCharacters);
        return AgentTools.Answer(
            new DocumentSearchView(asset.Id, asset.Title, text.Pages, text.PagesRead, [.. found.Passages.Select(p => AgentSourceTools.Found(refs, me.TokenId, p))]),
            JourneyEndpoints.Json);
    }

    /// <summary>What <c>search_document</c> gives.</summary>
    /// <param name="Pages">How many pages the PDF has.</param>
    /// <param name="PagesRead">How many of them were searched, from the first: fewer than all for a very long one.</param>
    /// <param name="Passages">In the PDF's order.</param>
    public record DocumentSearchView(Guid AssetId, string Title, int Pages, int PagesRead, IReadOnlyList<FoundPassage> Passages);

    private static async Task WriteBase64Async(Stream file, Stream to, CancellationToken ct)
    {
        // Each piece but the last is whole groups of 3 bytes, so that the pieces' base64 joined is the file's.
        byte[] piece = new byte[3 * 16 * 1024], text = new byte[Base64.GetMaxEncodedToUtf8Length(piece.Length)];
        int read;
        do
        {
            read = await file.ReadAtLeastAsync(piece, piece.Length, throwOnEndOfStream: false, ct);
            Base64.EncodeToUtf8(piece.AsSpan(0, read), text, out _, out int written);
            await to.WriteAsync(text.AsMemory(0, written), ct);
        }
        while (read == piece.Length);
    }

    [McpServerTool(Name = "add_image", Destructive = false)]
    [Description(
        "Keeps an image with the journey as an Asset, supplied by this agent, linked with the Concepts given. JPEG, PNG, GIF " +
        "or WebP, at most 5 MB, checked by its bytes. It starts personal: only the journey's owner can make it public, in " +
        "the app.")]
    public static async Task<CallToolResult> AddImage(
        IHttpContextAccessor accessor, JourneyWriter writer,
        [Description(Journey)] Guid journeyId,
        [Description("What it shows: one line of at most 120 characters.")] string title,
        [Description("The image's bytes, in base64.")] string data,
        [Description("The Concepts it supports, such as [\"c12\"]. None when left out.")] string[]? conceptIds = null,
        CancellationToken ct = default)
    {
        var (http, me) = AgentTools.Caller(accessor);
        if (await AgentTools.CheckAsync(http, me, journeyId, JourneyAccess.Edit, ct) is { } refused)
        {
            return refused;
        }

        if (string.IsNullOrWhiteSpace(title) || AssetTitles.From(title, null) is not { } line)
        {
            return AgentTools.Refused(StatusCodes.Status400BadRequest, AssetCodes.TitleInvalid,
                $"The title is one line of 1 to {AssetLimits.Title} characters, with no web address.");
        }

        if (data is not { Length: > 0 } || data.Length > (AssetLimits.MaxBytes + 2) / 3 * 4)
        {
            return AgentTools.Refused(StatusCodes.Status413PayloadTooLarge, AssetCodes.TooLarge,
                $"The image is empty or larger than {AssetLimits.MaxBytes / 1024 / 1024} MB.");
        }

        byte[] bytes = new byte[data.Length * 3 / 4];
        bool base64 = Convert.TryFromBase64String(data, bytes, out int written);
        // Base64 of one byte more than the most may be as long as that of the most.
        if (base64 && written > AssetLimits.MaxBytes)
        {
            return AgentTools.Refused(StatusCodes.Status413PayloadTooLarge, AssetCodes.TooLarge,
                $"The image is larger than {AssetLimits.MaxBytes / 1024 / 1024} MB.");
        }

        if (!base64 || ImageCheck.Read(bytes.AsSpan(0, written)) is not { } image)
        {
            return AgentTools.Refused(StatusCodes.Status400BadRequest, AssetCodes.NotAnImage,
                "This isn't a JPEG, PNG, GIF or WebP image in base64 that Lapillos can keep.");
        }

        var concepts = (conceptIds ?? []).Select(JourneyEndpoints.IdOf).ToList();
        if (concepts.Contains(0))
        {
            return ConceptNotFound();
        }

        var result = await writer.AddAssetAsync(
            journeyId, me.Person.Id, new(bytes[..written], AssetFile.Of(image), line, concepts, Visibility.Personal, me.Person.ReaderName, me.Name), ct);
        return Answered(journeyId, result);
    }

    [McpServerTool(Name = "add_document", Destructive = false)]
    [Description(
        "Keeps a PDF with the journey as a Document Asset, supplied by this agent, linked with the Concepts given. At most " +
        "5 MB, checked by its bytes: one that is damaged or encrypted isn't kept. Lapillos keeps the file as it is and " +
        "reads nothing from it. It starts personal: only the journey's owner can make it public, in the app.")]
    public static async Task<CallToolResult> AddDocument(
        IHttpContextAccessor accessor, JourneyWriter writer,
        [Description(Journey)] Guid journeyId,
        [Description("What it is: one line of at most 120 characters.")] string title,
        [Description("The PDF's bytes, in base64.")] string data,
        [Description("The Concepts it supports, such as [\"c12\"]. None when left out.")] string[]? conceptIds = null,
        CancellationToken ct = default)
    {
        var (http, me) = AgentTools.Caller(accessor);
        if (await AgentTools.CheckAsync(http, me, journeyId, JourneyAccess.Edit, ct) is { } refused)
        {
            return refused;
        }

        if (string.IsNullOrWhiteSpace(title) || AssetTitles.From(title, null) is not { } line)
        {
            return AgentTools.Refused(StatusCodes.Status400BadRequest, AssetCodes.TitleInvalid,
                $"The title is one line of 1 to {AssetLimits.Title} characters, with no web address.");
        }

        if (data is not { Length: > 0 } || data.Length > (AssetLimits.MaxBytes + 2) / 3 * 4)
        {
            return AgentTools.Refused(StatusCodes.Status413PayloadTooLarge, AssetCodes.TooLarge,
                $"The PDF is empty or larger than {AssetLimits.MaxBytes / 1024 / 1024} MB.");
        }

        byte[] bytes = new byte[data.Length * 3 / 4];
        bool base64 = Convert.TryFromBase64String(data, bytes, out int written);
        // Base64 of one byte more than the most may be as long as that of the most.
        if (base64 && written > AssetLimits.MaxBytes)
        {
            return AgentTools.Refused(StatusCodes.Status413PayloadTooLarge, AssetCodes.TooLarge,
                $"The PDF is larger than {AssetLimits.MaxBytes / 1024 / 1024} MB.");
        }

        if (!base64 || PdfCheck.Read(bytes.AsSpan(0, written)) is not { } pdf)
        {
            return AgentTools.Refused(StatusCodes.Status400BadRequest, AssetCodes.DocumentInvalid,
                "This isn't a PDF in base64: its bytes don't begin as one.");
        }

        if (pdf.Problem is { } problem)
        {
            return problem == PdfProblem.Encrypted
                ? AgentTools.Refused(StatusCodes.Status400BadRequest, AssetCodes.DocumentEncrypted,
                    "This PDF is encrypted or protected by a password, so it isn't kept.")
                : AgentTools.Refused(StatusCodes.Status400BadRequest, AssetCodes.DocumentInvalid,
                    "This PDF is damaged or cut short: Lapillos can't follow it to its pages, so it isn't kept.");
        }

        var concepts = (conceptIds ?? []).Select(JourneyEndpoints.IdOf).ToList();
        if (concepts.Contains(0))
        {
            return ConceptNotFound();
        }

        var result = await writer.AddAssetAsync(
            journeyId, me.Person.Id, new(bytes[..written], AssetFile.Pdf, line, concepts, Visibility.Personal, me.Person.ReaderName, me.Name), ct);
        return Answered(journeyId, result);
    }

    [McpServerTool(Name = "add_map", Destructive = false)]
    [Description(
        "Keeps a place with the journey as a Map Asset, supplied by this agent, linked with the Concepts given. A reader opens " +
        "it in Google Maps by a link the server builds. Give either link, a Google Maps link to a place, a search, a point or " +
        "an area, or a place, coordinates or both. A shortened link, such as maps.app.goo.gl, is refused, as it doesn't say " +
        "where it leads, and so are directions, Street View, My Maps and saved lists. Nothing is asked of Google, so check " +
        "that the place is the one meant: name its town or country when others share its name. It starts personal: only the " +
        "journey's owner can make it public, in the app.")]
    public static async Task<CallToolResult> AddMap(
        IHttpContextAccessor accessor, JourneyWriter writer,
        [Description(Journey)] Guid journeyId,
        [Description("What it shows: one line of at most 120 characters. Its place or coordinates when left out.")] string? title = null,
        [Description("A Google Maps link, from https://www.google.com/maps. Leave out the rest of the map with it.")] string? link = null,
        [Description("A name or address as Google Maps is searched for it, such as Mount Etna, Sicily: one line of at most 200 characters.")] string? place = null,
        [Description("From -90 to 90, with longitude. Beside a place, where it is.")] double? latitude = null,
        [Description("From -180 to 180, with latitude.")] double? longitude = null,
        [Description("From 0, the whole world, to 21, with coordinates. Coordinates and zoom with no place open an area, without a pin.")] int? zoom = null,
        [Description("Google's id for one exact place, only beside a place or coordinates, and only if Google gave it.")] string? googlePlaceId = null,
        [Description("The Concepts it supports, such as [\"c12\"]. None when left out.")] string[]? conceptIds = null,
        CancellationToken ct = default)
    {
        var (http, me) = AgentTools.Caller(accessor);
        if (await AgentTools.CheckAsync(http, me, journeyId, JourneyAccess.Edit, ct) is { } refused)
        {
            return refused;
        }

        var given = GivenMap.Of(new(place, latitude, longitude, zoom, googlePlaceId), link);
        if (given.Map is not { } map)
        {
            return AgentTools.Refused(StatusCodes.Status400BadRequest, given.Code, given.Message);
        }

        string? line = string.IsNullOrWhiteSpace(title) ? map.DefaultTitle() : AssetTitles.From(title, null);
        if (line is null)
        {
            return AgentTools.Refused(StatusCodes.Status400BadRequest, AssetCodes.TitleInvalid,
                $"The title is one line of 1 to {AssetLimits.Title} characters, with no web address.");
        }

        var concepts = (conceptIds ?? []).Select(JourneyEndpoints.IdOf).ToList();
        if (concepts.Contains(0))
        {
            return ConceptNotFound();
        }

        return Answered(journeyId, await writer.AddMapAsync(
            journeyId, me.Person.Id, new(map, line, concepts, me.Person.ReaderName, me.Name), ct));
    }

    [McpServerTool(Name = "rename_asset", Destructive = false, Idempotent = true)]
    [Description("Gives an Asset another title. Every quote from a PDF names it so too, so a paper reads well as who wrote it, when, " +
        "and its title, such as \"Smith et al., 2024, Trust in the news\". Only for the journey's owner or whoever supplied it.")]
    public static async Task<CallToolResult> RenameAsset(
        IHttpContextAccessor accessor, JourneyWriter writer,
        [Description(Journey)] Guid journeyId,
        [Description(AssetIdIs)] Guid assetId,
        [Description("The new title: one line of at most 120 characters, with no web address.")] string title,
        CancellationToken ct = default)
    {
        var (http, me) = AgentTools.Caller(accessor);
        if (await AgentTools.CheckAsync(http, me, journeyId, JourneyAccess.Edit, ct) is { } refused)
        {
            return refused;
        }

        if (!await MayReadAsync(http, me, journeyId, assetId))
        {
            return AgentTools.NotFound();
        }

        return !string.IsNullOrWhiteSpace(title) && AssetTitles.From(title, null) is { } line
            ? Answered(journeyId, await writer.RenameAssetAsync(journeyId, assetId, me.Person.Id, line))
            : AgentTools.Refused(StatusCodes.Status400BadRequest, AssetCodes.TitleInvalid,
                $"The title is one line of 1 to {AssetLimits.Title} characters, with no web address.");
    }

    [McpServerTool(Name = "link_asset", Destructive = false, Idempotent = true)]
    [Description("Links an Asset with a Concept of the same journey that it supports.")]
    public static async Task<CallToolResult> LinkAsset(
        IHttpContextAccessor accessor, JourneyWriter writer,
        [Description(Journey)] Guid journeyId,
        [Description(AssetIdIs)] Guid assetId,
        [Description(ConceptIdIs)] string conceptId,
        CancellationToken ct = default)
    {
        var (http, me) = AgentTools.Caller(accessor);
        if (await AgentTools.CheckAsync(http, me, journeyId, JourneyAccess.Edit, ct) is { } refused)
        {
            return refused;
        }

        if (!await MayReadAsync(http, me, journeyId, assetId))
        {
            return AgentTools.NotFound();
        }

        return JourneyEndpoints.IdOf(conceptId) is var id and > 0
            ? Answered(journeyId, await writer.LinkAssetAsync(journeyId, assetId, id))
            : ConceptNotFound();
    }

    [McpServerTool(Name = "unlink_asset", Destructive = false, Idempotent = true)]
    [Description("Unlinks an Asset from a Concept. The Asset stays with the journey.")]
    public static async Task<CallToolResult> UnlinkAsset(
        IHttpContextAccessor accessor, JourneyWriter writer,
        [Description(Journey)] Guid journeyId,
        [Description(AssetIdIs)] Guid assetId,
        [Description(ConceptIdIs)] string conceptId,
        CancellationToken ct = default)
    {
        var (http, me) = AgentTools.Caller(accessor);
        if (await AgentTools.CheckAsync(http, me, journeyId, JourneyAccess.Edit, ct) is { } refused)
        {
            return refused;
        }

        return await MayReadAsync(http, me, journeyId, assetId)
            ? Answered(journeyId, await writer.UnlinkAssetAsync(journeyId, assetId, JourneyEndpoints.IdOf(conceptId)))
            : AgentTools.NotFound();
    }

    /// <summary>
    /// The absolute URI an embedded resource needs, naming the Asset by its journey and id. Its <c>url</c>, in what it is,
    /// stays the app's own path.
    /// </summary>
    internal static string AssetUri(Guid journeyId, Guid assetId) => $"lapillos://journeys/{journeyId}/assets/{assetId}";

    /// <summary>A personal Asset is read, and changed, only through a token that includes personal text.</summary>
    private static bool Shows(AgentCaller me, JourneyAsset asset) => me.IncludesPersonal || asset.Visibility == Visibility.Public;

    private static async Task<bool> MayReadAsync(HttpContext http, AgentCaller me, Guid journeyId, Guid assetId) =>
        await JourneyWriter.FindAssetAsync(AgentTools.Db(http), journeyId, assetId) is { } asset && Shows(me, asset);

    private static CallToolResult ConceptNotFound() =>
        AgentTools.Refused(StatusCodes.Status404NotFound, AssetCodes.ConceptNotFound, "There is no such Concept in this journey.");

    private static CallToolResult Answered(Guid journeyId, AssetResult result) => result switch
    {
        { Change: AssetChange.Done, Asset: { } asset } =>
            AgentTools.Answer(JourneyAssetView.Of(asset, JourneyAssetView.UrlOf(journeyId, asset.Id)), JourneyEndpoints.Json),
        { Change: AssetChange.ConceptNotFound } => ConceptNotFound(),
        { Change: AssetChange.NotYours } => AgentTools.Refused(StatusCodes.Status403Forbidden, AssetCodes.NotYours,
            "Only the journey's owner, or whoever supplied this Asset, may rename it."),
        { Change: AssetChange.Full } => AgentTools.Refused(StatusCodes.Status409Conflict, AssetCodes.Full,
            $"This journey keeps as many Assets as it may: {AssetLimits.MaxPerJourney}, or {AssetLimits.MaxJourneyBytes / 1024 / 1024} MB " +
            "together, or the server has no more room for them."),
        _ => AgentTools.NotFound(),
    };
}
