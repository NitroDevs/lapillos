using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lapillos;

/// <summary>Why a file can't be imported, said so that the reader knows what to do.</summary>
public record ImportProblem(string Message);

public class ImportException(string message) : Exception(message);

/// <summary>
/// Makes a new Knowledge Journey from one that another reader exported, so that journeys can be shared. The file may
/// come from anyone, so nothing in it is trusted: it gets new ids, every reference inside it must point to something in
/// it, every link is built here again, and its size is limited. Importing asks the model for nothing.
/// </summary>
public static class JourneyImport
{
    /// <summary>The largest file taken. An export with a few hundred Concepts and their Passages is a few megabytes.</summary>
    public const long MaxBytes = 20 * 1024 * 1024;

    private const int MaxConcepts = 5_000;
    private const int MaxSections = 500;
    private const int MaxPassages = 100;
    private const int MaxHighlights = 500;
    private const int MaxCrossLinks = 20_000;
    private const int MaxVisits = 50_000;

    private const int Short = 1_000;
    private const int Long = 200_000;

    public const string NotAnExport = "This file isn't a journey exported from Lapillos.";
    public const string Damaged = "This journey file is damaged or incomplete, so nothing was imported.";

    /// <summary>
    /// The shape of the export, and nothing looser: every property it always has must be there, nothing may be null
    /// that is never null, and the named values, such as a Concept's Origin, must be spelt as names.
    /// </summary>
    private static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web)
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        MaxDepth = 16,
    };

    /// <summary>
    /// Takes the file as the request's body, and answers with the new journey, or with why it can't be imported. Behind
    /// the same Access and other-site checks as the rest of the api.
    /// </summary>
    public static async Task<IResult> HandleAsync(
        HttpRequest request, JourneyWriter writer, AvailableSources sources, IReaderIdentity readers, CancellationToken ct)
    {
        if (request.ContentLength > MaxBytes) return TooLarge();
        byte[] file;
        try
        {
            file = await ReadAsync(request.Body, ct);
        }
        catch (ImportException)
        {
            return TooLarge();
        }
        catch (BadHttpRequestException e) when (e.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return TooLarge();
        }

        try
        {
            var (journey, lastRead) = Build(Read(file), JourneyEndpoints.Me, DateTime.UtcNow, sources.Zotero);
            await writer.ImportAsync(journey, lastRead);
            return Results.Json(View.Of(journey, readers.NameOf(request.HttpContext)), JourneyEndpoints.Json);
        }
        catch (ImportException e)
        {
            return Results.Json(new ImportProblem(e.Message), JourneyEndpoints.Json, statusCode: StatusCodes.Status400BadRequest);
        }

        static IResult TooLarge() => Results.Json(
            new ImportProblem($"This file is larger than {MaxBytes / 1024 / 1024} MB, the most a journey can be."),
            JourneyEndpoints.Json, statusCode: StatusCodes.Status413PayloadTooLarge);
    }

    /// <summary>Reads at most <see cref="MaxBytes"/>, whatever the request said its length was.</summary>
    private static async Task<byte[]> ReadAsync(Stream body, CancellationToken ct)
    {
        using var copy = new MemoryStream();
        var buffer = new byte[81_920];
        int read;
        while ((read = await body.ReadAsync(buffer, ct)) > 0)
        {
            if (copy.Length + read > MaxBytes) throw new ImportException("too large");
            copy.Write(buffer, 0, read);
        }
        return copy.ToArray();
    }

    /// <summary>The export in the file, once it is known to be one this build can read.</summary>
    public static JourneyExport Read(byte[] file)
    {
        int version;
        try
        {
            using var document = JsonDocument.Parse(file, new JsonDocumentOptions { MaxDepth = 16 });
            var top = document.RootElement;
            if (top.ValueKind != JsonValueKind.Object
                || !top.TryGetProperty("format", out var format) || format.ValueKind != JsonValueKind.String
                || format.GetString() != JourneyExport.FormatName
                || !top.TryGetProperty("version", out var number) || number.ValueKind != JsonValueKind.Number
                || !number.TryGetInt32(out version))
                throw new ImportException(NotAnExport);
        }
        catch (JsonException)
        {
            throw new ImportException(NotAnExport);
        }

        var readable = $"This version of Lapillos reads journey files of version {JourneyExport.OldestReadable} to {JourneyExport.CurrentVersion}";
        if (version > JourneyExport.CurrentVersion)
            throw new ImportException(
                $"This journey was exported by a newer version of Lapillos, in a file of version {version}. {readable}, so update it first.");
        if (version < JourneyExport.OldestReadable)
            throw new ImportException(
                $"This journey was exported by an older version of Lapillos, in a file of version {version}. {readable}.");

        try
        {
            return JsonSerializer.Deserialize<JourneyExport>(file, Json) ?? throw new ImportException(NotAnExport);
        }
        catch (JsonException e)
        {
            throw new ImportException(e.Path is { Length: > 1 } path ? $"{Damaged} The problem is at {path}." : Damaged);
        }
    }

    /// <summary>
    /// A new journey with everything in the export, not yet saved, and where its reader's reading last stopped. The
    /// Concepts, Sections and the rest get new ids when saved: those in the file only say what refers to what.
    /// </summary>
    /// <param name="useZotero">Whether this server has a Zotero library, for the journey to go on writing from.</param>
    public static (KnowledgeJourney Journey, Concept? LastRead) Build(JourneyExport file, string ownerId, DateTime now, bool useZotero)
    {
        Require(file.Concepts.Count is > 0 and <= MaxConcepts, $"A journey has from 1 to {MaxConcepts} Concepts.");
        Require(file.CrossLinks.Count <= MaxCrossLinks, $"A journey has at most {MaxCrossLinks} Cross-links.");
        Require(file.Visits.Count <= MaxVisits, $"A journey has at most {MaxVisits} Visits.");
        Require(file.Journey.Subject is null || Enum.IsDefined(file.Journey.Subject.Value), "The journey's Subject is not one Lapillos knows.");

        var journey = KnowledgeJourney.Imported(
            ownerId, Utc(file.Journey.StartedAt), now, file.Journey.UseWikipedia, file.Journey.UseZotero && useZotero,
            file.Journey.Subject);

        // The file's ids mean something only inside the file.
        var concepts = new Dictionary<string, Concept>(StringComparer.Ordinal);
        var explored = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in file.Concepts)
        {
            var name = Text(part.Name, Short, "A Concept's name", required: true);
            var longest = part.Origin == ConceptOrigin.Start ? MapLimits.StartName : MapLimits.Name;
            Require(MapLimits.Fits(name, longest),
                $"A Concept's name in the file is longer than {longest} characters, runs over more than one line, or holds a web address.");
            Require(part.Id.Length is > 0 and <= 50 && !concepts.ContainsKey(part.Id), $"The Concept \"{name}\" has no id of its own in the file.");
            Require(Enum.IsDefined(part.Origin) && Enum.IsDefined(part.Status), $"The Concept \"{name}\" has an Origin or Status Lapillos doesn't know.");

            Concept? parent = null;
            if (concepts.Count == 0)
                Require(part.ParentId is null && part.Origin == ConceptOrigin.Start, "The file's first Concept must be where the journey starts.");
            else
            {
                Require(part.ParentId is not null && part.Origin != ConceptOrigin.Start, "The file has more than one Concept where the journey starts.");
                Require(concepts.TryGetValue(part.ParentId!, out parent), $"The Concept \"{name}\" leads from a Concept that isn't before it in the file.");
            }
            Require(part.Side is 1 or -1 && part.Tone is >= 0 and <= 5, $"The Concept \"{name}\" has no place on the map.");

            var reading = part.Status == ExplorationStatus.Reading;
            Require(
                reading ? part.Sections.Count is > 0 and <= MaxSections : part.Status == ExplorationStatus.Unexplored && part.Sections.Count == 0,
                $"The Concept \"{name}\" must have text if it was explored, and none if it wasn't.");
            Require(!reading || explored.Add(Concept.KeyOf(name)), $"The Concept \"{name}\" is explored twice in the file.");

            var concept = new Concept(name, Line(part.Why, MapLimits.Why, $"Why \"{name}\" was suggested"), Utc(part.SuggestedAt))
            {
                Parent = parent,
                Origin = part.Origin,
                Side = part.Side,
                Tone = part.Tone,
                Reader = Concept.IsReaders(part.Origin) ? ReaderOf(part.Reader) : null,
                Summary = Line(part.Summary, MapLimits.Summary, $"The summary of \"{name}\""),
                OpenedAt = part.OpenedAt is { } opened ? Utc(opened) : null,
            };
            concepts[part.Id] = concept;
            journey.Concepts.Add(concept);
        }

        // Sections next, as they lead to Concepts anywhere on the map.
        foreach (var part in file.Concepts)
        {
            var concept = concepts[part.Id];
            foreach (var (section, position) in part.Sections.OrderBy(s => s.Position).Select((s, i) => (s, i)))
                concept.Sections.Add(SectionFrom(section, position, concept, concepts));
            if (concept.Sections.Count > 0) concept.ExploredAt = Utc(part.ExploredAt ?? concept.Sections[0].WrittenAt);
        }

        var joined = new HashSet<(Concept, Concept)>();
        foreach (var link in file.CrossLinks)
        {
            var from = Find(concepts, link.From, "A Cross-link");
            var to = Find(concepts, link.To, "A Cross-link");
            Require(from != to && joined.Add((from, to)) && joined.Add((to, from)), "Two Concepts are joined by a Cross-link twice, or one to itself.");
            journey.CrossLinks.Add(new CrossLink(Line(link.Label, MapLimits.Label, "A Cross-link's label", required: true), Utc(link.CreatedAt))
            {
                From = from, To = to,
            });
        }

        foreach (var visit in file.Visits)
            journey.Visits.Add(new Visit(Utc(visit.At)) { Concept = Find(concepts, visit.ConceptId, "A Visit") });

        var lastRead = file.Journey.LastReadConceptId is { } id ? Find(concepts, id, "Where reading stopped") : null;
        return (journey, lastRead);
    }

    private static Section SectionFrom(
        JourneyExport.SectionPart part, int position, Concept concept, Dictionary<string, Concept> concepts)
    {
        var about = $"A Section of \"{concept.Name}\"";
        Require(part.Passages.Count <= MaxPassages && part.Highlights.Count <= MaxHighlights, $"{about} cites or highlights too much.");
        Require(Enum.IsDefined(part.Wikipedia) && Enum.IsDefined(part.Zotero), $"{about} says something about its Sources Lapillos doesn't know.");
        var text = Text(part.Text, Long, about, required: true);

        var numbers = new HashSet<int>();
        var section = new Section(position, text, Line(part.Model, 100, $"{about}'s model", required: true), Utc(part.WrittenAt))
        {
            Wikipedia = part.Wikipedia,
            Zotero = part.Zotero,
            Provider = part.Provider is null ? null : Line(part.Provider, 100, $"{about}'s provider", required: true),
            Passages = [.. part.Passages.Select(p =>
            {
                Require(p.Number > 0 && numbers.Add(p.Number), $"{about} cites two Passages by one number.");
                return PassageFrom(p, about);
            })],
            Asset = part.Asset is null ? null : AssetFrom(part.Asset, about),
            Topic = part.TopicId is null ? null : Find(concepts, part.TopicId, about),
        };
        foreach (var h in part.Highlights)
        {
            Require(h.Start >= 0 && h.Start <= text.Length, $"{about} has a highlight that isn't in its text.");
            section.Highlights.Add(new Highlight(Text(h.Words, Short, "Highlighted words", required: true), h.Start, Utc(h.CreatedAt))
            {
                Topic = Find(concepts, h.TopicId, about),
            });
        }
        return section;
    }

    /// <summary>The links a Passage shows are built from its title and revision, never taken from the file.</summary>
    private static Passage PassageFrom(JourneyExport.PassagePart p, string about)
    {
        Require(Enum.IsDefined(p.Source) && p.RevisionId >= 0, $"{about} cites a Passage Lapillos can't place.");
        var zotero = p.Source == Source.Zotero;
        Require(!zotero || p.ItemKey is null || ZoteroClient.ItemKey().IsMatch(p.ItemKey), $"{about} cites a Zotero item by a key Zotero wouldn't give.");
        return new Passage(
            p.Number, Text(p.Title, Short, "A Passage's title", required: true), Optional(p.Heading, Short, "A Passage's heading"),
            Text(p.Text, Long, "A Passage", required: true), p.RevisionId, Utc(p.RetrievedAt))
        {
            Source = p.Source,
            ItemKey = zotero ? p.ItemKey : null,
            CitationKey = zotero ? Optional(p.CitationKey, Short, "A citation key") : null,
            Reference = zotero ? Optional(p.Reference, Short, "A Passage's reference") : null,
        };
    }

    /// <summary>
    /// Only an image of Wikimedia's, as the server itself would have found it. Its file page's address is built again
    /// from the file's name, which is read from the address the export gave for it.
    /// </summary>
    private static Asset AssetFrom(AssetView a, string about)
    {
        var problem = $"{about} shows an image that isn't one of Wikimedia's.";
        // Every Asset comes from Wikipedia today, so its address must be on a host Wikipedia declares.
        Require(Uri.TryCreate(a.Url, UriKind.Absolute, out var url) && MediaHosts.Serves(Source.Wikipedia, url), problem);

        var page = WikipediaClient.ArticleUrl("File:");
        Require(a.PageUrl.StartsWith(page, StringComparison.Ordinal), problem);
        var fileName = Uri.UnescapeDataString(a.PageUrl[page.Length..]).Replace('_', ' ');
        Require(fileName.Length is > 0 and <= 255 && !fileName.Any(c => char.IsControl(c) || c is '/' or '#' or '?'), problem);
        Require(a.Width is > 0 and <= 10_000 && a.Height is > 0 and <= 10_000, problem);

        return new Asset(
            Text(a.Article, Short, "An image's article", required: true), fileName, url!.GetLeftPart(UriPartial.Path), a.Width, a.Height,
            Optional(a.Author, Short, "An image's author"), Text(a.Licence, 200, "An image's licence", required: true));
    }

    /// <summary>A reader's name, cut to the longest kept. One that holds a web address names nobody.</summary>
    private static string? ReaderOf(string? name) =>
        Readers.Tidy(name) is { } tidy && tidy[..Math.Min(tidy.Length, Readers.MaxName)] is var kept && MapLimits.Fits(kept, Readers.MaxName)
            ? kept
            : null;

    private static Concept Find(Dictionary<string, Concept> concepts, string id, string what) =>
        concepts.TryGetValue(id, out var concept) ? concept : throw new ImportException($"{what} leads to a Concept that isn't in the file.");

    private static string Text(string value, int max, string what, bool required = false)
    {
        Require(value.Length <= max, $"{what} is longer than Lapillos keeps.");
        Require(!required || !string.IsNullOrWhiteSpace(value), $"{what} is empty.");
        return value;
    }

    /// <summary>Text that shows on the map, or names its model: one line within the map's limits, as the server keeps it.</summary>
    private static string Line(string value, int max, string what, bool required = false)
    {
        Require(MapLimits.Fits(value, max), $"{what} is longer than {max} characters, runs over more than one line, or holds a web address.");
        return Text(value, max, what, required);
    }

    private static string? Optional(string? value, int max, string what) => value is null ? null : Text(value, max, what);

    /// <summary>Dates in an export are UTC. One written without a zone is taken as UTC too.</summary>
    private static DateTime Utc(DateTime date) => date.Kind switch
    {
        DateTimeKind.Utc => date,
        DateTimeKind.Local => date.ToUniversalTime(),
        _ => DateTime.SpecifyKind(date, DateTimeKind.Utc),
    };

    private static void Require(bool ok, string problem)
    {
        if (!ok) throw new ImportException(problem);
    }
}
