namespace Lapillos;

/// <summary>What the New journey form starts with when a journey is started from a topic on the map.</summary>
/// <param name="Name">
/// The topic's name, for the Start's, or the name of the item it is tied to where that is found by search, such as "Dune (1984
/// film)", since a topic is often called "Dune" and the Start has no route to say which.
/// </param>
/// <param name="Sources">The Sources of the topic's journey that the Person may use, in that journey's order.</param>
/// <param name="Item">
/// The item of a Source that the new Start is tied to while its Source is among those chosen, as
/// <see cref="TopicJourneys.CarriedItemAsync"/> finds it. Empty when there is none.
/// </param>
public record TopicJourneyForm(string Name, IReadOnlyList<string> Sources, TopicJourneyItem? Item);

/// <summary>An item a journey started from a topic is tied to.</summary>
public record TopicJourneyItem(string SourceId, string ItemKey, string Name);

/// <summary>Starts a journey from a topic on the map.</summary>
/// <param name="Name">The Start's name. The topic's name when left out.</param>
/// <param name="Sources">
/// The Sources' ids, as for <c>POST /api/journeys</c>. The topic's journey's Sources that the Person may use when left out.
/// </param>
/// <param name="Goal">The new journey's goal, as for <c>POST /api/journeys</c>. Empty for an organic journey.</param>
/// <param name="KnowsWhereItCameFrom">
/// Whether the Start is written knowing the topic it came from: its summary, and the goal of its journey when the Person
/// owns it. Off, it is written as it would be from the home screen.
/// </param>
public record TopicJourneyRequest(string? Name, IReadOnlyList<string>? Sources, string? Goal, bool KnowsWhereItCameFrom = false);

/// <summary>A journey started from a topic, which is being written in the background.</summary>
/// <param name="Link">The link the topic's journey now shows, which names the new journey and its Start.</param>
public record TopicJourneyView(JourneyLinkView Link);

/// <summary>
/// A reader starts a journey of their own from a topic on the map, as from words in a Chat (ADR 0014): reading the topic's
/// journey is enough, a lock on it doesn't stop them, and the new journey is private. Unlike from a Chat, each start makes
/// a new journey, since each may have its own goal.
/// </summary>
public static class TopicJourneys
{
    public static void MapTopicJourneys(this IEndpointRouteBuilder app)
    {
        var topic = app.MapGroup("/api/journeys/{id:guid}/concepts/{conceptId}/journey");

        // What the form starts with. Reading the journey is enough.
        topic.MapGet("", async (
            Guid id, string conceptId, LapillosDb db, CurrentPerson me, SourceAccess access, SourceRegistry registry,
            ILoggerFactory logs, CancellationToken ct) =>
        {
            if (await FindAsync(db, id, me.Id, conceptId) is not var (journey, concept))
            {
                return TopicGone();
            }

            var grant = access.For(me);
            var sources = UsableSources(journey, registry, grant);
            var item = await CarriedItemAsync(concept, sources, grant, registry, logs.CreateLogger(typeof(TopicJourneys)), ct);
            return Results.Json(new TopicJourneyForm(
                NameOf(concept.Name, item, registry), sources,
                item is var (anchor, found) ? new TopicJourneyItem(anchor.SourceId, anchor.ItemKey, found?.Name ?? concept.Name) : null),
                JourneyEndpoints.Json);
        })
            .RequireJourney(JourneyAccess.Read);

        // Starts the journey and writes its Start in the background. It changes nothing in the topic's journey, so reading
        // it is enough, as for chatting; it counts once, for writing the Start.
        topic.MapPost("", async (
            Guid id, string conceptId, TopicJourneyRequest request, LapillosDb db, JourneyWriter writer, CurrentPerson me,
            SourceAccess access, SourceRegistry registry, ILoggerFactory logs, CancellationToken ct) =>
        {
            if (!KnowledgeJourney.GoalFrom(request.Goal, out string? goal))
            {
                return JourneyEndpoints.GoalInvalid();
            }

            if (await FindAsync(db, id, me.Id, conceptId) is not var (journey, concept))
            {
                return TopicGone();
            }

            var log = logs.CreateLogger(typeof(TopicJourneys));
            var grant = access.For(me);
            // A reader's journey can't use personal Sources, unless one is open to everyone.
            List<string> chosen = request.Sources is null
                ? [.. UsableSources(journey, registry, grant)]
                : [.. registry.Usable(request.Sources).Where(grant.MayUse)];
            var item = await CarriedItemAsync(concept, chosen, grant, registry, log, ct);
            if (MapLimits.Line(string.IsNullOrWhiteSpace(request.Name) ? NameOf(concept.Name, item, registry) : request.Name, MapLimits.StartName)
                is not { Length: > 0 } name)
            {
                return JourneyEndpoints.StartNameInvalid();
            }

            var anchor = item?.Anchor;
            if (anchor is not null)
            {
                // Its Source comes first, as for a journey started at an item.
                chosen = [anchor.SourceId, .. chosen.Where(s => s != anchor.SourceId)];
            }

            var from = request.KnowsWhereItCameFrom
                ? new CameFrom(concept.Name, concept.Summary, journey.OwnerId == me.Id ? journey.Goal : null)
                : null;
            string? reader = me.ReaderName;
            var started = await writer.StartAsync(
                name, me.Id, chosen, reader, anchor, goal, new(StartWay.Topic, KnowsWhereItCameFrom: request.KnowsWhereItCameFrom));
            var link = await JourneyLinks.SaveAsync(db, writer, new JourneyLink
            {
                FromJourneyId = id,
                FromConceptId = concept.Id,
                ToJourneyId = started.Id,
                PersonId = me.Id,
                At = DateTime.UtcNow,
            }, log, CancellationToken.None);

            await WriteStartAsync(writer, started, me.Id, reader, grant, from);
            return Results.Json(new TopicJourneyView(new JourneyLinkView(
                JourneyLinkWay.Started, View.Id(link.FromConceptId), started.Id, View.Id(started.Root), started.Root.Name, link.At,
                started.Root.Name)), JourneyEndpoints.Json);
        })
            .RequireJourney(JourneyAccess.Read).LimitWriting();
    }

