using System.Text.Json.Serialization;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>What a journey dates, in the order of time.</summary>
public record TimelineView(IReadOnlyList<DatedEventView> Events, IReadOnlyList<EraView> Eras);

/// <param name="Date">As <see cref="EventDate"/> reads it.</param>
/// <param name="Quote">The words its writer gave for it. Null when it gave none, or when they may not be shown.</param>
/// <param name="Citation">Where the Concept's text cites those words now. Null when it doesn't: the Event is its writer's claim.</param>
/// <param name="Agent">The agent that gave it, if one did.</param>
public record DatedEventView(
    int Id, string ConceptId, string Name, string Date, string? Quote, EventCitationView? Citation,
    [property: JsonConverter(typeof(CamelCaseEnum<Visibility>))] Visibility Visibility,
    AgentWriter? Agent, string? Model, DateTime WrittenAt);

/// <summary>The Passage an Event's quote was found in: by its Section, and the number that Section's text cites it by.</summary>
/// <param name="SourceId">The id of the Source it comes from.</param>
public record EventCitationView(int SectionId, int Number, string Title, string SourceId);

/// <param name="ConceptId">The Concept it is about, if one is on the map shown.</param>
public record EraView(int Id, string Name, string Date, string? ConceptId, AgentWriter? Agent, string? Model, DateTime WrittenAt);

/// <summary>Reads a journey's <see cref="DatedEvent"/>s and <see cref="Era"/>s, each as whoever asks may see it (ADR 0037).</summary>
public static class Timelines
{
    /// <summary>An Event as it may be shown, with where its quote was found.</summary>
    /// <param name="Quote">Its quote, unless that may be personal text and whoever asks may not read any.</param>
    internal readonly record struct ShownEvent(DatedEvent Event, string? Quote, Section? Section = null, Passage? Passage = null);

