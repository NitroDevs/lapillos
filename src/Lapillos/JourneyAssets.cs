using System.Buffers.Binary;
using System.Globalization;
using System.IO.Enumeration;
using System.Security.Cryptography;
using System.Text;

namespace Lapillos;

/// <summary>Where an Asset kept with a journey came from.</summary>
public enum AssetOrigin
{
    /// <summary>A reader, or an agent for its Person, supplied the file itself.</summary>
    Upload,
    /// <summary>Copied from material already in the journey, such as an Inline Diagram in a Section, which stays as it was.</summary>
    Extraction,
    /// <summary>A Diagram the reader asked for in their own Chat at a Concept, and kept. The Chat itself stays theirs alone.</summary>
    Chat,
}

/// <summary>
/// Material kept with a Knowledge Journey (ADR 0024), which can support any number of its Concepts through Associations.
/// An image or a PDF a reader or an agent supplied, a Diagram copied from a Section, or a Map. Unlike a Section's picture (<see cref="Asset"/>), which is a public file
/// kept only as an address, the file itself is kept, on the server's disk (<see cref="AssetStore"/>), and goes with the
/// journey: removing an Association or a branch leaves it, and deleting the journey deletes it.
/// </summary>
public class JourneyAsset
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid JourneyId { get; init; }
    public AssetKind Kind { get; init; } = AssetKind.Image;
    public AssetOrigin Origin { get; init; } = AssetOrigin.Upload;
    /// <summary>What it shows, in a line: given when it was supplied, or its file's name.</summary>
    public string Title { get; set; } = "";
    /// <summary>What its bytes are, as the server found them, never as the browser or agent said.</summary>
    public string MediaType { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    /// <summary>Its size in bytes.</summary>
    public long Size { get; init; }
    /// <summary>The SHA-256 of its bytes, in lower-case hex, to tell copies apart and tag answers.</summary>
    public string Sha256 { get; init; } = "";
    /// <summary>
    /// Personal keeps it off a public link, out of an export without personal text and from an agent whose token doesn't
    /// include it. Supplied material starts personal: supplying it is no permission to publish it (ADR 0024).
    /// </summary>
    public Visibility Visibility { get; set; } = Visibility.Personal;
    /// <summary>The Person who supplied it, or for whom an agent did, or who imported the journey it came in.</summary>
    public Guid PersonId { get; init; }
    /// <summary>That Person's name then, when they had one.</summary>
    public string? Reader { get; init; }
    /// <summary>The name of the agent's token that supplied it, when an agent did.</summary>
    public string? AgentName { get; init; }
    public DateTime AddedAt { get; init; }
    /// <summary>The Concepts it supports, oldest link first.</summary>
    public List<Association> Associations { get; init; } = [];

    /// <summary>
    /// A Diagram's Mermaid text, which is what the Diagram is: a picture of it is drawn from it when shown. Empty for any
    /// other kind.
    /// </summary>
    public string? Text { get; init; }

    /// <summary>What a Map is: the link that opens it is built from this. Empty for any other kind.</summary>
    /// <remarks>Kept in the five columns below, each empty when the map hasn't it, rather than as a part that is there or not.</remarks>
    public MapDefinition? Map
    {
        get => Kind == AssetKind.Map ? new(MapPlace, MapLatitude, MapLongitude, MapZoom, MapGooglePlaceId) : null;
        init => (MapPlace, MapLatitude, MapLongitude, MapZoom, MapGooglePlaceId) =
            (value?.Place, value?.Latitude, value?.Longitude, value?.Zoom, value?.GooglePlaceId);
    }

    public string? MapPlace { get; private set; }
    public double? MapLatitude { get; private set; }
    public double? MapLongitude { get; private set; }
    public int? MapZoom { get; private set; }
    public string? MapGooglePlaceId { get; private set; }

    /// <summary>
    /// The Section an extracted Asset was copied from, while it is still kept: it goes when its Concept's branch does, and
    /// the Asset stays.
    /// </summary>
    public Section? FromSection { get; set; }

    /// <summary>The id of <see cref="FromSection"/>, while it is kept.</summary>
    public int? FromSectionId { get; init; }

    /// <summary>The Concept whose Section it was copied from, while it is still on the map.</summary>
    public Concept? FromConcept { get; set; }

    /// <summary>The id of <see cref="FromConcept"/>, while it is on the map.</summary>
#pragma warning disable S1144 // EF Core sets it.
    public int? FromConceptId { get; private set; }
#pragma warning restore S1144

    /// <summary>
    /// Where an extracted Asset was found and who wrote it, kept with it so that it says so after its Section or branch has
    /// gone. Empty for an upload.
    /// </summary>
    public AssetDerivation? Derivation { get; set; }

    /// <summary>Its bytes while it is being imported with a journey, before they are written to the disk. Never stored.</summary>
    internal byte[]? Content { get; set; }

    /// <summary>
    /// Where its file is to be read from, while it is being imported from a file that names it rather than carrying it,
    /// and where in that file it was. Never stored.
    /// </summary>
    internal (JourneyExport.ReferencePart Reference, string Path)? Referenced { get; set; }
}

