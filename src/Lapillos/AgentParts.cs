using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lapillos;

/// <summary>
/// A Passage an agent cites through the MCP server: the schema's Passage, without what only an export carries, such as its
/// link, which its Source builds from these parts. Or one that <c>search_sources</c> found, by its <c>ref</c> alone, which
/// the server fills in from what the Source gave (ADR 0019).
/// </summary>
/// <param name="Number">The number the Section's text cites it by, as [1].</param>
/// <param name="Source">The id of its Source, such as <c>git</c> for code or <c>wikipedia</c>. Required without a ref.</param>
/// <param name="Title">Required without a ref.</param>
/// <param name="Text">Required without a ref.</param>
/// <param name="ItemKey">
/// What its Source knows the item by. For code, <c>owner/repo@commit:path</c>, as an export has it. For a page on the public
/// web, whose Source is <c>pages</c>, its https address.
/// </param>
/// <param name="Locator">Which part or version was read. For code, the lines, such as <c>L10-L24</c>.</param>
/// <param name="RetrievedAt">When it was read. Now, when left out.</param>
/// <param name="Ref">
/// A Passage <c>search_sources</c> gave this token within the hour, cited by its ref with only a number. Nothing else may be
/// given with it.
/// </param>
/// <param name="Paraphrased">
/// True when <paramref name="Text"/> is the agent's own words for what the item says. False for an excerpt, word for word.
/// </param>
public record AgentPassagePart(
    int Number, string? Source = null, string? Title = null, string? Text = null,
    string? Heading = null, string? Locator = null, string? ItemKey = null, string? Byline = null, string? Handle = null,
    Presentation Presentation = Presentation.Prose, DateTime? RetrievedAt = null, string? Ref = null,
    bool Paraphrased = false)
{
    /// <summary>Members it doesn't have, such as the visibility it once had (<see cref="FormerMarks"/>).</summary>
    [JsonExtensionData]
    public IDictionary<string, JsonElement>? Others { get; init; }
}

/// <summary>A Section an agent writes, or writes again, through the MCP server.</summary>
/// <param name="Text">Markdown, citing its Passages as [1], with no links, images or raw HTML. At most 20,000 characters.</param>
/// <param name="Model">The model the agent says it is, as its client reports it.</param>
/// <param name="Provider">The provider of that model, when the agent knows it.</param>
public record AgentSectionPart(
    string Text, string Model, IReadOnlyList<AgentPassagePart>? Passages = null, string? Provider = null)
{
    /// <summary>Members it doesn't have, such as the visibility it once had (<see cref="FormerMarks"/>).</summary>
    [JsonExtensionData]
    public IDictionary<string, JsonElement>? Others { get; init; }
}

public static partial class JourneyImport
{
    /// <summary>The longest Section an agent writes.</summary>
    public const int MaxAgentText = 20_000;

    /// <summary>
    /// Checks a Section an agent sends with the same checks an imported Section gets, and gives it back unsaved, for
    /// <see cref="JourneyWriter"/> to add. Every problem is reported, with where it is.
    /// </summary>
    /// <exception cref="ImportException">Something in it can't be taken.</exception>
    public static Section AgentSection(
        AgentSectionPart part, string conceptName, DateTime now, Func<string, string?, bool>? mayLink)
    {
        var problems = new List<ProblemAt>();
        string about = $"A Section of \"{conceptName}\"";
        if (FormerMarks.Refusal(part.Others) is { } refusal)
        {
            problems.Add(new($"$.{FormerMarks.Member}", refusal));
        }

        if (part.Text is { Length: > MaxAgentText })
        {
            problems.Add(new("$.text", $"{about} is longer than {MaxAgentText:N0} characters."));
        }

        var passages = part.Passages ?? [];
        for (int i = 0; i < passages.Count; i++)
        {
            if (passages[i].Ref is not null)
            {
                problems.Add(new($"$.passages[{i}].ref", $"A Passage {about} cites by ref wasn't found. Search again with search_sources."));
                continue;
            }

            if (FormerMarks.Refusal(passages[i].Others) is { } refused)
            {
                problems.Add(new($"$.passages[{i}].{FormerMarks.Member}", refused));
            }

            foreach (var (name, value) in new[] { ("source", passages[i].Source), ("title", passages[i].Title), ("text", passages[i].Text) })
            {
                if (value is null)
                {
                    problems.Add(new($"$.passages[{i}].{name}", $"A Passage {about} cites has no {name}. Give it, or cite a search result by its ref."));
                }
            }
        }

        var sources = passages.Select(p => SourceCatalog.IdOf(p.Source)).OfType<string>().Distinct()
            .Select(id => new SectionSource(id, SourceUse.Cited)).ToList();
        var asPart = new JourneyExport.SectionPart(
            0, part.Text ?? "", part.Model ?? "", now, SourceUse.Off, null, [],
            [.. passages.Select(p => new JourneyExport.PassagePart(
                p.Number, p.Source ?? "", p.Title ?? "", p.Heading, p.Text ?? "", p.RetrievedAt ?? now, p.Locator, KeyOf(p), p.Byline,
                p.Handle, p.Presentation, Paraphrased: p.Paraphrased))],
            null, SourceUse.Off, part.Provider, sources);
        Section? section = null;
        if (problems.Count == 0)
        {
            var concept = new Concept(conceptName, "", now);
            Collect(problems, "$", () => section = SectionFrom(asPart, 0, concept, [], mayLink));
        }

        return problems.Count > 0
            ? throw new ImportException(problems[0].Message, problems[0].Path) { Problems = problems }
            : section!;
    }

