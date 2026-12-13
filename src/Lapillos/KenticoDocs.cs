using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Lapillos;

/// <summary>
/// The settings of the Kentico documentation Source. Off unless <c>Sources:KenticoDocs:Enabled</c> is true. The server's
/// address is fixed: only Kentico's own documentation server is asked.
/// </summary>
/// <param name="Scripted">Give the same Passages for every Concept, without going online, for trying the app and tests.</param>
public record KenticoDocsSettings(Uri Url, bool Scripted)
{
    public static readonly Uri Server = new("https://docs.kentico.com/mcp");

    /// <summary>The settings, or nothing when the Source is off.</summary>
    /// <exception cref="SettingsException">A setting is not true or false.</exception>
    public static KenticoDocsSettings? From(IConfiguration configuration)
    {
        bool enabled = Flag(configuration, "Sources:KenticoDocs:Enabled");
        bool scripted = Flag(configuration, "Sources:KenticoDocs:Scripted");
        return enabled || scripted ? new(Server, scripted) : null;
    }

    private static bool Flag(IConfiguration configuration, string key)
    {
        string? value = configuration[key]?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        return bool.TryParse(value, out bool flag) ? flag : throw new SettingsException($"{key} is \"{value}\". Set it to true or false.");
    }
}

/// <summary>
/// Kentico's official documentation and guides for Xperience by Kentico, read through Kentico's own MCP server at
/// docs.kentico.com/mcp. Only its search tool is called, with the Concept and what the text is to be about. Nothing the
/// server answers is trusted: Passages are kept to a few, each to one page and within the Section's budget, titles and
/// headings to one line with no web address, and a Passage links only to a page on docs.kentico.com, rebuilt here from
/// the page's path. Its answer may come as JSON, a list of results in it, or plain text, so each is read.
/// </summary>
public sealed partial class KenticoDocsSource(IMcpTools tools, ILogger<KenticoDocsSource> log) : ISource
{
    public const string Id = "kentico-docs";
    public const string Host = "docs.kentico.com";
    public const string SearchTool = "kentico_docs_search";

    /// <summary>The most Passages taken from one answer.</summary>
    public const int MaxPassages = 6;
    /// <summary>The most text taken from one result, and from one answer.</summary>
    public const int MaxPassageCharacters = 4_000;
    public const int MaxCharacters = 12_000;
    private const int MaxTitle = 200;
    private const int MaxHeading = 200;
    private const int MaxPath = 500;

    public static SourceManifest Manifest { get; } = new(
        Id, "Kentico documentation", "Kentico's official documentation for Xperience by Kentico", [SourceRole.Complements],
        [Presentation.Prose], [Host], [], new(DataKind.Public, ToModel.Text, SourceHosting.Anywhere),
        "Text from Kentico's documentation for Xperience by Kentico.", TimeSpan.FromSeconds(3), Concurrency: 4)
    {
        Link = p => p.ItemKey is { } path && IsPath(path) ? $"https://{Host}{path}" : null,
        PromptLabel = p => p.Heading is null ? $"Kentico documentation: \"{p.Title}\"" : $"Kentico documentation: \"{p.Title}\", section \"{p.Heading}\"",
        LegacyName = "KenticoDocs",
    };

    SourceManifest ISource.Manifest => Manifest;

    /// <summary>
    /// Whether a page's path, with its section's anchor if any, is one a link to docs.kentico.com may be built from: it
    /// starts with one slash and holds only the characters a page's address does, with nothing that leads elsewhere.
    /// </summary>
    public static bool IsPath(string path) =>
        path.Length <= MaxPath && PathShape().IsMatch(path) && !path.Contains("//") && !path.Contains("/../") && !path.EndsWith("/..");

    public async Task<SourceFinding> FindAsync(SourceQuery query, CancellationToken ct)
    {
        long started = Stopwatch.GetTimestamp();
        string question = query.Question is null ? query.Concept : $"{query.Concept}: {query.Question}";
        McpToolResult result;
        try
        {
            result = await tools.CallAsync(SearchTool, new Dictionary<string, object?> { ["query"] = question }, ct);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            var failure = e is HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } ? SourceUse.Limited : SourceUse.Unreachable;
            log.LogWarning("Wrote without Kentico's documentation ({Failure}) after {Elapsed:0} ms: {Reason}",
                failure, Stopwatch.GetElapsedTime(started).TotalMilliseconds, e.Message);
            return SourceFinding.Failed(failure);
        }