/// <summary>
/// Where an extracted Asset was found, and who wrote what it was copied from: authorship, kept apart from who saved it.
/// </summary>
/// <remarks>
/// A Diagram kept from a Chat (<see cref="AssetOrigin.Chat"/>) was in a reply, not a Section: <paramref name="ConceptName"/>
/// is the Concept the Chat is about, <paramref name="At"/> is where the fence started in the reply,
/// <paramref name="Version"/> is the Version of the Concept's text then, and the rest is who wrote the reply and when.
/// Nothing else of the Chat is kept with it.
/// </remarks>
/// <param name="ConceptName">The name of the Concept whose Section it was in, when it was copied.</param>
/// <param name="At">Where its fence started in the Section's text, as <see cref="MermaidFence.At"/>.</param>
/// <param name="Version">Which Version of the Concept's text the Section belonged to.</param>
/// <param name="Model">The AI model that wrote the Section, or that the agent said it was.</param>
/// <param name="Provider">That model's provider, when known.</param>
/// <param name="Agent">The agent's token that wrote the Section, when an agent did.</param>
/// <param name="WrittenAt">When the Section was written.</param>
/// <param name="Personal">
/// Whether the Section was personal when it was copied. A Diagram from a personal Section can be made public only once that
/// Section is public, or, when the Section has gone, never.
/// </param>
public sealed record AssetDerivation(
    string ConceptName, int At, int Version, string Model, string? Provider, string? Agent, DateTime WrittenAt, bool Personal);

/// <summary>A link between an Asset and a Concept it supports, in the same journey. It grants no access of its own.</summary>
public class Association
{
#pragma warning disable S1144 // EF Core sets it.
    public int Id { get; private set; }
#pragma warning restore S1144
    public Guid AssetId { get; init; }
    public required Concept Concept { get; init; }
    public DateTime CreatedAt { get; init; }
}

/// <summary>How much an Asset and a journey's Assets may be.</summary>
public static class AssetLimits
{
    /// <summary>
    /// The most one image or PDF may be: as a Picture, which the web app makes smaller before sending, and so that a
    /// journey's export stays portable.
    /// </summary>
    public const int MaxBytes = PictureConcepts.MaxBytes;
    /// <summary>
    /// The most a journey's Assets may be together, so that its export, which carries them in base64, can still be
    /// imported (<see cref="JourneyImport.MaxBytes"/>).
    /// </summary>
    public const long MaxJourneyBytes = 12 * 1024 * 1024;
    /// <summary>The most Assets one journey keeps.</summary>
    public const int MaxPerJourney = 50;
    /// <summary>An Asset's title: one line.</summary>
    public const int Title = 120;
    /// <summary>
    /// The longest a Diagram's Mermaid text may be, in characters: as long as the server's preview draws
    /// (<see cref="Diagrams.Supported"/>).
    /// </summary>
    public const int MaxDiagramText = 4000;
    /// <summary>
    /// The most a request to keep a Diagram may be, in bytes: room for the longest text and title even with every character
    /// escaped in JSON, as the preview's own requests are held to.
    /// </summary>
    public const int MaxDiagramRequestBytes = 32 * 1024;
    /// <summary>
    /// The most a request to keep or read a map may be, in bytes: room for the longest link, title and place with every
    /// character escaped in JSON.
    /// </summary>
    public const int MaxMapRequestBytes = 32 * 1024;
    /// <summary>The widest or tallest image taken.</summary>
    public const int MaxSide = 16_384;
    /// <summary>The most pixels an image may have, so that no browser is asked to draw an enormous one.</summary>
    public const long MaxPixels = 50_000_000;
}

/// <summary>The settings in the section <c>Assets</c>.</summary>
public static class AssetSettings
{
    /// <summary>The most all journeys' Assets may be together, in megabytes, unless set: the disk on Fly is 1 GB.</summary>
    public const int DefaultTotalMegabytes = 200;

    /// <summary>The most all Assets may be together, in bytes.</summary>
    public static long TotalBytes(IConfiguration config) =>
        (ValidTotal(config["Assets:TotalMegabytes"], out int megabytes) ? megabytes : DefaultTotalMegabytes) * 1024L * 1024;

    /// <summary>
    /// The folder Assets are kept in: <c>Assets:Folder</c>, or one named for the database beside it, such as
    /// <c>/data/lapillos-assets</c> for <c>/data/lapillos.db</c>.
    /// </summary>
    public static string Folder(IConfiguration config, string contentRoot, string databasePath) =>
        config["Assets:Folder"] is { Length: > 0 } folder
            ? Path.GetFullPath(Path.Combine(contentRoot, folder))
            : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(databasePath))!, Path.GetFileNameWithoutExtension(databasePath) + "-assets");

    public static IEnumerable<string> Problems(IConfiguration config)
    {
        string? text = config["Assets:TotalMegabytes"];
        if (!string.IsNullOrWhiteSpace(text) && !ValidTotal(text, out _))
        {
            yield return $"Assets:TotalMegabytes is \"{text}\". Set it to how many megabytes all journeys' Assets may be together, " +
                "from 1 to 1000000, or leave it out for 200.";
        }
    }

    private static bool ValidTotal(string? text, out int megabytes) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out megabytes) && megabytes is >= 1 and <= 1_000_000;
}

