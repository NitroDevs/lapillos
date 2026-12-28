using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Lapillos;

/// <summary>
/// A journey as the Public list shows it. All of it but <paramref name="StartedAt"/> is what its public link shows, or
/// counts it, so the list tells nothing the link keeps back: not the owner, a reader, a cost, or that there is more.
/// </summary>
/// <param name="Link">
/// Its address on the list: <c>{SignIn:PublicUrl}/p/{token}</c>, or <c>/p/{token}</c> with no <c>PublicUrl</c>. It shows
/// what the public link shows, and stops working once the journey is off the list. The public link itself isn't told.
/// </param>
/// <param name="Name">The starting Concept's name.</param>
/// <param name="Summary">The starting Concept's, in a line or two. Empty until it has been explored.</param>
/// <param name="Goal">What its owner wants it to help them understand. Empty for an organic journey.</param>
/// <param name="StartedAt">When it was started, or, for an imported one, when its file says it was.</param>
/// <param name="Topics">How many Concepts its public map shows.</param>
/// <param name="Connections">How many Connections, from a parent to its child, its public map shows.</param>
/// <param name="CrossLinks">How many Cross-links its public map shows.</param>
public record ListedJourney(
    string Link, string Name, string Summary, Subject? Subject, string? Goal, DateTime StartedAt, DateTime UpdatedAt,
    int Topics, int Connections, int CrossLinks);

/// <param name="Total">How many are listed in all, beyond this page.</param>
public record PublicListPage(int Total, IReadOnlyList<ListedJourney> Journeys);

/// <summary>
/// The Public list: the journeys with a public link that their owners chose to show to anyone who visits, beside the
/// sign-in. ADR 0034 gives the reasons, and docs/sign-in-and-sharing.md the design.
/// </summary>
public static class PublicList
{
    /// <summary>How many a page holds unless asked for fewer, and the most it does.</summary>
    public const int MaxTake = 24;

    public static void MapPublicList(this IEndpointRouteBuilder app)
    {
        var journeys = app.MapGroup("/api/journeys");

        // Puts the journey on the list, or keeps it there. Turning its public link on is a choice of its own, made first.
        journeys.MapPut("{id:guid}/public/listed", async (
            Guid id, JourneyWriter writer, LapillosDb db, CurrentPerson me, SignInSettings settings, CancellationToken ct) =>
            await writer.PutOnPublicListAsync(id, me.Id) switch
            {
                (JourneyWriter.Listing.Done, { } link) => Results.Json(await PublicLinks.ViewAsync(db, id, link, settings, ct), JourneyEndpoints.Json),
                (JourneyWriter.Listing.NoPublicLink, _) => SignIn.Problem(StatusCodes.Status409Conflict, PublicLinkCodes.PublicLinkOff,
                    "Turn on this journey's public link before listing it."),
                (JourneyWriter.Listing.Archived, _) => SignIn.Problem(StatusCodes.Status409Conflict, PublicLinkCodes.JourneyArchived,
                    "This journey is archived. Bring it back before listing it."),
                _ => Results.NotFound(),
            })
            .RequireJourney(JourneyAccess.Owner);

        // Takes it off: the address the list gave out answers as one never made. The public link stays.
        journeys.MapDelete("{id:guid}/public/listed", async (Guid id, JourneyWriter writer, CurrentPerson me) =>
            await writer.TakeOffPublicListAsync(id, me.Id) ? Results.NoContent() : Results.NotFound())
            .RequireJourney(JourneyAccess.Owner);

        // Open to anyone, and the same for everyone, with the public links' headers and limit. No token is this short.
        app.MapGet($"{PublicLinks.Api}/journeys", async (
            HttpContext http, LapillosDb db, SignInSettings settings, PublicMapCounts counts, CancellationToken ct,
            int skip = 0, int take = MaxTake) =>
            PublicLinks.Tagged(http, await PageAsync(db, settings, counts, skip, take, ct)))
            .OpenToAll();
    }

    /// <summary>The listed journeys, the latest changed first.</summary>
    internal static async Task<PublicListPage> PageAsync(
        LapillosDb db, SignInSettings settings, PublicMapCounts counts, int skip, int take, CancellationToken ct)
    {
        // Nearly always every count is remembered, and nobody waits for anybody.
        if (await ReadAsync(db, settings, counts, skip, take, count: false, ct) is { } known)
        {
            return known;
        }

        // Waited for before the database is read, as a snapshot kept open while waiting would hold up what others save.
        using var turn = await counts.TurnAsync(ct);
        return (await ReadAsync(db, settings, counts, skip, take, count: true, ct))!;
    }

