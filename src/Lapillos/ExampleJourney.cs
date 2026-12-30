using System.Globalization;
using System.Reflection;

namespace Lapillos;

/// <summary>
/// The example journey: Lapillos explained by a Knowledge Journey of its own, which anyone can open a copy of and explore.
/// Its text is a file for each explored Concept in <c>docs/example</c>, built into the server, so that it is reviewed with
/// the code and matches the release it came with. See "The example journey" in docs/development.md for how a file is
/// written. It comes in as any journey file does, by the same checks, and asks the model for nothing.
/// </summary>
public static class ExampleJourney
{
    private const string Texts = "example/";
    private const string Pictures = "screenshots/";
    private const string Repository = "https://github.com/NitroDevs/lapillos";

    /// <summary>What the Sections say wrote them: they are written outside the app, by a coding agent.</summary>
    private const string DefaultWriter = "Claude Code";

    private static readonly Assembly Here = typeof(ExampleJourney).Assembly;

    /// <summary>The release this server was built as, or <c>main</c>: where the documentation that goes with it is.</summary>
    private static readonly string Release =
        Here.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "Release")?.Value is { Length: > 0 } tag ? tag : "main";

    /// <summary>
    /// One explored Concept, as its file gives it: lines of <c>key: value</c> between two lines of <c>---</c>, then its text.
    /// </summary>
    /// <param name="File">The file's name, for saying where a problem is.</param>
    private sealed record Topic(string File, ILookup<string, string> Said, string Text)
    {
        private static readonly string[] Keys =
            ["name", "parent", "why", "summary", "also", "written", "writer", "model", "link", "picture", "page", "next", "loose", "goal", "event", "era"];

        public string Name => One("name");

        public static Topic Of(string file, string content)
        {
            string[] parts = content.ReplaceLineEndings("\n").Split("---\n", 3);
            if (parts.Length != 3 || parts[0].Length > 0)
            {
                throw new InvalidDataException($"{file} doesn't start with its lines of what it is, between two lines of ---.");
            }

            var said = parts[1].Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Split(": ", 2) is [var key, var value] && Keys.Contains(key)
                    ? (Key: key, Value: value.Trim())
                    : throw new InvalidDataException($"{file} says something unknown: {line}"))
                .ToLookup(l => l.Key, l => l.Value);
            return new(file, said, parts[2].Trim());
        }

        public string One(string key) => Maybe(key) ?? throw new InvalidDataException($"{File} has no {key}.");

        public string? Maybe(string key) => Said[key].SingleOrDefault();

        /// <summary>Each line of this key, in as many parts, split at <c>|</c>.</summary>
        public IEnumerable<string[]> All(string key, int parts) => Said[key].Select(line =>
            line.Split('|', StringSplitOptions.TrimEntries) is { } found && found.Length == parts
                ? found
                : throw new InvalidDataException($"{File} has a {key} without its {parts} parts: {line}"));
    }

    /// <summary>The example journey as a journey file, begun now, one Concept after another, so that a Replay shows it grow.</summary>
    public static JourneyExport Read(DateTime now)
    {
        var topics = Here.GetManifestResourceNames().Where(n => n.StartsWith(Texts, StringComparison.Ordinal)).Order(StringComparer.Ordinal)
            .Select(n => Topic.Of(n[Texts.Length..], System.Text.Encoding.UTF8.GetString(Bytes(n)))).ToList();
        var ids = topics.Select((t, i) => (t.Name, Id: $"c{i + 1}")).ToDictionary(t => t.Name, t => t.Id, StringComparer.Ordinal);
        var began = now.AddSeconds(-topics.Count);
        // Which side of the start each branch is on, and its tone, as the app gives them: in turn, and kept down the branch.
        var places = new Dictionary<string, (int Side, int Tone)>(StringComparer.Ordinal);
        int branches = 0;
        (int Side, int Tone) PlaceUnder(string? parent) => parent is null ? (1, 0)
            : parent == topics[0].Name ? (branches % 2 == 0 ? 1 : -1, (branches++ % 5) + 1)
            : places[parent];

        var concepts = new List<JourneyExport.ConceptPart>();
        var links = new List<JourneyExport.CrossLinkPart>();
        var assets = new List<JourneyExport.AssetPart>();
        foreach (var (topic, i) in topics.Select((t, i) => (t, i)))
        {
            string? parent = i == 0 ? null : topic.One("parent");
            if (parent is not null && !places.ContainsKey(parent))
            {
                throw new InvalidDataException($"{topic.File} grows from {parent}, which has no file before it.");
            }

            var at = began.AddSeconds(i);
            var (side, tone) = places[topic.Name] = PlaceUnder(parent);
            var written = DateTime.ParseExact(topic.One("written"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
            string writer = topic.Maybe("writer") ?? DefaultWriter;
            var section = new JourneyExport.SectionPart(
                0, topic.Text, topic.One("model"), written, SourceUse.Off, null, [], [], null, SourceUse.Off,
                Sources: [], Agent: new(writer, null, null), Visibility: Visibility.Public);
            concepts.Add(new(
                ids[topic.Name], topic.Name, topic.Maybe("why") ?? "", parent is null ? null : ids[parent],
                i == 0 ? ConceptOrigin.Start : ConceptOrigin.Suggested, side, tone, ExplorationStatus.Reading, topic.One("summary"), at, at, null,
                [section], OtherNames: topic.Maybe("also")?.Split(',', StringSplitOptions.TrimEntries), Pages: PagesOf(topic.All("page", 2), now),
                Events: [.. topic.All("event", 2).Select(e => new JourneyExport.EventPart(
                    e[1], e[0], written, Visibility.Public, Agent: new(writer, null, null), Model: topic.One("model")))]));
            links.AddRange(topic.All("link", 2).Select((l, n) => new JourneyExport.CrossLinkPart(
                $"l{i}.{n}", ids[topic.Name], ids.GetValueOrDefault(l[1]) ?? throw new InvalidDataException($"{topic.File} is linked with {l[1]}, which has no file."),
                l[0], $"{topic.Name}, {l[0]}, {l[1]}", now)));
            assets.AddRange(topic.All("picture", 2).Select((p, n) => new JourneyExport.AssetPart(
                $"a{i}.{n}", AssetKind.Image, AssetOrigin.Upload, p[1], "image/webp", 0, 0, now, [ids[topic.Name]],
                Convert.ToBase64String(Bytes(Pictures + p[0])), Visibility.Public, Agent: writer)));
        }

        // Then what is left to explore, each with the pages of the documentation it is written from once someone does.
        foreach (var topic in topics)
        {
            foreach (string[] next in topic.All("next", 3))
            {
                var (side, tone) = PlaceUnder(topic.Name);
                var pages = next[2].Split(',', StringSplitOptions.TrimEntries).Select(p => new[] { p, Path.GetFileNameWithoutExtension(p).Replace('-', ' ') });
                concepts.Add(new(
                    $"c{concepts.Count + 1}", next[0], next[1], ids[topic.Name], ConceptOrigin.Suggested, side, tone, ExplorationStatus.Unexplored, "",
                    now, null, null, [], Pages: PagesOf(pages, now)));
            }
        }

        return new(
            JourneyExport.FormatName, JourneyExport.CurrentVersion, now,
            new(Guid.Empty, topics[0].Name, began, now, Subject.Technology, false, null, false, [], topics[0].Maybe("goal")),
            concepts, links, [],
            [.. topics.SelectMany(t => t.All("loose", 2)).Select((l, i) => new JourneyExport.LooseTopicPart($"t{i}", l[0], l[1], null, now))],
            Assets: assets, Eras: ErasOf(topics[0], concepts));
    }

    /// <summary>
    /// The Eras, each given by the day it starts. It ends as the next starts, and the last just after the day of the newest
    /// Event, so that a release dates only what is new in it.
    /// </summary>
    private static List<JourneyExport.EraPart> ErasOf(Topic start, IEnumerable<JourneyExport.ConceptPart> concepts)
    {
        string[][] eras = [.. start.All("era", 2)];
        string end = concepts.SelectMany(c => c.Events ?? []).Select(e => DateOnly.ParseExact(e.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture))
            .DefaultIfEmpty().Max().AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var written = DateTime.ParseExact(start.One("written"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
        return [.. eras.Select((e, i) => new JourneyExport.EraPart(
            e[1], $"{e[0]}/{(i + 1 < eras.Length ? eras[i + 1][0] : end)}", written,
            Agent: new(start.Maybe("writer") ?? DefaultWriter, null, null), Model: start.One("model")))];
    }

    /// <summary>Opens a copy of it as a new journey of the Person's own.</summary>
    public static async Task<IResult> HandleAsync(
        JourneyWriter writer, SourceRegistry sources, SourceAccess access, CurrentPerson me, LapillosDb db, AssetStore store, CancellationToken ct) =>
        await JourneyImport.KeepAsync(Read(DateTime.UtcNow), writer, sources, access, me, db, store, ct);

    /// <summary>Pages of the documentation, by their paths in the repository and what they are called.</summary>
    private static List<JourneyExport.LinkedPagePart>? PagesOf(IEnumerable<string[]> pages, DateTime now) =>
        pages.Select(p => new JourneyExport.LinkedPagePart($"{Repository}/blob/{Release}/{p[0]}", $"Lapillos: {p[1]}", null, now)).ToList()
            is { Count: > 0 } found ? found : null;

    private static byte[] Bytes(string name)
    {
        using var stream = Here.GetManifestResourceStream(name) ?? throw new InvalidDataException($"The example journey has no {name}.");
        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
}
