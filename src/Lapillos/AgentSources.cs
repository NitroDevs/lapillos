using System.Collections.Concurrent;
using System.ComponentModel;
using System.Security.Cryptography;
using System.Text.Json.Serialization;

using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Lapillos;

/// <summary>A Source an agent may search, as <c>list_sources</c> gives it: what it is, and nothing of its setup.</summary>
/// <param name="About">What it holds, as the model that writes is told.</param>
/// <param name="Personal">Its text is the Person's own, kept back on a public link.</param>
/// <param name="Explorable">Its items can be browsed with <c>browse_source</c>, and searched within with <c>within</c>.</param>
/// <param name="Includes">What it holds on this server, such as the names of the trusted MCP servers. Empty for most.</param>
/// <param name="PerMinute">How many agent searches a minute the whole app makes of it. Null for no limit.</param>
public record AgentSourceView(
    string Id, string Name, string About, bool Personal, bool Explorable, IReadOnlyList<Presentation> Presentations,
    IReadOnlyList<string>? Includes, int? PerMinute);

/// <summary>
/// A Passage a Source gave an agent's search, in the shape a journey file gives one, with the link the server builds
/// from its ids and a <c>ref</c> to cite it by.
/// </summary>
/// <param name="Ref">Cites it in <c>add_section</c> or <c>revise_section</c> as <c>{ ref, number }</c>, for an hour, with this token only.</param>
/// <param name="Visibility">Personal for a Passage of a personal Source or item, which a public link keeps back.</param>
public record FoundPassage(
    string Ref, string Source, string Title, string? Heading, string Text, string? Locator, string? ItemKey, string? Byline,
    string? Handle, Presentation Presentation,
    [property: JsonConverter(typeof(CamelCaseEnum<Visibility>))] Visibility Visibility,
    string? Link, DateTime RetrievedAt);

/// <summary>What one Source gave a search: its Passages, best first, or why it gave none.</summary>
/// <param name="Failure">Unreachable, TooSlow or Limited when it couldn't answer. Null when it did, even with nothing.</param>
public record SourceSearchResult(string Id, string Name, SourceUse? Failure, IReadOnlyList<FoundPassage> Passages);

/// <summary>What <c>search_sources</c> gives: each Source it asked, in order.</summary>
public record SourceSearchView(IReadOnlyList<SourceSearchResult> Sources);

/// <summary>
/// Which Sources and items an agent reaches through <c>/mcp</c>'s search tools (ADR 0019): only those the app holds, as
/// each manifest's <see cref="SourceManifest.Agents"/> says, within its Person's grant, and the personal ones only through
/// a token that includes personal text.
/// </summary>
public static class AgentReachRules
{
    /// <summary>
    /// Whether what agents reach in a Source is personal: all of a personal Source, and the part of a Source that holds
    /// both kinds that agents may reach, which is its personal part, as code's folders on the server's disk are.
    /// </summary>
    public static bool IsPersonal(SourceManifest m) => m.Data.Kind == DataKind.Personal || m.Agents?.Items is not null;

    /// <summary>Whether the agent may list, browse and search the Source at all.</summary>
    public static bool Reaches(AgentCaller me, SourceGrant grant, SourceManifest m) =>
        m.Agents is not null && grant.MayUse(m.Id) && (!IsPersonal(m) || me.IncludesPersonal)
        // A Source agents reach only part of reaches only its personal items, which are admins' unless opened to everyone.
        && (m.Agents.Items is null || grant.All || grant.Everyone.Contains(m.Id));

    /// <summary>Whether the agent may reach one item of the Source, or a Passage with that item key.</summary>
    public static bool ReachesItem(AgentCaller me, SourceGrant grant, SourceManifest m, string? itemKey) =>
        Reaches(me, grant, m) && m.Agents!.Reaches(itemKey) && grant.MayUseItem(m.Id, itemKey)
        && (me.IncludesPersonal || !m.IsPersonal(itemKey));

    /// <summary>The Sources switched on here that the agent may reach, in the catalog's order.</summary>
    public static IReadOnlyList<ISource> Reachable(SourceRegistry sources, AgentCaller me, SourceGrant grant) =>
        [.. sources.All.Where(s => Reaches(me, grant, s.Manifest))];
}

/// <summary>
/// How many agent searches a minute the whole app makes of each Source (ADR 0019): its manifest's
/// <see cref="AgentReach.PerMinute"/>, unless <c>Sources:{id}:Mcp:PerMinute</c> says otherwise. Counted over the last
/// minute, for every token together, since the limit is for what the Source's own origin can take.
/// </summary>
public sealed class AgentSourceLimits
{
    private readonly IReadOnlyDictionary<string, int> perMinute;
    private readonly TimeProvider time;
    private readonly Dictionary<string, Queue<DateTimeOffset>> asked = [with(StringComparer.Ordinal)];
    private readonly Lock gate = new();