    public static void MapTimelines(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/journeys/{id:guid}/timeline", async (Guid id, HttpContext http, LapillosDb db, CurrentPerson me, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "private, no-cache";
            // In the app whoever may read a journey reads all its text, personal too.
            return await FindAsync(db, db.Journeys.ReadableBy(me.Id).Where(j => j.Id == id), true, null, ct) is { } timeline
                ? PublicLinks.Tagged(http, timeline)
                : Results.NotFound();
        }).RequireJourney(JourneyAccess.Read);

        app.MapGet($"{PublicLinks.Api}/{{token}}/timeline", async (string token, HttpContext http, LapillosDb db, CancellationToken ct) =>
        {
            if (await PublicLinks.MapAsync(db, token, ct) is not { } map
                || await FindAsync(db, PublicLinks.Find(db, token), false, null, ct) is not { } timeline)
            {
                return PublicLinks.Unknown();
            }

            // Only of the Concepts the public map shows, and not for whom an agent wrote them.
            var shown = map.Concepts.Select(c => c.Id).ToHashSet();
            return PublicLinks.Tagged(http, new TimelineView(
                [.. timeline.Events.Where(e => shown.Contains(e.ConceptId)).Select(e => e with { Agent = Unnamed(e.Agent) })],
                [.. timeline.Eras.Select(e => e with
                {
                    ConceptId = e.ConceptId is { } concept && shown.Contains(concept) ? concept : null,
                    Agent = Unnamed(e.Agent),
                })]));
        }).OpenToAll();

        static AgentWriter? Unnamed(AgentWriter? agent) => agent is null ? null : agent with { ReaderId = null, Reader = null };
    }

    /// <summary>The journey's Timeline, or nothing when there is no such journey.</summary>
    /// <param name="one">Finds the journey, or none.</param>
    /// <param name="personal">Whether whoever asks may read personal text.</param>
    /// <param name="mayRead">Of the Passages kept back as personal, which they may read. All, when left out.</param>
    /// <param name="only">Only the Events of these Concepts. Every Concept's, when left out.</param>
    internal static async Task<TimelineView?> FindAsync(
        LapillosDb db, IQueryable<KnowledgeJourney> one, bool personal, Func<Passage, bool>? mayRead, CancellationToken ct,
        IReadOnlyCollection<int>? only = null)
    {
        var journey = await db.ReadTogetherAsync(() => one
            .Include(j => j.Concepts.Where(c => c.Events.Count > 0 && (only == null || only.Contains(c.Id))))
            .ThenInclude(c => c.Events)
            .Include(j => j.Concepts).ThenInclude(c => c.Sections).ThenInclude(s => s.Passages)
            .Include(j => j.Eras).ThenInclude(e => e.Concept)
            .AsSplitQuery()
            .AsNoTracking()
            .SingleOrDefaultAsync(ct), ct);
        return journey is null ? null : new(
            [.. journey.Concepts.SelectMany(c => Shown(c.Events, c.Sections, personal, mayRead).Select(e => (Concept: c, Shown: e)))
                .OrderBy(e => OrderOf(e.Shown.Event.Date)).ThenBy(e => e.Shown.Event.Id)
                .Select(e => ViewOf(e.Concept, e.Shown))],
            [.. InOrder(journey.Eras).Select(e => new EraView(
                e.Id, e.Name, e.Date, e.Concept is null ? null : View.Id(e.Concept), e.Agent, e.Model, e.WrittenAt))]);
    }

    /// <summary>
    /// The Events of one Concept that may be shown, in the order of time. Each quote is looked for in the Passages the
    /// Concept's text cites now. One found only in text that is kept back takes its Event with it, as the Event says what
    /// that text does. One found nowhere may have been personal, so its words are given only where personal text is.
    /// </summary>
    internal static List<ShownEvent> Shown(
        IEnumerable<DatedEvent> events, IReadOnlyCollection<Section> sections, bool personal, Func<Passage, bool>? mayRead = null)
    {
        var shown = new List<ShownEvent>();
        foreach (var dated in events.OrderBy(e => OrderOf(e.Date)).ThenBy(e => e.Id))
        {
            if (!personal && dated.Visibility == Visibility.Personal)
            {
                continue;
            }

            if (dated.Quote is not { } quote)
            {
                shown.Add(new(dated, null));
            }
            else if (Cited(quote, sections, personal, mayRead) is { } cited)
            {
                shown.Add(new(dated, quote, cited.Section, cited.Passage));
            }
            else if (Cited(quote, sections, personal: true) is null)
            {
                shown.Add(new(dated, personal ? quote : null));
            }
        }

        return shown;
    }

    /// <summary>The first Passage the text cites that has the quote in it and may be read, if there is one.</summary>
    internal static (Section Section, Passage Passage)? Cited(
        string quote, IEnumerable<Section> sections, bool personal, Func<Passage, bool>? mayRead = null)
    {
        foreach (var section in sections.Where(s => personal || s.Visibility == Visibility.Public).OrderBy(s => s.Position))
        {
            var found = section.Passages.OrderBy(p => p.Number)
                .FirstOrDefault(p => (!p.KeptBack() || (personal && mayRead?.Invoke(p) != false)) && CitationCheck.IsIn(quote, p.Text));
            if (found is not null)
            {
                return (section, found);
            }
        }

        return null;
    }

    internal static IEnumerable<Era> InOrder(IEnumerable<Era> eras) => eras.OrderBy(e => OrderOf(e.Date)).ThenBy(e => e.Id);

    private static (int First, int Last) OrderOf(string date) => EventDate.From(date)?.Order ?? default;

    private static DatedEventView ViewOf(Concept concept, ShownEvent shown) => new(
        shown.Event.Id, View.Id(concept), shown.Event.Name, shown.Event.Date, shown.Quote,
        shown is { Section: { } section, Passage: { } passage } ? new(section.Id, passage.Number, passage.Title, passage.SourceId) : null,
        shown.Event.Visibility, shown.Event.Agent, shown.Event.Model, shown.Event.WrittenAt);
}