/// <summary>An image whose bytes were found to be one of the kinds taken.</summary>
public sealed record CheckedImage(string MediaType, int Width, int Height);

/// <summary>A supplied file whose bytes were found to be one Lapillos keeps: an image, or a PDF as a Document.</summary>
/// <param name="Width">An image's width; 0 for a Document.</param>
/// <param name="Height">An image's height; 0 for a Document.</param>
public sealed record AssetFile(AssetKind Kind, string MediaType, int Width, int Height)
{
    public static AssetFile Of(CheckedImage image) => new(AssetKind.Image, image.MediaType, image.Width, image.Height);

    /// <summary>A PDF, which has no size on a screen.</summary>
    public static AssetFile Pdf { get; } = new(AssetKind.Document, PdfCheck.MediaType, 0, 0);

    /// <summary>
    /// What supplied bytes are, by the bytes alone, as an upload, an agent and an import all check them: a PDF when they
    /// begin as one and it can be followed whole, otherwise an image. Nothing, with why, when they are neither.
    /// </summary>
    public static AssetFile? Read(ReadOnlySpan<byte> bytes, out PdfProblem? problem)
    {
        problem = null;
        if (bytes.Length is 0 or > AssetLimits.MaxBytes)
        {
            return null;
        }

        if (PdfCheck.Read(bytes) is { } pdf)
        {
            problem = pdf.Problem;
            return problem is null ? Pdf : null;
        }

        return ImageCheck.Read(bytes) is { } image ? Of(image) : null;
    }
}

