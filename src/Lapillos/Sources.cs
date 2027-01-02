using System.Globalization;
using System.Text.RegularExpressions;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>What a Source can do for a journey.</summary>
public enum SourceRole
{
    /// <summary>Gives Passages about a Concept, for the model to write from and cite.</summary>
    Complements,
    /// <summary>Can be browsed, and a journey started from one of its items, which its Concepts are then tied to.</summary>
    Explorable,
    /// <summary>Has too much to browse, but can be searched, and a journey started from an item found, as from an explorable one's.</summary>
    Searchable,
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
/// <param name="MediaHosts">
/// The hosts its pictures, sound, film and documents load from, for the content security policy. Empty for none.
/// </param>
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

    /// <summary>
    /// The licence a Passage's text is under, for a Source whose licence has to go with it: shown beside its link, and kept
    /// in an export. Null where nothing asks for that.
    /// </summary>
    public Func<Passage, string?> Licence { get; init; } = _ => null;

    /// <summary>
    /// What the model is told about citing this Source's passages, beside the citing rules every Source shares, when a
    /// Section is given some of them. Null for nothing more.
    /// </summary>
    public string? CitingNote { get; init; }

    /// <summary>How a Passage is introduced to the model, before its text.</summary>
    public Func<Passage, string> PromptLabel { get; init; } =
        p => $"{p.Title}{(p.Heading is null ? "" : $", section \"{p.Heading}\"")}";

    /// <summary>
    /// The name the api gave this Source before Sources had ids, as in a Passage's <c>source</c>: <c>Wikipedia</c> or
    /// <c>Zotero</c>. Read from journey files of version 8 and before, and still given to the web app beside the id.
    /// </summary>
    public string LegacyName { get; init; } = Id;

    /// <summary>
    /// Whether a Passage with this item key is the reader's own, for a Source that holds both kinds, as code repositories
    /// do. By default, whether the Source's <see cref="SourceData.Kind"/> is personal.
    /// </summary>
    public Func<string?, bool>? PersonalItem { get; init; }

    /// <summary>
    /// True for a Source whose links depend on the server's settings, such as trusted websites, whose hosts are set there,
    /// or Plex, whose links name this server's own Plex: its Passages' links are checked against those settings when a
    /// Passage is made and when a journey is imported, and are shown on any https host after that. False for every other
    /// Source, whose hosts are fixed in <see cref="LinkHosts"/>.
    /// </summary>
    public bool LinksCheckedWhenStored { get; init; }

    /// <summary>
    /// True where the journey itself holds what the Passages come from, as it does its PDFs: whoever may read the journey may
    /// use them, whatever Sources they may use elsewhere.
    /// </summary>
    public bool HeldByJourney { get; init; }

    /// <summary>What the Source holds on this server, for the start page, such as the sites or servers it reads.</summary>
    public IReadOnlyList<string>? Includes { get; init; }

    /// <summary>
    /// Whether a key is one of an item a Concept can be tied to, for a Source that has such items: what a journey file or an
    /// agent may give. Null for a Source nothing is tied to.
    /// </summary>
    public Func<string, bool>? IsItemKey { get; init; }

    /// <summary>
    /// For a Source with items, what the model is asked to make some related topics of, from the items near a Concept,
    /// such as "the patterns, technologies, tools and packages these show".
    /// </summary>
    public string NearbyHint { get; init; } = "the patterns, technologies, tools and packages these show, named as they are known in general";

    /// <summary>Whether a Passage's text is the reader's own, so that it may be left out of an export.</summary>
    public bool IsPersonal(string? itemKey) => Data.Kind != DataKind.Public || PersonalItem?.Invoke(itemKey) == true;

    /// <summary>
    /// How agents search and browse this Source through <c>/mcp</c> (ADR 0019), for a Source the app holds: one whose
    /// data is personal, or one an admin set up. Null for a Source agents reach themselves, such as Wikipedia.
    /// </summary>
    public AgentReach? Agents { get; init; }
}