    public AgentSourceLimits(IConfiguration config, TimeProvider time)
    {
        this.time = time;
        var limits = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var m in SourceCatalog.All.Where(m => m.Agents is not null))
        {
            if (Set(config, m.Id) is { } set)
            {
                limits[m.Id] = set;
            }
            else if (m.Agents!.PerMinute is { } given)
            {
                limits[m.Id] = given;
            }
        }

        perMinute = limits;
    }

    /// <summary>The searches a minute agents may make of a Source, or nothing for no limit.</summary>
    public int? Of(string sourceId) => perMinute.TryGetValue(sourceId, out int limit) ? limit : null;

    /// <summary>
    /// Counts one search of each Source, when every one of them is within its limit; otherwise counts none, and says
    /// which was over and in how many seconds it has room again.
    /// </summary>
    public (string SourceId, int RetryAfter)? TryTake(IReadOnlyList<string> sourceIds)
    {
        var now = time.GetUtcNow();
        lock (gate)
        {
            foreach (string id in sourceIds)
            {
                if (Of(id) is not { } limit)
                {
                    continue;
                }

                var times = Times(id, now);
                if (times.Count >= limit)
                {
                    var wait = times.Peek().AddMinutes(1) - now;
                    return (id, Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds)));
                }
            }

            foreach (string id in sourceIds.Where(id => Of(id) is not null))
            {
                Times(id, now).Enqueue(now);
            }

            return null;
        }
    }

    private Queue<DateTimeOffset> Times(string id, DateTimeOffset now)
    {
        if (!asked.TryGetValue(id, out var times))
        {
            asked[id] = times = new();
        }

        while (times.Count > 0 && times.Peek() <= now.AddMinutes(-1))
        {
            times.Dequeue();
        }

        return times;
    }

    /// <summary>What stops the server using these settings: a limit that isn't a whole number from 1 to 10,000.</summary>
    public static IEnumerable<string> Problems(IConfiguration config) =>
        from m in SourceCatalog.All
        where m.Agents is not null
        let text = config[Key(m.Id)]
        where !string.IsNullOrWhiteSpace(text) && !Valid(text, out _)
        select $"{Key(m.Id)} is \"{text}\". Set it to how many agent searches a minute the app may make of this Source, from 1 to 10,000, or leave it out.";

    private static int? Set(IConfiguration config, string id) => Valid(config[Key(id)], out int limit) ? limit : null;

    private static bool Valid(string? text, out int limit) =>
        int.TryParse(text, out limit) && limit is >= 1 and <= 10_000;

    private static string Key(string id) => $"Sources:{id}:Mcp:PerMinute";
}

/// <summary>
/// The Passages agents' searches found, kept an hour in memory so that an agent can cite one by its <c>ref</c>, which
/// only the token that searched can use. Nothing is written to the database, and a restart forgets them.
/// </summary>
public sealed class AgentPassageRefs(TimeProvider time)
{
    /// <summary>How long a ref works.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);

    /// <summary>The most refs kept at once. The oldest go first past it.</summary>
    public const int MaxKept = 5_000;

    private const string Prefix = "p_";

    private sealed record Kept(Guid TokenId, AgentPassagePart Passage, DateTimeOffset Until);

    private readonly ConcurrentDictionary<string, Kept> kept = new(StringComparer.Ordinal);

    /// <summary>Keeps a Passage found for a token, without its number, and gives the ref to cite it by.</summary>
    public string Keep(Guid tokenId, AgentPassagePart passage)
    {
        var now = time.GetUtcNow();
        if (kept.Count >= MaxKept)
        {
            foreach (var (key, _) in kept.Where(k => k.Value.Until <= now).ToList())
            {
                kept.TryRemove(key, out _);
            }

            foreach (var (key, _) in kept.OrderBy(k => k.Value.Until).Take(kept.Count - MaxKept + 1).ToList())
            {
                kept.TryRemove(key, out _);
            }
        }

        string id = Prefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(12)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        kept[id] = new(tokenId, passage, now + Lifetime);
        return id;
    }