/// <summary>
/// Whether bytes are a real image of a kind every browser shows and nothing in it runs: JPEG, PNG, GIF or WebP, taken for
/// what its bytes are, not what it is called. Its structure is read far enough to find its size, which must be sensible.
/// SVG, which can carry script, is never taken.
/// </summary>
public static class ImageCheck
{
    public static CheckedImage? Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is 0 or > AssetLimits.MaxBytes)
        {
            return null;
        }

        var found = Png(bytes) ?? Jpeg(bytes) ?? Gif(bytes) ?? WebP(bytes);
        return found is { } image && Sensible(image.Width, image.Height) ? image : null;
    }

    /// <summary>Whether an image, or a frame in one, is of a size any browser can draw.</summary>
    private static bool Sensible(int width, int height) =>
        width is > 0 and <= AssetLimits.MaxSide && height is > 0 and <= AssetLimits.MaxSide
        && (long)width * height <= AssetLimits.MaxPixels;

    private static ReadOnlySpan<byte> PngStart => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>
    /// A PNG: its chunks follow one another to the end chunk, the first is a header of a depth and colour type PNG has,
    /// and it has image data.
    /// </summary>
    private static CheckedImage? Png(ReadOnlySpan<byte> bytes)
    {
        if (!bytes.StartsWith(PngStart))
        {
            return null;
        }

        int at = PngStart.Length;
        int width = 0, height = 0;
        long data = 0;
        bool first = true;
        while (at + 12 <= bytes.Length)
        {
            uint length = BinaryPrimitives.ReadUInt32BigEndian(bytes[at..]);
            if (length > int.MaxValue || at + 12 + length > bytes.Length)
            {
                return null;
            }

            var type = bytes.Slice(at + 4, 4);
            var content = bytes.Slice(at + 8, (int)length);
            if (first)
            {
                if (!type.SequenceEqual("IHDR"u8) || length != 13 || content[8] is not (1 or 2 or 4 or 8 or 16)
                    || content[9] is not (0 or 2 or 3 or 4 or 6))
                {
                    return null;
                }

                width = (int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(content), int.MaxValue);
                height = (int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(content[4..]), int.MaxValue);
                first = false;
            }
            else if (type.SequenceEqual("IDAT"u8))
            {
                data += length;
            }
            else if (type.SequenceEqual("IEND"u8))
            {
                return data > 0 ? new("image/png", width, height) : null;
            }

            at += 12 + (int)length;
        }

        return null;
    }

    /// <summary>
    /// A JPEG: its segments follow one another from its start to a frame header, which gives its size, then its scan, whose
    /// data runs to the end marker.
    /// </summary>
    private static CheckedImage? Jpeg(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8 || bytes[2] != 0xFF)
        {
            return null;
        }

        int at = 2;
        int width = 0, height = 0;
        while (at + 4 <= bytes.Length)
        {
            if (bytes[at] != 0xFF)
            {
                return null;
            }

            byte marker = bytes[at + 1];
            if (marker == 0xFF)
            {
                // Fill bytes before a marker.
                at++;
                continue;
            }

            if (marker is 0x01 or (>= 0xD0 and <= 0xD7))
            {
                at += 2;
                continue;
            }

            int length = BinaryPrimitives.ReadUInt16BigEndian(bytes[(at + 2)..]);
            if (length < 2 || at + 2 + length > bytes.Length)
            {
                return null;
            }

            if (marker is (>= 0xC0 and <= 0xC3) or (>= 0xC5 and <= 0xC7) or (>= 0xC9 and <= 0xCB) or (>= 0xCD and <= 0xCF))
            {
                if (length < 8)
                {
                    return null;
                }

                height = BinaryPrimitives.ReadUInt16BigEndian(bytes[(at + 5)..]);
                width = BinaryPrimitives.ReadUInt16BigEndian(bytes[(at + 7)..]);
            }
            else if (marker == 0xDA)
            {
                // The scan: image data, which needs a frame header before it and the end marker after it.
                var scan = bytes[(at + 2 + length)..];
                int end = scan.IndexOf([(byte)0xFF, (byte)0xD9]);
                return width > 0 && height > 0 && end > 0 ? new("image/jpeg", width, height) : null;
            }
            else if (marker == 0xD9)
            {
                return null;
            }

            at += 2 + length;
        }

        return null;
    }

    /// <summary>
    /// A GIF: its header and size, its colour table if it has one, then blocks to its trailer, among them at least one
    /// image with data.
    /// </summary>
    private static CheckedImage? Gif(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 14 || !(bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8)))
        {
            return null;
        }

        int width = BinaryPrimitives.ReadUInt16LittleEndian(bytes[6..]), height = BinaryPrimitives.ReadUInt16LittleEndian(bytes[8..]);
        int at = 13 + ColourTable(bytes[10]);
        bool image = false;
        while (at < bytes.Length)
        {
            switch (bytes[at])
            {
                case 0x3B:
                    return image ? new("image/gif", width, height) : null;
                case 0x21 when at + 2 <= bytes.Length:
                    // An extension: its label, then its sub-blocks.
                    at = SubBlocks(bytes, at + 2, out _);
                    break;
                case 0x2C when at + 11 <= bytes.Length:
                    // An image: its descriptor, its own colour table if any, its code size, then its data's sub-blocks. Each
                    // frame is held to the same size as the whole.
                    if (!Sensible(BinaryPrimitives.ReadUInt16LittleEndian(bytes[(at + 5)..]), BinaryPrimitives.ReadUInt16LittleEndian(bytes[(at + 7)..])))
                    {
                        return null;
                    }

                    at += 10 + ColourTable(bytes[at + 9]);
                    if (at >= bytes.Length || bytes[at] is < 1 or > 11)
                    {
                        return null;
                    }

                    at = SubBlocks(bytes, at + 1, out long data);
                    image |= data > 0;
                    break;
                default:
                    return null;
            }

            if (at < 0)
            {
                return null;
            }
        }

        return null;

        static int ColourTable(byte packed) => (packed & 0x80) == 0 ? 0 : 3 * (1 << ((packed & 0x07) + 1));
    }

    /// <summary>Where a GIF's run of sub-blocks starting at <paramref name="at"/> ends, past its empty last one, or -1.</summary>
    private static int SubBlocks(ReadOnlySpan<byte> bytes, int at, out long data)
    {
        data = 0;
        while (at < bytes.Length)
        {
            int size = bytes[at];
            if (size == 0)
            {
                return at + 1;
            }

            data += size;
            at += 1 + size;
        }

        return -1;
    }

    /// <summary>
    /// A WebP: a RIFF file as long as it says, whose chunks follow one another to its end, with a lossy or lossless image,
    /// or an extended header followed by one or by animation frames.
    /// </summary>
    private static CheckedImage? WebP(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 30 || !bytes.StartsWith("RIFF"u8) || !bytes.Slice(8, 4).SequenceEqual("WEBP"u8))
        {
            return null;
        }

        long riff = BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]) + 8L;
        // A RIFF chunk of odd length is padded by a byte, which a writer may leave out at the very end.
        if (riff != bytes.Length && riff + 1 != bytes.Length)
        {
            return null;
        }

        CheckedImage? found = null;
        bool extended = false, frames = false;
        int at = 12;
        while (at + 8 <= bytes.Length)
        {
            var chunk = bytes.Slice(at, 4);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(at + 4)..]);
            if (at + 8 + size > bytes.Length)
            {
                return null;
            }

            var content = bytes.Slice(at + 8, (int)size);
            if (at == 12)
            {
                if (chunk.SequenceEqual("VP8X"u8))
                {
                    if (size < 10)
                    {
                        return null;
                    }

                    extended = true;
                    found = new("image/webp", (content[4] | (content[5] << 8) | (content[6] << 16)) + 1,
                        (content[7] | (content[8] << 8) | (content[9] << 16)) + 1);
                }
                else
                {
                    return Lossy(chunk, content) ?? Lossless(chunk, content);
                }
            }
            else if ((Lossy(chunk, content) ?? Lossless(chunk, content)) is { } image)
            {
                // The image inside is held to the same size as the canvas.
                if (!Sensible(image.Width, image.Height))
                {
                    return null;
                }

                frames = true;
            }
            else if (chunk.SequenceEqual("ANMF"u8) && size > 16)
            {
                // A frame: where it is, then its width and height, less one, in 24 bits each.
                if (!Sensible((content[6] | (content[7] << 8) | (content[8] << 16)) + 1, (content[9] | (content[10] << 8) | (content[11] << 16)) + 1))
                {
                    return null;
                }

                frames = true;
            }

            at += 8 + (int)size + (int)(size & 1);
        }

        return extended && frames ? found : null;

        static CheckedImage? Lossy(ReadOnlySpan<byte> chunk, ReadOnlySpan<byte> content) =>
            // A key frame's start code, then 14 bits of width and of height, then its data.
            chunk.SequenceEqual("VP8 "u8) && content.Length > 10 && content[3] == 0x9D && content[4] == 0x01 && content[5] == 0x2A
                ? new("image/webp", BinaryPrimitives.ReadUInt16LittleEndian(content[6..]) & 0x3FFF,
                    BinaryPrimitives.ReadUInt16LittleEndian(content[8..]) & 0x3FFF)
                : null;

        static CheckedImage? Lossless(ReadOnlySpan<byte> chunk, ReadOnlySpan<byte> content)
        {
            if (!chunk.SequenceEqual("VP8L"u8) || content.Length <= 5 || content[0] != 0x2F)
            {
                return null;
            }

            uint bits = BinaryPrimitives.ReadUInt32LittleEndian(content[1..]);
            return new("image/webp", (int)(bits & 0x3FFF) + 1, (int)((bits >> 14) & 0x3FFF) + 1);
        }
    }
}

