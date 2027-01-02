namespace Lapillos.Tests;

/// <summary>The dates a Timeline keeps as text (ADR 0037): what is one, which comes first, and which Eras overlap.</summary>
public sealed class EventDateTests
{
    [Theory]
    [InlineData("1841-03-04")]
    [InlineData("1841-03")]
    [InlineData("1841")]
    [InlineData("163X")]
    [InlineData("17XX")]
    [InlineData("1617~")]
    [InlineData("1617?")]
    [InlineData("1789/1801")]
    [InlineData("1789-04-30~/..")]
    [InlineData("1801-06/1801")]
    [InlineData("-0593~")]
    [InlineData("-0043-03-15")]
    [InlineData("0000")]
    [InlineData("-01XX/0014")]
    // A leap day in the calendar the colonies kept, and in ours.
    [InlineData("1700-02-29")]
    [InlineData("2000-02-29")]
    public void A_date_is_kept_as_it_is_written(string text) => Assert.Equal(text, EventDate.From(text)?.Text);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("March 1841")]
    [InlineData("841")]
    [InlineData("1841-3-4")]
    [InlineData("1841-13")]
    [InlineData("1841-00")]
    [InlineData("1841-04-31")]
    [InlineData("1841-02-29")]
    [InlineData("2100-02-29")]
    [InlineData("18X1")]
    [InlineData("1XXX")]
    [InlineData("184X-03")]
    [InlineData("1801/1789")]
    [InlineData("1801-06/1801-05")]
    [InlineData("../1801")]
    [InlineData("1789/1801/1809")]
    [InlineData("1789/")]
    [InlineData("-0000")]
    [InlineData("1841\n")]
    [InlineData("１８４１")]
    public void What_is_no_date_or_cannot_be_is_refused(string? text) => Assert.Null(EventDate.From(text));

    [Fact]
    public void Dates_come_in_the_order_of_time_and_a_day_before_the_longer_time_it_begins()
    {
        string[] ordered = ["-01XX", "-0043-03-15", "0000", "0001", "16XX", "163X", "1630-01-02", "1841-03-04", "1841-03-04/1841-04-04", "1841-03-05", "1841-03-05/.."];

        Assert.Equal(ordered, ordered.Reverse().OrderBy(d => EventDate.From(d)!.Order is var (first, last) ? (first, d is "16XX" ? int.MinValue : last) : default));
    }

    [Theory]
    [InlineData("1789/1801", "1801/1809", false)]
    [InlineData("1789-04-30/1801-03-04", "1801-03-04/..", false)]
    [InlineData("1789/1801", "1801-03-04/1809", false)]
    [InlineData("17XX", "18XX", false)]
    [InlineData("1789/1801", "1850/1860", false)]
    [InlineData("1789/1801", "1800/1809", true)]
    [InlineData("1789/..", "1801/1809", true)]
    [InlineData("17XX", "175X", true)]
    [InlineData("1801", "1801", true)]
    [InlineData("1789-04-30/1801-03-04", "1801-03-03/..", true)]
    // One that isn't a stretch takes all its days, from the first.
    [InlineData("1700/1710", "17XX", true)]
    [InlineData("1861-01/1861-06", "1861", true)]
    [InlineData("1789/1801", "1801", false)]
    [InlineData("17XX/17XX", "17XX/17XX", true)]
    [InlineData("1801/1801", "1801/1801", true)]
    [InlineData("1991/..", "1991/..", true)]
    public void Eras_may_share_only_the_date_one_ends_on_and_the_next_starts_on(string first, string second, bool overlap) =>
        Assert.Equal(overlap, EventDate.From(first)!.Overlaps(EventDate.From(second)!));
}
