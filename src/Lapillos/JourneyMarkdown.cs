using System.Text;
using System.Text.RegularExpressions;

namespace Lapillos;

public sealed partial class JourneyMarkdown
{
    private JourneyMarkdown() { }

    private readonly StringBuilder document = new();
    private readonly StringBuilder notes = new();
    private int nextNote;

    public static byte[] Write(JourneyExport export)
    {
        var writer = new JourneyMarkdown();
        writer.Map(export);
        return Encoding.UTF8.GetBytes(writer.document.Append(writer.notes).ToString());
    }

    private void Map(JourneyExport export)
    {
        var concepts = export.Concepts.ToDictionary(c => c.Id);
        var children = export.Concepts.ToLookup(c => c.ParentId);
        var links = export.CrossLinks.SelectMany(l => new[] { (l.From, l.To), (l.To, l.From) })
            .ToLookup(pair => pair.Item1, pair => concepts[pair.Item2].Name);
        var assets = (export.Assets ?? []).SelectMany(a => a.ConceptIds.Select(id => (id, a))).ToLookup(p => p.id, p => p.a);

        document.AppendLine($"# {Literal(export.Journey.Name)}").AppendLine();
        var pending = new Stack<JourneyExport.ConceptPart>();
        pending.Push(children[null].Single());
        while (pending.TryPop(out var concept))
        {
            document.AppendLine($"## {Literal(concept.Name)}").AppendLine();
            foreach (var section in concept.Sections)
            {
                Section(section);
            }

            foreach (var asset in assets[concept.Id])
            {
                if (asset.Kind == AssetKind.Diagram && asset.Text is { } diagram)
                {
                    if (!concept.Sections.Any(s => s.Text.Contains(diagram, StringComparison.Ordinal)))
                    {
                        Fence("mermaid", diagram);
                    }
                }
                else
                {
                    document.AppendLine(Literal(asset.Title)).AppendLine();
                }
            }

            if (links.Contains(concept.Id))
            {
                document.AppendLine($"See also: {string.Join(", ", links[concept.Id].Select(Literal))}").AppendLine();
            }

            // Visit each branch in full, the Start's right side first as in layout.ts.
            foreach (var child in children[concept.Id].OrderByDescending(c => c.Side).Reverse())
            {
                pending.Push(child);
            }
        }
    }

    private void Section(JourneyExport.SectionPart section)
    {
        var references = new Dictionary<int, string>();
        foreach (var passage in section.Passages)
        {
            if (passage.Source == ZoteroSource.Id && passage.Handle is { } key && CitationKey().IsMatch(key))
            {
                references[passage.Number] = $"[@{key}]";
                continue;
            }

            string mark = $"[^{++nextNote}]";
            references[passage.Number] = mark;
            string title = Literal(passage.Title);
            string source = passage.Link is { } link ? $"[{title}](<{link}>)" : title;
            notes.AppendLine($"{mark}: {source}").AppendLine();
        }

        string text = section.Text.ReplaceLineEndings("\n");
        int start = 0;
        foreach (Match code in MarkdownCode.Code().Matches(text))
        {
            Prose(text[start..code.Index], references);
            if (code.Groups["fence"].Success)
            {
                string[] lines = code.Value.Split('\n');
                string marker = code.Groups["fence"].Value;
                string language = lines[0].TrimStart()[marker.Length..].Trim().Split([' ', '\t'], 2)[0];
                int end = lines.Length;
                if (end > 1 && lines[^1].Trim().Trim(marker[0]).Length == 0 && lines[^1].Trim().Length >= marker.Length)
                {
                    end--;
                }

                Fence(language == "mermaid" ? language : "", string.Join("\n", lines[1..end]));
            }
            else if (code.Groups["ticks"].Length >= 3)
            {
                // Dropping indentation could turn this span into an unclosed block.
                int ticks = code.Groups["ticks"].Length;
                Fence("", code.Value[ticks..^ticks]);
            }
            else
            {
                document.Append(code.Value);
            }

            start = code.Index + code.Length;
        }

        Prose(text[start..], references);
        document.AppendLine().AppendLine();
        if (section.Asset is { } asset)
        {
            document.AppendLine(Literal(asset.Article)).AppendLine();
        }

        foreach (var image in section.Media ?? [])
        {
            document.AppendLine(Literal(image.Article)).AppendLine();
        }
    }

    private void Fence(string language, string text)
    {
        int longest = Backticks().Matches(text).Select(m => m.Length).DefaultIfEmpty().Max();
        string marker = new('`', Math.Max(3, longest + 1));

        document.AppendLine().AppendLine(marker + language).AppendLine(text).AppendLine(marker).AppendLine();
    }

    private void Prose(string text, Dictionary<int, string> references)
    {
        // Escape the reader's words separately from the Markdown we generate for citations.
        var citations = new Queue<string>();
        string marked = CitationFilter.Rewrite(text.Replace('\0', '�'), n =>
        {
            citations.Enqueue(references.GetValueOrDefault(n, $@"\[{n}\]"));
            return "\0";
        });
        bool first = true;
        foreach (string line in marked.Split('\n'))
        {
            if (!first)
            {
                document.AppendLine();
            }

            first = false;
            bool atStart = document.Length == 0 || document[^1] == '\n';
            string words = atStart ? line.TrimStart() : line;
            if (atStart && words.StartsWith("### ", StringComparison.Ordinal))
            {
                document.Append("### ");
                // Questions already have Markdown punctuation escaped by ConceptGenerator.AsPlainText.
                words = Escaped().Replace(words[4..], "$1");
            }

            string[] parts = Literal(words).Split('\0');
            document.Append(parts[0]);
            foreach (string part in parts.Skip(1))
            {
                document.Append(citations.Dequeue()).Append(part);
            }
        }
    }

    private static string Literal(string text) => Syntax().Replace(text.ReplaceLineEndings(" "), @"\$0");

    [GeneratedRegex(@"[\\`*_{}\[\]<>~|#@$^&=+!%-]")]
    private static partial Regex Syntax();

    [GeneratedRegex(@"\\([\\`*_\[\]<>~|#&])")]
    private static partial Regex Escaped();

    [GeneratedRegex("`+")]
    private static partial Regex Backticks();

    [GeneratedRegex(@"\A[\p{L}\p{N}_](?:[\p{L}\p{N}_:.#$%&+?<>~/\-]*[\p{L}\p{N}_])?\z")]
    private static partial Regex CitationKey();
}