        if (result.IsError)
        {
            log.LogWarning("Kentico's documentation answered with an error: {Reason}", Shorten(string.Join(' ', result.Texts)));
            return SourceFinding.Failed(SourceUse.Unreachable);
        }

        var passages = Read(result, DateTime.UtcNow, Math.Min(query.MaxCharacters, MaxCharacters));
        log.LogInformation("Read {Count} passages from Kentico's documentation in {Elapsed:0} ms",
            passages.Count, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        return new(passages);
    }

    /// <summary>The Passages in a search's answer, within the limits, numbered from 1.</summary>
    public static IReadOnlyList<Passage> Read(McpToolResult result, DateTime retrievedAt, int maxCharacters)
    {
        var found = new List<Passage>();
        int used = 0;
        foreach (var item in Results(result))
        {
            if (found.Count == MaxPassages)
            {
                break;
            }

            string text = Tidy(item.Text);
            if (text.Length == 0)
            {
                continue;
            }

            if (text.Length > MaxPassageCharacters)
            {
                text = text[..MaxPassageCharacters];
            }

            if (used + text.Length > maxCharacters)
            {
                break;
            }

            string? path = PathOf(item.Url);
            string title = Line(item.Title, MaxTitle) ?? Line(TitleFromPath(path), MaxTitle) ?? "Kentico documentation";
            found.Add(new Passage(found.Count + 1, title, Line(item.Heading, MaxHeading), text, null, retrievedAt)
            {
                SourceId = Id,
                ItemKey = path,
                Presentation = Presentation.Prose,
            });
            used += text.Length;
        }
        return found;
    }

    private record Item(string? Title, string? Heading, string? Text, string? Url);

    /// <summary>Every result in the answer, whichever of the shapes it came in.</summary>
    private static IEnumerable<Item> Results(McpToolResult result)
    {
        if (result.Structured is { } structured)
        {
            var items = ItemsIn(structured).ToList();
            if (items.Count > 0)
            {
                return items;
            }
        }
        var all = new List<Item>();
        foreach (string block in result.Texts)
        {
            string trimmed = block.TrimStart();
            if (trimmed.StartsWith('{') || trimmed.StartsWith('['))
            {
                try
                {
                    using var json = JsonDocument.Parse(block, new JsonDocumentOptions { MaxDepth = 16 });
                    all.AddRange(ItemsIn(json.RootElement));
                    continue;
                }
                catch (JsonException)
                {
                    // Plain text that starts like JSON.
                }
            }
            all.AddRange(ItemsInText(block));
        }
        return all;
    }

    private static readonly string[] ListNames = ["results", "items", "documents", "chunks", "data", "matches"];
    private static readonly string[] TitleNames = ["title", "pageTitle", "page_title", "name"];
    private static readonly string[] HeadingNames = ["section", "heading", "sectionTitle", "section_title", "subtitle"];
    private static readonly string[] TextNames = ["content", "text", "snippet", "chunk", "markdown", "body", "excerpt"];
    private static readonly string[] UrlNames = ["contentUrl", "url", "link", "href", "source", "pageUrl", "page_url"];

    private static IEnumerable<Item> ItemsIn(JsonElement json)
    {
        if (json.ValueKind == JsonValueKind.Array)
        {
            foreach (var element in json.EnumerateArray().Take(50))
            {
                if (element.ValueKind == JsonValueKind.Object)
                {
                    yield return ItemOf(element);
                }
            }

            yield break;
        }
        if (json.ValueKind != JsonValueKind.Object)
        {
            yield break;
        }

        foreach (string name in ListNames)
        {
            if (json.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in ItemsIn(list))
                {
                    yield return item;
                }

                yield break;
            }
        }

