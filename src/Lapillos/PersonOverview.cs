using System.Globalization;
using System.Text.Json.Serialization;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>
/// One page about a Person's own journeys, across all of them: a row for each, a few series of their spending and
/// reading, and some totals. Worked out from what is kept, with no call to the AI and nothing stored. The web app ranks,
/// groups and draws it. Only ever the asking Person's own (ADR 0022).
/// </summary>
/// <param name="TimeZone">The time zone days and months are counted in, as asked for, or UTC.</param>
/// <param name="Journeys">The Person's own journeys, archived included, newest first.</param>
/// <param name="Shared">
/// Other People's journeys the Person may still read and has read or asked for anything in, most lately read first.
/// </param>
/// <param name="ReadDays">
/// The days of the past 365, in <see cref="TimeZone"/>, that the Person opened a topic on in any journey they may still
/// read, oldest first, with how many Visits each had. Days with none are left out.
/// </param>
public record PersonOverview(
    string TimeZone, IReadOnlyList<PersonOverview.JourneyPart> Journeys, IReadOnlyList<PersonOverview.SharedPart> Shared,
    PersonOverview.SpendingPart Spending, IReadOnlyList<JourneyOverview.DayPart> ReadDays, PersonOverview.TotalsPart Totals)
{
    /// <summary>How many days back <see cref="ReadDays"/> reaches, today included.</summary>
    public const int DaysShown = 365;

    /// <summary>How many months back <see cref="SpendingPart.Months"/> reaches, this one included.</summary>
    public const int MonthsShown = 12;

    /// <summary>One of the Person's own journeys.</summary>
    /// <param name="Name">The name of its Start.</param>
    /// <param name="Subject">Empty for a journey that has none yet.</param>
    /// <param name="Began">How it began: <c>home</c>, <c>chat</c>, <c>topic</c>, <c>agent</c> or <c>import</c>.</param>
    /// <param name="Sources">Its Sources, in their order.</param>
    /// <param name="ArchivedAt">When the Person archived it. Empty while it isn't archived.</param>
    /// <param name="Sharing">Who else may read it: <c>private</c>, <c>read</c> or <c>edit</c>.</param>
    /// <param name="Explored">Topics with text.</param>
    /// <param name="OnMap">Every topic on the map, explored or not.</param>
    /// <param name="LastReadAt">When the Person last opened a topic in it. Empty when they never have.</param>
    /// <param name="Cost">What it has cost in all, every Person's requests in it, as on the journey's Costs.</param>
    /// <param name="YourCost">The Person's own requests in it.</param>
    public record JourneyPart(
        Guid Id, string Name, Subject? Subject, DateTime StartedAt,
        [property: JsonConverter(typeof(CamelCaseEnum<StartWay>))] StartWay Began, IReadOnlyList<string> Sources,
        DateTime? ArchivedAt, [property: JsonConverter(typeof(CamelCaseEnum<Sharing>))] Sharing Sharing, int Explored, int OnMap,
        DateTime? LastReadAt, CostView Cost, CostView YourCost);

    /// <summary>Another Person's journey, with only what the asking Person did in it.</summary>
    /// <param name="Name">The name of its Start.</param>
    /// <param name="LastReadAt">When the Person last opened a topic in it. Empty when they only asked.</param>
    /// <param name="YourCost">The Person's own requests in it, never the journey's whole cost.</param>
    public record SharedPart(Guid Id, string Name, OwnerView Owner, DateTime? LastReadAt, CostView YourCost);

    /// <summary>The Person's own requests, everywhere, as on the Costs page.</summary>
    /// <param name="Total">Equals <c>total</c> of <c>GET /api/me/costs</c>.</param>
    /// <param name="ThisMonth">Since the start of this calendar month in UTC, as providers bill and as the Costs page counts.</param>
    /// <param name="Months">The past 12 months in the time zone, this one last, months with nothing included.</param>
    /// <param name="Kinds">Each kind of request's share, the dearest first.</param>
    /// <param name="DeletedJourneys">
    /// Requests in journeys that have since been deleted, or that the Person may no longer read, whose names aren't given.
    /// </param>
    /// <param name="NoJourney">
    /// Calls made for no journey: Retries and checks of a provider out of credit, and Pictures named before a journey began.
    /// A Picture's naming counts here even once its journey is deleted.
    /// </param>
    public record SpendingPart(
        CostView Total, CostView ThisMonth, IReadOnlyList<MonthPart> Months, IReadOnlyList<KindCostView> Kinds,
        IReadOnlyList<ModelCostView> Models, CostView DeletedJourneys, CostView NoJourney);

    /// <param name="Month">As yyyy-MM, in the overview's time zone.</param>
    public record MonthPart(string Month, CostView Cost);

    /// <summary>Counts for all time.</summary>
    /// <param name="Journeys">The Person's own, archived included.</param>
    /// <param name="Explored">Topics with text across their own journeys.</param>
    /// <param name="SharedWithYou">As many as <see cref="Shared"/> lists.</param>
    /// <param name="DaysReadOn">The days they opened a topic on, in any journey they may still read, ever.</param>
    public record TotalsPart(int Journeys, int Archived, int Explored, int SharedWithYou, int DaysReadOn);

    /// <summary>The overview of a Person's journeys, with days and months counted in the time zone.</summary>
    public static async Task<PersonOverview> FindAsync(
        LapillosDb db, Guid personId, TimeZoneInfo zone, DateTime now, CancellationToken ct = default)
    {
        // Every query reads one snapshot, so a call recorded meanwhile can't count in one part and not another. A deferred
        // transaction only reads, and keeps no writer waiting.
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var snapshot = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: true);
            await db.Database.UseTransactionAsync(snapshot, ct);
            try
            {
                return await ReadAsync(db, personId, zone, now, ct);
            }
            finally
            {
                await db.Database.UseTransactionAsync(null, CancellationToken.None);
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private static async Task<PersonOverview> ReadAsync(
        LapillosDb db, Guid personId, TimeZoneInfo zone, DateTime now, CancellationToken ct)
    {
        var own = await db.Journeys.AsNoTracking().Where(j => j.OwnerId == personId)
            .OrderByDescending(j => j.StartedAt).ThenBy(j => j.Id)
            .Select(j => new
            {
                j.Id,
                j.Concepts.First(c => c.Parent == null).Name,
                j.Subject,
                j.StartedAt,
                j.Began,
                j.Sources,
                j.ArchivedAt,
                j.Sharing,
                Explored = j.Concepts.Count(c => c.ExploredAt != null),
                OnMap = j.Concepts.Count,
                LastReadAt = j.Visits.Where(v => v.PersonId == personId).Max(v => (DateTime?)v.At),
            })
            .ToListAsync(ct);
        var shared = await db.Journeys.AsNoTracking()
            .Where(j => j.OwnerId != personId && j.Sharing != Sharing.Private)
            .Where(j => j.Visits.Any(v => v.PersonId == personId)
                || db.ModelCalls.Any(c => c.JourneyId == j.Id && c.PersonId == personId))
            .Select(j => new
            {
                j.Id,
                j.Concepts.First(c => c.Parent == null).Name,
                j.OwnerId,
                LastReadAt = j.Visits.Where(v => v.PersonId == personId).Max(v => (DateTime?)v.At),
            })
            .ToListAsync(ct);
        var owners = await JourneyAccessRules.NamesAsync(db, shared.Select(s => s.OwnerId), ct);

        var costs = await Lapillos.Spending.ForPersonOverviewAsync(db, personId, now, zone, ct);
        // Counted a day at a time as they come, as a library can hold many thousands of Visits.
        var visitsByDay = new Dictionary<string, int>(StringComparer.Ordinal);
        await foreach (var at in db.Journeys.AsNoTracking().ReadableBy(personId).SelectMany(j => j.Visits)
            .Where(v => v.PersonId == personId).Select(v => v.At).AsAsyncEnumerable().WithCancellation(ct))
        {
            string day = JourneyOverview.DayOf(at, zone);
            visitsByDay[day] = visitsByDay.GetValueOrDefault(day) + 1;
        }

        var (firstDay, today) = DaysBefore(now, zone);

        List<JourneyPart> journeys = [.. own.Select(j => new JourneyPart(
            j.Id, j.Name, j.Subject, j.StartedAt, j.Began.Way, j.Sources, j.ArchivedAt, j.Sharing, j.Explored, j.OnMap,
            j.LastReadAt, costs.ByJourney.GetValueOrDefault(j.Id) ?? CostView.None,
            costs.Yours.GetValueOrDefault(j.Id) ?? CostView.None))];
        List<SharedPart> theirs = [.. shared
            .Select(s => new SharedPart(
                s.Id, s.Name, new(s.OwnerId, owners.GetValueOrDefault(s.OwnerId, "")), s.LastReadAt,
                costs.Yours.GetValueOrDefault(s.Id) ?? CostView.None))
            .OrderByDescending(s => s.LastReadAt).ThenBy(s => s.Name, StringComparer.CurrentCulture).ThenBy(s => s.Id)];

        return new(
            zone.Id,
            journeys,
            theirs,
            costs.Spending,
            [.. visitsByDay
                .Where(d => string.CompareOrdinal(d.Key, firstDay) >= 0 && string.CompareOrdinal(d.Key, today) <= 0)
                .OrderBy(d => d.Key, StringComparer.Ordinal)
                .Select(d => new JourneyOverview.DayPart(d.Key, d.Value))],
            new(journeys.Count, journeys.Count(j => j.ArchivedAt is not null), journeys.Sum(j => j.Explored), theirs.Count, visitsByDay.Count));
    }

    /// <summary>
    /// The first and last of the past <see cref="DaysShown"/> days, today the last, as yyyy-MM-dd, counted on the calendar in
    /// the time zone.
    /// </summary>
    public static (string First, string Today) DaysBefore(DateTime now, TimeZoneInfo zone)
    {
        var today = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(now, DateTimeKind.Utc), zone).Date;
        return (today.AddDays(1 - DaysShown).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }

    /// <summary>The past <see cref="MonthsShown"/> months in the time zone, as yyyy-MM, this one last.</summary>
    public static IReadOnlyList<string> MonthsBefore(DateTime now, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(now, DateTimeKind.Utc), zone);
        var thisMonth = new DateTime(local.Year, local.Month, 1, 0, 0, 0, DateTimeKind.Unspecified);
        return [.. Enumerable.Range(0, MonthsShown).Reverse()
            .Select(back => thisMonth.AddMonths(-back).ToString("yyyy-MM", CultureInfo.InvariantCulture))];
    }

    /// <summary>The month a moment falls in, in the time zone, as yyyy-MM.</summary>
    public static string MonthOf(DateTime at, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(at, DateTimeKind.Utc), zone).ToString("yyyy-MM", CultureInfo.InvariantCulture);
}
