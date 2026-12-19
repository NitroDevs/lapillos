using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

using Meziantou.Framework.Diagrams;
using Meziantou.Framework.Mermaid;

namespace Lapillos;

public static partial class Diagrams
{
    private static readonly SemaphoreSlim Workers = new(2);
    public record Request(string Text);

    // Only simple edges, messages and dated events. No configuration, URLs, markup or styling.
    public static bool Supported(string? source)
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
        if (!Supported(request.Text))
        {
            return Results.BadRequest();
        }

        if (!await Workers.WaitAsync(TimeSpan.FromSeconds(5), ct))
        {
            return Results.StatusCode(503);
        }

        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(5));
            string output = await RenderAsync(request.Text, limit.Token);
            return output.Length == 0 ? Results.BadRequest() : Results.Json(output);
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

    // Layout is synchronous. A cancelled request must also stop its CPU and memory use.
    private static async Task<string> RenderAsync(string source, CancellationToken ct)
    {
        string host = Environment.ProcessPath!;
        var start = new ProcessStartInfo(host)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
        };
        if (Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            start.ArgumentList.Add(typeof(Diagrams).Assembly.Location);
        }

        start.ArgumentList.Add("--render-diagram");
        start.Environment["DOTNET_GCHeapHardLimit"] = "4000000"; // 64 MiB, hexadecimal
        start.Environment["DOTNET_gcServer"] = "0";
        using var worker = Process.Start(start)!;
        try
        {
            await worker.StandardInput.WriteAsync(source.AsMemory(), ct);
            worker.StandardInput.Close();
            string svg = await worker.StandardOutput.ReadToEndAsync(ct);
            await worker.WaitForExitAsync(ct);
            return worker.ExitCode == 0 ? svg : "";
        }
        finally
        {
            if (!worker.HasExited)
            {
                worker.Kill();
            }
        }
    }

    public static async Task<int> RunWorkerAsync()
    {
        string source = await Console.In.ReadToEndAsync();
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
            if (!Safe(root))
            {
                return 1;
            }

            await Console.Out.WriteAsync(root.ToString(SaveOptions.DisableFormatting));
            return 0;
        }
        catch (MermaidParseException)
        {
            return 1;
        }
    }

    private static bool Safe(XElement root)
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
            // White timeline text on lavender has poor contrast.
            if (element.Name.LocalName == "text" && element.Attribute("fill")?.Value == "#ffffff")
            {
                element.SetAttributeValue("fill", "#111111");
            }
        }
        return true;
    }

    [GeneratedRegex("^#[a-fA-F0-9]{6}$")]
    private static partial Regex Colour();
}
