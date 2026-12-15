using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Lapillos;

/// <summary>One MCP server the server's admin trusts, and the one search tool of it that is called.</summary>
/// <param name="Key">Its name in the settings, such as <c>Handbook</c> in <c>Sources:Mcp:Servers:Handbook</c>.</param>
/// <param name="Name">What readers see it called, on its Passages.</param>
/// <param name="Argument">The tool's argument that takes the search words.</param>
/// <param name="LinkHosts">The hosts a Passage from it may link to. Empty for no links.</param>
/// <param name="Describe">What the model that writes is told its text is.</param>
/// <param name="Token">Sent as a bearer token, for a server that asks for one. Secret.</param>
public sealed record TrustedMcpServer(
    string Key, string Name, Uri Url, string Tool, string Argument, IReadOnlyList<string> LinkHosts, string Describe, string? Token,
    bool Scripted)
{
    /// <summary>Whether a Passage from it may link to this address: https, on one of its link hosts, with no user name.</summary>
    public bool MayLinkTo(Uri url) =>
        url.IsAbsoluteUri && url.Scheme == Uri.UriSchemeHttps && url.IsDefaultPort && url.UserInfo.Length == 0
        && url.AbsoluteUri.Length <= MapLimits.ItemKey && LinkHosts.Contains(url.Host);
}

/// <summary>
/// The settings of the trusted MCP servers Source. Off unless <c>Sources:Mcp:Enabled</c> is true. Each server is a section
/// under <c>Sources:Mcp:Servers</c> with its Name, Url, Tool, and optionally Argument, LinkHosts, Describe and Token.
/// </summary>
public sealed partial record TrustedMcpServersSettings(IReadOnlyList<TrustedMcpServer> Servers)
{
    public const int MaxServers = 10;
    private const string Section = "Sources:Mcp";

    /// <summary>The server <c>Sources:Mcp:Scripted</c> adds, which answers without going online.</summary>
    public static readonly TrustedMcpServer ScriptedServer = new(
        "Scripted", "Scripted MCP server", new("https://mcp.example.com/mcp"), "search", "query", ["docs.example.com"],
        "a scripted MCP server", null, Scripted: true);

    /// <summary>The settings, or nothing when the Source is off.</summary>
    /// <exception cref="SettingsException">A setting can't be used, naming each.</exception>
    public static TrustedMcpServersSettings? From(IConfiguration config)
    {
        var problems = new List<string>();
        bool enabled = Settings.Flag(config, $"{Section}:Enabled", problems);
        bool scripted = Settings.Flag(config, $"{Section}:Scripted", problems);
        if (!enabled && !scripted)
        {
            return problems.Count == 0 ? null : throw new SettingsException(problems);
        }

        var servers = new List<TrustedMcpServer>();
        if (scripted)
        {
            servers.Add(ScriptedServer);
        }

        foreach (var server in config.GetSection($"{Section}:Servers").GetChildren())
        {
            string at = $"{Section}:Servers:{server.Key}";
            string? name = server["Name"]?.Trim();
            string? tool = server["Tool"]?.Trim();
            string argument = server["Argument"]?.Trim() is { Length: > 0 } a ? a : "query";
            string? token = server["Token"]?.Trim() is { Length: > 0 } t ? t : null;
            if (MapLimits.Line(name, 60) is not { Length: > 0 })
            {
                problems.Add($"{at}:Name is not set, or is longer than 60 characters. It is what readers see the server called.");
            }
            if (!Uri.TryCreate(server["Url"]?.Trim(), UriKind.Absolute, out var url)
                || !(url.Scheme == Uri.UriSchemeHttps || (url.Scheme == Uri.UriSchemeHttp && url.IsLoopback)) || url.UserInfo.Length > 0)
            {
                problems.Add($"{at}:Url must be the server's https address, such as https://mcp.example.com/mcp (http only to localhost).");
            }
            if (tool is null || !Identifier().IsMatch(tool))
            {
                problems.Add($"{at}:Tool must name the server's search tool, such as search_docs.");
            }
            if (!Identifier().IsMatch(argument))
            {
                problems.Add($"{at}:Argument must name the search tool's argument for the search words, such as query.");
            }

            var hosts = new List<string>();
            foreach (string host in Settings.List(config, $"{at}:LinkHosts"))
            {
                string h = host.Trim().ToLowerInvariant();
                if (Uri.CheckHostName(h) != UriHostNameType.Dns || !h.Contains('.'))
                {
                    problems.Add($"{at}:LinkHosts names \"{host}\", which isn't a host. Write each as a host alone, such as docs.example.com.");
                }
                else if (!hosts.Contains(h))
                {
                    hosts.Add(h);
                }
            }

            string describe = MapLimits.Line(server["Describe"]?.Trim(), 200) is { Length: > 0 } d ? d : name ?? "";
            if (problems.Count == 0)
            {
                servers.Add(new(server.Key, name!, url!, tool!, argument, hosts, describe, token, Scripted: false));
            }
        }

        if (servers.Count == 0 && problems.Count == 0)
        {
            problems.Add($"{Section}:Enabled is true, but no server is set under {Section}:Servers.");
        }
        if (servers.Count > MaxServers)
        {
            problems.Add($"{Section}:Servers sets {servers.Count} servers. Set at most {MaxServers}.");
        }
        if (servers.GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } same)
        {
            problems.Add($"Two servers under {Section}:Servers are called \"{same.Key}\". Give each its own Name.");
        }

