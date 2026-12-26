using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

using Meziantou.Framework.Diagrams;
using Meziantou.Framework.Mermaid;

namespace Lapillos;

public static partial class Diagrams
{
    private static readonly SemaphoreSlim Workers = new(2);
    private static readonly UTF8Encoding Utf8 = WorkerProcess.Utf8;
    public record Request(string Text);

    /// <summary>How many drawings are kept to show again, the latest drawn. Each is at most 64,000 characters.</summary>
    public const int MostKept = 100;
    private static readonly ConcurrentDictionary<string, string> Kept = new(StringComparer.Ordinal);
    private static readonly ConcurrentQueue<string> KeptInOrder = new();

    /// <summary>Whether a Diagram by this text would be shown without drawing it again.</summary>
    public static bool IsKept(string text) => Kept.ContainsKey(text);

    public static void Keep(string text, string drawing)
    {
        if (!Kept.TryAdd(text, drawing))
        {
            return;
        }

        KeptInOrder.Enqueue(text);
        while (KeptInOrder.Count > MostKept && KeptInOrder.TryDequeue(out string? oldest))
        {
            Kept.TryRemove(oldest, out _);
        }
    }

    /// <summary>
    /// What a model that writes for a reader is told about Diagrams: when to draw one, and only what
    /// <see cref="Supported"/> takes and the renderer draws, as anything else shows as code.
    /// </summary>
    public const string DrawingRules = """


        A diagram can go with the prose, in its own fenced code block marked mermaid, on top of any length asked for.
        Draw one whenever the reader asks for one, and draw it afresh, whole, when they ask for a change to it.
        Otherwise draw one only where a process, an exchange or a run of dates is much clearer seen than read, which
        is seldom, and never more than one. Say in prose what it shows. Only these three kinds are drawn, and anything
        else shows as code:

        ```mermaid
        flowchart TD
        A[Magma rises] --> B[Gas escapes]
        B --> C[Lava flows]
        ```

        ```mermaid
        sequenceDiagram
        Reader->>Library: Asks for a book
        Library-->>Reader: Lends it
        ```

        ```mermaid
        timeline
        title Eruptions
        79 : Vesuvius buries Pompeii
        1883 : Krakatoa erupts
        ```

        A flowchart starts with flowchart TD or flowchart LR and has one arrow a line, between two boxes: no words on
        arrows, no other shapes and no chains of arrows. A box is a short id of letters and digits, with its label in
        square brackets the first time. A timeline has one event a line, as a date, a colon and what happened. Labels
        hold only letters, digits, spaces, commas and hyphens: no quotes, brackets, colons, citations or markup. Use
        at most 30 lines, and no comments, subgraphs, sections, notes, links or styling.
        """;

    // Only simple edges, messages and dated events. No configuration, URLs, markup or styling.
    public static bool Supported([NotNullWhen(true)] string? source)
    {
        if (source is not { Length: > 0 and <= 4000 })
        {
            return false;
        }

        string[] lines = source.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length is < 2 or > 33)
        {
            return false;
        }

