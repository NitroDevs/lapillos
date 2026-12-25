using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>A journey's lock, as the api shows it.</summary>
/// <param name="By">Who locked it: the one Person who may change it until it is unlocked.</param>
/// <param name="Since">When they locked it.</param>
/// <param name="Until">When it unlocks by itself, unless they change something or lock it again first.</param>
public record JourneyLockView(OwnerView By, DateTime Since, DateTime Until);

/// <summary>Why a request about a lock, or one a lock stopped, was refused.</summary>
public static class JourneyLockCodes
{
    /// <summary>423: another Person locked the journey, so only they may change it until it is unlocked.</summary>
    public const string Locked = "locked";
}

/// <summary>
/// Locking a journey for editing. Anyone who may edit a journey may lock it, and then only they may change it until it is
/// unlocked: the others who may edit it, its owner among them, can still read it and pick up where they were. The one
/// who locked it unlocks it, and so may its owner, whoever locked it. A lock unlocks by itself <see cref="Lasts"/> after
/// it was taken, or after the one who holds it last changed something, so that a lock nobody remembers doesn't keep
/// everyone out. Writing already under way when a journey is locked finishes, as it always does.
/// </summary>
public static class JourneyLocks
{
    /// <summary>How long a lock holds without its holder changing anything or locking it again.</summary>
    public static readonly TimeSpan Lasts = TimeSpan.FromHours(12);

    /// <summary>A lock found on a journey, still holding at the time it was read.</summary>
    public sealed record Held(Guid ById, DateTime Since, DateTime Until);

    /// <summary>The lock that holds on the journey now, if any. One that has run out is none.</summary>
    public static Held? Of(KnowledgeJourney journey, DateTime now) =>
        Of(journey.LockedById, journey.LockedAt, journey.LockedUntil, now);

    public static Held? Of(Guid? byId, DateTime? since, DateTime? until, DateTime now) =>
        byId is { } by && since is { } from && until is { } to && to > now ? new Held(by, from, to) : null;

    /// <summary>The lock as the api shows it, with its holder's name, or null when there is none.</summary>
    public static async Task<JourneyLockView?> ViewAsync(LapillosDb db, Held? held, CancellationToken ct = default)
    {
        if (held is null)
        {
            return null;
        }

        var names = await JourneyAccessRules.NamesAsync(db, [held.ById], ct);
        return new JourneyLockView(new OwnerView(held.ById, names.GetValueOrDefault(held.ById, "")), held.Since, held.Until);
    }

    /// <summary>
    /// Locks the journey for this Person, or renews their own lock for another <see cref="Lasts"/>. Their access to edit
    /// it is already checked.
    /// </summary>
    /// <returns>The lock that holds now: theirs, or another Person's when someone else holds it.</returns>
    public static async Task<Held?> TakeAsync(LapillosDb db, Guid journeyId, Guid personId, DateTime now, CancellationToken ct = default)
    {
        var until = now + Lasts;
        // Renewing keeps when it was first locked. Done in one statement, so that two Person locking at once can't both win.
        await db.Journeys
            .Where(j => j.Id == journeyId && (j.LockedById == null || j.LockedUntil <= now || j.LockedById == personId))
            .ExecuteUpdateAsync(s => s
                .SetProperty(j => j.LockedAt, j => j.LockedById == personId && j.LockedUntil > now ? j.LockedAt : now)
                .SetProperty(j => j.LockedById, personId)
                .SetProperty(j => j.LockedUntil, until), ct);
        return await FindAsync(db, journeyId, now, ct);
    }

    /// <summary>
    /// Unlocks the journey, when the Person holds its lock or owns it. A journey that isn't locked, or whose lock has run
    /// out, stays unlocked.
    /// </summary>
    /// <returns>False when another Person holds the lock, and this one may not take it off.</returns>
    public static async Task<bool> ReleaseAsync(
        LapillosDb db, Guid journeyId, Guid personId, bool owner, DateTime now, CancellationToken ct = default)
    {
        int released = await db.Journeys
            .Where(j => j.Id == journeyId && j.LockedById != null && (owner || j.LockedById == personId || j.LockedUntil <= now))
            .ExecuteUpdateAsync(s => s
                .SetProperty(j => j.LockedById, (Guid?)null)
                .SetProperty(j => j.LockedAt, (DateTime?)null)
                .SetProperty(j => j.LockedUntil, (DateTime?)null), ct);
        return released > 0 || await FindAsync(db, journeyId, now, ct) is null;
    }

