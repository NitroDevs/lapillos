using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>Why a file can't be imported, said so that the reader knows what to do.</summary>
/// <param name="Message">The first problem, as older clients show it.</param>
/// <param name="Problems">Every problem found, each with where it is in the file, as a path in the journey schema.</param>
public record ImportProblem(string Message, IReadOnlyList<ProblemAt>? Problems = null);

/// <summary>One problem with a journey, or part of one, and where it is.</summary>
/// <param name="Path">Where it is, such as <c>$.concepts[3].sections[0].passages[1]</c>. <c>$</c> is the whole file.</param>
public record ProblemAt(string Path, string Message);

/// <summary>A journey, or part of one, that can't be taken, with every problem found.</summary>
public class ImportException(string message, string path = "$") : Exception(message)
{
    /// <summary>Where the first problem is, from the part that was being read.</summary>
    public string Path { get; } = path;

    /// <summary>Every problem found. Just the one, at <see cref="Path"/>, unless more were collected.</summary>
    public IReadOnlyList<ProblemAt> Problems { get; init; } = [new(path, message)];
}

/// <summary>
/// Makes a new Knowledge Journey from one that another reader exported, so that journeys can be shared. The file may
/// come from anyone, so nothing in it is trusted: it gets new ids, every reference inside it must point to something in
/// it, every link is built here again, and its size is limited. Importing asks the model for nothing.
/// </summary>
public static partial class JourneyImport
{
    /// <summary>The largest file taken. An export with a few hundred Concepts and their Passages is a few megabytes.</summary>
    public const long MaxBytes = 20 * 1024 * 1024;

    private const int MaxConcepts = 5_000;
    private const int MaxSections = 500;
    private const int MaxPassages = 100;
    private const int MaxHighlights = 500;
    private const int MaxCrossLinks = 20_000;
    private const int MaxVisits = 50_000;
    private const int MaxSources = 20;
    private const int MaxLooseTopics = 5_000;
    private const int MaxBridges = 5_000;

