using System.Globalization;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>
/// What may be spent on writing in a day, in US dollars: by everyone together, <c>WritingLimit:DollarsPerDay</c>, and by
/// each Person, <c>WritingLimit:PerPerson:DollarsPerDay</c>. Neither is set unless whoever runs the server sets it.
/// </summary>
/// <param name="App">Nothing when the whole app has no Daily cap.</param>
/// <param name="PerPerson">Nothing when each Person has none.</param>
/// <param name="TimeZone">Whose midnight a day starts at, <c>WritingLimit:TimeZone</c>. UTC when left out.</param>
public sealed record DailyCapSettings(decimal? App, decimal? PerPerson, TimeZoneInfo? TimeZone = null)
{
    private const string AppKey = "WritingLimit:DollarsPerDay";
    private const string PersonKey = "WritingLimit:PerPerson:DollarsPerDay";
    private const string TimeZoneKey = "WritingLimit:TimeZone";

    public bool IsSet => App is not null || PerPerson is not null;

    /// <exception cref="SettingsException">An amount can't be read, or is nothing or less, or the time zone isn't one.</exception>
    public static DailyCapSettings Read(IConfiguration config)
    {
        List<string> problems = [];
        var settings = new DailyCapSettings(AmountIn(config, AppKey, problems), AmountIn(config, PersonKey, problems), ZoneIn(config, problems));
        return problems.Count > 0 ? throw new SettingsException(problems) : settings;
    }

    /// <summary>
    /// The models that may be asked with no price set, whose calls would count as nothing, so that a cap would never be
    /// reached. One for each, saying what to set.
    /// </summary>
    /// <param name="models">Each provider and model that this server may ask.</param>
    public IEnumerable<string> UnpricedProblems(
        IEnumerable<(string Provider, string Model)> models, ModelPrices prices, DateTime now) =>
        !IsSet
            ? []
            : models.Distinct().Where(m => prices.For(m.Provider, m.Model, now) is null).Select(m =>
                $"{(App is not null ? AppKey : PersonKey)} is set, but {m.Provider}'s model {m.Model} has no price, so what it costs " +
                $"can't be counted. Set Prices:{m.Model}:Input and Prices:{m.Model}:Output, in US dollars for a million tokens, or " +
                $"{m.Provider}:Prices:Input and {m.Provider}:Prices:Output, which price every model of {m.Provider}'s alike.");

    private static TimeZoneInfo? ZoneIn(IConfiguration config, List<string> problems)
    {
        // The web app is told its name, and browsers know only IANA names.
        string? typed = config[TimeZoneKey]?.Trim();
        if (JourneyOverview.ZoneOf(typed) is { HasIanaId: true } zone)
        {
            return zone;
        }

        problems.Add($"{TimeZoneKey} is \"{typed}\", which isn't the IANA name of a time zone this server knows. Set one such as America/New_York, or leave it out for UTC.");
        return null;
    }

    private static decimal? AmountIn(IConfiguration config, string key, List<string> problems)
    {
        if (config[key] is not { } typed || string.IsNullOrWhiteSpace(typed))
        {
            return null;
        }

        if (decimal.TryParse(typed, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite,
                CultureInfo.InvariantCulture, out decimal amount) && amount > 0)
        {
            return amount;
        }

        problems.Add($"{key} is \"{typed}\". Set it to an amount in US dollars above 0, such as 5 or 0.50, or leave it out for no cap.");
        return null;
    }
}

/// <summary>A Daily cap that has been reached, and what the reader is told.</summary>
/// <param name="Code"><see cref="WritingLimitCodes.PersonDailyCap"/> or <see cref="WritingLimitCodes.AppDailyCap"/>.</param>
/// <param name="ResetsAt">When writing starts again: the next midnight in the Daily cap's time zone, as a moment in UTC.</param>
public record DailyCapReached(string Code, string Message, DateTime ResetsAt);

/// <summary>A Daily cap as one Person sees it.</summary>
/// <param name="Amount">What they may spend in a day, in US dollars, or nothing when only the whole app has a cap.</param>
/// <param name="Reached">The <c>code</c> their next request that writes would be refused with, or nothing while they may write.</param>
/// <param name="ResetsAt">When today ends: the next midnight in the Daily cap's time zone, as a moment in UTC.</param>
public record DailyCapView(decimal? Amount, string? Reached, DateTime ResetsAt);

