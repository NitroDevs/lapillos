using System.Text.Json.Serialization;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>What a journey dates, in the order of time.</summary>
public record TimelineView(IReadOnlyList<DatedEventView> Events, IReadOnlyList<EraView> Eras);

/// <param name="Date">As <see cref="EventDate"/> reads it.</param>
/// <param name="Quote">The words its writer gave for it. Null when it gave none.</param>
/// <param name="Citation">Where the Concept's text cites those words now. Null when it doesn't: the Event is its writer's claim.</param>
/// <param name="Agent">The agent that gave it, if one did and nobody has corrected it since.</param>
/// <param name="CorrectedBy">The Person who corrected it by hand, if one did. No agent changes it then.</param>
public record DatedEventView(
    int Id, string ConceptId, string Name, string Date, string? Quote, EventCitationView? Citation,
    [property: JsonConverter(typeof(CamelCaseEnum<Visibility>))] Visibility Visibility,
    AgentWriter? Agent, string? Model, DateTime WrittenAt, EventCorrector? CorrectedBy = null);

/// <summary>What a Person makes of an Event by hand, whole.</summary>
/// <param name="Quote">Words of a Passage its Concept cites, or those it had. None, when empty.</param>
/// <param name="WrittenAt">The Event's own, as the Person saw it, to be refused if it was corrected since. Not looked at, when left out.</param>
public record EventRequest(
    string? Name, string? Date, string? Quote, [property: JsonConverter(typeof(CamelCaseEnum<Visibility>))] Visibility? Visibility,
    DateTime? WrittenAt = null);

/// <summary>The Passage an Event's quote was found in: by its Section, and the number that Section's text cites it by.</summary>
/// <param name="SourceId">The id of the Source it comes from.</param>
public record EventCitationView(int SectionId, int Number, string Title, string SourceId);

/// <param name="ConceptId">The Concept it is about, if one is on the map shown.</param>
public record EraView(int Id, string Name, string Date, string? ConceptId, AgentWriter? Agent, string? Model, DateTime WrittenAt);

/// <summary>Reads a journey's <see cref="DatedEvent"/>s and <see cref="Era"/>s, each as whoever asks may see it (ADR 0037).</summary>
public static class Timelines
{
    /// <summary>An Event that may be shown, with where its quote was found, if anywhere.</summary>
    internal readonly record struct ShownEvent(DatedEvent Event, Section? Section = null, Passage? Passage = null);

    /// <summary>Whoever asks what a journey dates, by what they may read of it.</summary>
    /// <param name="Personal">Whether they may read personal text.</param>
    /// <param name="MayRead">Of the Passages kept back as personal, which they may read. All, when null.</param>
    /// <param name="MayReadUncited">Of the Events whose quote nothing cites, which they may read. All, when null.</param>
    internal readonly record struct Reader(bool Personal, Func<Passage, bool>? MayRead = null, Func<DatedEvent, bool>? MayReadUncited = null)
    {
        public static Reader OfAll { get; } = new(true);
        public static Reader OfPublic { get; } = new(false);

        /// <summary>
        /// An agent, for one Person. The words of a quote no longer cited could be from a Source that Person may not use, so
        /// they are only for the journey's owner and whomever the Event was given for.
        /// </summary>
        public static Reader Agent(bool personal, Func<Passage, bool> mayRead, Guid personId, KnowledgeJourney journey) =>
            new(personal, mayRead, e => journey.OwnerId == personId || e.AgentReaderId == personId);
    }

    /// <summary>What a Concept's text cites now, to look quotes up in. Each Passage is made ready once, however many quotes there are.</summary>
    internal sealed class CitedText(IEnumerable<Section> sections)
    {
        private readonly List<(Section Section, Passage Passage, Lazy<string> Words)> cited =
            [.. sections.OrderBy(s => s.Position).SelectMany(s => s.Passages.OrderBy(p => p.Number)
                .Select(p => (s, p, new Lazy<string>(() => CitationCheck.Words(p.Text)))))];

        /// <summary>The first Passage that has the quote in it and may be read, if there is one.</summary>
        public (Section Section, Passage Passage)? Find(string quote, Reader reader)
        {
            string words = CitationCheck.Words(quote);
            foreach (var (section, passage, all) in cited)
            {
                bool open = section.Visibility == Visibility.Public && !passage.KeptBack();
                if ((open || (reader.Personal && (!passage.KeptBack() || reader.MayRead?.Invoke(passage) != false)))
                    && CitationCheck.AreIn(words, all.Value))
                {
                    return (section, passage);
                }
            }

            return null;
        }
    }

