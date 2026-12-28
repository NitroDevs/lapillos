using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>
/// One page about a journey: how it was set up and began, facts about what it has become, what the pictures of its shape
/// and of the reader's reading are drawn from, and, for its owner, what it cost. Worked out from what is kept, with no call
/// to the AI. Visits, Highlights, Questions and Chats are the asking Person's own.
/// </summary>
/// <param name="TimeZone">The time zone days are counted in, as asked for, or UTC.</param>
/// <param name="ReadDays">The days the Person opened a topic on, oldest first, with how many Visits each had.</param>
/// <param name="Costs">What it has cost, for its owner. Empty for anyone else.</param>
public partial record JourneyOverview(
    string TimeZone, JourneyOverview.SetupPart Setup, JourneyOverview.FactsPart Facts, JourneyOverview.ShapePart Shape,
    IReadOnlyList<JourneyOverview.DayPart> ReadDays, JourneyOverview.WrittenFromPart WrittenFrom, JourneyOverview.CostsPart? Costs)
{
    /// <param name="Sources">The journey's Sources, in their order.</param>
    /// <param name="Models">Each model the app wrote Sections with, by the topics and then the Sections it wrote, most first.</param>
    /// <param name="Listed">Whether it is on the Public list, where anyone who visits sees it.</param>
    public record SetupPart(
        string? Goal, IReadOnlyList<string> Sources, DateTime StartedAt, IReadOnlyList<ModelPart> Models, WritersPart Writers,
        BeganPart Began, bool Listed);

    /// <param name="Topics">The topics it wrote at least one Section of now.</param>
    public record ModelPart(string? Provider, string Model, int Topics, int Sections);

    /// <param name="App">Whether the app's model wrote any of its text now.</param>
    /// <param name="People">The People whose topics are on the map, by their name now, most topics first.</param>
    /// <param name="Agents">The agents that wrote Sections, by their token's name, most topics first.</param>
    public record WritersPart(bool App, IReadOnlyList<PersonPart> People, IReadOnlyList<AgentPart> Agents);

    public record PersonPart(Guid Id, string Name, int Topics);

    public record AgentPart(string Name, int Topics, int Sections);

    /// <summary>How the journey began.</summary>
    /// <param name="From">For <c>home</c>: <c>name</c>, <c>picture</c> or <c>item</c>.</param>
    /// <param name="Item">For a home start from an item, the item its Start is tied to, with the Start's name.</param>
    /// <param name="Link">
    /// For <c>chat</c> and <c>topic</c>, the link back to where it was started, as <c>journeys</c> gives it. Empty when that
    /// journey or topic has gone, or the Person may not read it.
    /// </param>
    /// <param name="Agent">For <c>agent</c>, and an import an agent made, the token's name.</param>
    /// <param name="ImportedAt">For <c>import</c>.</param>
    /// <param name="ExportedAt">For <c>import</c>, when the file says it was exported.</param>
    /// <param name="KnowsWhereItCameFrom">For <c>topic</c>.</param>
    public record BeganPart(
        [property: JsonConverter(typeof(CamelCaseEnum<StartWay>))] StartWay Way,
        [property: JsonConverter(typeof(CamelCaseEnum<HomeStart>))] HomeStart? From, ItemPart? Item, JourneyLinkView? Link,
        string? Agent, DateTime? ImportedAt, DateTime? ExportedAt, bool? KnowsWhereItCameFrom);

    public record ItemPart(string SourceId, string Key, string Name);

    /// <param name="LastReadAt">When the Person last opened a topic in it. Empty when they never have.</param>
    /// <param name="DaysReadOn">The days they opened a topic on, in <see cref="TimeZone"/>.</param>
    /// <param name="Explored">Topics with text.</param>
    /// <param name="OnMap">Every topic on the map, explored or not.</param>
    /// <param name="Deepest">The explored topic furthest from the Start, and how far. Empty with only the Start explored.</param>
    /// <param name="MostRelated">The topic with the most Related topics under it. Empty when none has any.</param>
    /// <param name="JourneysStarted">Journeys started from its topics that the Person may read.</param>
    /// <param name="Words">The words of its text now, citations left out.</param>
    /// <param name="Passages">The passages its text now cites.</param>
    /// <param name="Highlights">The Person's own Highlights.</param>
    /// <param name="Questions">The questions the Person asked.</param>
    /// <param name="Chats">The Person's own Chats, one at a topic and one about the whole journey.</param>
    /// <param name="MostRead">The topic the Person opened most often, and how often. Empty when they never have.</param>
    /// <param name="ReadLongestAgo">
    /// Of the topics the Person opened, the one they last opened longest ago, and when. Empty when they never have.
    /// </param>
    public record FactsPart(
        DateTime? LastReadAt, int DaysReadOn, int Explored, int OnMap, DepthPart? Deepest, CountPart? MostRelated,
        int CrossLinks, int Bridges, int JourneysStarted, int Words, int Passages, int Highlights, int Questions, int Chats,
        CountPart? MostRead, ReadAtPart? ReadLongestAgo);

    public record TopicPart(string Id, string Name);

    public record DepthPart(TopicPart Topic, int Depth);

    public record CountPart(TopicPart Topic, int Count);

    public record ReadAtPart(TopicPart Topic, DateTime At);

    /// <summary>The map as a tree, for a picture drawn the same size for every journey.</summary>
    /// <param name="Concepts">In the order they came to the map.</param>
    /// <param name="CrossLinks">The only lines across the tree, besides Bridges.</param>
    /// <param name="Bridges">From the explored topic each Bridge starts at to the Loose topic it ends on.</param>
    public record ShapePart(IReadOnlyList<ConceptPart> Concepts, IReadOnlyList<PairPart> CrossLinks, IReadOnlyList<PairPart> Bridges);

    /// <param name="Parent">Empty for the Start.</param>
    /// <param name="Depth">0 for the Start, 1 for the topics under it, and so on.</param>
    /// <param name="Explored">Its place in the order topics were explored, from 1 for the Start. Empty while it is unexplored.</param>
    /// <param name="Read">Whether the Person has opened it.</param>
    /// <param name="Visits">How often the Person has opened it.</param>
    /// <param name="Highlights">The Person's Highlights in its text.</param>
    /// <param name="Questions">The questions the Person asked at it.</param>
    public record ConceptPart(
        string Id, string Name, string? Parent, int Depth, [property: JsonConverter(typeof(CamelCaseEnum<ConceptOrigin>))] ConceptOrigin Origin,
        int? Explored, DateTime? ExploredAt, bool Read, int Visits, int Highlights, int Questions);

    public record PairPart(string From, string To);

    /// <param name="Day">As yyyy-MM-dd, in <see cref="TimeZone"/>.</param>
    public record DayPart(string Day, int Visits);

    /// <param name="Sources">Each Source by the passages its text now cites from it, most first.</param>
    /// <param name="ModelAlone">The Sections that cite nothing, written from the model alone.</param>
    /// <param name="Sections">Every Section of its text now.</param>
    public record WrittenFromPart(IReadOnlyList<SourceCountPart> Sources, int ModelAlone, int Sections);

    public record SourceCountPart(string SourceId, int Passages);

    /// <param name="Kinds">Each kind of request's share, the dearest first, as on the Costs page.</param>
    /// <param name="Days">What each day cost, in <see cref="TimeZone"/>, oldest first, for the days anything was asked.</param>
    public record CostsPart(CostView Total, IReadOnlyList<KindCostView> Kinds, IReadOnlyList<CostDayPart> Days);

    /// <param name="Day">As yyyy-MM-dd, in <see cref="TimeZone"/>.</param>
    public record CostDayPart(string Day, CostView Cost);

    /// <summary>
    /// The overview of a journey the Person may read, or nothing when there is no such journey for them. Costs come only
    /// for its owner.
    /// </summary>
    public static async Task<JourneyOverview?> FindAsync(
        LapillosDb db, Guid journeyId, Guid personId, TimeZoneInfo zone, CancellationToken ct = default)
    {
        var journeys = db.Journeys.AsNoTracking().ReadableBy(personId).Where(j => j.Id == journeyId);
        var onList = PublicLinks.Listed(db);
        var journey = await journeys
            .Select(j => new { j.OwnerId, j.Goal, j.Sources, j.StartedAt, j.Began, Listed = onList.Any(l => l.Id == j.Id) })
            .SingleOrDefaultAsync(ct);
        if (journey is null)
        {
            return null;
        }

        var concepts = await journeys.SelectMany(j => j.Concepts).OrderBy(c => c.Id).Select(c => new
        {
            c.Id,
            ParentId = EF.Property<int?>(c, "ParentId"),
            c.Name,
            c.Origin,
            c.ExploredAt,
            c.ReaderId,
            c.Reader,
            c.BridgeId,
            c.AnchorSourceId,
            c.AnchorKey,
        }).ToListAsync(ct);
        var sections = await journeys.SelectMany(j => j.Concepts).SelectMany(c => c.Sections).Select(s => new
        {
            ConceptId = EF.Property<int>(s, "ConceptId"),
            s.Model,
            s.Provider,
            s.AgentName,
            s.Text,
            Cites = s.Passages.Select(p => p.SourceId).ToList(),
        }).ToListAsync(ct);
        var crossLinks = await journeys.SelectMany(j => j.CrossLinks).OrderBy(l => l.Id)
            .Select(l => new { From = l.From.Id, To = l.To.Id }).ToListAsync(ct);
        var bridges = await journeys.SelectMany(j => j.Bridges).OrderBy(b => b.CreatedAt)
            .Select(b => new { b.Id, From = b.From.Id, To = (int?)b.To!.Id }).ToListAsync(ct);
        var visits = await journeys.SelectMany(j => j.Visits).Where(v => v.PersonId == personId)
            .Select(v => new { ConceptId = v.Concept.Id, v.At }).ToListAsync(ct);
        var highlights = await HighlightsAsync(journeys, personId, ct);
        var questions = (await db.ModelCalls.AsNoTracking()
            .Where(c => c.JourneyId == journeyId && c.PersonId == personId && c.Kind == RequestKind.Question && c.ConceptId != null)
            .Select(c => new { ConceptId = c.ConceptId!.Value, c.At }).ToListAsync(ct))
            // The calls for one question are recorded together, at one time.
            .Distinct().GroupBy(q => q.ConceptId).ToDictionary(g => g.Key, g => g.Count());
        int chats = await db.Chats.AsNoTracking().CountAsync(c => c.JourneyId == journeyId && c.PersonId == personId, ct);
        var links = await JourneyLinks.ViewAsync(db, journeyId, personId, ct);

        // The tree, from the Start down.
        var byId = concepts.ToDictionary(c => c.Id);
        var depth = new Dictionary<int, int>();
        int DepthOf(int id)
        {
            if (depth.TryGetValue(id, out int known))
            {
                return known;
            }

            // The map is a tree, so a parent is never its own descendant; the walk is bounded all the same.
            int steps = 0;
            for (var at = byId[id]; at.ParentId is { } parent && byId.ContainsKey(parent) && steps <= byId.Count; at = byId[parent])
            {
                steps++;
            }

            return depth[id] = steps;
        }

        var exploredOrder = concepts.Where(c => c.ExploredAt is not null).OrderBy(c => c.ExploredAt).ThenBy(c => c.Id)
            .Select((c, i) => (c.Id, Place: i + 1)).ToDictionary(c => c.Id, c => c.Place);
        var visitsOf = visits.GroupBy(v => v.ConceptId).ToDictionary(g => g.Key, g => (Count: g.Count(), Last: g.Max(v => v.At)));
        var children = concepts.Where(c => c.ParentId is not null).GroupBy(c => c.ParentId!.Value).ToDictionary(g => g.Key, g => g.Count());
        TopicPart Topic(int id) => new(View.Id(id), byId[id].Name);

        var shape = new ShapePart(
            [.. concepts.Select(c => new ConceptPart(
                View.Id(c.Id), c.Name, c.ParentId is { } p ? View.Id(p) : null, DepthOf(c.Id), c.Origin,
                exploredOrder.TryGetValue(c.Id, out int place) ? place : null, c.ExploredAt,
                visitsOf.ContainsKey(c.Id), visitsOf.GetValueOrDefault(c.Id).Count, highlights.GetValueOrDefault(c.Id),
                questions.GetValueOrDefault(c.Id)))],
            [.. crossLinks.Select(l => new PairPart(View.Id(l.From), View.Id(l.To)))],
            // A Bridge's pair is its start and its end: the Loose topic, or for a Bridge between two Concepts, its To.
            [.. bridges.Select(b => (b.From, End: b.To ?? concepts.Find(c => c.BridgeId == b.Id && c.Origin == ConceptOrigin.Loose)?.Id))
                .Where(b => b.End is not null).Select(b => new PairPart(View.Id(b.From), View.Id(b.End!.Value)))]);

        var deepest = concepts.Where(c => c.ExploredAt is not null && c.ParentId is not null)
            .OrderByDescending(c => DepthOf(c.Id)).ThenBy(c => c.ExploredAt).FirstOrDefault();
        var mostRelated = children.OrderByDescending(c => c.Value).ThenBy(c => c.Key).FirstOrDefault();
        var mostRead = visitsOf.OrderByDescending(v => v.Value.Count).ThenByDescending(v => v.Value.Last).FirstOrDefault();
        var longestAgo = visitsOf.OrderBy(v => v.Value.Last).FirstOrDefault();
        var days = visits.GroupBy(v => DayOf(v.At, zone)).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new DayPart(g.Key, g.Count())).ToList();
        var facts = new FactsPart(
            visits.Count > 0 ? visits.Max(v => v.At) : null,
            days.Count,
            exploredOrder.Count,
            concepts.Count,
            deepest is null ? null : new(Topic(deepest.Id), DepthOf(deepest.Id)),
            children.Count == 0 ? null : new(Topic(mostRelated.Key), mostRelated.Value),
            crossLinks.Count,
            bridges.Count,
            links.Count(l => l.Way == JourneyLinkWay.Started),
            sections.Sum(s => WordCount(s.Text)),
            sections.Sum(s => s.Cites.Count),
            highlights.Values.Sum(),
            questions.Values.Sum(),
            chats,
            visitsOf.Count == 0 ? null : new(Topic(mostRead.Key), mostRead.Value.Count),
            visitsOf.Count == 0 ? null : new(Topic(longestAgo.Key), longestAgo.Value.Last));

        var setup = new SetupPart(
            journey.Goal,
            journey.Sources,
            journey.StartedAt,
            [.. sections.Where(s => s.AgentName is null).GroupBy(s => (s.Provider, s.Model))
                .Select(g => new ModelPart(g.Key.Provider, g.Key.Model, g.Select(s => s.ConceptId).Distinct().Count(), g.Count()))
                .OrderByDescending(m => m.Topics).ThenByDescending(m => m.Sections).ThenBy(m => m.Model, StringComparer.Ordinal)],
            await WritersAsync(db, sections.Select(s => (s.ConceptId, s.AgentName)),
                concepts.Where(c => Concept.IsReaders(c.Origin) && c.ReaderId is not null).Select(c => (c.ReaderId!.Value, c.Reader)), ct),
            BeganFrom(journey.Began, concepts.Find(c => c.ParentId is null) is { } root
                ? (root.Name, root.AnchorSourceId, root.AnchorKey) : default, links),
            journey.Listed);

        var writtenFrom = new WrittenFromPart(
            [.. sections.SelectMany(s => s.Cites).GroupBy(id => id)
                .Select(g => new SourceCountPart(g.Key, g.Count()))
                .OrderByDescending(s => s.Passages).ThenBy(s => s.SourceId, StringComparer.Ordinal)],
            sections.Count(s => s.Cites.Count == 0),
            sections.Count);

        var costs = journey.OwnerId == personId ? await Spending.ForOverviewAsync(db, journeyId, call => DayOf(call, zone), ct) : null;
        return new(zone.Id, setup, facts, shape, days, writtenFrom, costs);
    }

    /// <summary>A time zone by its IANA name, such as America/New_York, or UTC when none is named. Nothing for a name not known.</summary>
    public static TimeZoneInfo? ZoneOf(string? name) =>
        string.IsNullOrWhiteSpace(name) ? TimeZoneInfo.Utc
        : name.Length <= 100 && TimeZoneInfo.TryFindSystemTimeZoneById(name, out var zone) ? zone
        : null;

    /// <summary>The day a moment falls on in the time zone, as yyyy-MM-dd.</summary>
    public static string DayOf(DateTime at, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(at, DateTimeKind.Utc), zone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The words of a Section's text as read, its citations left out.</summary>
    public static int WordCount(string text) => WordPattern().Count(CitationFilter.Strip(text));

    /// <summary>A run of characters between spaces with a letter or digit in it, so that a lone mark left by a citation isn't one.</summary>
    [GeneratedRegex(@"\S*[\p{L}\p{N}]\S*")]
    private static partial Regex WordPattern();

    /// <summary>The Person's own Highlights, by the Concept whose text, now or earlier, they are in.</summary>
    private static async Task<Dictionary<int, int>> HighlightsAsync(
        IQueryable<KnowledgeJourney> journeys, Guid personId, CancellationToken ct)
    {
        var now = await journeys.SelectMany(j => j.Concepts).SelectMany(c => c.Sections)
            .SelectMany(s => s.Highlights.Where(h => h.PersonId == personId), (s, _) => EF.Property<int>(s, "ConceptId"))
            .ToListAsync(ct);
        var earlier = await journeys.SelectMany(j => j.Concepts).SelectMany(c => c.EarlierSections)
            .SelectMany(s => s.Highlights.Where(h => h.PersonId == personId), (s, _) => EF.Property<int>(s, "EarlierConceptId"))
            .ToListAsync(ct);
        return now.Concat(earlier).GroupBy(id => id).ToDictionary(g => g.Key, g => g.Count());
    }

    private static async Task<WritersPart> WritersAsync(
        LapillosDb db, IEnumerable<(int ConceptId, string? Agent)> sections, IEnumerable<(Guid Id, string? Name)> readersTopics,
        CancellationToken ct)
    {
        var written = sections.ToList();
        var people = readersTopics.GroupBy(r => r.Id).ToList();
        var names = await JourneyAccessRules.NamesAsync(db, people.Select(p => p.Key), ct);
        return new(
            written.Any(s => s.Agent is null),
            [.. people
                .Select(p => new PersonPart(
                    p.Key, names.GetValueOrDefault(p.Key) is { Length: > 0 } name ? name : p.Select(r => r.Name).LastOrDefault(n => n is not null) ?? "",
                    p.Count()))
                .OrderByDescending(p => p.Topics).ThenBy(p => p.Name, StringComparer.CurrentCulture)],
            [.. written.Where(s => s.Agent is not null).GroupBy(s => s.Agent!)
                .Select(g => new AgentPart(g.Key, g.Select(s => s.ConceptId).Distinct().Count(), g.Count()))
                .OrderByDescending(a => a.Topics).ThenBy(a => a.Name, StringComparer.CurrentCulture)]);
    }

    private static BeganPart BeganFrom(
        JourneyBeginning began, (string Name, string? SourceId, string? Key) root, IReadOnlyList<JourneyLinkView> links) => new(
        began.Way,
        began.From,
        began is { Way: StartWay.Home, From: HomeStart.Item } && root is { SourceId: { } source, Key: { } key } ? new(source, key, root.Name) : null,
        began.Way is StartWay.Chat or StartWay.Topic ? links.FirstOrDefault(l => l.Way == JourneyLinkWay.StartedFrom) : null,
        began.Agent,
        began.ImportedAt,
        began.ExportedAt,
        began.KnowsWhereItCameFrom);
}