    /// <summary>
    /// The Section with every Passage cited by ref filled in from what the Source gave, keeping the number the agent gave
    /// it and its visibility, if it gave one. A ref that is unknown, has run out, or belongs to another token is a
    /// problem, as is a Passage that gives a ref and its own text, title or Source too.
    /// </summary>
    public AgentSectionPart Fill(AgentSectionPart section, Guid tokenId, List<ProblemAt> problems)
    {
        if (section.Passages is not { Count: > 0 } passages || passages.All(p => p.Ref is null))
        {
            return section;
        }

        var now = time.GetUtcNow();
        var filled = new List<AgentPassagePart>();
        for (int i = 0; i < passages.Count; i++)
        {
            var p = passages[i];
            if (p.Ref is not { } reference)
            {
                filled.Add(p);
                continue;
            }

            if (p.Source is not null || p.Title is not null || p.Text is not null || p.ItemKey is not null || p.Locator is not null
                || p.Heading is not null || p.Byline is not null || p.Handle is not null || p.RetrievedAt is not null || p.Paraphrased)
            {
                problems.Add(new($"$.passages[{i}]", "A Passage cited by ref gives only its ref, its number and, if it likes, its visibility."));
                continue;
            }

            if (!kept.TryGetValue(reference, out var found) || found.TokenId != tokenId || found.Until <= now)
            {
                problems.Add(new($"$.passages[{i}].ref", "This ref is unknown or has run out. Search again with search_sources, or cite the Passage itself."));
                continue;
            }

            filled.Add(found.Passage with { Number = p.Number, Visibility = p.Visibility ?? found.Passage.Visibility, Ref = null });
        }

        return section with { Passages = filled };
    }
}

/// <summary>
/// The search tools agents call through <c>/mcp</c> (ADR 0019), listed only while <c>Mcp:Sources</c> is on: the Sources
/// the app holds, searched and browsed as the token's Person may in the app, with Passages the agent cites itself or by
/// ref. They read only, call no model and spend nothing.
/// </summary>
[McpServerToolType]
public static class AgentSourceTools
{
    /// <summary>The fewest, most and usual characters of Passages one search gives, shared between its Sources.</summary>
    public const int MinCharacters = 2_000;
    public const int MaxCharacters = 24_000;
    public const int DefaultCharacters = 12_000;

    /// <summary>The longest search words.</summary>
    public const int MaxQuery = 500;

    /// <summary>How long a search waits for each Source, at least: longer than writing waits, since nobody watches text appear.</summary>
    public static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    /// <summary>The tools behind <c>Mcp:Sources</c>.</summary>
    public static readonly IReadOnlySet<string> Names = new HashSet<string>(StringComparer.Ordinal)
    {
        "list_sources", "browse_source", "search_sources",
    };

    /// <summary>429: a Source has had as many agent searches this minute as the app makes of it.</summary>
    public const string SourceLimit = "sourceLimit";

    /// <summary>404: a Source that isn't here, isn't one the app holds, or isn't one this token may reach.</summary>
    public const string SourceUnknown = "sourceUnknown";

    [McpServerTool(Name = "list_sources", ReadOnly = true, Idempotent = true)]
    [Description(
        "The Sources this app holds that this token may search: a Zotero library, Plex, folders on the server's disk and " +
        "trusted MCP servers, as set up here. Public Sources such as Wikipedia aren't listed: reach them yourself. " +
        "Personal Sources only with a token that includes personal text.")]
    public static CallToolResult ListSources(IHttpContextAccessor accessor, SourceRegistry sources, SourceAccess access, AgentSourceLimits limits)
    {
        var (_, me) = AgentTools.Caller(accessor);
        var grant = access.For(me.Person);
        return AgentTools.Answer(
            AgentReachRules.Reachable(sources, me, grant).Select(s => s.Manifest).Select(m => new AgentSourceView(
                m.Id, m.Name, m.ModelDescription, AgentReachRules.IsPersonal(m), m.Roles.Contains(SourceRole.Explorable), m.Presentations,
                m.Includes, limits.Of(m.Id))).ToList(),
            JourneyEndpoints.Json);
    }

    [McpServerTool(Name = "browse_source", ReadOnly = true, Idempotent = true)]
    [Description(
        "The items of an explorable Source, as the app's start page browses them: its top items without a parent, and the " +
        "items under one with it. Code: the folders on the server's disk, their projects, folders and files; Plex: its " +
        "libraries, shows and seasons. An item's key scopes search_sources with within.")]
    public static async Task<CallToolResult> BrowseSource(
        IHttpContextAccessor accessor, SourceRegistry sources, SourceAccess access,
        [Description("The Source's id, as list_sources gives it, such as plex or git.")] string source,
        [Description("An item's key, to list the items under it. The Source's top items when left out.")] string? parent = null,
        CancellationToken ct = default)
    {
        var (_, me) = AgentTools.Caller(accessor);
        var grant = access.For(me.Person);
        string? key = string.IsNullOrEmpty(parent) ? null : parent;
        if (sources.Find(source) is not IExplorableSource explorable || !AgentReachRules.Reaches(me, grant, explorable.Manifest)
            || (key is not null && !AgentReachRules.ReachesItem(me, grant, explorable.Manifest, key)))
        {
            return Unknown(source);
        }

        var items = await explorable.ChildrenAsync(key, ct);
        return AgentTools.Answer(
            items.Where(i => AgentReachRules.ReachesItem(me, grant, explorable.Manifest, i.Key)).ToList(), JourneyEndpoints.Json);
    }