    /// <summary>A page's address tidied as the app keeps one, where it is one the app may link to.</summary>
    private static string? KeyOf(AgentPassagePart p) =>
        SourceCatalog.IdOf(p.Source) == GivenPages.Id ? GivenPages.AddressOf(p.ItemKey) ?? p.ItemKey : p.ItemKey;

    /// <summary>The Passages of a Section an agent sent that were kept without their link, and why. Null when there are none.</summary>
    internal static IReadOnlyList<ProblemAt>? LinksLeftOut(AgentSectionPart part, Func<string, string?, bool> mayLink)
    {
        var problems = LinksLeftOut(
            (part.Passages ?? []).Select(p => new JourneyExport.PassagePart(p.Number, p.Source ?? "", "", null, "", default, ItemKey: KeyOf(p))),
            "$.", mayLink).ToList();
        return problems.Count > 0 ? problems : null;
    }

    /// <summary>An anchor an agent gives a Concept, checked as an imported one is.</summary>
    /// <exception cref="ImportException">It names no item Lapillos could place.</exception>
    public static ConceptAnchor? AgentAnchor(ConceptAnchor? anchor, string conceptName) => AnchorOf(anchor, conceptName);
}

public static partial class JourneyImport
{
    /// <summary>Where the published schema is, for a file's <c>$schema</c> to name.</summary>
#pragma warning disable S1075 // The schema's published address, which files name.
    public const string SchemaUrl = "https://raw.githubusercontent.com/NitroDevs/lapillos/main/docs/journey.schema.json";
#pragma warning restore S1075

    /// <summary>
    /// The JSON Schema of a journey file, as this build reads it (ADR 0017): drawn from the same types and the same strict
    /// options that import reads a file with, so the two can't drift. docs/journey.schema.json is a copy, which a test
    /// keeps the same. It says what a file may hold, not every check: ids that point into the file, a tree of
    /// Connections and the size limits are checked on import.
    /// </summary>
    public static System.Text.Json.Nodes.JsonObject Schema()
    {
        var schema = System.Text.Json.Schema.JsonSchemaExporter.GetJsonSchemaAsNode(
            Json, typeof(JourneyExport), new() { TreatNullObliviousAsNonNullable = true }).AsObject();
        var top = new System.Text.Json.Nodes.JsonObject
        {
            ["$schema"] = "https://json-schema.org/draft/2020-12/schema",
            ["$id"] = SchemaUrl,
            ["title"] = $"Lapillos journey, version {JourneyExport.CurrentVersion}",
            ["description"] = $"A Knowledge Journey exported from Lapillos, or written for it. Files of version {JourneyExport.OldestReadable} to {JourneyExport.CurrentVersion} are read.",
        };
        foreach (var (key, value) in schema.ToList())
        {
            schema.Remove(key);
            top[key] = value;
        }

        WithoutMarks(top);
        return top;

        // What only a file before version 48 has isn't offered to whoever writes a new one.
        static void WithoutMarks(System.Text.Json.Nodes.JsonNode? node)
        {
            if (node is System.Text.Json.Nodes.JsonArray items)
            {
                foreach (var item in items)
                {
                    WithoutMarks(item);
                }
            }
            else if (node is System.Text.Json.Nodes.JsonObject part)
            {
                if (part["properties"] is System.Text.Json.Nodes.JsonObject properties)
                {
                    properties.Remove(FormerMarks.Member);
                    properties.Remove("personal");
                }

                foreach (var (_, value) in part)
                {
                    WithoutMarks(value);
                }
            }
        }
    }
}
