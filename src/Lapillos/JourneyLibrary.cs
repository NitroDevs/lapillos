using System.Text.Json.Serialization;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

public enum JourneySort { Latest, Oldest, Largest, Name }

/// <summary>How long ago a Knowledge Journey last changed.</summary>
public enum JourneyAge { PastWeek, PastMonth, PastYear, Older }

/// <summary>A Knowledge Journey as the Library shows it, to be recognised without opening it.</summary>
/// <param name="Includes">A few of the other Concepts explored in it, in the order they were suggested.</param>
/// <param name="Owner">Whose journey it is.</param>
/// <param name="Access">What the Person may do with it: <c>owner</c>, <c>edit</c> or <c>read</c>.</param>
/// <param name="Sharing">Who else may read it: <c>private</c>, <c>read</c> or <c>edit</c>, with every Person.</param>
/// <param name="ArchivedAt">When the reader archived it, in their own library only. Empty while it isn't archived.</param>
/// <param name="Goal">What its owner wants it to help them understand. Empty for an organic journey.</param>
/// <param name="StartedFrom">The journey it was started from, when the Person may read it and links were asked for.</param>
/// <param name="LedTo">The journeys started from it that the Person may read, oldest first. Empty as above.</param>
/// <param name="Listed">Whether it is on the Public list, where anyone who visits sees it.</param>
public record JourneySummary(
    Guid Id, string Name, string Summary, Subject? Subject, DateTime UpdatedAt, int Explored, IReadOnlyList<string> Includes,
    OwnerView? Owner = null,
    [property: JsonConverter(typeof(CamelCaseEnum<JourneyAccess>))] JourneyAccess Access = JourneyAccess.Owner,
    [property: JsonConverter(typeof(CamelCaseEnum<Sharing>))] Sharing Sharing = Sharing.Private, DateTime? ArchivedAt = null,
    string? Goal = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JourneyName? StartedFrom = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<JourneyName>? LedTo = null,
    bool Listed = false);

/// <param name="Name">Its Start's.</param>
public record JourneyName(Guid Id, string Name);

/// <param name="Subject">Null for journeys that have none yet.</param>
public record SubjectCount(Subject? Subject, int Count);

/// <param name="Total">How many there are in all, beyond this page.</param>
/// <param name="Subjects">How many each Subject has, whichever one was asked for.</param>
/// <param name="Archived">
/// How many of these journeys, the Person's own or those shared, are archived, whatever Subject or age was asked for.
/// </param>
public record LibraryPage(int Total, IReadOnlyList<SubjectCount> Subjects, IReadOnlyList<JourneySummary> Journeys, int Archived = 0);

/// <summary>
/// Finds a Person's own Knowledge Journeys, or other People's journeys shared with everyone, among many, a page at a time.
/// Archived journeys are listed apart from the rest.
/// </summary>
public static class JourneyLibrary
{
    public const int MaxTake = 60;
    private const int MaxIncludes = 4;

    /// <param name="links">Whether to say which journeys each is linked to.</param>
    public static async Task<LibraryPage> FindAsync(
        LapillosDb db, Guid personId, DateTime now, Subject? subject = null, JourneyAge? age = null,
        JourneySort sort = JourneySort.Latest, int skip = 0, int take = MaxTake, CancellationToken ct = default,
        Whose whose = Whose.Mine, bool archived = false, bool links = false)
    {
        var (from, to) = SpanOf(age, now);
        var theirs = whose == Whose.Shared
            ? db.Journeys.Where(j => j.OwnerId != personId && j.Sharing != Sharing.Private)
            : db.Journeys.Where(j => j.OwnerId == personId);
        // Archiving sorts only the owner's own library: a journey shared with others stays where it was for them.
        bool own = whose == Whose.Mine;
        int archivedCount = own ? await theirs.CountAsync(j => j.ArchivedAt != null, ct) : 0;
        var listed = !own ? (archived ? theirs.Where(j => false) : theirs)
            : archived ? theirs.Where(j => j.ArchivedAt != null) : theirs.Where(j => j.ArchivedAt == null);
        var ofAge = listed.Where(j => j.UpdatedAt >= from && j.UpdatedAt < to);
        var subjects = await ofAge.GroupBy(j => j.Subject)
            .Select(g => new SubjectCount(g.Key, g.Count()))
            .ToListAsync(ct);

        var found = subject is null ? ofAge : ofAge.Where(j => j.Subject == subject);
        var sorted = sort switch
        {
            JourneySort.Oldest => found.OrderBy(j => j.UpdatedAt),
            JourneySort.Largest => found.OrderByDescending(j => j.Concepts.Count(c => c.ExploredAt != null)).ThenByDescending(j => j.UpdatedAt),
            JourneySort.Name => found.OrderBy(j => j.Concepts.First(c => c.Parent == null).NameKey),
            _ => found.OrderByDescending(j => j.UpdatedAt),
        };
        var onList = PublicLinks.Listed(db);
        var page = await sorted.ThenBy(j => j.Id)
            .Skip(Math.Max(skip, 0)).Take(Math.Clamp(take, 1, MaxTake))
            .Select(j => new
            {
                Summary = new JourneySummary(
                    j.Id,
                    j.Concepts.First(c => c.Parent == null).Name,
                    j.Concepts.First(c => c.Parent == null).Summary,
                    j.Subject,
                    j.UpdatedAt,
                    j.Concepts.Count(c => c.ExploredAt != null),
                    j.Concepts.Where(c => c.Parent != null && c.ExploredAt != null).OrderBy(c => c.Id).Take(MaxIncludes).Select(c => c.Name).ToList(),
                    null,
                    JourneyAccess.Owner,
                    Sharing.Private,
                    own ? j.ArchivedAt : null,
                    j.Goal,
                    null,
                    null,
                    onList.Any(l => l.Id == j.Id)),
                j.OwnerId,
                j.Sharing,
            })
            .ToListAsync(ct);
        var names = await JourneyAccessRules.NamesAsync(db, page.Select(f => f.OwnerId), ct);
        var journeys = page.Select(f => f.Summary with
        {
            Owner = new(f.OwnerId, names.GetValueOrDefault(f.OwnerId, "")),
            Access = JourneyAccessRules.Of(f.OwnerId, f.Sharing, personId),
            Sharing = f.Sharing,
        }).ToList();
        if (links)
        {
            var (startedFrom, ledTo) = await JourneyLinks.OfAsync(db, [.. journeys.Select(j => j.Id)], personId, ct);
            journeys = [.. journeys.Select(j => j with { StartedFrom = startedFrom.GetValueOrDefault(j.Id), LedTo = [.. ledTo[j.Id]] })];
        }

        return new(subjects.Where(s => subject is null || s.Subject == subject).Sum(s => s.Count), subjects, journeys, archivedCount);
    }

    /// <summary>When a journey of this age last changed: from the first date, up to but not including the second.</summary>
    public static (DateTime From, DateTime To) SpanOf(JourneyAge? age, DateTime now) => age switch
    {
        JourneyAge.PastWeek => (now.AddDays(-7), DateTime.MaxValue),
        JourneyAge.PastMonth => (now.AddMonths(-1), DateTime.MaxValue),
        JourneyAge.PastYear => (now.AddYears(-1), DateTime.MaxValue),
        JourneyAge.Older => (DateTime.MinValue, now.AddYears(-1)),
        _ => (DateTime.MinValue, DateTime.MaxValue),
    };
}
