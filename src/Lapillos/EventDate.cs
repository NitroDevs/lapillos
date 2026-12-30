using System.Globalization;
using System.Text.RegularExpressions;

namespace Lapillos;

/// <summary>
/// When a <see cref="DatedEvent"/> happened or an <see cref="Era"/> ran, read from the text it is kept as: a small part of
/// EDTF, the extended form of ISO 8601 for dates that aren't known to the day (ADR 0037). A day <c>1841-03-04</c>, a month
/// <c>1841-03</c>, a year <c>1841</c>, a decade <c>163X</c> or a century <c>17XX</c>, each with <c>~</c> after it for about
/// or <c>?</c> for disputed, and a stretch from one to another, <c>1789/1801</c>, or still going on, <c>1789/..</c>. A year
/// before the common era is negative, with <c>0000</c> for 1 BCE.
/// </summary>
/// <remarks>
/// Nothing is turned from one calendar into another: the text says what the Source says. .NET's own dates start in the year
/// 1, so days are counted here.
/// </remarks>
public sealed partial record EventDate
{
    /// <summary>The longest text: two days before the common era, each about.</summary>
    public const int MaxLength = 25;

    public const string Problem =
        "Give a date as 1841-03-04, 1841-03, 1841, 163X for a decade or 17XX for a century, with ~ after it for about or ? for " +
        "disputed. Give a stretch as 1789/1801, or 1789/.. when it still goes on. Years before the common era are negative, " +
        "with 0000 for 1 BCE.";

    /// <summary>The last year a country still kept the Julian calendar, in which every fourth year is a leap year.</summary>
    private const int LastJulianYear = 1923;

    private EventDate(string text, Span start, Span end, bool isStretch) =>
        (Text, this.start, this.end, IsStretch) = (text, start, end, isStretch);

    /// <summary>One date as the days it may mean, first to last, each a number that only puts days in order.</summary>
    private readonly record struct Span(int First, int Last)
    {
        public static Span Open { get; } = new(int.MaxValue, int.MaxValue);
    }

    private readonly Span start;
    private readonly Span end;

    public string Text { get; }

    /// <summary>Whether it runs from one date to another, or is still going on.</summary>
    public bool IsStretch { get; }

    /// <summary>What puts dates in order: the first day it may mean, and then the last.</summary>
    public (int First, int Last) Order => (start.First, end.Last);

    /// <summary>
    /// Whether another that starts later starts before this one is over. The two may share the date one ends on and the other
    /// starts on, as 1789/1801 and 1801/1809 do.
    /// </summary>
    /// <remarks>A date that isn't a stretch, such as 17XX, takes all of its days, so it starts on the first of them.</remarks>
    public bool Overlaps(EventDate later)
    {
        int starts = later.IsStretch ? later.start.Last : later.start.First;
        return (start, end) == (later.start, later.end) || (IsStretch ? starts < end.First : starts <= end.Last);
    }

    /// <summary>The date the text gives, or nothing when it gives none, or one that can't be.</summary>
    public static EventDate? From(string? text)
    {
        if (text is null || text.Length > MaxLength)
        {
            return null;
        }

        string[] sides = text.Split('/');
        if (sides.Length > 2 || SpanOf(sides[0]) is not { } start)
        {
            return null;
        }

        if (sides.Length == 1)
        {
            return new(text, start, start, false);
        }

        // It ends no earlier than it starts, as far as the two say.
        return (sides[1] == ".." ? Span.Open : SpanOf(sides[1])) is { } end && end.Last >= start.First
            ? new(text, start, end, true)
            : null;
    }

    private static Span? SpanOf(string side)
    {
        if (Side().Match(side) is not { Success: true } match)
        {
            return null;
        }

        string sign = match.Groups["sign"].Value;
        string digits = match.Groups["year"].Value;
        int first = Number(digits.Replace('X', '0'));
        int last = Number(digits.Replace('X', '9'));
        if (sign.Length > 0)
        {
            // 0 is a year like any other, and has no negative. The later of two negative years is the smaller number.
            if (last == 0)
            {
                return null;
            }

            (first, last) = (-last, -first);
        }

        if (!match.Groups["month"].Success)
        {
            return new(DayOf(first, 1, 1), DayOf(last, 12, 31));
        }

        int month = Number(match.Groups["month"].Value);
        if (month is < 1 or > 12)
        {
            return null;
        }

        int days = DaysIn(first, month);
        if (!match.Groups["day"].Success)
        {
            return new(DayOf(first, month, 1), DayOf(first, month, days));
        }

        int day = Number(match.Groups["day"].Value);
        return day >= 1 && day <= days ? new(DayOf(first, month, day), DayOf(first, month, day)) : null;
    }

    private static int Number(string digits) => int.Parse(digits, CultureInfo.InvariantCulture);

    private static int DayOf(int year, int month, int day) => (((year * 12) + month - 1) * 31) + day - 1;

    /// <summary>29 February 1700 was a day in Boston and none in Paris, so a Source may give either calendar's.</summary>
    private static int DaysIn(int year, int month) => month switch
    {
        2 => year % 4 == 0 && (year <= LastJulianYear || year % 100 != 0 || year % 400 == 0) ? 29 : 28,
        4 or 6 or 9 or 11 => 30,
        _ => 31,
    };

    [GeneratedRegex(@"\A(?<sign>-?)(?:(?<year>[0-9]{4})(?:-(?<month>[0-9]{2})(?:-(?<day>[0-9]{2}))?)?|(?<year>[0-9]{3}X|[0-9]{2}XX))[~?]?\z")]
    private static partial Regex Side();
}