    public static void MapTimelines(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/journeys/{id:guid}/timeline", async (Guid id, HttpContext http, LapillosDb db, CurrentPerson me, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "private, no-cache";
            // In the app whoever may read a journey reads all its text, personal too.
            return await FindAsync(db, db.Journeys.ReadableBy(me.Id).Where(j => j.Id == id), _ => Reader.OfAll, ct) is { } timeline
                ? PublicLinks.Tagged(http, timeline)
                : Results.NotFound();
        }).RequireJourney(JourneyAccess.Read);

        // Corrects one Event by hand, or removes it. The owner may any, and who else may edit those given for them.
        app.MapPut("/api/journeys/{id:guid}/timeline/events/{eventId:int}", async (
            Guid id, int eventId, EventRequest request, JourneyWriter writer, CurrentPerson me) =>
        {
            try
            {
                return Changed(await writer.CorrectEventAsync(id, eventId, me.Id, new(me.Id, me.ReaderName), request));
            }
            catch (ImportException e)
            {
                return SignIn.Problem(StatusCodes.Status400BadRequest, JourneyAccessCodes.EventInvalid, e.Message);
            }
        }).RequireJourney(JourneyAccess.Edit);

        app.MapDelete("/api/journeys/{id:guid}/timeline/events/{eventId:int}", async (
            Guid id, int eventId, JourneyWriter writer, CurrentPerson me) => Changed(await writer.RemoveEventAsync(id, eventId, me.Id)))
            .RequireJourney(JourneyAccess.Edit);

        app.MapGet($"{PublicLinks.Api}/{{token}}/timeline", async (string token, HttpContext http, LapillosDb db, CancellationToken ct) =>
            // The link may have been turned off since the map was read.
            await PublicLinks.MapAsync(db, token, ct) is { } map
                && await db.ReadTogetherAsync(() => LoadAsync(PublicLinks.Find(db, token), ct), ct) is { } journey
                    ? PublicLinks.Tagged(http, PublicOf(journey, map, ct))
                    : PublicLinks.Unknown()).OpenToAll();

        static IResult Changed(EventChange change) => change switch
        {
            EventChange.Done => Results.NoContent(),
            EventChange.NotTheirs => SignIn.Problem(StatusCodes.Status403Forbidden, JourneyAccessCodes.OwnerOnly,
                "Only the journey's owner may change an Event that came from someone else."),
            EventChange.OwnerOnly => SignIn.Problem(StatusCodes.Status403Forbidden, JourneyAccessCodes.OwnerOnly,
                "That would show the Event on a public link, which only the journey's owner may do."),
            EventChange.Twice => SignIn.Problem(StatusCodes.Status409Conflict, JourneyAccessCodes.EventTwice,
                "Its Concept has another Event of that name and date. Remove one of them instead."),
            EventChange.Stale => SignIn.Problem(StatusCodes.Status409Conflict, JourneyAccessCodes.EventChanged,
                "This Event was corrected since you opened it. Cancel to see it as it is now."),
            _ => SignIn.Problem(StatusCodes.Status404NotFound, JourneyAccessCodes.EventGone,
                "This Event isn't there any more. It was removed, or dated again."),
        };
    }

    /// <summary>The journey's Timeline, or nothing when there is no such journey.</summary>
    /// <param name="one">Finds the journey, or none.</param>
    /// <param name="reader">Whoever asks, of that journey.</param>
    /// <param name="only">Only the Events of these Concepts. Every Concept's, when left out.</param>
    internal static async Task<TimelineView?> FindAsync(
        LapillosDb db, IQueryable<KnowledgeJourney> one, Func<KnowledgeJourney, Reader> reader, CancellationToken ct,
        IReadOnlyCollection<int>? only = null) =>
        await db.ReadTogetherAsync(() => LoadAsync(one, ct, only), ct) is { } journey ? Of(journey, reader(journey), ct) : null;

    /// <summary>The journey with what its Timeline is made from: its Concepts' text, with the Passages it cites, its Events and Eras.</summary>
    internal static Task<KnowledgeJourney?> LoadAsync(
        IQueryable<KnowledgeJourney> one, CancellationToken ct, IReadOnlyCollection<int>? only = null) =>
        one.Include(j => j.Concepts.Where(c => c.Events.Count > 0 && (only == null || only.Contains(c.Id))))
            .ThenInclude(c => c.Events)
            .Include(j => j.Concepts).ThenInclude(c => c.Sections).ThenInclude(s => s.Passages)
            .Include(j => j.Eras).ThenInclude(e => e.Concept)
            .AsSplitQuery()
            .AsNoTracking()
            .SingleOrDefaultAsync(ct);

    /// <summary>The Timeline of a journey <see cref="LoadAsync"/> loaded, as its reader may see it.</summary>
    internal static TimelineView Of(KnowledgeJourney journey, Reader reader, CancellationToken ct = default) => new(
        [.. journey.Concepts.SelectMany(c => Shown(c.Events, new(c.Sections), reader, ct).Select(e => (Concept: c, Shown: e)))
            .OrderBy(e => OrderOf(e.Shown.Event.Date)).ThenBy(e => e.Shown.Event.Id)
            .Select(e => ViewOf(e.Concept, e.Shown))],
        [.. InOrder(journey.Eras).Select(e => new EraView(
            e.Id, e.Name, e.Date, e.Concept is null ? null : View.Id(e.Concept), e.Agent, e.Model, e.WrittenAt))]);

    /// <summary>
    /// The Timeline of a journey <see cref="LoadAsync"/> loaded, as its public link shows it: only of the Concepts its public
    /// map shows, and not for whom an agent wrote them.
    /// </summary>
    internal static TimelineView PublicOf(KnowledgeJourney journey, PublicJourneyView map, CancellationToken ct)
    {
        var timeline = Of(journey, Reader.OfPublic, ct);
        var shown = map.Concepts.Select(c => c.Id).ToHashSet();
        return new(
            [.. timeline.Events.Where(e => shown.Contains(e.ConceptId)).Select(e => e with { Agent = Unnamed(e.Agent), CorrectedBy = null })],
            [.. timeline.Eras.Select(e => e with
            {
                ConceptId = e.ConceptId is { } concept && shown.Contains(concept) ? concept : null,
                Agent = Unnamed(e.Agent),
            })]);

        static AgentWriter? Unnamed(AgentWriter? agent) => agent is null ? null : agent with { ReaderId = null, Reader = null };
    }

    /// <summary>
    /// The Events of one Concept that may be shown, in the order of time. Each quote is looked for in the Passages the
    /// Concept's text cites now. One found only in text that is kept back takes its Event with it, as the Event says what
    /// that text does. So does one found nowhere, which may have been in such text before it was written again.
    /// </summary>
    internal static List<ShownEvent> Shown(IEnumerable<DatedEvent> events, CitedText text, Reader reader, CancellationToken ct = default)
    {
        var shown = new List<ShownEvent>();
        foreach (var dated in events.Where(e => reader.Personal || e.Visibility == Visibility.Public).OrderBy(e => OrderOf(e.Date)).ThenBy(e => e.Id))
        {
            ct.ThrowIfCancellationRequested();
            if (dated.Quote is null)
            {
                shown.Add(new(dated));
            }
            else if (text.Find(dated.Quote, reader) is { } cited)
            {
                shown.Add(new(dated, cited.Section, cited.Passage));
            }
            else if (reader.Personal && reader.MayReadUncited?.Invoke(dated) != false && text.Find(dated.Quote, Reader.OfAll) is null)
            {
                shown.Add(new(dated));
            }
        }

        return shown;
    }

    internal static IEnumerable<Era> InOrder(IEnumerable<Era> eras) => eras.OrderBy(e => OrderOf(e.Date)).ThenBy(e => e.Id);

    private static (int First, int Last) OrderOf(string date) => EventDate.From(date)?.Order ?? default;

    private static DatedEventView ViewOf(Concept concept, ShownEvent shown) => new(
        shown.Event.Id, View.Id(concept), shown.Event.Name, shown.Event.Date, shown.Event.Quote,
        shown is { Section: { } section, Passage: { } passage } ? new(section.Id, passage.Number, passage.Title, passage.SourceId) : null,
        shown.Event.Visibility, shown.Event.Agent, shown.Event.Model, shown.Event.WrittenAt, shown.Event.CorrectedBy);
}