    private const int Short = 1_000;
    internal const int Long = 200_000;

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
        HttpRequest request, JourneyWriter writer, SourceRegistry sources, SourceAccess access, CurrentPerson me, LapillosDb db,
        AssetStore store, CancellationToken ct)
    {
        if (request.ContentLength > MaxBytes)
        {
            return TooLarge();
        }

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
            return await KeepAsync(Read(file), writer, sources, access, me, db, store, ct);
        }
        catch (ImportException e)
        {
            return Refused(e);
        }

        static IResult TooLarge() => Results.Json(
            new ImportProblem($"This file is larger than {MaxBytes / 1024 / 1024} MB, the most a journey can be."),
            JourneyEndpoints.Json, statusCode: StatusCodes.Status413PayloadTooLarge);
    }

    private static IResult Refused(ImportException e) =>
        Results.Json(new ImportProblem(e.Message, e.Problems), JourneyEndpoints.Json, statusCode: StatusCodes.Status400BadRequest);

    /// <summary>Makes the journey in the file a new one of the Person's own, and answers with it, or with why it can't be.</summary>
    internal static async Task<IResult> KeepAsync(
        JourneyExport export, JourneyWriter writer, SourceRegistry sources, SourceAccess access, CurrentPerson me, LapillosDb db,
        AssetStore store, CancellationToken ct)
    {
        try
        {
            // A reader's journey goes on writing only from the Sources they may use.
            var grant = access.For(me);
            var (journey, lastRead) = Build(
                export, me.Id, DateTime.UtcNow, [.. sources.All.Select(s => s.Manifest.Id).Where(grant.MayUse)],
                MayLink(sources));
            await ReadReferencedAsync(journey, db, store, me.Id, ct);
            await writer.ImportAsync(journey, lastRead);
            return Results.Json(
                View.Of(journey, me, new OwnerView(me.Id, me.Name)) with
                {
                    AssetsLeftOut = LeftOut(export),
                    LinksLeftOut = LinksLeftOut(export, MayLink(sources)),
                    PartsOncePersonal = PartsOncePersonal(export),
                }, JourneyEndpoints.Json);
        }
        catch (ImportException e)
        {
            return Refused(e);
        }
    }

    /// <summary>
    /// How many parts of a file from before version 48 were marked personal, for its reader to know of before they share the
    /// journey, where they now show as the rest does. Null when none was.
    /// </summary>
    internal static int? PartsOncePersonal(JourneyExport export)
    {
        int parts = Marked(export).Count(m => !m.Within);
        return parts == 0 ? null : parts;
    }

    /// <summary>How many marks a file is refused with at most, as its size isn't held to a journey's limits yet.</summary>
    private const int MaxMarks = 100;

    /// <summary>Where each part is that the file marks personal, and whether it is within another that is.</summary>
    private static IEnumerable<(string At, bool Within)> Marked(JourneyExport export)
    {
        foreach (var (ci, concept) in export.Concepts.Index())
        {
            string at = $"$.concepts[{ci}]";
            foreach (var (si, section) in concept.Sections.Index())
            {
                bool personal = section.Visibility == FormerMark.Personal;
                if (personal)
                {
                    yield return ($"{at}.sections[{si}].visibility", false);
                }

                foreach (var (pi, passage) in section.Passages.Index())
                {
                    if (passage.Visibility == FormerMark.Personal)
                    {
                        yield return ($"{at}.sections[{si}].passages[{pi}].visibility", personal);
                    }
                }
            }

            foreach (var (ei, dated) in (concept.Events ?? []).Index())
            {
                if (dated.Visibility == FormerMark.Personal)
                {
                    yield return ($"{at}.events[{ei}].visibility", false);
                }
            }

            if (concept.HopEvidence?.Personal == true)
            {
                yield return ($"{at}.hopEvidence.personal", false);
            }
        }

        foreach (var (bi, bridge) in (export.Bridges ?? []).Index())
        {
            if (bridge.ClosingEvidence?.Personal == true)
            {
                yield return ($"$.bridges[{bi}].closingEvidence.personal", false);
            }
        }

        foreach (var (ai, asset) in (export.Assets ?? []).Index())
        {
            if (asset.Visibility == FormerMark.Personal)
            {
                yield return ($"$.assets[{ai}].visibility", false);
            }
        }
    }

    /// <summary>
    /// Whether an Asset in the file has no file of its own, as it was missing where the journey was exported: it is there by
    /// its title only, and an import leaves it out.
    /// </summary>
    private static bool Fileless(JourneyExport.AssetPart part) =>
        part.Data is null && part.Reference is null && part.Kind.HasFile();

    /// <summary>The titles of the Assets an import of the file leaves out, for whoever imports it, or null when there are none.</summary>
    public static IReadOnlyList<string>? LeftOut(JourneyExport file) =>
        file.Assets?.Where(Fileless).Select(a => MapLimits.Line(a.Title, AssetLimits.Title) ?? "An Asset with no title").ToList() is { Count: > 0 } titles
            ? titles : null;

    /// <summary>
    /// The Passages whose link is left out, as <see cref="PassageFrom"/> leaves it: where each is, and why. Null when there
    /// are none.
    /// </summary>
    internal static IReadOnlyList<ProblemAt>? LinksLeftOut(JourneyExport file, Func<string, string?, bool> mayLink)
    {
        var problems = file.Concepts.SelectMany((c, ci) => c.Sections.SelectMany((s, si) =>
            LinksLeftOut(s.Passages, $"$.concepts[{ci}].sections[{si}].", mayLink))).ToList();
        return problems.Count > 0 ? problems : null;
    }

    private static IEnumerable<ProblemAt> LinksLeftOut(
        IEnumerable<JourneyExport.PassagePart> passages, string at, Func<string, string?, bool> mayLink) =>
        passages.Select((p, i) => (Passage: p, Index: i, Source: SourceCatalog.IdOf(p.Source)))
            .Where(p => p.Passage.ItemKey is not null && p.Source is not null
                && SourceCatalog.Find(p.Source)?.LinksCheckedWhenStored == true && !mayLink(p.Source, p.Passage.ItemKey))
            .Select(p => new ProblemAt($"{at}passages[{p.Index}].itemKey", p.Source == GivenPages.Id
                ? "The Passage was kept without its link: only an https page on the public web can be linked to, with no port, user name or password."
                : "The Passage was kept without its link: this server's settings don't let that Source link there."));

    /// <summary>
    /// Which links a whole journey's Passages keep: those this server's settings allow, and those to a page a reader gave,
    /// on the public web.
    /// </summary>
    internal static Func<string, string?, bool> MayLink(SourceRegistry sources) => (id, key) => id == GivenPages.Id
        ? key is not null && GivenPages.AddressOf(key) == key
        : sources.Find(id) is ISettingsLinkedSource linked && linked.MayLinkTo(key);

    /// <summary>Reads at most <see cref="MaxBytes"/>, whatever the request said its length was.</summary>
    private static async Task<byte[]> ReadAsync(Stream body, CancellationToken ct)
    {
        using var copy = new MemoryStream();
        byte[] buffer = new byte[81_920];
        int read;
        while ((read = await body.ReadAsync(buffer, ct)) > 0)
        {
            if (copy.Length + read > MaxBytes)
            {
                throw new ImportException("too large");
            }

            await copy.WriteAsync(buffer.AsMemory(0, read), ct);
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
            {
                throw new ImportException(NotAnExport);
            }

            // No list in an export holds null, which the shape below can't say.
            if (version is >= JourneyExport.OldestReadable and <= JourneyExport.CurrentVersion && NullIn(top) is { } path)
            {
                throw new ImportException($"{Damaged} The problem is at ${path}.", $"${path}");
            }
        }
        // Invalid text, such as half of a character, is only found when it is read.
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw new ImportException(NotAnExport);
        }

        string readable = $"This version of Lapillos reads journey files of version {JourneyExport.OldestReadable} to {JourneyExport.CurrentVersion}";
        if (version > JourneyExport.CurrentVersion)
        {
            throw new ImportException(
                $"This journey was exported by a newer version of Lapillos, in a file of version {version}. {readable}, so update it first.");
        }

        if (version < JourneyExport.OldestReadable)
        {
            throw new ImportException(
                $"This journey was exported by an older version of Lapillos, in a file of version {version}. {readable}.");
        }

        try
        {
            var export = JsonSerializer.Deserialize<JourneyExport>(file, Json) ?? throw new ImportException(NotAnExport);
            // No export of this version marks anything. One that does was written by somebody who believes that it hides.
            return version < FormerMarks.EndedIn || Marked(export).Take(MaxMarks).Select(m => m.At).ToList() is not [var first, ..] marks
                ? export
                : throw new ImportException($"{FormerMarks.Why} The problem is at {first}.", first)
                {
                    Problems = [.. marks.Select(at => new ProblemAt(at, FormerMarks.Why))],
                };
        }
        catch (JsonException e)
        {
            throw e.Path is { Length: > 1 } path
                ? new ImportException($"{Damaged} The problem is at {path}.", path)
                : new ImportException(Damaged);
        }
    }

    /// <summary>Where a list in the file holds null, or nothing when none does.</summary>
    private static string? NullIn(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject()
            .Select(p => NullIn(p.Value) is { } within ? $".{p.Name}{within}" : null).FirstOrDefault(p => p is not null),
        JsonValueKind.Array => element.EnumerateArray()
            .Select((e, i) => e.ValueKind == JsonValueKind.Null ? $"[{i}]" : NullIn(e) is { } within ? $"[{i}]{within}" : null)
            .FirstOrDefault(p => p is not null),
        _ => null,
    };

    /// <summary>
    /// A new journey with everything in the export, not yet saved, and where its reader's reading last stopped. The
    /// Concepts, Sections and the rest get new ids when saved: those in the file only say what refers to what.
    /// </summary>
    /// <param name="usable">
    /// The Sources this server has switched on. The journey goes on writing from those of its Sources that are among them,
    /// and its Sections keep what every Source gave them.
    /// </param>
    /// <param name="mayLink">
    /// Whether a Passage of a Source whose links are set in this server's settings, such as trusted websites, may keep its
    /// link: a page on a site this server trusts. Its text is kept either way. Without it, no such link is kept.
    /// </param>
    /// <param name="agent">The name of the agent's token importing it, when an agent does.</param>
    public static (KnowledgeJourney Journey, Concept? LastRead) Build(
        JourneyExport file, Guid ownerId, DateTime now, IReadOnlyCollection<string> usable, Func<string, string?, bool>? mayLink = null,
        string? agent = null)
    {
        Require(file.Concepts.Count is > 0 and <= MaxConcepts, $"A journey has from 1 to {MaxConcepts} Concepts.");
        Require(file.CrossLinks.Count <= MaxCrossLinks, $"A journey has at most {MaxCrossLinks} Cross-links.");
        Require(file.Visits.Count <= MaxVisits, $"A journey has at most {MaxVisits} Visits.");
        Require(file.Journey.Subject is null || Enum.IsDefined(file.Journey.Subject.Value), "The journey's Subject is not one Lapillos knows.");

        var named = file.Journey.Sources ?? [
            .. file.Journey.UseWikipedia ? [WikipediaSource.Id] : Array.Empty<string>(),
            .. file.Journey.UseZotero ? [ZoteroSource.Id] : Array.Empty<string>()];
        Require(named.Count <= MaxSources, $"A journey uses at most {MaxSources} Sources.");
        Require(file.Journey.Goal is null || (file.Journey.Goal.Trim().Length > 0 && file.Journey.Goal == file.Journey.Goal.Trim()
            && MapLimits.Fits(file.Journey.Goal, MapLimits.Goal)),
            $"The journey's goal is one line of at most {MapLimits.Goal} characters, with no web address.");
        var journey = KnowledgeJourney.Imported(
            ownerId, Utc(file.Journey.StartedAt), now, named.Select(SourceCatalog.IdOf).OfType<string>().Where(usable.Contains), file.Journey.Subject,
            file.Journey.Goal, Utc(file.ExportedAt), agent);

        // The file's ids mean something only inside the file.
        var looseTopics = LooseTopicsFrom(file.LooseTopics, journey);
        var bridges = new Dictionary<string, (JourneyExport.BridgePart Part, Bridge? Made)>(StringComparer.Ordinal);
        Require((file.Bridges?.Count ?? 0) <= MaxBridges, $"A journey has at most {MaxBridges} Bridges.");
        foreach (var bridge in file.Bridges ?? [])
        {
            Require(bridge.Id.Length is > 0 and <= 50 && !bridges.ContainsKey(bridge.Id) && Enum.IsDefined(bridge.Reach),
                "A Bridge in the file has no id of its own, or a reach Lapillos doesn't know.");
            bridges[bridge.Id] = (bridge, null);
        }
        var joinedLoose = new HashSet<string>(StringComparer.Ordinal);

        var concepts = new Dictionary<string, Concept>(StringComparer.Ordinal);
        var explored = new HashSet<string>(StringComparer.Ordinal);
        // Every problem is collected, part by part. A Concept under one that can't be taken isn't checked further, as
        // its only problem would be its parent's.
        var problems = new List<ProblemAt>();
        var failed = new HashSet<string>(StringComparer.Ordinal);
        for (int index = 0; index < file.Concepts.Count; index++)
        {
            var part = file.Concepts[index];
            if (part.ParentId is { } parentId && failed.Contains(parentId))
            {
                failed.Add(part.Id);
                continue;
            }

            if (!Collect(problems, $"$.concepts[{index}]", () => AddConcept(part, journey, concepts, explored, bridges, looseTopics, joinedLoose)))
            {
                failed.Add(part.Id);
            }
        }

        // A name leads to one Concept: one that has it and is explored or had others merged into it, or the one that a
        // Concept of that name was merged into.
        var holders = file.Concepts.Where(p => concepts.ContainsKey(p.Id)).Select(p => (Part: p, Concept: concepts[p.Id]))
            .Where(c => c.Part.Status == ExplorationStatus.Reading || c.Concept.HoldsNames)
            .ToLookup(c => c.Concept.NameKey, c => c.Concept, StringComparer.Ordinal);
        var mergedNames = new Dictionary<string, Concept>(StringComparer.Ordinal);
        for (int index = 0; index < file.Concepts.Count; index++)
        {
            var part = file.Concepts[index];
            if (!concepts.TryGetValue(part.Id, out var concept) || failed.Contains(part.Id))
            {
                continue;
            }

            Collect(problems, $"$.concepts[{index}].mergedNames", () =>
            {
                foreach (string name in concept.MergedNames)
                {
                    string key = Concept.KeyOf(name);
                    Require(holders[key].All(c => c == concept)
                        && (mergedNames.TryAdd(key, concept) || mergedNames[key] == concept),
                        $"\"{name}\" was merged into \"{concept.Name}\" in the file, and is another Concept's name too.");
                }
            });
        }

        // Sections next, as they lead to Concepts anywhere on the map.
        var sections = new Dictionary<int, Section?>();
        for (int index = 0; index < file.Concepts.Count; index++)
        {
            var part = file.Concepts[index];
            if (!concepts.TryGetValue(part.Id, out var concept) || failed.Contains(part.Id))
            {
                continue;
            }

            var ordered = part.Sections.Select((s, i) => (Section: s, Index: i)).OrderBy(s => s.Section.Position).ToList();
            for (int position = 0; position < ordered.Count; position++)
            {
                var (section, at) = ordered[position];
                Collect(problems, $"$.concepts[{index}].sections[{at}]", () =>
                {
                    var made = SectionFrom(section, position, concept, concepts, mayLink);
                    concept.Sections.Add(made);
                    // What a Diagram Asset was copied from, by the Section's id in the file. An id two Sections share
                    // leads to neither.
                    if (section.Id is { } fileId && !sections.TryAdd(fileId, made))
                    {
                        sections[fileId] = null;
                    }
                });
            }

            if (concept.Sections.Count > 0)
            {
                concept.ExploredAt = Utc(part.ExploredAt ?? concept.Sections[0].WrittenAt);
            }
        }

        // A Bridge with no stone left in the file is left out, as the server leaves none.
        foreach (var (_, made) in bridges.Values)
        {
            if (made is not null)
            {
                journey.Bridges.Add(made);
            }
        }

        var joined = new HashSet<(Concept, Concept)>();
        for (int index = 0; index < file.CrossLinks.Count; index++)
        {
            var link = file.CrossLinks[index];
            Collect(problems, $"$.crossLinks[{index}]", () =>
            {
                var from = Find(concepts, link.From, "A Cross-link");
                var to = Find(concepts, link.To, "A Cross-link");
                Require(from != to && joined.Add((from, to)) && joined.Add((to, from)), "Two Concepts are joined by a Cross-link twice, or one to itself.");
                journey.CrossLinks.Add(new CrossLink(Line(link.Label, MapLimits.Label, "A Cross-link's label", required: true), Utc(link.CreatedAt))
                {
                    From = from,
                    To = to,
                });
            });
        }

        // A Bridge between two Concepts ends on an explored Concept other than its start, its stones hold no Loose
        // topic, and one Cross-link runs from its last stone to where it ends.
        for (int index = 0; index < (file.Bridges?.Count ?? 0); index++)
        {
            var part = file.Bridges![index];
            if (bridges[part.Id].Made is not { } made || (part.ToId is null && part.Why is null && part.ClosingWikipediaLinked is null && part.ClosingEvidence is null))
            {
                continue;
            }

            Collect(problems, $"$.bridges[{index}]", () =>
            {
                // A cemented Bridge whose far end or last stone was deleted keeps its steer, with nowhere to end.
                made.Why = part.Why is null ? null : Line(part.Why, MapLimits.Why, "A Bridge's steer", required: true);
                if (part.ToId is null)
                {
                    Require(part.ClosingWikipediaLinked is null && part.ClosingEvidence is null, "Only a closing Hop can have a Wikipedia link check.");
                    return;
                }

                string problem = "A Bridge between two Concepts doesn't end on an explored Concept by a Cross-link from its last stone.";
                Require(concepts.TryGetValue(part.ToId, out var to) && to.ExploredAt is not null && to != made.From, problem);
                var stones = journey.StonesOf(made);
                Require(stones.Count > 0 && stones.TrueForAll(c => c.LooseTopicId is null), problem);
                made.To = to;
                made.ClosingWikipediaLinked = part.ClosingWikipediaLinked;
                made.ClosingEvidence = Evidence(part.ClosingEvidence);
                Require(journey.ClosingLinkOf(made) is not null, problem);
            });
        }

        for (int index = 0; index < file.Visits.Count; index++)
        {
            var visit = file.Visits[index];
            Collect(problems, $"$.visits[{index}]", () => journey.Visits.Add(
                new Visit(Utc(visit.At)) { Concept = Find(concepts, visit.ConceptId, "A Visit"), PersonId = journey.OwnerId }));
        }

        Require(journey.Concepts.Sum(c => c.Events.Count) <= DatedEvent.MostInJourney, $"A journey has at most {DatedEvent.MostInJourney} Events.");
        ErasFrom(file.Eras ?? [], journey, concepts, problems);

        Concept? lastRead = null;
        if (file.Journey.LastReadConceptId is { } id)
        {
            Collect(problems, "$.journey.lastReadConceptId", () => lastRead = Find(concepts, id, "Where reading stopped"));
        }

        var assets = file.Assets ?? [];
        Require(assets.Count <= AssetLimits.MaxPerJourney, $"A journey has at most {AssetLimits.MaxPerJourney} Assets.");
        var assetIds = new HashSet<string>(StringComparer.Ordinal);
        // Each PDF by its id in the file, for the Passages that cite it.
        var documents = new Dictionary<string, JourneyAsset>(StringComparer.Ordinal);
        long assetBytes = 0;
        for (int index = 0; index < assets.Count; index++)
        {
            var part = assets[index];
            Collect(problems, $"$.assets[{index}]", () =>
            {
                Require(part is not null, "An Asset in the file is empty.");
                if (Fileless(part!))
                {
                    // Its file was missing where it was exported, as the file says: nothing to keep. The answer names it.
                    return;
                }

                var asset = AssetFrom(part!, journey, concepts, sections, assetIds, $"$.assets[{index}]");
                assetBytes += asset.Size;
                Require(assetBytes <= AssetLimits.MaxJourneyBytes,
                    $"A journey's Assets are at most {AssetLimits.MaxJourneyBytes / 1024 / 1024} MB together.");
                journey.Assets.Add(asset);
                if (asset.Kind == AssetKind.Document)
                {
                    documents[part!.Id] = asset;
                }
            });
        }

        // An imported PDF is a new Asset, so what cites it leads to that one, or to none when the file doesn't hold it.
        foreach (var passages in concepts.Values.SelectMany(c => c.Sections).Select(s => s.Passages))
        {
            for (int i = 0; i < passages.Count; i++)
            {
                if (passages[i].SourceId == SuppliedDocuments.Id)
                {
                    passages[i] = passages[i].Keyed(
                        documents.TryGetValue($"a{passages[i].ItemKey}", out var document) ? SuppliedDocuments.KeyOf(document.Id) : null);
                    passages[i].Retitle(document?.Title ?? passages[i].Title);
                }
            }
        }

        if (problems.Count > 0)
        {
            throw new ImportException(problems[0].Message, problems[0].Path) { Problems = problems };
        }

        return (journey, lastRead);
    }

    /// <summary>
    /// An Asset from the file, taken only if its file is an image or PDF the server would take itself: its kind, size and
    /// dimensions are read from its bytes again, whatever the file says, and an image is never taken as a Document or the
    /// other way round. It is its importer's, as what they supplied is.
    /// </summary>
    private static JourneyAsset AssetFrom(
        JourneyExport.AssetPart part, KnowledgeJourney journey, Dictionary<string, Concept> concepts, Dictionary<int, Section?> sections,
        HashSet<string> ids, string path)
    {
        Require(part.Id.Length is > 0 and <= 50 && ids.Add(part.Id), "An Asset has no id of its own in the file.");
        string title = Line(part.Title ?? "", AssetLimits.Title, "An Asset's title", required: true);
        Require(part.Kind is AssetKind.Image or AssetKind.Document or AssetKind.Diagram or AssetKind.Map && Enum.IsDefined(part.Origin),
            $"The Asset \"{title}\" is of a kind or origin Lapillos doesn't know.");
        Require(part.Origin != AssetOrigin.Chat || part.Kind == AssetKind.Diagram, $"The Asset \"{title}\" is said to be from a Chat, which gives only Diagrams.");
        if (part.Kind == AssetKind.Diagram)
        {
            return DiagramFrom(part, title, journey, concepts, sections);
        }

        if (part.Kind == AssetKind.Map)
        {
            return MapFrom(part, title, journey, concepts);
        }

        string what = part.Kind == AssetKind.Document ? "PDF" : "image";
        if (part.Data is null && part.Reference is { } reference)
        {
            return ReferencedFrom(part, reference, title, what, journey, concepts, path);
        }

        Require((part.Data?.Length ?? 0) is > 0 and <= (AssetLimits.MaxBytes + 2) / 3 * 4,
            $"The Asset \"{title}\" has no {what}, or one larger than {AssetLimits.MaxBytes / 1024 / 1024} MB.");
        byte[] bytes = new byte[part.Data!.Length * 3 / 4];
        Require(Convert.TryFromBase64String(part.Data, bytes, out int written), $"The {what} of the Asset \"{title}\" isn't base64.");
        bytes = bytes[..written];
        var file = AssetFile.Read(bytes, out var problem);
        Require(problem != PdfProblem.Encrypted, $"The PDF of the Asset \"{title}\" is encrypted, and Lapillos keeps none.");
        Require(file is not null && file.Kind == part.Kind, part.Kind == AssetKind.Document
            ? $"The PDF of the Asset \"{title}\" isn't a whole PDF Lapillos can keep."
            : $"The image of the Asset \"{title}\" isn't a JPEG, PNG, GIF or WebP image Lapillos can keep.");
        var linked = new HashSet<Concept>();
        foreach (string? conceptId in part.ConceptIds ?? [])
        {
            Require(conceptId is not null, $"The Asset \"{title}\" supports a Concept with no id.");
            Require(linked.Add(Find(concepts, conceptId!, $"The Asset \"{title}\"")), $"The Asset \"{title}\" supports a Concept twice.");
        }

        var added = Utc(part.AddedAt);
        return new JourneyAsset
        {
            JourneyId = journey.Id,
            Kind = part.Kind,
            Origin = part.Origin,
            Title = title,
            MediaType = file!.MediaType,
            Width = file.Width,
            Height = file.Height,
            Size = bytes.Length,
            Sha256 = AssetStore.Hash(bytes),
            PersonId = journey.OwnerId,
            Reader = ReaderOf(part.Reader),
            AgentName = AgentOf(part.Agent),
            AddedAt = added,
            Associations = [.. linked.Select(c => new Association { Concept = c, CreatedAt = added })],
            Content = bytes,
        };
    }

    /// <summary>
    /// An image or PDF the file names by where its file is rather than carrying it. Its bytes are read from there, and
    /// checked as any supplied file is, only once the journey is built, by <see cref="ReadReferencedAsync"/>.
    /// </summary>
    private static JourneyAsset ReferencedFrom(
        JourneyExport.AssetPart part, JourneyExport.ReferencePart reference, string title, string what, KnowledgeJourney journey,
        Dictionary<string, Concept> concepts, string path)
    {
        Require(reference.JourneyId != Guid.Empty && reference.AssetId != Guid.Empty
            && reference.Size is > 0 and <= AssetLimits.MaxBytes
            && reference.Sha256 is { Length: 64 } hash && hash.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f')),
            $"The {what} of the Asset \"{title}\" is named by a reference Lapillos can't follow, or one larger than {AssetLimits.MaxBytes / 1024 / 1024} MB.");
        var linked = new HashSet<Concept>();
        foreach (string? conceptId in part.ConceptIds ?? [])
        {
            Require(conceptId is not null, $"The Asset \"{title}\" supports a Concept with no id.");
            Require(linked.Add(Find(concepts, conceptId!, $"The Asset \"{title}\"")), $"The Asset \"{title}\" supports a Concept twice.");
        }

        var added = Utc(part.AddedAt);
        return new JourneyAsset
        {
            JourneyId = journey.Id,
            Kind = part.Kind,
            Origin = part.Origin,
            Title = title,
            Size = reference.Size,
            Sha256 = reference.Sha256,
            PersonId = journey.OwnerId,
            Reader = ReaderOf(part.Reader),
            AgentName = AgentOf(part.Agent),
            AddedAt = added,
            Associations = [.. linked.Select(c => new Association { Concept = c, CreatedAt = added })],
            Referenced = (reference, path),
        };
    }

    /// <summary>
    /// Reads the file of each image and PDF the journey's file named by a reference, from the journey and Asset it names,
    /// for a Person who may read them there: that journey must be one they may read, and its bytes must be the ones the reference says, and a file the
    /// server would take.
    /// Nothing is fetched from anywhere else. Every file that can't be read is named, with what to do instead.
    /// </summary>
    public static async Task ReadReferencedAsync(
        KnowledgeJourney journey, LapillosDb db, AssetStore? store, Guid personId, CancellationToken ct = default)
    {
        var problems = new List<ProblemAt>();
        foreach (var asset in journey.Assets.Where(a => a.Referenced is not null))
        {
            var (reference, path) = asset.Referenced!.Value;
            string what = asset.Kind == AssetKind.Document ? "PDF" : "image";
            byte[]? bytes = null;
            var kept = await db.Journeys.ReadableBy(personId).Where(j => j.Id == reference.JourneyId)
                .SelectMany(j => j.Assets, (j, a) => new { a.Id, a.Sha256, a.Kind })
                .Where(a => a.Id == reference.AssetId).SingleOrDefaultAsync(ct);
            if (store is not null && kept is not null && kept.Kind == asset.Kind && kept.Sha256 == reference.Sha256)
            {
                try
                {
                    bytes = await store.ReadAsync(reference.JourneyId, reference.AssetId, ct);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // A file the server can't read is one this import can't take, and is said so with the rest.
                    bytes = null;
                }
            }

            // Its size too, which the journey's and the server's room are counted by.
            var file = bytes is not null && bytes.LongLength == reference.Size && AssetStore.Hash(bytes) == reference.Sha256
                ? AssetFile.Read(bytes, out _)
                : null;
            if (file is null || file.Kind != asset.Kind)
            {
                problems.Add(new(path, $"The {what} of the Asset \"{asset.Title}\" isn't in the file, and can't be read here from the journey it names: " +
                    "that journey or Asset isn't one you may read, has changed, or is gone."));
                continue;
            }

            asset.Content = bytes;
            asset.MediaType = file.MediaType;
            asset.Width = file.Width;
            asset.Height = file.Height;
            asset.Referenced = null;
        }

        if (problems.Count > 0)
        {
            string count = problems.Count == 1 ? "1 Asset's file" : $"{problems.Count} Assets' files";
            throw new ImportException(
                $"{count} aren't in this file and can't be read here, so nothing was imported. Export the journey from the app, " +
                "or by export_journey with withFiles, whose file carries each file, or give each of those Assets its file, in base64, as data.", problems[0].Path)
            { Problems = problems };
        }
    }

    /// <summary>
    /// A Diagram Asset from the file, taken only if its Mermaid text is one the server would keep itself: one its preview
    /// draws. Where it was found comes with it, linked again with its Concept and Section when the file has them.
    /// </summary>
    private static JourneyAsset DiagramFrom(
        JourneyExport.AssetPart part, string title, KnowledgeJourney journey, Dictionary<string, Concept> concepts,
        Dictionary<int, Section?> sections)
    {
        Require(part.Data is null && part.Text is { Length: > 0 and <= AssetLimits.MaxDiagramText }
            && Diagrams.Supported(part.Text.ReplaceLineEndings("\n")),
            $"The Diagram Asset \"{title}\" has no Mermaid text Lapillos can draw, or has a file.");
        var linked = new HashSet<Concept>();
        foreach (string? conceptId in part.ConceptIds ?? [])
        {
            Require(conceptId is not null, $"The Asset \"{title}\" supports a Concept with no id.");
            Require(linked.Add(Find(concepts, conceptId!, $"The Asset \"{title}\"")), $"The Asset \"{title}\" supports a Concept twice.");
        }

        AssetDerivation? derivation = null;
        Concept? fromConcept = null;
        Section? fromSection = null;
        if (part.Derivation is { } from)
        {
            string problem = $"Where the Diagram Asset \"{title}\" was found isn't said as Lapillos says it.";
            Require(from.At >= 0 && from.Version >= 1, problem);
            string conceptName = Line(from.ConceptName ?? "", MapLimits.StartName, "The name of the Concept a Diagram was found in", required: true);
            // Who wrote what it was found in, held to the rules for a Section's writer.
            string model = Line(from.Model ?? "", 100, $"The model that wrote what the Diagram Asset \"{title}\" was found in", required: true);
            string? provider = from.Provider is null ? null : Line(from.Provider, 100, $"The provider that wrote what the Diagram Asset \"{title}\" was found in", required: true);
            fromConcept = from.ConceptId is { } conceptId ? Find(concepts, conceptId, $"The Asset \"{title}\"") : null;
            // A Section left out of the file leaves the Diagram where it is, without it.
            fromSection = from.SectionId is { } sectionId && sections.TryGetValue(sectionId, out var found) && found is not null
                && fromConcept?.Sections.Contains(found) == true ? found : null;
            // A Section comes in as its Concept's current text, Version 1, whatever its Version was where it was exported.
            derivation = new(conceptName, from.At, fromSection?.Version ?? from.Version, model, provider, AgentOf(from.Agent), Utc(from.WrittenAt));
        }

        var added = Utc(part.AddedAt);
        return new JourneyAsset
        {
            JourneyId = journey.Id,
            Kind = AssetKind.Diagram,
            Origin = part.Origin,
            Title = title,
            MediaType = DiagramTitles.MediaType,
            Size = System.Text.Encoding.UTF8.GetByteCount(part.Text!),
            Sha256 = AssetStore.Hash(System.Text.Encoding.UTF8.GetBytes(part.Text!)),
            Text = part.Text,
            PersonId = journey.OwnerId,
            Reader = ReaderOf(part.Reader),
            AgentName = AgentOf(part.Agent),
            AddedAt = added,
            FromConcept = fromConcept,
            FromSection = fromSection,
            Derivation = derivation,
            Associations = [.. linked.Select(c => new Association { Concept = c, CreatedAt = added })],
        };
    }

    /// <summary>
    /// A Map from the file, taken only if its definition is one the server would keep itself. The link that opens it is built
    /// here, so a file's own would count for nothing.
    /// </summary>
    private static JourneyAsset MapFrom(
        JourneyExport.AssetPart part, string title, KnowledgeJourney journey, Dictionary<string, Concept> concepts)
    {
        Require(part is { Map: not null, Data: null, Reference: null, Text: null, Derivation: null, Origin: AssetOrigin.Upload },
            $"The Map Asset \"{title}\" has no map, or has what only another kind of Asset has.");
        var map = part.Map!;
        Require(map.Problem() is null, $"The Map Asset \"{title}\" isn't one Lapillos can keep. {map.Problem()}");
        var linked = new HashSet<Concept>();
        foreach (string? conceptId in part.ConceptIds ?? [])
        {
            Require(conceptId is not null, $"The Asset \"{title}\" supports a Concept with no id.");
            Require(linked.Add(Find(concepts, conceptId!, $"The Asset \"{title}\"")), $"The Asset \"{title}\" supports a Concept twice.");
        }

        var added = Utc(part.AddedAt);
        byte[] bytes = map.ToBytes();
        return new JourneyAsset
        {
            JourneyId = journey.Id,
            Kind = AssetKind.Map,
            Origin = part.Origin,
            Title = title,
            MediaType = MapDefinition.MediaType,
            Size = bytes.Length,
            Sha256 = AssetStore.Hash(bytes),
            Map = map,
            PersonId = journey.OwnerId,
            Reader = ReaderOf(part.Reader),
            AgentName = AgentOf(part.Agent),
            AddedAt = added,
            Associations = [.. linked.Select(c => new Association { Concept = c, CreatedAt = added })],
        };
    }

    /// <summary>An agent's token's name from a file, as a token's name was taken when it was made, which is all it was checked against then.</summary>
    private static string? AgentOf(string? name) =>
        Readers.Tidy(new string([.. (name ?? "").Where(c => !char.IsControl(c))])) is { } agent
            ? agent[..Math.Min(agent.Length, AgentTokenLimits.MaxName)]
            : null;

    /// <summary>
    /// Runs one part's checks, and keeps its problem, with the part's path in front of any path the problem has within it.
    /// </summary>
    /// <returns>Whether the part was taken.</returns>
    private static bool Collect(List<ProblemAt> problems, string path, Action read)
    {
        try
        {
            read();
            return true;
        }
        catch (ImportException e)
        {
            problems.AddRange(e.Problems.Select(p => p with { Path = p.Path == "$" ? path : path + p.Path.TrimStart('$') }));
            return false;
        }
    }

    private static void AddConcept(
        JourneyExport.ConceptPart part, KnowledgeJourney journey, Dictionary<string, Concept> concepts, HashSet<string> explored,
        Dictionary<string, (JourneyExport.BridgePart Part, Bridge? Made)> bridges, Dictionary<string, LooseTopic> looseTopics,
        HashSet<string> joinedLoose)
    {
        string name = Text(part.Name, Short, "A Concept's name", required: true);
        int longest = part.Origin == ConceptOrigin.Start ? MapLimits.StartName : MapLimits.Name;
        Require(MapLimits.Fits(name, longest),
            $"A Concept's name in the file is longer than {longest} characters, runs over more than one line, or holds a web address.");
        Require(part.Id.Length is > 0 and <= 50 && !concepts.ContainsKey(part.Id), $"The Concept \"{name}\" has no id of its own in the file.");
        Require(Enum.IsDefined(part.Origin) && Enum.IsDefined(part.Status), $"The Concept \"{name}\" has an Origin or Status Lapillos doesn't know.");

        Concept? parent = null;
        if (concepts.Count == 0)
        {
            Require(part.ParentId is null && part.Origin == ConceptOrigin.Start, "The file's first Concept must be where the journey starts.");
        }
        else
        {
            Require(part.ParentId is not null && part.Origin != ConceptOrigin.Start, "The file has more than one Concept where the journey starts.");
            Require(concepts.TryGetValue(part.ParentId!, out parent), $"The Concept \"{name}\" leads from a Concept that isn't before it in the file.");
        }
        Require(part.Side is 1 or -1 && part.Tone is >= 0 and <= 5, $"The Concept \"{name}\" has no place on the map.");

        bool reading = part.Status == ExplorationStatus.Reading;
        Require(
            reading ? part.Sections.Count is > 0 and <= MaxSections : part.Status == ExplorationStatus.Unexplored && part.Sections.Count == 0,
            $"The Concept \"{name}\" must have text if it was explored, and none if it wasn't.");
        Require(!reading || explored.Add(Concept.KeyOf(name)), $"The Concept \"{name}\" is explored twice in the file.");

        var (bridge, loose) = BridgeOf(part, name, parent, concepts, bridges, looseTopics, joinedLoose);
        var concept = new Concept(name, Line(part.Why, MapLimits.Why, $"Why \"{name}\" was suggested"), Utc(part.SuggestedAt))
        {
            Parent = parent,
            BridgeId = bridge?.Id,
            HopLabel = bridge is null ? null : Line(part.HopLabel ?? "", MapLimits.Label, $"How \"{name}\" is reached", required: true),
            WikipediaLinked = part.WikipediaLinked,
            HopEvidence = Evidence(part.HopEvidence),
            LooseTopicId = loose?.Id,
            Origin = part.Origin,
            Side = part.Side,
            Tone = part.Tone,
            Reader = Concept.IsReaders(part.Origin) ? ReaderOf(part.Reader) : null,
            Summary = Line(part.Summary, MapLimits.Summary, $"The summary of \"{name}\""),
            OpenedAt = part.OpenedAt is { } opened ? Utc(opened) : null,
            AnchorSourceId = AnchorOf(part.Anchor, name)?.SourceId,
            AnchorKey = part.Anchor?.ItemKey,
            OtherNames = NamesOf(part.OtherNames, name, "other", MapLimits.OtherNames, MapLimits.Name),
            MergedNames = NamesOf(part.MergedNames, name, "merged", MapLimits.MergedNames, MapLimits.StartName),
        };
        concept.Pages.AddRange(PagesOf(part, name));
        concept.Events.AddRange(EventsOf(part, name));
        concepts[part.Id] = concept;
        journey.Concepts.Add(concept);
    }

    private static IEnumerable<LinkedPage> PagesOf(JourneyExport.ConceptPart part, string name)
    {
        var pages = part.Pages ?? [];
        Require(pages.Count <= LinkedPage.Most, $"The Concept \"{name}\" has more than {LinkedPage.Most} pages.");
        Require(pages.All(p => p?.Url is { } url && GivenPages.AddressOf(url) == url) && pages.DistinctBy(p => p.Url).Count() == pages.Count,
            $"The Concept \"{name}\" has a page whose address Lapillos can't use, or has it twice.");
        // A page without a title of its own has its host as one, which may look like an address.
        return pages.Select(p => new LinkedPage(
            p.Url, p.Title == new Uri(p.Url).Host ? p.Title : Line(p.Title, GivenPages.MaxTitle, $"The title of a page of \"{name}\"", required: true),
            Utc(p.AddedAt))
        {
            Reader = ReaderOf(p.Reader),
        });
    }

    private static Dictionary<string, LooseTopic> LooseTopicsFrom(IReadOnlyList<JourneyExport.LooseTopicPart>? parts, KnowledgeJourney journey)
    {
        Require((parts?.Count ?? 0) <= MaxLooseTopics, $"A journey has at most {MaxLooseTopics} Loose topics.");
        var looseTopics = new Dictionary<string, LooseTopic>(StringComparer.Ordinal);
        foreach (var part in parts ?? [])
        {
            string name = Line(part.Name ?? "", MapLimits.Name, "A Loose topic's name", required: true);
            Require(part.Id.Length is > 0 and <= 50 && !looseTopics.ContainsKey(part.Id), $"The Loose topic \"{name}\" has no id of its own in the file.");
            var loose = new LooseTopic(name, part.Why is null ? null : Line(part.Why, MapLimits.Why, $"Why \"{name}\" is wanted", required: true),
                Utc(part.CreatedAt))
            {
                Reader = ReaderOf(part.Reader),
            };
            looseTopics[part.Id] = loose;
            journey.LooseTopics.Add(loose);
        }
        return looseTopics;
    }

    /// <summary>
    /// The Bridge a Concept is a stone of, made the first time one of its stones comes, and the Loose topic it is. A stone
    /// hangs from its Bridge's start or from the stone before it; a Loose topic is the stone of one Bridge, and the last.
    /// </summary>
    private static (Bridge? Bridge, LooseTopic? Loose) BridgeOf(
        JourneyExport.ConceptPart part, string name, Concept? parent, Dictionary<string, Concept> concepts,
        Dictionary<string, (JourneyExport.BridgePart Part, Bridge? Made)> bridges, Dictionary<string, LooseTopic> looseTopics,
        HashSet<string> joinedLoose)
    {
        string problem = $"The Concept \"{name}\" is on a Bridge Lapillos can't place.";
        bool stone = part.Origin is ConceptOrigin.Bridge or ConceptOrigin.Loose;
        Require(stone == (part.BridgeId is not null) && part.Origin == ConceptOrigin.Loose == (part.LooseTopicId is not null), problem);
        if (part.BridgeId is null)
        {
            Require(part.HopLabel is null && part.WikipediaLinked is null && part.HopEvidence is null, problem);
            return (null, null);
        }

        Require(bridges.TryGetValue(part.BridgeId, out var entry), problem);
        var bridge = entry.Made;
        if (bridge is null)
        {
            Require(concepts.TryGetValue(entry.Part.FromId, out var from) && from == parent, problem);
            bridge = new Bridge(entry.Part.Reach, Utc(entry.Part.CreatedAt)) { From = from!, Reader = ReaderOf(entry.Part.Reader) };
            bridges[part.BridgeId] = (entry.Part, bridge);
        }
        else
        {
            Require(parent?.BridgeId == bridge.Id && parent.LooseTopicId is null, problem);
        }

        LooseTopic? loose = null;
        if (part.LooseTopicId is not null)
        {
            Require(looseTopics.TryGetValue(part.LooseTopicId, out loose) && joinedLoose.Add(part.LooseTopicId)
                && Concept.KeyOf(loose.Name) == Concept.KeyOf(name), problem);
        }

        return (bridge, loose);
    }

    private static Section SectionFrom(
        JourneyExport.SectionPart part, int position, Concept concept, Dictionary<string, Concept> concepts,
        Func<string, string?, bool>? mayLink)
    {
        string about = $"A Section of \"{concept.Name}\"";
        Require(part.Passages.Count <= MaxPassages && part.Highlights.Count <= MaxHighlights, $"{about} cites or highlights too much.");
        string unknown = $"{about} says something about its Sources Lapillos doesn't know.";
        Require(Enum.IsDefined(part.Wikipedia) && Enum.IsDefined(part.Zotero), unknown);
        var sources = part.Sources ?? [new(WikipediaSource.Id, part.Wikipedia), new(ZoteroSource.Id, part.Zotero)];
        Require(sources.Count <= MaxSources, unknown);
        var used = new List<SectionSource>();
        foreach (var source in sources)
        {
            string? id = SourceCatalog.IdOf(source.SourceId);
            Require(id is not null && Enum.IsDefined(source.Use) && used.All(u => u.SourceId != id), unknown);
            if (source.Use != SourceUse.Off)
            {
                used.Add(new(id!, source.Use));
            }
        }
        string text = Text(part.Text, Long, about, required: true);

        var numbers = new HashSet<int>();
        var section = new Section(position, text, Line(part.Model, 100, $"{about}'s model", required: true), Utc(part.WrittenAt))
        {
            Sources = used,
            Provider = part.Provider is null ? null : Line(part.Provider, 100, $"{about}'s provider", required: true),
            Passages = [.. part.Passages.Select((p, i) =>
            {
                try
                {
                    Require(p.Number > 0 && numbers.Add(p.Number), $"{about} cites two Passages by one number.");
                    return PassageFrom(p, about, mayLink);
                }
                catch (ImportException e)
                {
                    throw new ImportException(e.Message, $"$.passages[{i}]");
                }
            })],
            Agent = AgentOf(part.Agent, about),
            Asset = part.Asset is null ? null : AssetFrom(part.Asset, about),
            Media = [.. MediaFrom(part.Media, about)],
            Topic = part.TopicId is null ? null : Find(concepts, part.TopicId, about),
        };
        // A file or an agent may leave its Sources out, but what cites a PDF was written from one.
        if (!section.DrawsOnDocuments && section.Passages.Exists(p => p.SourceId == SuppliedDocuments.Id))
        {
            section.Sources.Add(new(SuppliedDocuments.Id, SourceUse.Cited));
        }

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

    /// <summary>
    /// A Concept's tie to an item of a Source that has items, by a key that Source would give. The item need not be
    /// on this server: it is only looked for when the Concept is written.
    /// </summary>
    private static ConceptAnchor? AnchorOf(ConceptAnchor? anchor, string name)
    {
        if (anchor is null)
        {
            return null;
        }

        string problem = $"The Concept \"{name}\" is tied to something Lapillos can't place.";
        string? source = SourceCatalog.IdOf(anchor.SourceId);
        Require(source is not null, problem);
        Require(anchor.ItemKey is { Length: > 0 and <= 1_000 } key && !key.Any(char.IsControl), problem);
        // A Source this build doesn't know, from a newer one, is taken at its word.
        Require(SourceCatalog.Find(source) is not { } known || known.IsItemKey?.Invoke(anchor.ItemKey) == true, problem);
        return new(source!, anchor.ItemKey);
    }

    /// <summary>
    /// The links a Passage shows are built by its Source from its ids, never taken from the file. Its text may be missing,
    /// as an export before version 48 could leave out that of the reader's own Sources. A Passage of a Source whose links
    /// are set in the server's settings keeps its link only when this server's settings allow it.
    /// </summary>
    private static Passage PassageFrom(JourneyExport.PassagePart p, string about, Func<string, string?, bool>? mayLink)
    {
        string problem = $"{about} cites a Passage Lapillos can't place.";
        string? source = SourceCatalog.IdOf(p.Source);
        Require(source is not null && p.RevisionId is null or >= 0 && Enum.IsDefined(p.Presentation), problem);
        bool zotero = source == ZoteroSource.Id;
        Require(!zotero || p.ItemKey is null || ZoteroClient.ItemKey().IsMatch(p.ItemKey), $"{about} cites a Zotero item by a key Zotero wouldn't give.");
        Require(source != KenticoDocsSource.Id || p.ItemKey is null || KenticoDocsSource.IsPath(p.ItemKey), problem);
        Require(source != GitRepositorySource.Id || GitRepositorySource.IsPassage(p.ItemKey, p.Locator), problem);
        Require(source != PlexSource.Id || p.ItemKey is null || PlexSource.IsPassageKey(p.ItemKey), problem);
        Require(source != FilmsTvSource.Id || p.ItemKey is null || FilmsTvSource.IsPassageKey(p.ItemKey), problem);
        Require(source != SuppliedDocuments.Id || SuppliedDocuments.IsPassage(p.ItemKey, p.Locator), problem);
        string? itemKey = Optional(p.ItemKey, MapLimits.ItemKey, "A Passage's key");
        if (SourceCatalog.Find(source!)?.LinksCheckedWhenStored == true && mayLink?.Invoke(source!, itemKey) != true)
        {
            itemKey = null;
        }

        return new Passage(
            p.Number, Text(p.Title, Short, "A Passage's title", required: true), Optional(p.Heading, Short, "A Passage's heading"),
            p.TextKeptBack ? Text(p.Text, 0, "A Passage without its text") : Text(p.Text, Long, "A Passage", required: true),
            Optional(p.Locator ?? p.RevisionId?.ToString(System.Globalization.CultureInfo.InvariantCulture), 100, "A Passage's version"),
            Utc(p.RetrievedAt))
        {
            SourceId = source!,
            ItemKey = itemKey,
            Byline = Optional(p.Byline ?? p.Reference, Short, "A Passage's byline"),
            Handle = Optional(p.Handle ?? p.CitationKey, Short, "A citation key"),
            Presentation = p.Presentation,
            Paraphrased = p.Paraphrased,
        };
    }

    /// <summary>
    /// The agent the file says wrote a Section, as the file's claim. Who it wrote for stays a name: the Person it names
    /// is someone on the server it came from. Its name is kept as a token's is when it is made, so that every export of an
    /// agent's writing can be imported.
    /// </summary>
    private static AgentWriter? AgentOf(AgentWriter? agent, string about) => agent is null
        ? null
        : AgentOf(agent.Name) is { } name
            ? new(name, null, ReaderOf(agent.Reader))
            : throw new ImportException($"The agent that wrote {about} is empty.");

    /// <summary>
    /// Only an image of Wikimedia's, as the server itself would have found it. Its file page's address is built again
    /// from the file's name, which is read from the address the export gave for it.
    /// </summary>
    private static Asset AssetFrom(AssetView a, string about)
    {
        Require(a.Kind == AssetKind.Image && a.MediaType is null, $"{about} shows as its picture something that isn't one.");
        return WikimediaFile(a, $"{about} shows an image that isn't one of Wikimedia's.", media: false);
    }

    /// <summary>Sound, film and documents, each one of Wikimedia's files as the server itself would have found it.</summary>
    private static IEnumerable<Asset> MediaFrom(IReadOnlyList<AssetView>? media, string about)
    {
        Require((media?.Count ?? 0) <= Section.MostMedia, $"{about} has more than {Section.MostMedia} sounds, films and documents.");
        foreach (var m in media ?? [])
        {
            string problem = $"{about} has sound, film or a document that isn't one of Wikimedia's.";
            Require(m.Kind is AssetKind.Audio or AssetKind.Video or AssetKind.Document, problem);
            Require(m.MediaType is null || MediaType().IsMatch(m.MediaType), problem);
            yield return WikimediaFile(m, problem, media: true);
        }
    }

    /// <summary>One of Wikimedia's files. A picture has a size; sound and documents may not.</summary>
    private static Asset WikimediaFile(AssetView a, string problem, bool media)
    {
        // Every Asset comes from Wikipedia today, so its address must be on a host Wikipedia declares.
        Require(SourceCatalog.IdOf(a.Source) == WikipediaSource.Id, problem);
        Require(Uri.TryCreate(a.Url, UriKind.Absolute, out var url) && MediaHosts.Serves(WikipediaSource.Id, url), problem);

        string page = WikipediaClient.ArticleUrl("File:");
        Require(a.PageUrl.StartsWith(page, StringComparison.Ordinal), problem);
        string fileName = Uri.UnescapeDataString(a.PageUrl[page.Length..]).Replace('_', ' ');
        Require(fileName.Length is > 0 and <= 255 && !fileName.Any(c => char.IsControl(c) || c is '/' or '#' or '?'), problem);
        Require(media
            ? a.Width is >= 0 and <= 100_000 && a.Height is >= 0 and <= 100_000
            : a.Width is > 0 and <= 10_000 && a.Height is > 0 and <= 10_000, problem);

        return new Asset(
            Text(a.Article, Short, "An image's article", required: true), fileName, url!.GetLeftPart(UriPartial.Path), a.Width, a.Height,
            Optional(a.Author, Short, "An image's author"), Text(a.Licence, 200, "An image's licence", required: true))
        {
            Kind = a.Kind,
            MediaType = a.MediaType,
        };
    }

    /// <summary>A file's type as Wikimedia gives it, such as <c>audio/ogg</c>.</summary>
    [GeneratedRegex("^(audio|video|application)/[a-z0-9.+-]{1,60}$")]
    private static partial Regex MediaType();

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

    private static HopEvidence? Evidence(JourneyExport.HopEvidencePart? evidence)
    {
        if (evidence is null)
        {
            return null;
        }

        Require(evidence is { SourceId: null, Title: null, Quote: null }
            || (evidence.SourceId is { Length: > 0 and <= 100 } && evidence.Title is { Length: > 0 and <= 500 }
                && evidence.Quote is { Length: > 0 and <= 500 } && !string.IsNullOrWhiteSpace(evidence.Quote)),
            "A supporting quote needs a Source, a title and up to 500 characters of text.");
        return new(evidence.SourceId, evidence.Title, evidence.Quote,
            evidence.SourceId is { } source && SourceCatalog.IsOwn(source, evidence.OwnSource ?? evidence.Personal ?? false));
    }

    /// <summary>Text that shows on the map, or names its model: one line within the map's limits, as the server keeps it.</summary>
    private static string Line(string value, int max, string what, bool required = false)
    {
        Require(MapLimits.Fits(value, max), $"{what} is longer than {max} characters, runs over more than one line, or holds a web address.");
        return Text(value, max, what, required);
    }

    private static List<string> NamesOf(IReadOnlyList<string>? names, string name, string which, int most, int longest)
    {
        Require((names?.Count ?? 0) <= most, $"The Concept \"{name}\" has more than {most} {which} names.");
        return [.. (names ?? []).Select(n => Line(n ?? "", longest, $"Another name of \"{name}\"", required: true))];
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
        if (!ok)
        {
            throw new ImportException(problem);
        }
    }
}
