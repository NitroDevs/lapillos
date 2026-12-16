using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>What the New journey form starts with when a journey is started from a topic on the map.</summary>
/// <param name="Name">The topic's name, for the Start's.</param>
/// <param name="Sources">The Sources of the topic's journey that the Person may use, in that journey's order.</param>
/// <param name="Item">
/// The item of an explorable Source that the topic, or its nearest tied ancestor, is tied to, which the new Start is tied
/// to while its Source is among those chosen. Empty when there is none, or it can't be read now.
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
                concept.Name, sources, item is var (anchor, found) ? new TopicJourneyItem(anchor.SourceId, anchor.ItemKey, found.Name) : null),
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

            string name = string.IsNullOrWhiteSpace(request.Name) ? concept.Name : request.Name.Trim();
            if (name.Length > MapLimits.StartName || name.Contains('\n') || name.Contains('\r'))
            {
                return SignIn.Problem(StatusCodes.Status400BadRequest, JourneyAccessCodes.StartNameInvalid,
                    $"Give the Start's name as one line of at most {MapLimits.StartName} characters.");
            }

            var log = logs.CreateLogger(typeof(TopicJourneys));
            var grant = access.For(me);
            // A reader's journey can't use personal Sources, unless one is open to everyone.
            List<string> chosen = request.Sources is null
                ? [.. UsableSources(journey, registry, grant)]
                : [.. registry.Usable(request.Sources).Where(grant.MayUse)];
            ConceptAnchor? anchor = null;
            if (await CarriedItemAsync(concept, chosen, grant, registry, log, ct) is var (carried, _))
            {
                // Its Source comes first, as for a journey started at an item.
                anchor = carried;
                chosen = [carried.SourceId, .. chosen.Where(s => s != carried.SourceId)];
            }

            var from = request.KnowsWhereItCameFrom
                ? new CameFrom(concept.Name, concept.Summary, journey.OwnerId == me.Id ? journey.Goal : null)
                : null;
            string? reader = me.ReaderName;
            var started = await writer.StartAsync(
                name, me.Id, chosen, reader, anchor, goal, new(StartWay.Topic, KnowsWhereItCameFrom: request.KnowsWhereItCameFrom));
            var link = new JourneyLink
            {
                FromJourneyId = id,
                FromConceptId = concept.Id,
                ToJourneyId = started.Id,
                PersonId = me.Id,
                At = DateTime.UtcNow,
            };
            db.JourneyLinks.Add(link);
            try
            {
                await db.SaveChangesAsync(CancellationToken.None);
            }
            catch (DbUpdateException e)
            {
                // The topic went while the journey was being started: the new journey stays the Person's, unlinked.
                log.LogInformation(e, "A journey started from a topic couldn't be linked to it");
                db.ChangeTracker.Clear();
            }

            await WriteStartAsync(writer, started, me.Id, reader, grant, from);
            return Results.Json(new TopicJourneyView(new JourneyLinkView(
                JourneyLinkWay.Started, View.Id(concept.Id), started.Id, View.Id(started.Root), started.Root.Name, link.At,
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
    /// </summary>
    internal static async Task<(ConceptAnchor Anchor, SourceItem Item)?> CarriedItemAsync(
        Concept concept, IReadOnlyCollection<string> chosen, SourceGrant grant, SourceRegistry? registry, ILogger log,
        CancellationToken ct)
    {
        if (KnowledgeJourney.ScopeOf(concept) is not { } scope || !chosen.Contains(scope.SourceId)
            || registry?.Find(scope.SourceId) is not IExplorableSource explorable || !grant.MayUseItem(scope.SourceId, scope.ItemKey))
        {
            return null;
        }

        try
        {
            return await explorable.ItemAsync(scope.ItemKey, ct) is { } item ? (scope, item) : null;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            log.LogWarning(e, "The item a new journey would be tied to couldn't be read");
            return null;
        }
    }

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