    /// <summary>Unlocks every journey this Person holds a lock on, such as when an admin removes them.</summary>
    public static Task ReleaseAllAsync(LapillosDb db, Guid personId, CancellationToken ct = default) =>
        db.Journeys.Where(j => j.LockedById == personId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(j => j.LockedById, (Guid?)null)
                .SetProperty(j => j.LockedAt, (DateTime?)null)
                .SetProperty(j => j.LockedUntil, (DateTime?)null), ct);

    /// <summary>
    /// Renews the Person's own lock as they change the journey, once half of it has gone, so that a lock held by someone
    /// at work never runs out under them, and the journey isn't written to on every change.
    /// </summary>
    public static Task RenewAsync(LapillosDb db, Guid journeyId, Guid personId, DateTime now, CancellationToken ct = default)
    {
        var until = now + Lasts;
        var halfway = now + (Lasts / 2);
        return db.Journeys
            .Where(j => j.Id == journeyId && j.LockedById == personId && j.LockedUntil > now && j.LockedUntil < halfway)
            .ExecuteUpdateAsync(s => s.SetProperty(j => j.LockedUntil, until), ct);
    }

    /// <summary>The lock that holds on the journey at this time, if any, as the database has it now.</summary>
    internal static async Task<Held?> FindAsync(LapillosDb db, Guid journeyId, DateTime now, CancellationToken ct)
    {
        var found = await db.Journeys.AsNoTracking().Where(j => j.Id == journeyId)
            .Select(j => new { j.LockedById, j.LockedAt, j.LockedUntil }).FirstOrDefaultAsync(ct);
        return found is null ? null : Of(found.LockedById, found.LockedAt, found.LockedUntil, now);
    }

    public static void MapJourneyLocks(this RouteGroupBuilder journeys)
    {
        // Locks the journey for the Person asking, or renews their own lock. Anyone who may edit it may lock it.
        journeys.MapPut("{id:guid}/lock", async (Guid id, LapillosDb db, CurrentPerson me, TimeProvider time, CancellationToken ct) =>
        {
            var now = time.GetUtcNow().UtcDateTime;
            var held = await TakeAsync(db, id, me.Id, now, ct);
            if (held is null)
            {
                return Results.NotFound();
            }

            return held.ById == me.Id
                ? Results.Json(await ViewAsync(db, held, ct), JourneyEndpoints.Json)
                : await LockedAsync(db, held, ct);
        }).RequireJourney(JourneyAccess.Edit, heedLock: false);

        // Unlocks it: its holder may, and so may its owner, whoever holds it.
        journeys.MapDelete("{id:guid}/lock", async (
            Guid id, LapillosDb db, CurrentPerson me, HttpContext http, TimeProvider time, CancellationToken ct) =>
        {
            var now = time.GetUtcNow().UtcDateTime;
            bool owner = JourneyAccessRules.Found(http) == JourneyAccess.Owner;
            if (await ReleaseAsync(db, id, me.Id, owner, now, ct))
            {
                return Results.NoContent();
            }

            return await FindAsync(db, id, now, ct) is { } held ? await LockedAsync(db, held, ct) : Results.NoContent();
        }).RequireJourney(JourneyAccess.Edit, heedLock: false);
    }

    /// <summary>423 <see cref="JourneyLockCodes.Locked"/>, naming who holds the lock.</summary>
    public static async Task<IResult> LockedAsync(LapillosDb db, Held held, CancellationToken ct = default) =>
        SignIn.Problem(StatusCodes.Status423Locked, JourneyLockCodes.Locked, (await LockedRefusalAsync(db, held, ct)).Message);

    /// <summary>The same refusal, for any caller to give in its own way.</summary>
    public static async Task<JourneyAccessRules.Refusal> LockedRefusalAsync(LapillosDb db, Held held, CancellationToken ct = default)
    {
        var names = await JourneyAccessRules.NamesAsync(db, [held.ById], ct);
        string who = names.GetValueOrDefault(held.ById) is { Length: > 0 } name ? name : "Someone else";
        return new(StatusCodes.Status423Locked, JourneyLockCodes.Locked,
            $"{who} locked this journey for editing. Only they can change it until it is unlocked.");
    }
}
