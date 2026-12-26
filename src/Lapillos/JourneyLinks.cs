using System.Text.Json.Serialization;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>
/// Where a journey was started from: a Concept in another journey, by the Person who started it there, from their Chat
/// at the Concept or from the Concept itself on the map. Which of the two isn't kept. It goes with either journey, and
/// with the Concept. It is kept in the database only, never in a journey file.
/// </summary>
public class JourneyLink
{
#pragma warning disable S1144 // EF Core sets it.
    public int Id { get; private set; }
#pragma warning restore S1144
    /// <summary>The journey it was started from.</summary>
    public Guid FromJourneyId { get; init; }
    /// <summary>The Concept in that journey it was started from, from its Chat or from the Concept itself.</summary>
    public int FromConceptId { get; init; }
    /// <summary>The journey started. A journey is started from one place at most.</summary>
    public Guid ToJourneyId { get; init; }
    /// <summary>Who started it, from their own Chat or from the Concept: the new journey's owner.</summary>
    public Guid PersonId { get; init; }
    public DateTime At { get; init; }
}

/// <summary>Which way a link between two journeys goes, from the journey being looked at.</summary>
public enum JourneyLinkWay
{
    /// <summary>A journey was started from one of this journey's Concepts.</summary>
    Started,
    /// <summary>This journey was started from a Concept in another.</summary>
    StartedFrom,
}

/// <summary>A link from the journey being looked at to another, shown only to a Person who may read both.</summary>
/// <param name="Concept">
/// The Concept in this journey the link is at: the one the other journey was started from, or this journey's Start.
/// </param>
/// <param name="Journey">The other journey.</param>
/// <param name="JourneyConcept">
/// The Concept to open in the other journey: its Start, or the Concept this journey was started from.
/// </param>
/// <param name="Name">That Concept's name.</param>
/// <param name="JourneyName">The other journey's name: its Start's.</param>
public record JourneyLinkView(
    [property: JsonConverter(typeof(CamelCaseEnum<JourneyLinkWay>))] JourneyLinkWay Way, string Concept, Guid Journey,
    string JourneyConcept, string Name, DateTime At, string JourneyName = "");

/// <summary>A journey started from words in a Chat's reply, which is being written in the background.</summary>
/// <param name="Link">The link the journey the Chat is in now shows.</param>
/// <param name="Started">False when those words had started this journey before, and it was found again.</param>
public record ChatJourneyView(JourneyLinkView Link, bool Started);

public static class JourneyLinks
{
    /// <summary>
    /// Saves where a journey was started from, and returns the link as it is kept: at the Concept that one was merged into,
    /// if it was meanwhile. When the Concept was deleted instead, the new journey stays the Person's, unlinked.
    /// </summary>
    public static async Task<JourneyLink> SaveAsync(
        LapillosDb db, JourneyWriter writer, JourneyLink link, ILogger log, CancellationToken ct)
    {
        while (true)
        {
            db.JourneyLinks.Add(link);
            try
            {
                await db.SaveChangesAsync(ct);
                return link;
            }
            catch (DbUpdateException e)
            {
                db.ChangeTracker.Clear();
                if (writer.MergedInto(link.FromConceptId) is not { } into)
                {
                    log.LogInformation(e, "A journey couldn't be linked to the Concept it was started from");
                    return link;
                }

                link = new JourneyLink
                {
                    FromJourneyId = link.FromJourneyId,
                    FromConceptId = into,
                    ToJourneyId = link.ToJourneyId,
                    PersonId = link.PersonId,
                    At = link.At,
                };
            }
        }
    }

    /// <summary>
    /// The journeys these were started from, and those started from them, by these journeys' ids, where the Person may read
    /// the journey at the other end. They may read these. Asked for all at once, for the Library.
    /// </summary>
    public static async Task<(IReadOnlyDictionary<Guid, JourneyName> From, ILookup<Guid, JourneyName> To)> OfAsync(
        LapillosDb db, IReadOnlyList<Guid> journeyIds, Guid personId, CancellationToken ct)
    {
        var readable = db.Journeys.ReadableBy(personId).Select(j => j.Id);
        // Names and links in one query, as a journey may be deleted between two.
        var links = await (
            from l in db.JourneyLinks
            where (journeyIds.Contains(l.ToJourneyId) && readable.Contains(l.FromJourneyId))
                || (journeyIds.Contains(l.FromJourneyId) && readable.Contains(l.ToJourneyId))
            from root in db.Set<Concept>()
            where EF.Property<Guid>(root, "JourneyId") == l.FromJourneyId && EF.Property<int?>(root, "ParentId") == null
            from otherRoot in db.Set<Concept>()
            where EF.Property<Guid>(otherRoot, "JourneyId") == l.ToJourneyId && EF.Property<int?>(otherRoot, "ParentId") == null
            orderby l.At, l.Id
            select new { From = new JourneyName(l.FromJourneyId, root.Name), To = new JourneyName(l.ToJourneyId, otherRoot.Name) })
            .ToListAsync(ct);
        return (links.ToDictionary(l => l.To.Id, l => l.From), links.ToLookup(l => l.From.Id, l => l.To));
    }

    /// <summary>
    /// The links to and from a journey, where the Person may read the journey at the other end. Empty when there are none.
    /// </summary>
    public static async Task<IReadOnlyList<JourneyLinkView>> ViewAsync(LapillosDb db, Guid journeyId, Guid personId, CancellationToken ct)
    {
        var readable = db.Journeys.ReadableBy(personId).Select(j => j.Id);
        var started = await (
            from l in db.JourneyLinks
            where l.FromJourneyId == journeyId && readable.Contains(l.ToJourneyId)
            from root in db.Set<Concept>()
            where EF.Property<Guid>(root, "JourneyId") == l.ToJourneyId && EF.Property<int?>(root, "ParentId") == null
            orderby l.Id
            select new { l.FromConceptId, l.ToJourneyId, RootId = root.Id, root.Name, l.At }).ToListAsync(ct);
        var from = await (
            from l in db.JourneyLinks
            where l.ToJourneyId == journeyId && readable.Contains(l.FromJourneyId)
            from root in db.Set<Concept>()
            where EF.Property<Guid>(root, "JourneyId") == journeyId && EF.Property<int?>(root, "ParentId") == null
            from at in db.Set<Concept>()
            where at.Id == l.FromConceptId
            from otherRoot in db.Set<Concept>()
            where EF.Property<Guid>(otherRoot, "JourneyId") == l.FromJourneyId && EF.Property<int?>(otherRoot, "ParentId") == null
            select new { RootId = root.Id, l.FromJourneyId, l.FromConceptId, at.Name, l.At, JourneyName = otherRoot.Name })
            .ToListAsync(ct);
        return
        [
            .. from.Select(l => new JourneyLinkView(
                JourneyLinkWay.StartedFrom, View.Id(l.RootId), l.FromJourneyId, View.Id(l.FromConceptId), l.Name, l.At,
                l.JourneyName)),
            .. started.Select(l => new JourneyLinkView(
                JourneyLinkWay.Started, View.Id(l.FromConceptId), l.ToJourneyId, View.Id(l.RootId), l.Name, l.At, l.Name)),
        ];
    }
}
