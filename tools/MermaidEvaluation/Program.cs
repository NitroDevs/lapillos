using System.Diagnostics;
using System.Xml.Linq;

using Meziantou.Framework.Diagrams;
using Meziantou.Framework.Mermaid;

var cases = new Dictionary<string, string>
{
    ["repository"] = """
        flowchart LR
            Web[React client] --> API[Journey API]
            API --> DB[SQLite]
            API --> AI[Language model]
        """,
    ["request"] = """
        sequenceDiagram
            Reader->>Lapillos: Explore
            Lapillos->>Wikipedia: Retrieve passages
            Wikipedia-->>Lapillos: Article text
            Lapillos-->>Reader: Stream explanation
        """,
    ["history"] = """
        timeline
            title Crisis of the Third Century
            235 : Severus Alexander assassinated
            260 : Valerian captured
            284 : Diocletian becomes emperor
        """,
    ["long"] = "flowchart LR\n A[Reader asks a question about an existing Knowledge Journey] --> B[Retrieve cited Passages]",
    ["image"] = """
        flowchart LR
         A@{ img: "https://example.invalid/photo.png", label: "Photo", w: 60, h: 60 } --> B
        """,
    ["callback"] = "flowchart LR\n A --> B\n click A call showDetails()",
    ["plain"] = "flowchart LR\n A --> B",
    ["link"] = "flowchart LR\n A --> B\n click A \"https://example.invalid/details\"",
    ["directive"] = "%%{init: {'theme': 'dark'}}%%\nflowchart LR\n A --> B",
    ["unsupported"] = "zenuml\n A->B: Read",
    ["broken"] = "flowchart LR\n A[unfinished",
    ["chain"] = "flowchart LR\n" + string.Join(" --> ", Enumerable.Range(1, 120).Select(i => $"N{i}")),
    ["oversize"] = "flowchart LR\n A[" + new string('x', 20000) + "]",
};

foreach (var (name, text) in cases)
{
    if (text.Length > 4000)
    {
        Console.WriteLine($"{name}: skipped before parsing ({text.Length} characters)");
        continue;
    }

    try
    {
        var timer = Stopwatch.StartNew();
        var document = MermaidDocument.Parse(text);
        string svg = document.Content switch
        {
            FlowchartDiagram flow => flow.ToSvg(),
            SequenceDiagram sequence => sequence.ToSvg(),
            TimelineDiagram timeline => timeline.ToSvg(),
            _ => throw new NotSupportedException(document.DiagramType),
        };
        timer.Stop();
        var root = XElement.Parse(svg);
        Console.WriteLine($"{name}: {root.Attribute("viewBox")} {svg.Length} chars {timer.ElapsedMilliseconds} ms");
        foreach (var warning in document.Warnings)
        {
            Console.WriteLine(warning);
        }

        foreach (var link in root.DescendantsAndSelf().Attributes().Where(a => a.Name.LocalName == "href"))
        {
            Console.WriteLine(link);
        }

        await File.WriteAllTextAsync(Path.Combine(AppContext.BaseDirectory, name + ".svg"), svg);
    }
    catch (MermaidParseException error)
    {
        Console.WriteLine($"{name}: {error.Message}");
    }
}
