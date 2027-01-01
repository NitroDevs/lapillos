using System.Linq.Expressions;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>
/// What a Person may do with a Knowledge Journey: everything as its owner, read and ask for more where it is shared to
/// edit, only read where it is shared to read, or nothing. An admin is no different: another Person's private journey is
/// nothing to them.
/// </summary>
public enum JourneyAccess
{
    None,
    Read,
    Edit,
    Owner,
}

/// <summary>A journey's owner, as the api shows them.</summary>
public record OwnerView(Guid Id, string Name);

/// <summary>Why a request about a journey the Person can see was refused, as the api answers it.</summary>
public static class JourneyAccessCodes
{
    /// <summary>403: the journey is shared with them to read, and the request would change it.</summary>
    public const string ReadOnly = "readOnly";

    /// <summary>403: only the journey's owner may do that, such as share it, delete it or see its costs.</summary>
    public const string OwnerOnly = "ownerOnly";

    /// <summary>400: sharing asked for is neither <c>read</c> nor <c>edit</c>.</summary>
    public const string SharingInvalid = "sharingInvalid";

    /// <summary>400: <c>whose</c> is neither <c>mine</c> nor <c>shared</c>.</summary>
    public const string WhoseInvalid = "whoseInvalid";

    /// <summary>400: the goal is longer than one line of 300 characters, or holds a web address.</summary>
    public const string GoalInvalid = "goalInvalid";

    /// <summary>400: the Start's name for a new journey is empty, longer than 200 characters, or holds a web address.</summary>
    public const string StartNameInvalid = "startNameInvalid";

    /// <summary>404: the topic a journey would be started from is no longer on the map.</summary>
    public const string TopicGone = "topicGone";

    /// <summary>400: <c>timeZone</c> isn't a time zone this server knows by its IANA name, such as America/New_York.</summary>
    public const string TimeZoneInvalid = "timeZoneInvalid";

    /// <summary>400: <c>archived</c> is neither true nor false.</summary>
    public const string ArchivedInvalid = "archivedInvalid";

    /// <summary>409: the starting Concept can't be deleted, only the whole journey.</summary>
    public const string ConceptIsRoot = "conceptIsRoot";

    /// <summary>409: a Concept in the branch is being written, so it can't be deleted yet.</summary>
    public const string ConceptBusy = "conceptBusy";

    /// <summary>400: a Concept can't be merged into itself.</summary>
    public const string MergeSame = "mergeSame";

    /// <summary>409: neither Concept is explored, so there is nothing to merge.</summary>
    public const string MergeNothingWritten = "mergeNothingWritten";

    /// <summary>409: the Concept to keep isn't explored, and another explored one has its name.</summary>
    public const string MergeNameTaken = "mergeNameTaken";

    /// <summary>409: merging these this way round would cut a Bridge one of them is on.</summary>
    public const string MergeOnBridge = "mergeOnBridge";

    /// <summary>409: the Concept to keep would be cut off from the item of a Source it is written from.</summary>
    public const string MergeLeavesItem = "mergeLeavesItem";

    /// <summary>409: a Bridge with nothing explored on it yet joins the two.</summary>
    public const string MergeBridgeBetween = "mergeBridgeBetween";

    /// <summary>409: together the two have more Sections, or more Linked pages, or a longer Section, than one Concept may.</summary>
    public const string MergeTooMuch = "mergeTooMuch";

    /// <summary>409: the journey is shared more widely than asked for, and sharing never narrows.</summary>
    public const string CantNarrow = "cantNarrow";

    /// <summary>400: an export's <c>for</c> is something other than <c>repository</c>.</summary>
    public const string ExportInvalid = "exportInvalid";

    /// <summary>400: <c>visibility</c> is neither <c>public</c> nor <c>personal</c>.</summary>
    public const string VisibilityInvalid = "visibilityInvalid";

    /// <summary>409: the Passage comes from a personal Source, so it can't be made public.</summary>
    public const string PersonalSource = "personalSource";