/// <summary>How agents reach a Source the app holds, through <c>/mcp</c>'s search tools (ADR 0019).</summary>
/// <param name="PerMinute">
/// How many agent searches a minute the whole app makes of it, unless <c>Sources:{id}:Mcp:PerMinute</c> says otherwise.
/// Null for no limit, for a Source the app reads into memory or from its own disk.
/// </param>
/// <param name="Items">
/// Which of its items agents may reach, by key, for a Source that holds both kinds: of code, only folders on the server's
/// disk, since an agent clones a public repository itself. All of them when null.
/// </param>
public record AgentReach(int? PerMinute, Func<string?, bool>? Items = null)
{
    /// <summary>Whether agents may reach the item with this key.</summary>
    public bool Reaches(string? itemKey) => Items?.Invoke(itemKey) ?? true;
}

/// <summary>A Source as the start page sees it: what it is, and nothing secret.</summary>
/// <param name="WaitSeconds">How long a Section waits for it.</param>
/// <param name="Includes">What it holds on this server, such as the trusted sites or servers it reads. Empty for most.</param>
public record SourceView(
    string Id, string Name, IReadOnlyList<SourceRole> Roles, IReadOnlyList<Presentation> Presentations, IReadOnlyList<string> LinkHosts,
    SourceData Data, string? Credit, double WaitSeconds, IReadOnlyList<string>? Includes = null)
{
    public static SourceView Of(SourceManifest m) => new(
        m.Id, m.Name, m.Roles, m.Presentations, m.LinkHosts, m.Data, m.Credit, m.Wait.TotalSeconds, m.Includes);
}

/// <summary>What one Source is asked for a Section.</summary>
/// <param name="Start">The journey's starting Concept, when it is another, to tell meanings of one name apart.</param>
/// <param name="Question">What the text is to be about within the Concept, such as the reader's question.</param>
/// <param name="MaxCharacters">Its share of the Section's passage budget. Passages beyond it are dropped.</param>
/// <param name="AnchorKey">The item of this Source the Concept is tied to, if it is tied to one of this Source's.</param>
/// <param name="ScopeKey">
/// The item of this Source that the Concept's nearest tied ancestor, or the Concept itself, is tied to, so that the Source
/// can keep to the part of it the journey is about.
/// </param>
/// <param name="Used">
/// Told what each call to an AI provider the Source makes used, such as trusted websites' search, so that it is counted
/// with the Section's own.
/// </param>
public record SourceQuery(
    string Concept, string? Start, string? Question, int MaxCharacters, string? AnchorKey = null, string? ScopeKey = null,
    Action<ModelUsage>? Used = null, string? Goal = null)
{
    /// <summary>
    /// Which items may be read, by key, for a Source that holds both kinds, such as code, when only some may: an agent's
    /// search reaches only folders on the server's disk. A Source that can't tell may ignore it: what it finds is
    /// filtered again. Every item when null.
    /// </summary>
    public Func<string, bool>? Reaches { get; init; }

    /// <summary>The Concepts from the journey's start down to this one's parent. Empty at the start.</summary>
    public IReadOnlyList<string> Route { get; init; } = [];

    /// <summary>
    /// The model that writes the text, for a Source to ask which of the things it found is meant. It tells what its calls
    /// used itself. Nothing when no AI may be asked, as in an agent's search: the agent can judge what it is given.
    /// </summary>
    public ILanguageModel? Model { get; init; }
}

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
    public SourceManifest Manifest { get; }

    /// <summary>
    /// Passages about a Concept, each with <see cref="Passage.SourceId"/> set to this Source's id. Never throws for the
    /// Source's own failures: those come back as the finding's Failure. Throws only when <paramref name="ct"/> is cancelled.
    /// </summary>
    public Task<SourceFinding> FindAsync(SourceQuery query, CancellationToken ct);
}

/// <summary>
/// A Source whose Passages link to hosts set in the server's settings, as <see cref="SourceManifest.LinksCheckedWhenStored"/>
/// says, so that a journey imported here keeps only the links this server's settings allow.
/// </summary>
public interface ISettingsLinkedSource : ISource
{
    /// <summary>Whether a Passage's item key is an address this server's settings let it link to.</summary>
    public bool MayLinkTo(string? itemKey);
}

/// <summary>A Source that can give a picture to go with its first Passage.</summary>
public interface IMediaSource : ISource
{
    /// <summary>The picture for a finding's <see cref="SourceFinding.MediaKey"/>. Nothing if there is none: never throws.</summary>
    public Task<Asset?> AssetAsync(SourceFinding finding, CancellationToken ct);