        if (Field(json, TextNames) is not null)
        {
            yield return ItemOf(json);
        }
    }

    private static Item ItemOf(JsonElement e) => new(Field(e, TitleNames), Field(e, HeadingNames), Field(e, TextNames), Field(e, UrlNames));

    private static string? Field(JsonElement e, string[] names)
    {
        foreach (string name in names)
        {
            if (e.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
            {
                return value.GetString();
            }
        }

        return null;
    }

    /// <summary>
    /// Results written as text: one to a block, or several split by a line of dashes. The first Markdown heading is the
    /// title, and the first address on docs.kentico.com is the page.
    /// </summary>
    private static IEnumerable<Item> ItemsInText(string block)
    {
        foreach (string? part in Separator().Split(block).Take(50))
        {
            string? title = null;
            var body = new StringBuilder();
            foreach (string line in part.Split('\n'))
            {
                string trimmed = line.Trim();
                if (title is null && trimmed.StartsWith('#'))
                {
                    title = trimmed.TrimStart('#').Trim();
                    continue;
                }
                body.AppendLine(line);
            }
            string? url = DocsAddress().Match(part) is { Success: true } m ? m.Value : null;
            yield return new(title, null, body.ToString(), url);
        }
    }

    /// <summary>The path of a page on docs.kentico.com, with its anchor, or nothing for an address anywhere else.</summary>
    public static string? PathOf(string? url)
    {
        if (url is null || url.Length > MapLimits.Link)
        {
            return null;
        }

        if (url.StartsWith('/') && !url.StartsWith("//"))
        {
            url = $"https://{Host}{url}";
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps
            || address.Host != Host || !address.IsDefaultPort || address.UserInfo.Length > 0)
        {
            return null;
        }

        string path = address.AbsolutePath + (address.Fragment.Length > 1 ? address.Fragment : "");
        return IsPath(path) ? path : null;
    }

    private static string? TitleFromPath(string? path)
    {
        if (path is null)
        {
            return null;
        }

        string last = path.Split('#')[0].TrimEnd('/').Split('/')[^1];
        if (last.Length == 0)
        {
            return null;
        }

        string words = Uri.UnescapeDataString(last).Replace('-', ' ').Replace('_', ' ');
        return char.ToUpperInvariant(words[0]) + words[1..];
    }

    private static string? Line(string? words, int max) =>
        words is null ? null : MapLimits.Line(new string([.. words.Where(c => !char.IsControl(c) || c == '\n')]).Trim(), max) is { Length: > 0 } line ? line : null;

    /// <summary>Text with nothing unprintable but line breaks and tabs, and no more than one empty line in a row.</summary>
    private static string Tidy(string? text)
    {
        if (text is null)
        {
            return "";
        }

        string kept = new string([.. text.Replace("\r\n", "\n").Where(c => !char.IsControl(c) || c is '\n' or '\t')]);
        return EmptyLines().Replace(kept, "\n\n").Trim();
    }

    private static string Shorten(string text) => text.Length <= 200 ? text : text[..200];

    [GeneratedRegex(@"^/[A-Za-z0-9\-._~/%()]*(#[A-Za-z0-9\-._~]*)?$")]
    private static partial Regex PathShape();

    [GeneratedRegex(@"^\s*-{3,}\s*$", RegexOptions.Multiline)]
    private static partial Regex Separator();

    [GeneratedRegex(@"https://docs\.kentico\.com/[^\s)\]>""'`]*")]
    private static partial Regex DocsAddress();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex EmptyLines();
}

/// <summary>
/// Answers the Kentico documentation's search with the same two results for any question, without going online. Chosen
/// with <c>Sources:KenticoDocs:Scripted</c> set to true.
/// </summary>
public sealed class ScriptedKenticoDocs : IMcpTools
{
    public Task<McpToolResult> CallAsync(string tool, IReadOnlyDictionary<string, object?> arguments, CancellationToken ct)
    {
        string question = arguments.TryGetValue("question", out object? q) ? q as string ?? "" : "";
        var results = new[]
        {
            new
            {
                title = "Scripted documentation page",
                section = "Overview",
                url = "https://docs.kentico.com/documentation/scripted-page",
                content = $"A scripted passage from Kentico's documentation about {question}. It stands in for a real page.",
            },
            new
            {
                title = "Scripted guide",
                section = "Before you start",
                url = "https://docs.kentico.com/guides/scripted-guide#before-you-start",
                content = $"A scripted passage from a Kentico guide about {question}.",
            },
        };
        return Task.FromResult(new McpToolResult(false, [JsonSerializer.Serialize(new { results })]));
    }
}