    /// <summary>
    /// Writes a new journey's Start as exploring it would write it, saved whether or not anyone is reading (ADR 0007).
    /// </summary>
    /// <param name="from">The topic the Start keeps in mind, when the reader chose that it knows where it came from.</param>
    internal static async Task WriteStartAsync(
        JourneyWriter writer, KnowledgeJourney started, Guid personId, string? reader, SourceGrant grant, CameFrom? from = null)
    {
        var writing = await writer.AskAsync(
            started.Id, personId, started.Root.Id, RequestKind.Explore, reader: reader, grant: grant, from: from);
        if (writing.Events is { } events)
        {
            _ = Task.Run(async () =>
            {
                await foreach (var _ in events.ReadAllAsync(CancellationToken.None))
                {
                    // Nobody is reading: the writer saves it all the same.
                }
            }, CancellationToken.None);
        }
    }

    /// <summary>A journey's Sources that this server has and the Person may use, in the journey's order.</summary>
    internal static List<string> UsableSources(KnowledgeJourney journey, SourceRegistry? registry, SourceGrant grant) =>
        [.. journey.Sources.Where(id => (registry?.Has(id) ?? true) && grant.MayUse(id))];

    /// <summary>
    /// The item a journey started from the Concept is tied to: the one the Concept, or its nearest tied ancestor, is tied
    /// to, when its Source is among those chosen, the Person may use the item, and the Source still has it. Null otherwise.
    /// <para>
    /// An item found by search, such as a film, is one thing and not a place to look within, as a repository is. So only the
    /// Concept's own tie is carried, and only to a Start about the same thing: a journey on a film's composer is not
    /// written from the film.
    /// </para>
    /// </summary>
    /// <param name="about">What the new Start is about, when that may be something else than the Concept, as words from a Chat are.</param>
    /// <returns>Without the item, only its tie, when the Source can't be read now: it is most likely still there.</returns>
    internal static async Task<(ConceptAnchor Anchor, SourceItem? Item)?> CarriedItemAsync(
        Concept concept, IReadOnlyCollection<string> chosen, SourceGrant grant, SourceRegistry? registry, ILogger log,
        CancellationToken ct, string? about = null)
    {
        if (KnowledgeJourney.ScopeOf(concept) is not { } scope || !chosen.Contains(scope.SourceId)
            || registry?.Find(scope.SourceId) is not IExplorableSource explorable || !grant.MayUseItem(scope.SourceId, scope.ItemKey))
        {
            return null;
        }

        bool searched = explorable is ISearchableSource;
        if (searched && concept.Anchor is null)
        {
            return null;
        }

        try
        {
            return await explorable.ItemAsync(scope.ItemKey, ct) is { } item
                && (!searched || about is null || Names(about, item.Name) || Names(about, concept.Name))
                ? (scope, item) : null;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            log.LogWarning(e, "The item a new journey is tied to couldn't be read");
            return !searched || about is null || Names(about, concept.Name) ? (scope, null) : null;
        }
    }

    /// <summary>
    /// Whether words name a title: the same, or the same but for the title's words in brackets, as "Dune" does "Dune (1984 film)".
    /// Words with others in brackets, such as "Dune (novel)", don't.
    /// </summary>
    private static bool Names(string words, string title)
    {
        int bracket = title.EndsWith(')') ? title.LastIndexOf(" (", StringComparison.Ordinal) : -1;
        return Concept.KeyOf(words) == Concept.KeyOf(title) || (bracket > 0 && Concept.KeyOf(words) == Concept.KeyOf(title[..bracket]));
    }

    /// <summary>What a Start is called unless the reader says: see <see cref="TopicJourneyForm"/>.</summary>
    internal static string NameOf(string name, (ConceptAnchor Anchor, SourceItem? Item)? carried, SourceRegistry? registry) =>
        carried is { Item: { } item, Anchor.SourceId: var id } && registry?.Find(id) is ISearchableSource
            ? MapLimits.Line(item.Name, MapLimits.StartName) ?? name : name;

    /// <summary>The journey, with the topic, when the Person may read it and the topic is on its map.</summary>
    private static async Task<(KnowledgeJourney Journey, Concept Concept)?> FindAsync(LapillosDb db, Guid id, Guid personId, string conceptId)
    {
        int number = JourneyEndpoints.IdOf(conceptId);
        return await db.FindJourneyAsync(id, personId, need: JourneyAccess.Read) is { } journey
            && journey.Concepts.Find(c => c.Id == number) is { } concept
            ? (journey, concept)
            : null;
    }

    private static IResult TopicGone() => SignIn.Problem(StatusCodes.Status404NotFound, JourneyAccessCodes.TopicGone,
        "This topic is no longer on the map.");
}