    /// <summary>
    /// Sound, film and documents that go with a finding's first item, at most <see cref="Section.MostMedia"/>, each with
    /// its Source's id. Only addresses on the Source's media hosts. Nothing if there are none: never throws.
    /// </summary>
    public Task<IReadOnlyList<Asset>> MediaAsync(SourceFinding finding, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Asset>>([]);
}

/// <summary>An item a Source can be browsed by, such as a repository, a project in it, or a package it depends on.</summary>
/// <param name="Key">What the Source knows it by, to ask for it or its children. Never a web address.</param>
/// <param name="Kind">What it is, in the Source's own words, such as <c>repository</c>, <c>project</c> or <c>dependency</c>.</param>
/// <param name="Detail">A few words on it, such as a dependency's version.</param>
/// <param name="HasChildren">It can be opened to list more items.</param>
/// <param name="Link">Its page, built by the server from its key. Empty when it has none.</param>
/// <param name="Path">Where it is within the item it belongs to, such as a file's path in a repository.</param>
/// <param name="Line">The line it starts on in that file, from 1.</param>
public record SourceItem(string Key, string Name, string Kind, string? Detail, bool HasChildren, string? Link, string? Path, int? Line);

/// <summary>A Concept's tie to one item of an <see cref="IExplorableSource"/>.</summary>
public record ConceptAnchor(string SourceId, string ItemKey);

/// <summary>
/// A Source with items a journey can start from and its Concepts be tied to, browsed when its role is
/// <see cref="SourceRole.Explorable"/>, and found by search when it is <see cref="SourceRole.Searchable"/>. One that asks a
/// service for them throws <see cref="HttpRequestException"/> when that fails or takes too long.
/// </summary>
public interface IExplorableSource : ISource
{
    /// <summary>The items listed under one, or the Source's top items when the key is empty. Empty for a key it doesn't know.</summary>
    public Task<IReadOnlyList<SourceItem>> ChildrenAsync(string? parentKey, CancellationToken ct);

    /// <summary>One item, or nothing when the Source doesn't have it now.</summary>
    public Task<SourceItem?> ItemAsync(string key, CancellationToken ct);

    /// <summary>
    /// The items, among those under <paramref name="scopeKey"/>'s top item or anywhere in the Source when it is null, that
    /// the names given stand for, by the name given, so that topics the model suggests can be tied to them.
    /// </summary>
    public Task<IReadOnlyDictionary<string, SourceItem>> MatchAsync(string? scopeKey, IEnumerable<string> names, CancellationToken ct);

    /// <summary>The items near one that are worth suggesting as topics from it.</summary>
    public Task<IReadOnlyList<SourceItem>> NeighboursAsync(string key, CancellationToken ct);
}

/// <summary>A Source whose items are found by search, as <see cref="SourceRole.Searchable"/> says.</summary>
public interface ISearchableSource : IExplorableSource
{
    /// <summary>The items a name stands for, best first. Each has a key <see cref="IExplorableSource.ItemAsync"/> takes.</summary>
    /// <exception cref="ServiceBusyException">It was asked as often as may be lately.</exception>
    /// <exception cref="HttpRequestException">It couldn't be searched, or not in time.</exception>
    public Task<IReadOnlyList<SourceItem>> SearchAsync(string words, CancellationToken ct);
}

/// <summary>Every Source this build knows, switched on or not, by id.</summary>
public static partial class SourceCatalog
{
    public static IReadOnlyList<SourceManifest> All { get; } =
        [
            WikipediaSource.Manifest, ZoteroSource.Manifest, KenticoDocsSource.Manifest, GitRepositorySource.Manifest,
            TrustedWebsitesSource.Manifest, TrustedMcpServersSource.Manifest, FilmsTvSource.Manifest,
            PlexSource.Manifest, GivenPages.Manifest, SuppliedDocuments.Manifest,
        ];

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
        if (Find(passage.SourceId) is not { } manifest || manifest.Link(passage) is not { } link)
        {
            return null;
        }