        var pattern = lines[0] switch
        {
            "flowchart LR" or "flowchart TD" or "flowchart TB" => Edge(),
            "sequenceDiagram" => Message(),
            "timeline" => Event(),
            _ => null,
        };
        return pattern != null && lines.Skip(1).All(line => line.Length <= 200 && pattern.IsMatch(line));
    }

    private const string Label = @"[\p{L}\p{N} .,()'’?!_–-]+";
    private const string Id = @"[A-Za-z][A-Za-z0-9_]*";
    private const string Node = Id + @"(\[" + Label + @"\])?";

    [GeneratedRegex("^" + Node + @" *--> *" + Node + "$")]
    private static partial Regex Edge();
    [GeneratedRegex("^" + Id + @" *--?>> *" + Id + " *:" + Label + "$")]
    private static partial Regex Message();
    [GeneratedRegex("^(title " + Label + "|" + Label + ":" + Label + ")$")]
    private static partial Regex Event();

    public static async Task<IResult> PreviewAsync(Request request, CancellationToken ct)
    {
        // Markdown ends a line at CR LF, LF or a lone CR. Lines are split, and the renderer reads them, at LF.
        string? text = request.Text?.ReplaceLineEndings("\n");
        if (!Supported(text))
        {
            return Results.BadRequest();
        }

        // The same text always gives the same drawing, so a page opened again needn't start a process for each.
        if (Kept.TryGetValue(text, out string? kept))
        {
            return Results.Json(kept);
        }

        if (!await Workers.WaitAsync(TimeSpan.FromSeconds(5), ct))
        {
            return Results.StatusCode(503);
        }

        try
        {
            // Another request may have drawn it while this one waited.
            if (Kept.TryGetValue(text, out kept))
            {
                return Results.Json(kept);
            }

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(5));
            string output = await RenderAsync(text, limit.Token);
            if (output.Length == 0)
            {
                return Results.BadRequest();
            }

            Keep(text, output);
            return Results.Json(output);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or System.ComponentModel.Win32Exception)
        {
            return Results.StatusCode(503);
        }
        finally
        {
            Workers.Release();
        }
    }

    // Layout is synchronous. A cancelled request must also stop its CPU and memory use, as ending its process does.
    private static async Task<string> RenderAsync(string source, CancellationToken ct) =>
        await WorkerProcess.RunAsync(
            "--render-diagram", heapMegabytes: 64, mostCharacters: 1024 * 1024,
            (input, stop) => input.WriteAsync(Utf8.GetBytes(source), stop).AsTask(), ct) ?? "";

    public static async Task<int> RunWorkerAsync()
    {
        using var input = new StreamReader(Console.OpenStandardInput(), Utf8);
        string source = await input.ReadToEndAsync();
        if (!Supported(source))
        {
            return 1;
        }

        try
        {
            var document = MermaidDocument.Parse(source);
            if (document.Warnings.Any())
            {
                return 1;
            }

            string svg = document.Content switch
            {
                FlowchartDiagram flow => flow.ToSvg(),
                SequenceDiagram sequence => sequence.ToSvg(),
                TimelineDiagram timeline => timeline.ToSvg(),
                _ => "",
            };
            if (svg.Length is 0 or > 64000)
            {
                return 1;
            }

            var root = XElement.Parse(svg);
            if (!IsSupportedSvg(root))
            {
                return 1;
            }

            ApplyPalette(root);
            await using var output = new StreamWriter(Console.OpenStandardOutput(), Utf8);
            await output.WriteAsync(root.ToString(SaveOptions.DisableFormatting));
            return 0;
        }
        catch (MermaidParseException)
        {
            return 1;
        }
    }

    // SVG images cannot inherit the card CSS. Match paper, ink and the mineral tints in styles.css.
    // Keep the renderer’s measured font, paths, arrowheads and dash patterns. Each timeline colour
    // identifies a date and its events, so give each of the twelve original colours a distinct pair.
    private static readonly (string Tint, string Stone)[] Minerals =
    [
        ("#d6e9e8", "#4f8f96"), ("#f3e1cd", "#b8763a"), ("#e2eacb", "#7d9445"),
        ("#e9dced", "#99699c"), ("#f1d9d6", "#c27b78"), ("#dbe3f1", "#5b76a8"),
        ("#f3eac7", "#b59a3c"), ("#d6eadd", "#579174"), ("#e7ded2", "#8a7358"),
        ("#dce3e5", "#5c6a70"), ("#ecd7cf", "#9c5a4a"), ("#e1e4dd", "#687569"),
    ];

    private static void ApplyPalette(XElement root)
    {
        var groups = new Dictionary<string, int>();
        foreach (var element in root.Descendants())
        {
            if (element.Attribute("fill") is { } fill && fill.Value != "none")
            {
                fill.Value = element.Name.LocalName == "text" ? "#252b29" : fill.Value switch
                {
                    "#ffffff" => "#f8f9f5",
                    "#ececff" => "#e1e4dd",
                    "#333333" => "#2b3230",
                    _ => fill.Value,
                };
            }
            if (element.Attribute("stroke") is { } stroke)
            {
                stroke.Value = stroke.Value switch
                {
                    "#9370db" => "#687569",
                    "#333333" => "#2b3230",
                    _ => stroke.Value,
                };
            }
            if (element.Attribute("class")?.Value.StartsWith("timeline-node ", StringComparison.Ordinal) == true
                && element.Element(element.Name.Namespace + "path")?.Attribute("fill") is { } background
                && element.Element(element.Name.Namespace + "line")?.Attribute("stroke") is { } rule)
            {
                groups.TryAdd(background.Value, groups.Count);
                int index = groups[background.Value];
                if (index < Minerals.Length)
                {
                    (background.Value, rule.Value) = Minerals[index];
                }
            }
        }
    }

    /// <summary>Checks the size and drawing vocabulary of rendered SVG before applying our palette.</summary>
    public static bool IsSupportedSvg(XElement root)
    {
        XNamespace ns = "http://www.w3.org/2000/svg";
        if (root.Name != ns + "svg")
        {
            return false;
        }

        foreach (string? size in new[] { "width", "height" })
        {
            if (!double.TryParse(root.Attribute(size)?.Value, CultureInfo.InvariantCulture, out double value)
                || value is not (> 0 and <= 4096))
            {
                return false;
            }
        }
        foreach (var element in root.DescendantsAndSelf())
        {
            if (element.Name.Namespace != ns || element.Name.LocalName is not
                ("svg" or "g" or "line" or "path" or "rect" or "text" or "title"))
            {
                return false;
            }

            foreach (var a in element.Attributes())
            {
                if (a.Name.Namespace != XNamespace.None || a.Name.LocalName is not
                    ("xmlns" or "width" or "height" or "viewBox" or "role" or "font-family" or "font-size"
                    or "class" or "data-id" or "x" or "y" or "x1" or "y1" or "x2" or "y2" or "d"
                    or "fill" or "stroke" or "stroke-width" or "stroke-dasharray" or "text-anchor" or "transform"))
                {
                    return false;
                }

                if (a.Name.LocalName is "fill" or "stroke" && a.Value != "none" && !Colour().IsMatch(a.Value))
                {
                    return false;
                }
            }
        }
        return true;
    }

    [GeneratedRegex("^#[a-fA-F0-9]{6}$")]
    private static partial Regex Colour();
}