/// <summary>
/// Where the files of journeys' Assets are kept: a folder on the server's disk, beside the database, with a folder for
/// each journey that has any, and each file named by its Asset's id, never by what the reader called it. Only the server's
/// own user may read them. The database says what each is; a file is written before its row is saved, and deleted after
/// its row is. A file never changes once it is written: another file is another Asset, with another id.
/// </summary>
/// <param name="totalBytes">The most all journeys' Assets may be together.</param>
public sealed class AssetStore(string folder, long totalBytes = AssetSettings.DefaultTotalMegabytes * 1024L * 1024)
{
    public string Folder { get; } = folder;

    /// <summary>The most all journeys' Assets may be together, in bytes.</summary>
    public long TotalBytes { get; } = totalBytes;

    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>Where a backup's files are unpacked, until they are taken (<see cref="Take"/>) or dropped.</summary>
    public string Unpacked { get; } = Path.Combine(folder, ".restoring");

    /// <summary>The files a database kept for an undo names. They stay when their Asset or journey is deleted.</summary>
    public IReadOnlySet<(Guid JourneyId, Guid AssetId)> Kept
    {
        get => kept;
        set => kept = value;
    }

    private volatile IReadOnlySet<(Guid JourneyId, Guid AssetId)> kept = new HashSet<(Guid, Guid)>();
    private readonly Lock holding = new();
    private readonly List<Action> held = [];
    private int holds;

    /// <summary>
    /// Until it is disposed, a file that is to be deleted stays, and goes afterwards. A backup copies the database first,
    /// then the files that copy names: as no file changes, and none goes meanwhile, the two are from the same moment.
    /// </summary>
    public IDisposable HoldDeletes()
    {
        lock (holding)
        {
            holds++;
        }

        return new Hold(this);
    }

    private void Release()
    {
        lock (holding)
        {
            if (--holds > 0)
            {
                return;
            }

            foreach (var delete in held)
            {
                try
                {
                    delete();
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // Its row has gone: a file left behind is only wasted space.
                }
            }

            held.Clear();
        }
    }

    /// <summary>Deletes now, or once nothing holds deletes.</summary>
    private void WhenFree(Action delete)
    {
        lock (holding)
        {
            if (holds > 0)
            {
                held.Add(delete);
            }
            else
            {
                delete();
            }
        }
    }

