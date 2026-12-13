using System.Text.RegularExpressions;

namespace Lapillos;

/// <summary>What a Source can do for a journey.</summary>
public enum SourceRole
{
    /// <summary>Gives Passages about a Concept, for the model to write from and cite.</summary>
    Complements,
    /// <summary>Can be browsed, and a journey started from one of its items. Not built yet.</summary>
    Explorable,
}

/// <summary>What kind of thing a Passage is, so that the web app knows how to draw it. Never code from the Source.</summary>
public enum Presentation
{
    /// <summary>Text to read, as Wikipedia's passages are.</summary>
    Prose,
    /// <summary>Source code, with its language, path and lines.</summary>
    Code,
    /// <summary>A short list of labels and values, such as a film's year and director.</summary>
    Record,
    /// <summary>A picture, as an Asset is.</summary>
    Image,
}

/// <summary>Whose text a Source holds.</summary>
public enum DataKind
{
    /// <summary>Text anyone can read, such as Wikipedia or published documentation.</summary>
    Public,
    /// <summary>The reader's own, such as their Zotero library. Its text can be left out of an export.</summary>
    Personal,
}

/// <summary>What of a Source reaches the AI provider.</summary>
public enum ToModel { Text, MetadataOnly, Never }

/// <summary>Where a Source may run.</summary>
public enum SourceHosting
{
    Anywhere,
    /// <summary>Only on the reader's own network, or behind Cloudflare Access.</summary>
    HomeOnly,
}

/// <summary>What a Source holds, and so how carefully it is handled.</summary>
public record SourceData(DataKind Kind, ToModel ToModel, SourceHosting Hosting);

/// <summary>
/// How a Source describes itself, once: what it is called, what it can do, and the hosts its links and media may be on.
/// Every Source this build knows has one in <see cref="SourceCatalog"/>, whether or not the server has it switched on.
/// </summary>
/// <param name="Id">Stored in the database and in exports, such as <c>wikipedia</c>. Never changes.</param>
/// <param name="ModelDescription">What the model is told the Source's passages come from.</param>
/// <param name="LinkHosts">A Passage's link is kept only when it is https on one of these hosts.</param>
/// <param name="MediaHosts">The hosts its pictures load from, for the content security policy. Empty for none.</param>
/// <param name="Credit">The line that credits the Source under the Passages, where it asks for one.</param>
/// <param name="Wait">How long a Section waits for it before being written without it.</param>
/// <param name="Concurrency">How many questions it is asked at once, at most.</param>
public record SourceManifest(
    string Id, string Name, string ModelDescription, IReadOnlyList<SourceRole> Roles, IReadOnlyList<Presentation> Presentations,
    IReadOnlyList<string> LinkHosts, IReadOnlyList<string> MediaHosts, SourceData Data, string? Credit, TimeSpan Wait, int Concurrency)
{
    /// <summary>
    /// The address a Passage leads to, built from its own fields, never from text. <see cref="SourceCatalog.LinkOf"/> keeps
    /// it only on <see cref="LinkHosts"/>.
    /// </summary>
    public Func<Passage, string?> Link { get; init; } = _ => null;

    /// <summary>How a Passage is introduced to the model, before its text.</summary>
    public Func<Passage, string> PromptLabel { get; init; } =
        p => $"{p.Title}{(p.Heading is null ? "" : $", section \"{p.Heading}\"")}";

    /// <summary>
    /// The name the api gave this Source before Sources had ids, as in a Passage's <c>source</c>: <c>Wikipedia</c> or
    /// <c>Zotero</c>. Read from journey files of version 8 and before, and still given to the web app beside the id.
    /// </summary>
    public string LegacyName { get; init; } = Id;
}