/// <summary>The Daily caps as an admin sees them.</summary>
/// <param name="Amount">What everyone together may spend in a day, in US dollars, or nothing when the app has no cap.</param>
/// <param name="PerPerson">What each Person may spend in a day, or nothing when they have none.</param>
/// <param name="Reached">Whether the whole app has reached its cap, so that nobody can write.</param>
/// <param name="ResetsAt">When today ends: the next midnight in the Daily cap's time zone, as a moment in UTC.</param>
public record AppDailyCapView(decimal? Amount, decimal? PerPerson, bool Reached, DateTime ResetsAt);

/// <summary>
/// Stops writing for the day once what it has cost, by the Model Calls recorded since midnight, reaches a Daily cap.
/// It is asked before a request writes, so what is being written when a cap is reached is finished, and the day may
/// end a little over it. Counted from the database each time, so a restart forgets nothing.
/// </summary>
public class DailyCap(DailyCapSettings settings, IServiceScopeFactory scopes, TimeProvider time)
{
    /// <summary>Whose midnight a day starts at, for what today has cost too, so that it is what a cap counts.</summary>
    public TimeZoneInfo TimeZone { get; } = settings.TimeZone ?? TimeZoneInfo.Utc;

    /// <summary>
    /// The day a moment falls on in a time zone: its first moment, and the next day's, both in UTC. A day is 23 or 25 hours
    /// long when the clocks change.
    /// </summary>
    public static (DateTime Start, DateTime End) DayOf(DateTime now, TimeZoneInfo zone)
    {
        var date = TimeZoneInfo.ConvertTimeFromUtc(now, zone).Date;
        return (StartOf(date, zone), StartOf(date.AddDays(1), zone));
    }

    private static DateTime StartOf(DateTime date, TimeZoneInfo zone)
    {
        // Where the clocks go forward at midnight, the day starts at the first time there is.
        while (zone.IsInvalidTime(date))
        {
            date = date.AddMinutes(1);
        }

        // Where they go back over midnight, there are two, and the day starts at the first.
        var offset = zone.IsAmbiguousTime(date) ? zone.GetAmbiguousTimeOffsets(date).Max() : zone.GetUtcOffset(date);
        return DateTime.SpecifyKind(date - offset, DateTimeKind.Utc);
    }

    /// <summary>The Daily cap that stops this Person writing now, their own before the app's, or nothing when they may.</summary>
    public async Task<DailyCapReached?> ReachedAsync(Guid personId, CancellationToken ct = default, decimal pending = 0)
    {
        if (!settings.IsSet)
        {
            return null;
        }

        await using var scope = scopes.CreateAsyncScope();
        return await ReachedAsync(scope.ServiceProvider.GetRequiredService<LapillosDb>(), personId, ct, pending);
    }

    /// <summary>The Daily cap as this Person sees it, or nothing when the server has none.</summary>
    public async Task<DailyCapView?> ViewAsync(LapillosDb db, Guid personId, CancellationToken ct) =>
        settings.IsSet
            ? new(settings.PerPerson, (await ReachedAsync(db, personId, ct))?.Code, ResetsAt(Now))
            : null;

    /// <summary>The Daily caps as an admin sees them, or nothing when the server has none.</summary>
    /// <param name="today">What everyone's requests have cost today.</param>
    public AppDailyCapView? ViewForAdmin(CostView today) =>
        settings.IsSet ? new(settings.App, settings.PerPerson, today.Cost >= settings.App, ResetsAt(Now)) : null;

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private DateTime ResetsAt(DateTime now) => DayOf(now, TimeZone).End;

    /// <summary>When writing starts again, as the reader is told: whose midnight, as it may not be theirs.</summary>
    private string Midnight => TimeZone.Id == TimeZoneInfo.Utc.Id ? "midnight UTC" : $"midnight, {TimeZone.Id.Replace('_', ' ')} time";

    private async Task<DailyCapReached?> ReachedAsync(LapillosDb db, Guid personId, CancellationToken ct, decimal pending = 0)
    {
        var (start, end) = DayOf(Now, TimeZone);
        var today = db.ModelCalls.Where(c => c.At >= start);
        if (settings.PerPerson is { } own && await today.Where(c => c.PersonId == personId).SumAsync(c => c.Cost ?? 0, ct) + pending >= own)
        {
            return new(WritingLimitCodes.PersonDailyCap,
                $"You have reached what you may spend on writing in a day. You can write again after {Midnight}.", end);
        }

        return settings.App is { } all && await today.SumAsync(c => c.Cost ?? 0, ct) + pending >= all
            ? new(WritingLimitCodes.AppDailyCap,
                $"Lapillos has reached what it may spend on writing in a day, for everyone. Writing starts again after {Midnight}.",
                end)
            : null;
    }
}