        return link.Length <= MapLimits.Link && Uri.TryCreate(link, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps
            && (manifest.LinksCheckedWhenStored || manifest.LinkHosts.Contains(url.Host, StringComparer.Ordinal))
            && url.IsDefaultPort && url.UserInfo.Length == 0
            ? link
            : null;
    }

    /// <summary>Whether a Passage's text is the reader's own. A Source this build doesn't know is taken to be.</summary>
    public static bool IsPersonal(string? sourceId, string? itemKey) => Find(sourceId)?.IsPersonal(itemKey) ?? true;

    /// <summary>Whether words came from a Source of somebody's own, where no key of the item is kept.</summary>
    /// <param name="said">Whether they were said to. Only heeded for a Source that holds both, such as code repositories.</param>
    public static bool IsOwn(string sourceId, bool said) =>
        IsPersonal(sourceId, null) || (said && Find(sourceId)?.PersonalItem is not null);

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
/// <param name="Defaults">
/// The Sources, in order, the reader's new journeys start with and the start page ticks: their own choice, kept to the
/// Sources offered here. Empty when they have never chosen, for the start page to tick what it does without a choice.
/// </param>
public record AvailableSources(bool Zotero, IReadOnlyList<SourceView> Sources, IReadOnlyList<string>? Defaults = null)
{
    /// <summary>Wikipedia is always there. Kept for the web app as it is now.</summary>
#pragma warning disable S2325 // Sent to the web app as JSON, which has only instance properties.
    public bool Wikipedia => true;
#pragma warning restore S2325
}

/// <summary>The codes in the answers of a Source's search, and of starting a journey from an item of one.</summary>
public static class SourceCodes
{
    /// <summary>400: the words to search for are missing, longer than 200 characters, or hold something unprintable.</summary>
    public const string SearchInvalid = "searchInvalid";

    /// <summary>429: the Source was searched as often as may be lately. <c>Retry-After</c> says when to try again.</summary>
    public const string SourceBusy = "sourceBusy";

    /// <summary>503: the service the Source reads didn't answer, or not in time.</summary>
    public const string SourceUnavailable = "sourceUnavailable";
}

public static class SourceEndpoints
{
    /// <summary>The longest words a Source is searched for.</summary>
    public const int MaxSearch = 200;