    private sealed class Hold(AssetStore store) : IDisposable
    {
        private int released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref released, 1) == 0)
            {
                store.Release();
            }
        }
    }

    /// <summary>Whether the file is there, as long as its Asset says it is. Quick: its bytes aren't read.</summary>
    public bool Has(Guid journeyId, Guid assetId, long size) =>
        new FileInfo(PathOf(journeyId, assetId)) is { Exists: true } file && file.Length == size;

    /// <summary>Whether the file is there with the very bytes its Asset was kept with.</summary>
    public async Task<bool> IsWholeAsync(AssetFileName file, CancellationToken ct)
    {
        await using var stream = Open(file.JourneyId, file.AssetId);
        return stream is not null && Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct)) == file.Sha256;
    }

    public string PathOf(Guid journeyId, Guid assetId) =>
        Path.Combine(Folder, journeyId.ToString("N", CultureInfo.InvariantCulture), assetId.ToString("N", CultureInfo.InvariantCulture));

    /// <summary>Writes the file whole, to a temporary name first, so that it is never found half written.</summary>
    public async Task SaveAsync(Guid journeyId, Guid assetId, byte[] bytes, CancellationToken ct)
    {
        string path = PathOf(journeyId, assetId);
        string temporary = path + ".saving";
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        try
        {
            await using (var file = Begin(Path.GetDirectoryName(path)!, temporary, options))
            {
                await file.WriteAsync(bytes, ct);
            }

            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    /// <summary>
    /// Moves a whole file from a backup into its place. It is on the same disk, in <see cref="Unpacked"/>, so it takes no
    /// more room.
    /// </summary>
    public void Take(string from, Guid journeyId, Guid assetId)
    {
        string path = PathOf(journeyId, assetId);
        lock (holding)
        {
            MakeFolder(Path.GetDirectoryName(path)!);
            File.Move(from, path, overwrite: true);
        }
    }

    private void MakeFolder(string journeyFolder)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(journeyFolder);
        }
        else
        {
            Directory.CreateDirectory(Folder, OwnerOnly);
            Directory.CreateDirectory(journeyFolder, OwnerOnly);
        }
    }

    /// <summary>
    /// Makes a journey's folder and the first file in it as one, so that the folder isn't deleted for being empty in
    /// between, as when the journey's last file goes just then.
    /// </summary>
    private FileStream Begin(string journeyFolder, string file, FileStreamOptions options)
    {
        lock (holding)
        {
            MakeFolder(journeyFolder);
            return new FileStream(file, options);
        }
    }

    /// <summary>The file, to read, or nothing when it isn't there.</summary>
    public FileStream? Open(Guid journeyId, Guid assetId)
    {
        try
        {
            // Shared for deleting, so that an Asset or journey deleted while its file is being sent goes all the same.
            return new FileStream(PathOf(journeyId, assetId), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// What every file in the folder takes, whether or not a row still points at it. A backup's, which nobody has put back
    /// yet, don't count.
    /// </summary>
    /// <remarks>
    /// No journey's folder goes while they are counted: Windows denies access to a folder that is just being deleted, which
    /// can't be told from a folder the server may not read. A backup's folder is deleted without waiting for this, so it
    /// isn't opened at all.
    /// </remarks>
    public long UsedBytes()
    {
        string unpacked = Path.GetFullPath(Unpacked);
        lock (holding)
        {
            return Directory.Exists(Folder)
                ? new FileSystemEnumerable<FileInfo>(
                    Folder,
                    (ref FileSystemEntry entry) => (FileInfo)entry.ToFileSystemInfo(),
                    // Nothing is skipped, and a folder that can't be read is an error, neither of which is the default.
                    new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false })
                {
                    ShouldIncludePredicate = (ref FileSystemEntry entry) => !entry.IsDirectory,
                    ShouldRecursePredicate = (ref FileSystemEntry entry) => entry.ToFullPath() != unpacked,
                }.Sum(LengthOf)
                : 0;
        }

        // A file just saved may take its own name while they are counted, and no longer be there under its temporary one.
        static long LengthOf(FileInfo file)
        {
            try
            {
                return file.Length;
            }
            catch (FileNotFoundException)
            {
                return 0;
            }
        }
    }

    /// <summary>The whole file, or nothing when it isn't there.</summary>
    public async Task<byte[]?> ReadAsync(Guid journeyId, Guid assetId, CancellationToken ct)
    {
        await using var file = Open(journeyId, assetId);
        if (file is null)
        {
            return null;
        }

        // Files never change once written, so one array of its length holds it.
        byte[] bytes = new byte[file.Length];
        await file.ReadExactlyAsync(bytes, ct);
        return bytes;
    }

    public void Delete(Guid journeyId, Guid assetId) => WhenFree(() => DeleteNow(journeyId, assetId));

    private void DeleteNow(Guid journeyId, Guid assetId)
    {
        if (kept.Contains((journeyId, assetId)))
        {
            return;
        }

        File.Delete(PathOf(journeyId, assetId));
        string journeyFolder = Path.GetDirectoryName(PathOf(journeyId, assetId))!;
        if (Directory.Exists(journeyFolder) && !Directory.EnumerateFileSystemEntries(journeyFolder).Any())
        {
            Directory.Delete(journeyFolder);
        }
    }

    /// <summary>Deletes every file of the journeys, once they are gone from the database.</summary>
    public void DeleteJourneys(IEnumerable<Guid> journeyIds)
    {
        Guid[] ids = [.. journeyIds];
        WhenFree(() => DeleteJourneysNow(ids));
    }

    private void DeleteJourneysNow(Guid[] journeyIds)
    {
        foreach (var id in journeyIds)
        {
            if (kept.Any(k => k.JourneyId == id))
            {
                DeleteAllButKept(id);
                continue;
            }

            string journeyFolder = Path.Combine(Folder, id.ToString("N", CultureInfo.InvariantCulture));
            if (Directory.Exists(journeyFolder))
            {
                Directory.Delete(journeyFolder, recursive: true);
            }
        }
    }

    private void DeleteAllButKept(Guid journeyId)
    {
        string journeyFolder = Path.Combine(Folder, journeyId.ToString("N", CultureInfo.InvariantCulture));
        foreach (string path in Directory.Exists(journeyFolder) ? Directory.GetFiles(journeyFolder) : [])
        {
            if (!Guid.TryParseExact(Path.GetFileName(path), "N", out var assetId) || !kept.Contains((journeyId, assetId)))
            {
                File.Delete(path);
            }
        }
    }

    /// <summary>The SHA-256 of bytes, in lower-case hex, as an Asset keeps it.</summary>
    public static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}

/// <summary>Why a request about a journey's Assets was refused, as the api and the MCP server answer it.</summary>
public static class AssetCodes
{
    /// <summary>
    /// 400: the file isn't a JPEG, PNG, GIF or WebP image, or a PDF where one is taken, or is damaged, too wide or too
    /// tall.
    /// </summary>
    public const string NotAnImage = "notAnImage";

    /// <summary>400: the file begins as a PDF, but its structure can't be followed to its catalogue and every page: damaged or cut short.</summary>
    public const string DocumentInvalid = "documentInvalid";

    /// <summary>400: the PDF is encrypted, so nobody could open it without its password. Lapillos keeps none.</summary>
    public const string DocumentEncrypted = "documentEncrypted";

    /// <summary>413: the file is larger than <see cref="AssetLimits.MaxBytes"/>.</summary>
    public const string TooLarge = "assetTooLarge";

    /// <summary>409: the journey keeps as many Assets, or as many bytes of them, as it may, or the server does.</summary>
    public const string Full = "assetsFull";

    /// <summary>400: the title isn't one line of 1 to 120 characters with no web address.</summary>
    public const string TitleInvalid = "assetTitleInvalid";

    /// <summary>400: the request isn't a form with one file in <c>file</c>.</summary>
    public const string FileMissing = "assetFileMissing";

    /// <summary>404: there is no such Concept in the journey to link the Asset with.</summary>
    public const string ConceptNotFound = "conceptNotFound";

    /// <summary>
    /// 409: the Asset supports Concepts, and the delete didn't say how many it expected, or the number has changed. The
    /// answer lists them, as <c>concepts</c>, so that the reader can be told before it goes.
    /// </summary>
    public const string InUse = "assetInUse";

    /// <summary>403: only the journey's owner, or whoever supplied the Asset, may delete it.</summary>
    public const string NotYours = "assetNotYours";

    /// <summary>400: the request to keep a Diagram doesn't say its Section, where it starts and its text.</summary>
    public const string DiagramRequestInvalid = "diagramRequestInvalid";

    /// <summary>404: there is no such Section in the journey, current or of an earlier Version.</summary>
    public const string SectionNotFound = "sectionNotFound";

    /// <summary>
    /// 409: the Section has no completed Mermaid fence starting there whose text is the one sent: it has changed since it was
    /// read, or the request points elsewhere. Nothing was kept.
    /// </summary>
    public const string DiagramStale = "diagramStale";

    /// <summary>400: the Diagram isn't one the server's preview draws, so it isn't kept.</summary>
    public const string DiagramNotSupported = "diagramNotSupported";

    /// <summary>400: the map has neither a place nor coordinates, or one of them out of range, or the request has both a map and a link, or neither.</summary>
    public const string MapInvalid = "mapInvalid";

    /// <summary>400: the link isn't one on Google Maps, or has no place or coordinates in it.</summary>
    public const string MapLinkInvalid = "mapLinkInvalid";

    /// <summary>400: the link is a shortened one, which doesn't say where it leads. The server doesn't ask Google.</summary>
    public const string MapLinkShortened = "mapLinkShortened";

    /// <summary>400: the link is to directions, Street View, a map made in My Maps or a saved list, none of which is kept, even in part.</summary>
    public const string MapLinkNotSupported = "mapLinkNotSupported";

    /// <summary>404: the Person's own Chat at the Concept has no such reply.</summary>
    public const string ReplyNotFound = "chatReplyNotFound";

    /// <summary>409: a Diagram copied from a personal Section stays personal until that Section is public.</summary>
    public const string PersonalSource = "assetPersonalSource";

    /// <summary>400: the setting to keep Diagrams as they are written doesn't say <c>enabled</c>, true or false.</summary>
    public const string ExtractionSettingInvalid = "extractionSettingInvalid";
}

/// <summary>A Concept an Asset supports.</summary>
public record AssetUseView(string Id, string Name);

/// <summary>An Asset kept with a journey, as the api and agents see it.</summary>
/// <param name="Url">Where its file is, for the web app. Left out for a Map, which has none.</param>
/// <param name="Reader">Who supplied it, by name. Left out on a public link.</param>
/// <param name="Agent">The agent's token that supplied it, when one did.</param>
/// <param name="Concepts">The Concepts it supports, in the order they were linked. On a public link, only those it shows.</param>
/// <param name="Text">A Diagram's Mermaid text, which is the Diagram. Left out for an image.</param>
/// <param name="Derivation">Where an extracted Asset was found and who wrote it. Left out for an upload.</param>
/// <param name="FileMissing">
/// True when its file isn't on the server, or is cut short, as after a database was put back without its files, so that nothing can show it
/// and an export has no file for it. Left out otherwise.
/// </param>
/// <param name="Map">What a Map is. Left out for any other kind.</param>
/// <param name="MapUrl">The link that opens a Map in Google Maps, built from <paramref name="Map"/> for each answer.</param>
public record JourneyAssetView(
    Guid Id, AssetKind Kind, AssetOrigin Origin, string Title, string MediaType, int Width, int Height, long Size,
    [property: System.Text.Json.Serialization.JsonConverter(typeof(CamelCaseEnum<Visibility>))] Visibility Visibility, DateTime AddedAt, string? Reader, string? Agent, IReadOnlyList<AssetUseView> Concepts,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Url,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Text = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] DerivationView? Derivation = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool FileMissing = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] MapDefinition? Map = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? MapUrl = null)
{
    /// <summary>With whether its file is missing from the store.</summary>
    public static JourneyAssetView Of(JourneyAsset asset, string url, AssetStore store, IEnumerable<AssetUseView>? concepts = null) =>
        Of(asset, url, concepts) with { FileMissing = asset.Kind.HasFile() && !store.Has(asset.JourneyId, asset.Id, asset.Size) };

    public static JourneyAssetView Of(JourneyAsset asset, string url, IEnumerable<AssetUseView>? concepts = null) => new(
        asset.Id, asset.Kind, asset.Origin, asset.Title, asset.MediaType, asset.Width, asset.Height, asset.Size, asset.Visibility,
        asset.AddedAt, asset.Reader, asset.AgentName,
        [.. concepts ?? asset.Associations.OrderBy(a => a.Id).Select(a => new AssetUseView(View.Id(a.Concept), a.Concept.Name))],
        asset.Map is null ? url : null, asset.Text, DerivationView.Of(asset), Map: asset.Map,
        MapUrl: asset.Map is { } map ? GoogleMaps.UrlOf(map) : null);

    public static string UrlOf(Guid journeyId, Guid assetId) => $"/api/journeys/{journeyId}/assets/{assetId}/file";

    public static string PublicUrlOf(string token, Guid assetId) => $"{PublicLinks.Api}/{token}/assets/{assetId}/file";
}