    /// <param name="count">Whether to count the maps whose counts aren't remembered, which takes a turn.</param>
    /// <returns>The page, or null when a count it needs isn't remembered and may not be made.</returns>
    private static Task<PublicListPage?> ReadAsync(
        LapillosDb db, SignInSettings settings, PublicMapCounts counts, int skip, int take, bool count, CancellationToken ct) =>
        // All read as at one moment, so that a journey deleted meanwhile can't be found without its map.
        db.ReadTogetherAsync(async () =>
        {
            var listed = PublicLinks.Shown(db).Where(j => j.ListedToken != null);
            int total = await listed.CountAsync(ct);
            // Its Start is always on the public map, with its name and summary.
            var page = await listed.OrderByDescending(j => j.UpdatedAt).ThenBy(j => j.Id)
                .Skip(Math.Max(skip, 0)).Take(Math.Clamp(take, 1, MaxTake))
                .Select(j => new
                {
                    j.Id,
                    Token = j.ListedToken!,
                    j.Concepts.First(c => c.Parent == null).Name,
                    j.Concepts.First(c => c.Parent == null).Summary,
                    j.Subject,
                    j.Goal,
                    j.StartedAt,
                    j.UpdatedAt,
                })
                .ToListAsync(ct);
            List<ListedJourney> journeys = [];
            foreach (var j in page)
            {
                if (counts.Remembered(j.Id, j.UpdatedAt) is not { } counted)
                {
                    if (!count)
                    {
                        return null;
                    }

                    counted = await counts.CountAsync(db, j.Id, j.UpdatedAt, ct);
                }

                var (topics, connections, crossLinks) = counted;
                journeys.Add(new(PublicLinks.Link(settings, j.Token), j.Name, j.Summary, j.Subject, j.Goal, j.StartedAt, j.UpdatedAt,
                    topics, connections, crossLinks));
            }

            return new PublicListPage(total, journeys);
        }, ct);
}

/// <summary>
/// How much a journey's public map shows, counted on the map itself, so that a count tells nothing the public link keeps
/// back. Reading a page of large maps takes most of a second, for a page open to anyone, so each count is remembered until
/// the journey changes. Only counts are: who is listed, and what each says of itself, is read each time.
/// </summary>
public sealed class PublicMapCounts : IDisposable
{
    private static readonly TimeSpan Keep = TimeSpan.FromHours(1);
    private readonly MemoryCache remembered = new(new MemoryCacheOptions { SizeLimit = 1_000 });
    private readonly SemaphoreSlim turns = new(1, 1);

    /// <summary>
    /// Waits for a turn to count, which ends when what this returns is disposed: one at a time, so that visitors arriving
    /// together don't each count the same maps.
    /// </summary>
    public async Task<IDisposable> TurnAsync(CancellationToken ct)
    {
        await turns.WaitAsync(ct);
        return new Turn(turns);
    }

    /// <summary>The journey's counts, if they were made since it last changed.</summary>
    /// <param name="updatedAt">When it last changed, as every change to the map records.</param>
    public (int Topics, int Connections, int CrossLinks)? Remembered(Guid journeyId, DateTime updatedAt) =>
        remembered.TryGetValue((journeyId, updatedAt), out (int, int, int) known) ? known : null;

    /// <summary>Counts what the journey's public map shows, and remembers it. Call it in a turn.</summary>
    public async Task<(int Topics, int Connections, int CrossLinks)> CountAsync(LapillosDb db, Guid journeyId, DateTime updatedAt, CancellationToken ct)
    {
        // One journey at a time: EF Core takes much longer to join up many together.
        db.ChangeTracker.Clear();
        var map = (await PublicLinks.MapAsync(db, db.Journeys.Where(j => j.Id == journeyId), ct))!;
        db.ChangeTracker.Clear();
        var counts = (map.Concepts.Count, map.Concepts.Count(c => c.ParentId is not null), map.CrossLinks.Count);
        remembered.Set((journeyId, updatedAt), counts, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = Keep, Size = 1 });
        return counts;
    }

    public void Dispose()
    {
        remembered.Dispose();
        turns.Dispose();
    }

    private sealed class Turn(SemaphoreSlim turns) : IDisposable
    {
        public void Dispose() => turns.Release();
    }
}