    /// <summary>
    /// Reads every Source's settings, refusing to start when they are half set or wrong, and registers the Sources that
    /// are switched on. Wikipedia is always on. <c>Wikipedia:Scripted</c>, <c>Zotero:Scripted</c> and
    /// <c>Sources:KenticoDocs:Scripted</c> give the same passages for every Concept, without going online.
    /// </summary>
    public static IServiceCollection AddSources(this IServiceCollection services, IConfiguration config)
    {
        // Films and TV reads Wikidata, one of Wikimedia's sites too, and they count an app's requests to all of them as one.
        var wikimedia = RequestWindow.ForWikimedia();
        if (config.GetValue<bool>("Wikipedia:Scripted"))
        {
            services.AddSingleton<IWikipedia, ScriptedWikipedia>();
        }
        else
        {
            services.AddSingleton<IWikipedia>(s => new WikipediaClient(
                config["Wikipedia:Contact"]!, s.GetRequiredService<ILogger<WikipediaClient>>(), wikimedia: wikimedia));
        }

        services.AddSingleton<ISource>(s => new WikipediaSource(s.GetRequiredService<IWikipedia>()));

        if (config.GetValue<bool>("Zotero:Scripted"))
        {
            services.AddSingleton<IZotero, ScriptedZotero>();
        }
        else if (ZoteroSettings.From(config) is { } zotero)
        {
            services.AddSingleton<IZotero>(s => new ZoteroClient(zotero, s.GetRequiredService<ILogger<ZoteroClient>>()));
        }

        if (services.Any(d => d.ServiceType == typeof(IZotero)))
        {
            services.AddSingleton<ISource>(s => new ZoteroSource(s.GetRequiredService<IZotero>()));
        }

        if (KenticoDocsSettings.From(config) is { } kentico)
        {
            services.AddSingleton<ISource>(s => new KenticoDocsSource(
                kentico.Scripted
                    ? new ScriptedKenticoDocs()
                    : new McpTools(kentico.Url, new HashSet<string> { KenticoDocsSource.SearchTool }, s.GetRequiredService<ILoggerFactory>()),
                s.GetRequiredService<ILogger<KenticoDocsSource>>()));
        }

        if (GitSettings.From(config) is { } git)
        {
            services.AddSingleton(git);
            services.AddSingleton<IGitHub>(git.Scripted ? new ScriptedGitHub() : new GitHubClient());
            services.AddSingleton(s => new RepositoryLibrary(
                git, s.GetRequiredService<IGitHub>(),
                git.Folder ?? Path.Combine(Path.GetDirectoryName(s.GetRequiredService<DatabaseFile>().Path)!, "git"),
                s.GetRequiredService<ILogger<RepositoryLibrary>>()));
            services.AddHostedService(s => s.GetRequiredService<RepositoryLibrary>());
            services.AddSingleton<ISource>(s => new GitRepositorySource(s.GetRequiredService<RepositoryLibrary>()));
        }

        if (TrustedWebsitesSettings.From(config) is { } websites)
        {
            services.AddSingleton(websites);
            services.AddSingleton<ISource>(s => new TrustedWebsitesSource(
                websites,
                websites.Scripted ? new ScriptedWebSearch() : WebSearch.For(websites),
                websites.Scripted ? new ScriptedWebPages() : new WebPages(config["Wikipedia:Contact"]!),
                s.GetRequiredService<ILogger<TrustedWebsitesSource>>()));
        }

        if (TrustedMcpServersSettings.From(config) is { } servers)
        {
            services.AddSingleton<ISource>(s => new TrustedMcpServersSource(
                servers,
                server => server.Scripted
                    ? new ScriptedMcpServer(server)
                    : new McpTools(server.Url, new HashSet<string> { server.Tool }, s.GetRequiredService<ILoggerFactory>(), token: server.Token),
                s.GetRequiredService<ILogger<TrustedMcpServersSource>>()));
        }

        if (FilmsTvSettings.From(config) is { } films)
        {
            string contact = config["Wikipedia:Contact"]!;
            services.AddSingleton<IWikidata>(_ => films.Scripted ? new ScriptedWikidata() : new WikidataClient(contact, wikimedia: wikimedia));
            if (films.Tvmaze)
            {
                services.AddSingleton<ITvmaze>(_ => films.Scripted ? new ScriptedTvmaze() : new TvmazeClient(contact));
            }

            services.AddSingleton<ISource>(s => new FilmsTvSource(
                s.GetRequiredService<IWikidata>(), s.GetService<ITvmaze>(), s.GetRequiredService<ILogger<FilmsTvSource>>()));
        }

        if (PlexSettings.From(config) is { } plex)
        {
            services.AddSingleton(plex);
            services.AddSingleton<IPlex>(plex.Scripted ? new ScriptedPlex() : new PlexClient(plex));
            services.AddSingleton(s => new PlexLibrary(plex, s.GetRequiredService<IPlex>(), s.GetRequiredService<ILogger<PlexLibrary>>()));
            services.AddHostedService(s => s.GetRequiredService<PlexLibrary>());
            services.AddSingleton<ISource>(s => new PlexSource(
                s.GetRequiredService<PlexLibrary>(), s.GetRequiredService<IPlex>(), s.GetRequiredService<ILogger<PlexSource>>()));
        }

        // Pages readers give are read unless switched off, as nothing is read until someone gives one.
        services.AddSingleton(s => new GivenPages(
            config.GetValue<bool>("Sources:Pages:Scripted") ? new ScriptedGivenPages()
                : config.GetValue("Sources:Pages:Enabled", true) ? new WebPages(config["Wikipedia:Contact"]!, PublicWeb.Handler())
                : null,
            s.GetRequiredService<ILogger<GivenPages>>()));
        // As the PDFs kept with journeys are, once someone asks for one.
        services.AddSingleton<DocumentTexts>();
        services.AddSingleton(s => new SourceRegistry(s.GetServices<ISource>()));
        services.AddSingleton(new SourceAccess(config));
        return services;
    }