    /// <summary>400: an Event's name, date, quote or visibility can't be taken.</summary>
    public const string EventInvalid = "eventInvalid";

    /// <summary>409: the Concept has another Event of that name and date.</summary>
    public const string EventTwice = "eventTwice";

    /// <summary>409: the Event was corrected since the Person looked at it.</summary>
    public const string EventChanged = "eventChanged";

    /// <summary>404: the Event was removed, or an agent gave the Concept others in its place.</summary>
    public const string EventGone = "eventGone";
}

/// <summary>
/// Works out <see cref="JourneyAccess"/>. Every query of a journey goes through <see cref="Allowing"/>, so a journey a
/// Person may not read is never found for them, and is answered 404 as one that doesn't exist.
/// </summary>
public static class JourneyAccessRules
{
    private static readonly object Key = new();

    public static JourneyAccess Of(Guid ownerId, Sharing sharing, Guid personId) =>
        ownerId == personId ? JourneyAccess.Owner
        : sharing switch
        {
            Sharing.Edit => JourneyAccess.Edit,
            Sharing.Read => JourneyAccess.Read,
            _ => JourneyAccess.None,
        };

    public static JourneyAccess Of(KnowledgeJourney journey, Guid personId) => Of(journey.OwnerId, journey.Sharing, personId);

    /// <summary>What the Person may do with the journey, or <see cref="JourneyAccess.None"/> when there is no such journey.</summary>
    public static async Task<JourneyAccess> OfAsync(LapillosDb db, Guid journeyId, Guid personId, CancellationToken ct = default)
    {
        var found = await db.Journeys.AsNoTracking().Where(j => j.Id == journeyId)
            .Select(j => new { j.OwnerId, j.Sharing }).FirstOrDefaultAsync(ct);
        return found is null ? JourneyAccess.None : Of(found.OwnerId, found.Sharing, personId);
    }

    /// <summary>The journeys the Person may at least <paramref name="need"/>.</summary>
    public static IQueryable<KnowledgeJourney> Allowing(this IQueryable<KnowledgeJourney> journeys, Guid personId, JourneyAccess need) =>
        journeys.Where(Allows(personId, need));

    /// <summary>The journeys the Person may at least read.</summary>
    public static IQueryable<KnowledgeJourney> ReadableBy(this IQueryable<KnowledgeJourney> journeys, Guid personId) =>
        journeys.Allowing(personId, JourneyAccess.Read);

    public static Expression<Func<KnowledgeJourney, bool>> Allows(Guid personId, JourneyAccess need) => need switch
    {
        JourneyAccess.Owner => j => j.OwnerId == personId,
        JourneyAccess.Edit => j => j.OwnerId == personId || j.Sharing == Sharing.Edit,
        JourneyAccess.Read => j => j.OwnerId == personId || j.Sharing != Sharing.Private,
        _ => j => true,
    };

    /// <summary>
    /// Lets the route go on only for a journey, named by its <c>id</c>, that the signed-in Person may at least
    /// <paramref name="need"/>. One they can't read is 404, as if it didn't exist; one they can read but not change is 403
    /// <see cref="JourneyAccessCodes.ReadOnly"/>, and one that only its owner may do this to is 403
    /// <see cref="JourneyAccessCodes.OwnerOnly"/>. Where the route changes what the journey holds, one that another Person
    /// has locked is 423 <see cref="JourneyLockCodes.Locked"/>, for its owner too, and the Person's own lock is renewed.
    /// Put it before the writing limit, so that a refused request costs nothing.
    /// </summary>
    /// <param name="heedLock">
    /// Whether a lock stops the route. By default, every route that needs <see cref="JourneyAccess.Edit"/> heeds it, and no
    /// other: the owner's own routes, such as sharing, archiving or deleting the journey, don't, unless they change what it
    /// holds, as deleting a Concept and the goal do.
    /// </param>
    public static RouteHandlerBuilder RequireJourney(this RouteHandlerBuilder endpoint, JourneyAccess need, bool? heedLock = null) =>
        endpoint.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            if (http.Request.RouteValues["id"] is not string text || !Guid.TryParse(text, out var id))
            {
                return Results.NotFound();
            }

