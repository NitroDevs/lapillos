using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Lapillos;

/// <summary>One result in an MCP search tool's answer, as it came: nothing in it is trusted yet.</summary>
public sealed record McpResultItem(string? Title, string? Heading, string? Text, string? Url);

/// <summary>
/// Reads the results in an MCP search tool's answer, whichever shape it came in: structured content, JSON in a text
/// block, a list of results in it, or plain text. Every MCP server words its answers its own way, so the common names
/// for a title, a section, the text and an address are each tried. Used by every Source that reads an MCP server.
/// </summary>
public static partial class McpResults
{
    /// <summary>The most results read from one answer.</summary>
    private const int MaxResults = 50;

    /// <summary>Every result in the answer.</summary>
    /// <param name="linkHosts">
    /// For results written as plain text, the hosts whose first https address in the result is taken as its page.
    /// </param>
    public static IReadOnlyList<McpResultItem> Items(McpToolResult result, IReadOnlyCollection<string> linkHosts)
    {
        if (result.Structured is { } structured)
        {
            var items = ItemsIn(structured).ToList();
            if (items.Count > 0)
            {
                return items;
            }
        }
        var all = new List<McpResultItem>();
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
            all.AddRange(ItemsInText(block, linkHosts));
        }
        return all;
    }

    private static readonly string[] ListNames = ["results", "items", "documents", "chunks", "data", "matches"];
    private static readonly string[] TitleNames = ["title", "pageTitle", "page_title", "name"];
    private static readonly string[] HeadingNames = ["section", "heading", "sectionTitle", "section_title", "subtitle"];
    private static readonly string[] TextNames = ["content", "text", "snippet", "chunk", "markdown", "body", "excerpt"];
    private static readonly string[] UrlNames = ["contentUrl", "url", "link", "href", "source", "pageUrl", "page_url"];

    private static IEnumerable<McpResultItem> ItemsIn(JsonElement json)
    {
        if (json.ValueKind == JsonValueKind.Array)
        {
            foreach (var element in json.EnumerateArray().Take(MaxResults))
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

    private static McpResultItem ItemOf(JsonElement e) =>
        new(Field(e, TitleNames), Field(e, HeadingNames), Field(e, TextNames), Field(e, UrlNames));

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
    /// title, and the first https address on one of the link hosts is the page.
    /// </summary>
    private static IEnumerable<McpResultItem> ItemsInText(string block, IReadOnlyCollection<string> linkHosts)
    {
        foreach (string part in Separator().Split(block).Take(MaxResults))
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
            string? url = Address().Matches(part)
                .Select(m => m.Value)
                .FirstOrDefault(a => Uri.TryCreate(a, UriKind.Absolute, out var u) && linkHosts.Contains(u.Host, StringComparer.Ordinal));
            yield return new(title, null, body.ToString(), url);
        }
    }

    [GeneratedRegex(@"^\s*-{3,}\s*$", RegexOptions.Multiline)]
    private static partial Regex Separator();

    [GeneratedRegex(@"https://[^\s)\]>""'`]+")]
    private static partial Regex Address();
}