    /// <summary>
    /// The Sources switched on that a Person may use, a reader isn't offered personal Sources, and their default Sources
    /// among them.
    /// </summary>
    public static AvailableSources Available(SourceRegistry registry, SourceGrant? grant = null, IEnumerable<string>? defaults = null)
    {
        grant ??= SourceGrant.Everything;
        var usable = registry.All.Where(s => grant.MayUse(s.Manifest.Id)).ToList();
        return new(
            usable.Any(s => s.Manifest.Id == ZoteroSource.Id), [.. usable.Select(s => SourceView.Of(s.Manifest))],
            defaults is null ? null : DefaultSources.Usable(defaults, registry, grant));
    }

    public static void MapSources(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/sources", async (SourceRegistry sources, SourceAccess access, CurrentPerson me, LapillosDb db, CancellationToken ct) =>
            Results.Json(Available(sources, access.For(me), await DefaultSources.OfAsync(db, me.Id, ct)), JourneyEndpoints.Json));

        // The reader's own default Sources: "Make these my defaults" on the start page. Each Person sets only their own.
        app.MapPut("/api/me/default-sources", async (
            DefaultSourcesRequest request, SourceRegistry sources, SourceAccess access, CurrentPerson me, LapillosDb db, CancellationToken ct) =>
        {
            if (request.Sources is not { Count: <= DefaultSources.Max } ids || ids.Any(id => id is null || SourceCatalog.Find(id) is null))
            {
                return Results.BadRequest();
            }

            var grant = access.For(me);
            var person = await db.People.SingleAsync(p => p.Id == me.Id, ct);
            // Only what they may use now is kept: a reader can't make a personal Source their default.
            person.DefaultSources = [.. DefaultSources.Usable(ids, sources, grant)];
            await db.SaveChangesAsync(ct);
            return Results.Json(new DefaultSourcesView(person.DefaultSources), JourneyEndpoints.Json);
        });

        // Browsing an explorable Source: its top items without a parent, and the items under one with it. A reader sees
        // only the items they may use: no folder on the server's disk, unless it is open to everyone.
        app.MapGet("/api/sources/{id}/items", async (
            string id, string? parent, SourceRegistry sources, SourceAccess access, CurrentPerson me, CancellationToken ct) =>
        {
            var grant = access.For(me);
            string? key = string.IsNullOrEmpty(parent) ? null : parent;
            if (Browsable(sources, id) is not { } source || (key is null ? !grant.MayUse(id) : !grant.MayUseItem(id, key)))
            {
                return Results.NotFound();
            }

            return Results.Json((await source.ChildrenAsync(key, ct)).Where(i => grant.MayUseItem(id, i.Key)), JourneyEndpoints.Json);
        });
        app.MapGet("/api/sources/{id}/item", async (
            string id, string key, SourceRegistry sources, SourceAccess access, CurrentPerson me, CancellationToken ct) =>
            Browsable(sources, id) is { } source && access.For(me).MayUseItem(id, key) && await source.ItemAsync(key, ct) is { } item
                ? Results.Json(item, JourneyEndpoints.Json)
                : Results.NotFound());

        // Searching a searchable Source for an item to start from, when the reader asks, not at each letter.
        app.MapGet("/api/sources/{id}/search", async (
            string id, string? q, SourceRegistry sources, SourceAccess access, CurrentPerson me, HttpContext http, CancellationToken ct) =>
        {
            var grant = access.For(me);
            if (sources.Find(id) is not ISearchableSource source || !grant.MayUse(id))
            {
                return Results.NotFound();
            }

            string words = (q ?? "").Trim();
            if (words.Length is 0 or > MaxSearch || words.Any(char.IsControl))
            {
                return SignIn.Problem(StatusCodes.Status400BadRequest, SourceCodes.SearchInvalid,
                    $"Search for 1 to {MaxSearch} characters, on one line.");
            }

            try
            {
                return Results.Json((await source.SearchAsync(words, ct)).Where(i => grant.MayUseItem(id, i.Key)), JourneyEndpoints.Json);
            }
            catch (ServiceBusyException e)
            {
                int seconds = Math.Max(1, (int)Math.Ceiling(e.RetryAfter.TotalSeconds));
                http.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
                return SignIn.Problem(StatusCodes.Status429TooManyRequests, SourceCodes.SourceBusy,
                    $"{source.Manifest.Name} was searched as often as it may be for now. Try again in a while, or type the name instead.");
            }
            catch (HttpRequestException)
            {
                return SignIn.Problem(StatusCodes.Status503ServiceUnavailable, SourceCodes.SourceUnavailable,
                    $"{source.Manifest.Name} can't be searched just now. Try again in a while, or type the name instead.");
            }
        });