            var (access, refused) = await CheckAsync(
                http.RequestServices.GetRequiredService<LapillosDb>(), http.RequestServices.GetRequiredService<TimeProvider>(),
                id, CurrentPerson.Of(http).Id, need, heedLock ?? (need == JourneyAccess.Edit), http.RequestAborted);
            if (refused is not null)
            {
                return refused.Status == StatusCodes.Status404NotFound
                    ? Results.NotFound()
                    : SignIn.Problem(refused.Status, refused.Code, refused.Message);
            }

            http.Items[Key] = access;
            return await next(context);
        });

    /// <summary>Why a Person may not do something with a journey, as the api answers it.</summary>
    public sealed record Refusal(int Status, string Code, string Message);

    /// <summary>
    /// What the Person may do with the journey, or why they may not do what they <paramref name="need"/>: 404 for a journey
    /// they may not read, 403 <c>readOnly</c> or <c>ownerOnly</c>, and 423 <c>locked</c> under someone else's lock when it
    /// is heeded. Their own lock is renewed. The api's routes and the MCP server's tools both check this way.
    /// </summary>
    public static async Task<(JourneyAccess Access, Refusal? Refused)> CheckAsync(
        LapillosDb db, TimeProvider time, Guid id, Guid me, JourneyAccess need, bool heedLock, CancellationToken ct)
    {
        var found = await db.Journeys.AsNoTracking().Where(j => j.Id == id)
            .Select(j => new { j.OwnerId, j.Sharing, j.LockedById, j.LockedAt, j.LockedUntil })
            .FirstOrDefaultAsync(ct);
        var access = found is null ? JourneyAccess.None : Of(found.OwnerId, found.Sharing, me);
        if (access == JourneyAccess.None)
        {
            return (access, new(StatusCodes.Status404NotFound, "notFound", "There is no such journey that you may read."));
        }

        if (access < need)
        {
            return (access, need == JourneyAccess.Owner
                ? new(StatusCodes.Status403Forbidden, JourneyAccessCodes.OwnerOnly, "Only the journey's owner can do that.")
                : new(StatusCodes.Status403Forbidden, JourneyAccessCodes.ReadOnly,
                    "This journey is shared with you to read, so it can't be changed."));
        }

        if (heedLock)
        {
            var now = time.GetUtcNow().UtcDateTime;
            if (JourneyLocks.Of(found!.LockedById, found.LockedAt, found.LockedUntil, now) is { } held)
            {
                if (held.ById != me)
                {
                    return (access, await JourneyLocks.LockedRefusalAsync(db, held, ct));
                }

                await JourneyLocks.RenewAsync(db, id, me, now, ct);
            }
        }

        return (access, null);
    }

    /// <summary>What <see cref="RequireJourney"/> found the Person may do, on a route behind it.</summary>
    public static JourneyAccess Found(HttpContext http) =>
        http.Items.TryGetValue(Key, out object? found) && found is JourneyAccess access ? access : JourneyAccess.None;

    /// <summary>The name of each Person among these ids, as the api shows owners. A Person with no name yet has "".</summary>
    public static async Task<Dictionary<Guid, string>> NamesAsync(LapillosDb db, IEnumerable<Guid> ids, CancellationToken ct = default)
    {
        var wanted = ids.Distinct().ToList();
        return await db.People.AsNoTracking().Where(p => wanted.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
    }
}

/// <summary>Writes and reads an enum as a camelCase string, as the sign-in's api does, whatever the options say.</summary>
public sealed class CamelCaseEnum<T>() : JsonStringEnumConverter<T>(JsonNamingPolicy.CamelCase, allowIntegerValues: false)
    where T : struct, Enum;