/// <summary>Where an extracted Asset was found, and who wrote the Section it was found in.</summary>
/// <param name="ConceptId">The Concept it was found in, such as c12, while that Concept is on the map.</param>
/// <param name="ConceptName">That Concept's name when it was copied, kept after the Concept has gone.</param>
/// <param name="SectionId">The Section it was found in, while that Section is kept.</param>
/// <param name="At">Where its fence started in that Section's text.</param>
/// <param name="Version">Which Version of the Concept's text that Section belonged to.</param>
/// <param name="Model">The AI model that wrote the Section, or that the agent said it was.</param>
/// <param name="Agent">The agent's token that wrote the Section, when one did.</param>
/// <param name="Personal">Whether the Section was personal when it was copied.</param>
public record DerivationView(
    string? ConceptId, string ConceptName, int? SectionId, int At, int Version, string Model, string? Provider, string? Agent,
    DateTime WrittenAt, bool Personal)
{
    public static DerivationView? Of(JourneyAsset asset) => asset.Derivation is not { } from ? null : new(
        asset.FromConceptId is { } concept ? View.Id(concept) : null, from.ConceptName, asset.FromSectionId, from.At,
        from.Version, from.Model, from.Provider, from.Agent, from.WrittenAt, from.Personal);
}

/// <summary>The title an Asset is given from what was typed, or from its file's name when nothing was.</summary>
public static class AssetTitles
{
    /// <summary>The title as one line, or nothing when it is too long, holds a web address or is empty.</summary>
    public static string? From(string? typed, string? fileName, string unnamed = "Image")
    {
        if (!string.IsNullOrWhiteSpace(typed))
        {
            return MapLimits.Line(typed, AssetLimits.Title) is { Length: > 0 } line ? line : null;
        }

        string stem = Path.GetFileNameWithoutExtension(fileName ?? "");
        var tidy = new StringBuilder(stem.Length);
        foreach (char c in stem)
        {
            tidy.Append(c is '_' or '-' ? ' ' : c);
        }

        string? named = MapLimits.Line(tidy.ToString(), AssetLimits.Title);
        if (named is null && tidy.Length > 0)
        {
            string cut = string.Join(' ', tidy.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            named = MapLimits.Line(cut[..Math.Min(cut.Length, AssetLimits.Title)], AssetLimits.Title);
        }

        return named is { Length: > 0 } ? named : unnamed;
    }
}

/// <summary>What a Diagram Asset is called when nobody named it, and what its text is.</summary>
public static class DiagramTitles
{
    /// <summary>The media type a Diagram's text is kept and sent as.</summary>
    public const string MediaType = "text/vnd.mermaid";

    /// <summary>What kind of Diagram the text defines, as the web app labels it.</summary>
    public static string KindOf(string text)
    {
        // The preview ignores blank lines and indentation, so the first line may not be the type.
        string first = text.TrimStart();
        return first.StartsWith("timeline", StringComparison.Ordinal) ? "Timeline"
            : first.StartsWith("sequenceDiagram", StringComparison.Ordinal) ? "Sequence diagram"
            : "Flowchart";
    }

    /// <summary>Its kind and the Concept it was found in, such as "Timeline from Pumice", as one line.</summary>
    public static string Of(string text, string conceptName)
    {
        string kind = KindOf(text);
        string title = $"{kind} from {conceptName}";
        return MapLimits.Line(title.Length <= AssetLimits.Title ? title : title[..AssetLimits.Title].TrimEnd(), AssetLimits.Title)
            ?? kind;
    }
}