        return problems.Count > 0 ? throw new SettingsException(problems) : new(servers);
    }

    [GeneratedRegex("^[A-Za-z0-9_.-]{1,64}$")]
    private static partial Regex Identifier();
}

/// <summary>
/// Text from MCP servers the server's admin trusts, such as a company handbook's or a project's documentation. Each server
/// is asked with its one search tool, all at once, for the Concept and what the text is to be about. Nothing a server
/// answers is trusted: results are read as <see cref="McpResults"/> reads them, kept to a few Passages each within the
/// Section's budget, titles and headings to one line with no web address, and a Passage links only to an https page on
/// that server's link hosts. The model that writes never calls a server: the server reads them first, as with every
/// other Source.
/// </summary>
public sealed class TrustedMcpServersSource : ISettingsLinkedSource
{
    public const string Id = "mcp";

    /// <summary>The most Passages from one server, and in all.</summary>
    public const int PerServer = 3;
    public const int MaxPassages = 6;
    /// <summary>The most text taken from one result, and from all servers.</summary>
    public const int MaxPassageCharacters = 4_000;
    public const int MaxCharacters = 12_000;
    private const int MaxTitle = 200;

    public static SourceManifest Manifest { get; } = new(
        Id, "Trusted MCP servers", "documents from MCP servers this server trusts", [SourceRole.Complements], [Presentation.Prose], [], [],
        new(DataKind.Public, ToModel.Text, SourceHosting.Anywhere), null, TimeSpan.FromSeconds(5), Concurrency: 4)
    {
        Link = p => p.ItemKey,
        LinksCheckedWhenStored = true,
        PromptLabel = p => $"{p.Byline}: \"{p.Title}\"{(p.Heading is null ? "" : $", section \"{p.Heading}\"")}",
        // Set up by an admin, who knows what the servers take: no limit unless Sources:mcp:Mcp:PerMinute sets one (ADR 0019).
        Agents = new(PerMinute: null),
    };

    private readonly TrustedMcpServersSettings settings;
    private readonly IReadOnlyList<(TrustedMcpServer Server, IMcpTools Tools)> servers;
    private readonly ILogger<TrustedMcpServersSource> log;
    private readonly SourceManifest manifest;

    public TrustedMcpServersSource(
        TrustedMcpServersSettings settings, Func<TrustedMcpServer, IMcpTools> connect, ILogger<TrustedMcpServersSource> log)
    {
        this.settings = settings;
        this.log = log;
        servers = [.. settings.Servers.Select(s => (s, connect(s)))];
        string described = string.Join("; ", settings.Servers.Select(s => s.Describe));
        manifest = Manifest with
        {
            ModelDescription = $"documents from MCP servers this server trusts: {described}",
            Includes = [.. settings.Servers.Select(s => s.Name)],
        };
    }

    SourceManifest ISource.Manifest => manifest;

    public bool MayLinkTo(string? itemKey) =>
        itemKey is not null && Uri.TryCreate(itemKey, UriKind.Absolute, out var url) && settings.Servers.Any(s => s.MayLinkTo(url));

    public async Task<SourceFinding> FindAsync(SourceQuery query, CancellationToken ct)
    {
        long started = Stopwatch.GetTimestamp();
        string question = query.Question is null ? query.Concept : $"{query.Concept}: {query.Question}";
        int share = Math.Min(query.MaxCharacters, MaxCharacters) / servers.Count;
        var answers = await Task.WhenAll(servers.Select(s => AskAsync(s.Server, s.Tools, question, share, ct)));
        if (answers.All(a => a.Failure is not null))
        {
            var failure = answers.Any(a => a.Failure == SourceUse.Limited) ? SourceUse.Limited : SourceUse.Unreachable;
            return SourceFinding.Failed(failure);
        }

        var passages = answers.SelectMany(a => a.Passages).Take(MaxPassages).Select((p, i) => p.Numbered(i + 1)).ToList();
        log.LogInformation("Read {Count} passages from {Servers} trusted MCP servers in {Elapsed:0} ms",
            passages.Count, servers.Count, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        return new(passages);
    }

    private async Task<SourceFinding> AskAsync(TrustedMcpServer server, IMcpTools tools, string question, int share, CancellationToken ct)
    {
        McpToolResult result;
        try
        {
            result = await tools.CallAsync(server.Tool, new Dictionary<string, object?> { [server.Argument] = question }, ct);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            var failure = e is HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } ? SourceUse.Limited : SourceUse.Unreachable;
            log.LogWarning("Wrote without the trusted MCP server {Server} ({Failure}): {Reason}", server.Name, failure, e.Message);
            return SourceFinding.Failed(failure);
        }

        if (result.IsError)
        {
            log.LogWarning("The trusted MCP server {Server} answered with an error", server.Name);
            return SourceFinding.Failed(SourceUse.Unreachable);
        }

        return new(Read(server, result, DateTime.UtcNow, share));
    }

    /// <summary>The Passages in one server's answer, within the limits, numbered from 1.</summary>
    public static IReadOnlyList<Passage> Read(TrustedMcpServer server, McpToolResult result, DateTime retrievedAt, int maxCharacters)
    {
        var found = new List<Passage>();
        int used = 0;
        foreach (var item in McpResults.Items(result, server.LinkHosts))
        {
            if (found.Count == PerServer)
            {
                break;
            }

            string text = KenticoDocsSource.Tidy(item.Text);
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

            string? link = item.Url is not null && Uri.TryCreate(item.Url, UriKind.Absolute, out var url) && server.MayLinkTo(url)
                ? url.AbsoluteUri
                : null;
            found.Add(new Passage(
                found.Count + 1, KenticoDocsSource.Line(item.Title, MaxTitle) ?? server.Name, KenticoDocsSource.Line(item.Heading, MaxTitle),
                text, null, retrievedAt)
            {
                SourceId = Id,
                ItemKey = link,
                Byline = server.Name,
                Presentation = Presentation.Prose,
            });
            used += text.Length;
        }
        return found;
    }
}

/// <summary>Answers any search with the same result, without going online. Added with <c>Sources:Mcp:Scripted</c>.</summary>
public sealed class ScriptedMcpServer(TrustedMcpServer server) : IMcpTools
{
    public Task<McpToolResult> CallAsync(string tool, IReadOnlyDictionary<string, object?> arguments, CancellationToken ct)
    {
        string question = arguments.TryGetValue(server.Argument, out object? q) ? q as string ?? "" : "";
        var results = new[]
        {
            new
            {
                title = "Scripted MCP document",
                section = "Overview",
                url = $"https://{server.LinkHosts[0]}/scripted",
                content = $"A scripted passage from {server.Name} about {question}. It stands in for a real document.",
            },
        };
        return Task.FromResult(new McpToolResult(false, [JsonSerializer.Serialize(new { results })]));
    }
}