    [McpServerTool(Name = "search_sources", ReadOnly = true, Idempotent = true)]
    [Description(
        "Searches the Sources this app holds and gives Passages, best first for each Source, in the shape a journey file " +
        "gives them, each with its link and a ref. Cite one in add_section or revise_section as { ref, number }, within the " +
        "hour, or as any Passage, by its own fields. Without sources, it searches the journey's Sources, if journeyId is " +
        "given, or the Person's defaults, among those this token may search. Calls no model and spends nothing.")]
    public static async Task<CallToolResult> SearchSources(
        IHttpContextAccessor accessor, SourceRegistry registry, SourceAccess access, AgentSourceLimits limits, AgentPassageRefs refs,
        JourneyWriter writer,
        [Description("What to look for, in a few words or a question. At most 500 characters.")] string query,
        [Description("The ids of the Sources to search, as list_sources gives them.")] IReadOnlyList<string>? sources = null,
        [Description("A journey, to search its Sources, and to scope the search to one of its Concepts with conceptId.")] Guid? journeyId = null,
        [Description(
            "A Concept of that journey, such as c12: the search is about it, as writing it would be, keeping to the item it " +
            "or its nearest ancestor is tied to, and to the journey's goal.")] string? conceptId = null,
        [Description("An item's key from browse_source, to search only within it. Needs sources to name its one Source.")] string? within = null,
        [Description("How many characters of Passages to give, from 2,000 to 24,000, shared between the Sources. 12,000 when left out.")] int? maxCharacters = null,
        CancellationToken ct = default)
    {
        var (http, me) = AgentTools.Caller(accessor);
        var grant = access.For(me.Person);
        var problems = ProblemsOf(query, maxCharacters);
        string words = (query ?? "").Trim();
        if (conceptId is not null && journeyId is null)
        {
            problems.Add(new("$.conceptId", "A conceptId needs the journeyId of its journey."));
        }

        if (within is not null && sources is not { Count: 1 })
        {
            problems.Add(new("$.within", "within needs sources to name the one Source the item is in."));
        }

        if (problems.Count > 0)
        {
            return AgentTools.Refused(StatusCodes.Status400BadRequest, "searchInvalid", problems[0].Message, problems);
        }

        var reachable = AgentReachRules.Reachable(registry, me, grant);
        KnowledgeJourney? journey = null;
        Concept? concept = null;
        if (journeyId is { } id)
        {
            if (await AgentTools.CheckAsync(http, me, id, JourneyAccess.Read, ct) is { } refused)
            {
                return refused;
            }

            journey = await writer.FindAsync(id, me.Person.Id);
            concept = conceptId is null ? null : journey?.Concepts.FirstOrDefault(c => c.Id == JourneyEndpoints.IdOf(conceptId));
            if (journey is null || (conceptId is not null && concept is null))
            {
                return AgentTools.NotFound();
            }
        }

        IReadOnlyList<ISource> asked;
        if (sources is not null)
        {
            var unknown = sources.Where(s => reachable.All(r => r.Manifest.Id != s)).ToList();
            if (unknown.Count > 0)
            {
                return Unknown(unknown[0]);
            }

            asked = [.. reachable.Where(r => sources.Contains(r.Manifest.Id))];
        }
        else if (journey is not null)
        {
            asked = [.. reachable.Where(r => journey.Sources.Contains(r.Manifest.Id))];
        }
        else
        {
            var defaults = await DefaultSources.OfAsync(AgentTools.Db(http), me.Person.Id, ct) ?? [];
            var chosen = reachable.Where(r => defaults.Contains(r.Manifest.Id)).ToList();
            asked = chosen.Count > 0 ? chosen : reachable;
        }

        if (within is not null && (asked is not [IExplorableSource only] || !AgentReachRules.ReachesItem(me, grant, only.Manifest, within)))
        {
            return AgentTools.Refused(StatusCodes.Status404NotFound, "itemUnknown",
                "There is no such item that this token may search within. Take a key from browse_source.");
        }

        if (asked.Count == 0)
        {
            return AgentTools.Answer(new SourceSearchView([]), JourneyEndpoints.Json);
        }

        if (limits.TryTake([.. asked.Select(s => s.Manifest.Id)]) is var (limited, retryAfter))
        {
            string name = asked.First(s => s.Manifest.Id == limited).Manifest.Name;
            return AgentTools.Refused(StatusCodes.Status429TooManyRequests, SourceLimit,
                $"{name} ({limited}) has had as many agent searches this minute as the app makes of it. Try again in {retryAfter} seconds, or search the other Sources without it.",
                retryAfter: retryAfter);
        }

        int share = (maxCharacters ?? DefaultCharacters) / asked.Count;
        var anchor = concept?.Anchor;
        var scope = concept is null ? null : KnowledgeJourney.ScopeOf(concept);
        string? start = concept is null ? null : Root(concept) is { } root && root != concept ? root.Name : null;
        var results = await Task.WhenAll(asked.Select(async source =>
        {
            var m = source.Manifest;
            bool Reaches(string? key) => AgentReachRules.ReachesItem(me, grant, m, key);
            var sourceQuery = new SourceQuery(
                concept?.Name ?? words, start, concept is null ? null : words, share,
                AnchorKey: anchor?.SourceId == m.Id && Reaches(anchor.ItemKey) ? anchor.ItemKey : null,
                ScopeKey: within ?? (scope?.SourceId == m.Id && Reaches(scope.ItemKey) ? scope.ItemKey : null),
                Goal: journey?.Goal)
            {
                Reaches = key => Reaches(key),
            };
            using var waiting = CancellationTokenSource.CreateLinkedTokenSource(ct);
            waiting.CancelAfter(m.Wait > Wait ? m.Wait : Wait);
            SourceFinding finding;
            try
            {
                finding = await source.FindAsync(sourceQuery, waiting.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                finding = SourceFinding.Failed(SourceUse.TooSlow);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                finding = SourceFinding.Failed(SourceUse.Unreachable);
            }

            var found = new List<FoundPassage>();
            int used = 0;
            foreach (var p in finding.Passages.Where(p => Reaches(p.ItemKey)))
            {
                if (used + p.Text.Length > share)
                {
                    break;
                }

                used += p.Text.Length;
                found.Add(Found(refs, me.TokenId, p));
            }

            return new SourceSearchResult(m.Id, m.Name, finding.Failure, found);
        }));
        ct.ThrowIfCancellationRequested();
        return AgentTools.Answer(new SourceSearchView(results), JourneyEndpoints.Json);
    }

    /// <summary>What is wrong with a search's words, or with how much it asks for.</summary>
    internal static List<ProblemAt> ProblemsOf(string? query, int? maxCharacters)
    {
        var problems = new List<ProblemAt>();
        string words = (query ?? "").Trim();
        if (words.Length is 0 or > MaxQuery || words.Any(char.IsControl))
        {
            problems.Add(new("$.query", $"The query is one line of 1 to {MaxQuery} characters."));
        }

        if (maxCharacters is { } max && max is < MinCharacters or > MaxCharacters)
        {
            problems.Add(new("$.maxCharacters", $"maxCharacters is from {MinCharacters:N0} to {MaxCharacters:N0}."));
        }

        return problems;
    }

    private static Concept Root(Concept concept)
    {
        var c = concept;
        while (c.Parent is not null)
        {
            c = c.Parent;
        }

        return c;
    }

    /// <summary>A Passage as an agent gets it, kept for its ref.</summary>
    internal static FoundPassage Found(AgentPassageRefs refs, Guid tokenId, Passage p)
    {
        var visibility = SourceCatalog.IsPersonal(p.SourceId, p.ItemKey) ? Visibility.Personal : Visibility.Public;
        string reference = refs.Keep(tokenId, new AgentPassagePart(
            0, p.SourceId, p.Title, p.Text, visibility, p.Heading, p.Locator, p.ItemKey, p.Byline, p.Handle, p.Presentation,
            p.RetrievedAt));
        return new(reference, p.SourceId, p.Title, p.Heading, p.Text, p.Locator, p.ItemKey, p.Byline, p.Handle, p.Presentation,
            visibility, SourceCatalog.LinkOf(p), p.RetrievedAt);
    }

    private static CallToolResult Unknown(string source) =>
        AgentTools.Refused(StatusCodes.Status404NotFound, SourceUnknown,
            $"There is no Source \"{source}\" that this token may search. list_sources lists those it may.");
}