/// <summary>A Source as the start page sees it: what it is, and nothing secret.</summary>
/// <param name="WaitSeconds">How long a Section waits for it.</param>
public record SourceView(
    string Id, string Name, IReadOnlyList<SourceRole> Roles, IReadOnlyList<Presentation> Presentations, IReadOnlyList<string> LinkHosts,
    SourceData Data, string? Credit, double WaitSeconds)
{
    public static SourceView Of(SourceManifest m) => new(
        m.Id, m.Name, m.Roles, m.Presentations, m.LinkHosts, m.Data, m.Credit, m.Wait.TotalSeconds);
}

/// <summary>What one Source is asked for a Section.</summary>
/// <param name="Start">The journey's starting Concept, when it is another, to tell meanings of one name apart.</param>
/// <param name="Question">What the text is to be about within the Concept, such as the reader's question.</param>
/// <param name="MaxCharacters">Its share of the Section's passage budget. Passages beyond it are dropped.</param>
public record SourceQuery(string Concept, string? Start, string? Question, int MaxCharacters);

/// <summary>What one Source gave for a Concept.</summary>
/// <param name="Passages">Best match first. Empty when nothing suitable was found.</param>
/// <param name="Failure">Why there was no answer: unreachable, too slow or limited. Empty when there was one.</param>
/// <param name="MediaKey">
/// What an <see cref="IMediaSource"/> needs to find a picture for the first Passage, such as a Wikipedia image's file name.
/// It is looked up only for a Concept's first Section, while the model starts writing.
/// </param>
public record SourceFinding(IReadOnlyList<Passage> Passages, SourceUse? Failure = null, string? MediaKey = null)
{
    public static SourceFinding Failed(SourceUse failure) => new([], failure);
}

/// <summary>
/// One Source of Passages besides the model, such as Wikipedia, the reader's Zotero library or Kentico's documentation.
/// Built into the server: no Source is loaded at run time, and none sends the browser code.
/// </summary>
public interface ISource
{
    SourceManifest Manifest { get; }

    /// <summary>
    /// Passages about a Concept, each with <see cref="Passage.SourceId"/> set to this Source's id. Never throws for the
    /// Source's own failures: those come back as the finding's Failure. Throws only when <paramref name="ct"/> is cancelled.
    /// </summary>
    Task<SourceFinding> FindAsync(SourceQuery query, CancellationToken ct);
}

/// <summary>A Source that can give a picture to go with its first Passage.</summary>
public interface IMediaSource : ISource
{
    /// <summary>The picture for a finding's <see cref="SourceFinding.MediaKey"/>. Nothing if there is none: never throws.</summary>
    Task<Asset?> AssetAsync(SourceFinding finding, CancellationToken ct);
}

/// <summary>Every Source this build knows, switched on or not, by id.</summary>
public static partial class SourceCatalog
{
    public static IReadOnlyList<SourceManifest> All { get; } =
        [WikipediaSource.Manifest, ZoteroSource.Manifest, KenticoDocsSource.Manifest];

    public static SourceManifest? Find(string? id) => All.FirstOrDefault(m => m.Id == id);

    /// <summary>
    /// The id of a Source named by its id, or by the name a journey file of version 8 or before gave it. An id this build
    /// doesn't know, from a newer one, is kept if it looks like an id.
    /// </summary>
    public static string? IdOf(string? name) =>
        name is null ? null
        : All.FirstOrDefault(m => m.Id == name || m.LegacyName == name)?.Id ?? (IdShape().IsMatch(name) ? name : null);

    /// <summary>The address a Passage leads to, when its Source builds one and it is https on one of its link hosts.</summary>
    public static string? LinkOf(Passage passage)
    {
        if (Find(passage.SourceId) is not { } manifest || manifest.Link(passage) is not { } link) return null;
        return link.Length <= MapLimits.Link && Uri.TryCreate(link, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps
            && manifest.LinkHosts.Contains(url.Host, StringComparer.Ordinal) && url.IsDefaultPort && url.UserInfo.Length == 0
            ? link
            : null;
    }

    /// <summary>The name the api gave a Source before Sources had ids, for the web app as it is now.</summary>
    public static string LegacyNameOf(string id) => Find(id)?.LegacyName ?? id;

    /// <summary>How a Source's id looks.</summary>
    [GeneratedRegex("^[a-z][a-z0-9-]{0,39}$")]
    public static partial Regex IdShape();
}

/// <summary>The Sources this server has switched on, in the catalog's order.</summary>
public sealed class SourceRegistry(IEnumerable<ISource> sources)
{
    public IReadOnlyList<ISource> All { get; } = [.. sources
        .DistinctBy(s => s.Manifest.Id)
        .OrderBy(s => SourceCatalog.All.Select(m => m.Id).ToList().IndexOf(s.Manifest.Id) is var i and >= 0 ? i : int.MaxValue)];