        app.MapGet("/api/sources/git/repositories", (IServiceProvider services, SourceAccess access, CurrentPerson me) =>
        {
            if (services.GetService<RepositoryLibrary>() is not { } library)
            {
                return Results.NotFound();
            }

            var grant = access.For(me);
            return Results.Json(library.Views().Where(v => grant.MayUseItem(GitRepositorySource.Id, v.Id)), JourneyEndpoints.Json);
        });
        app.MapPost("/api/sources/git/repositories/{owner}/{repo}/update", (string owner, string repo, IServiceProvider services) =>
        {
            if (services.GetService<RepositoryLibrary>() is not { } library || RepositoryName.Parse($"{owner}/{repo}") is not { } name)
            {
                return Results.NotFound();
            }

            return library.AskUpdate(name, DateTime.UtcNow) switch
            {
                RepositoryLibrary.Asked.Started => Results.Accepted(),
                RepositoryLibrary.Asked.Running => Results.Conflict(new { error = "running", message = "It is being read already." }),
                RepositoryLibrary.Asked.TooSoon => Results.Json(
                    new { error = "tooSoon", message = "It was checked less than a minute ago." }, statusCode: StatusCodes.Status429TooManyRequests),
                _ => Results.NotFound(),
            };
        }).AdminOnly();

        // The Plex library, for the admin: whether it was read, when, and what each library holds. Never the token.
        app.MapGet("/api/sources/plex/libraries", (IServiceProvider services, SourceAccess access, CurrentPerson me) =>
            services.GetService<PlexLibrary>() is { } library && access.For(me).MayUse(PlexSource.Id)
                ? Results.Json(library.View(), JourneyEndpoints.Json)
                : Results.NotFound());
        app.MapPost("/api/sources/plex/update", (IServiceProvider services) =>
        {
            if (services.GetService<PlexLibrary>() is not { } library)
            {
                return Results.NotFound();
            }

            return library.AskUpdate(DateTime.UtcNow) switch
            {
                PlexLibrary.Asked.Started => Results.Accepted(),
                PlexLibrary.Asked.Running => Results.Conflict(new { error = "running", message = "It is being read already." }),
                _ => Results.Json(
                    new { error = "tooSoon", message = "It was read less than a minute ago." }, statusCode: StatusCodes.Status429TooManyRequests),
            };
        }).AdminOnly();
    }

    /// <summary>The Source, when its items can be listed: one that can only be searched has no list.</summary>
    private static IExplorableSource? Browsable(SourceRegistry sources, string id) =>
        sources.Find(id) is IExplorableSource source && source.Manifest.Roles.Contains(SourceRole.Explorable) ? source : null;
}

/// <summary>The Sources to make the reader's defaults, by id and in order. An empty list means none: the model alone.</summary>
public record DefaultSourcesRequest(IReadOnlyList<string>? Sources);

/// <summary>The reader's default Sources, as saved.</summary>
public record DefaultSourcesView(IReadOnlyList<string> Defaults);

/// <summary>
/// Each Person's default Sources: the ones a new journey of theirs starts with unless it names its own. A journey copies
/// them when it starts, so changing them never changes a journey.
/// </summary>
public static class DefaultSources
{
    /// <summary>The most default Sources, as a journey may have.</summary>
    public const int Max = 20;

    /// <summary>A Person's default Sources as they chose them, or nothing when they never have.</summary>
    public static async Task<IReadOnlyList<string>?> OfAsync(LapillosDb db, Guid personId, CancellationToken ct) =>
        await db.People.AsNoTracking().Where(p => p.Id == personId).Select(p => p.DefaultSources).FirstOrDefaultAsync(ct);

    /// <summary>Those of the ids that name a Source switched on here that the Person may use, once each, in order.</summary>
    public static IReadOnlyList<string> Usable(IEnumerable<string> ids, SourceRegistry registry, SourceGrant grant) =>
        [.. registry.Usable(ids).Where(grant.MayUse)];
}