    public ISource? Find(string id) => All.FirstOrDefault(s => s.Manifest.Id == id);

    public bool Has(string id) => Find(id) is not null;

    /// <summary>The ids that name a Source switched on here, once each, in the order given.</summary>
    public IReadOnlyList<string> Usable(IEnumerable<string>? ids) => [.. (ids ?? []).Where(Has).Distinct()];
}

/// <summary>The Sources this server can read, besides the model, for the start page to offer.</summary>
/// <param name="Zotero">A Zotero library is set, so a journey can write from it. Kept for the web app as it is now.</param>
/// <param name="Sources">Every Source switched on, in order, as the start page should list them.</param>
public record AvailableSources(bool Zotero, IReadOnlyList<SourceView> Sources)
{
    /// <summary>Wikipedia is always there. Kept for the web app as it is now.</summary>
    public bool Wikipedia => true;
}

public static class SourceEndpoints
{
    /// <summary>
    /// Reads every Source's settings, refusing to start when they are half set or wrong, and registers the Sources that
    /// are switched on. Wikipedia is always on. <c>Wikipedia:Scripted</c>, <c>Zotero:Scripted</c> and
    /// <c>Sources:KenticoDocs:Scripted</c> give the same passages for every Concept, without going online.
    /// </summary>
    public static IServiceCollection AddSources(this IServiceCollection services, IConfiguration config)
    {
        if (config.GetValue<bool>("Wikipedia:Scripted"))
            services.AddSingleton<IWikipedia, ScriptedWikipedia>();
        else
            services.AddSingleton<IWikipedia>(s => new WikipediaClient(
                config["Wikipedia:Contact"]!, s.GetRequiredService<ILogger<WikipediaClient>>()));
        services.AddSingleton<ISource>(s => new WikipediaSource(s.GetRequiredService<IWikipedia>()));

        if (config.GetValue<bool>("Zotero:Scripted"))
            services.AddSingleton<IZotero, ScriptedZotero>();
        else if (ZoteroSettings.From(config) is { } zotero)
            services.AddSingleton<IZotero>(s => new ZoteroClient(zotero, s.GetRequiredService<ILogger<ZoteroClient>>()));
        if (services.Any(d => d.ServiceType == typeof(IZotero)))
            services.AddSingleton<ISource>(s => new ZoteroSource(s.GetRequiredService<IZotero>()));

        if (KenticoDocsSettings.From(config) is { } kentico)
            services.AddSingleton<ISource>(s => new KenticoDocsSource(
                kentico.Scripted
                    ? new ScriptedKenticoDocs()
                    : new McpTools(kentico.Url, new HashSet<string> { KenticoDocsSource.SearchTool }, s.GetRequiredService<ILoggerFactory>()),
                s.GetRequiredService<ILogger<KenticoDocsSource>>()));

        services.AddSingleton(s => new SourceRegistry(s.GetServices<ISource>()));
        return services;
    }

    public static AvailableSources Available(SourceRegistry registry) => new(
        registry.Has(ZoteroSource.Id), [.. registry.All.Select(s => SourceView.Of(s.Manifest))]);

    public static void MapSources(this IEndpointRouteBuilder app) =>
        app.MapGet("/api/sources", (SourceRegistry sources) => Results.Json(Available(sources), JourneyEndpoints.Json));
}
