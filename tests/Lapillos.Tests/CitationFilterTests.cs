namespace Lapillos.Tests;

public class CitationFilterTests
{
    [Theory]
    [InlineData("Leaves are green.[1] Roots grow.[2]", "Leaves are green.[1] Roots grow.[2]")]
    [InlineData("Leaves are green.[7] Roots grow.", "Leaves are green. Roots grow.")]
    [InlineData("Leaves are green [7]. Roots grow.", "Leaves are green. Roots grow.")]
    [InlineData("Green.[1][7][2]", "Green.[1][2]")]
    [InlineData("Green.[2, 7, 1]", "Green.[2][1]")]
    [InlineData("Green.[1][1]", "Green.[1][1]")]
    [InlineData("Green.[ 7 ] Next.", "Green. Next.")]
    [InlineData("Green, as noted,[2] and wet.", "Green, as noted,[2] and wet.")]
    [InlineData("Green [7][2] and wet [7][8].", "Green [2] and wet.")]
    [InlineData("Green [7]and wet [7][8]too, **so [7]**.", "Green and wet too, **so**.")]
    public void Keeps_only_issued_numbers(string written, string expected) =>
        Assert.Equal(expected, Filter(written, [1, 2]));

    [Theory]
    [InlineData("Index it as arr[1] or arr[7].")]
    [InlineData("Write `x = [7]` to make a list.")]
    [InlineData("A list:\n\n```\nx = [7]\ny = [1, 9]\n```\n\nDone.")]
    [InlineData("Not a citation: [1234] or [a] or [7 b] or [].")]
    [InlineData("A link [text](https://example.com) stays text for the browser to deal with.")]
    [InlineData("Unfinished at the end.[1")]
    public void Leaves_what_is_not_a_citation(string written) =>
        Assert.Equal(written, Filter(written, [1, 2]));

    [Fact]
    public void One_citation_of_several_can_be_taken_out()
    {
        int at = 0;

        Assert.Equal("Green.[1] Wet [2]. `a [1]`", CitationFilter.Rewrite("Green.[1] Wet [1][2].[2] `a [1]`", n => ++at is 2 or 4 ? "" : $"[{n}]"));
        Assert.Equal(4, at);
        Assert.Equal([1, 2], CitationFilter.NumbersIn("Green.[2][1] `a [3]`"));
    }

    [Fact]
    public void Without_passages_every_citation_goes() =>
        Assert.Equal("Green. Roots grow.", Filter("Green.[1] Roots grow [2].", []));

    [Theory]
    [InlineData("Leaves are green.[1] Roots grow [7]. Stems hold,[2, 9] and `a[7]` stays.[9]\n\n```\n[7]\n```")]
    [InlineData("Ends with a space then a citation [7]")]
    [InlineData("Many spaces before      [7] and   [1].")]
    [InlineData("One after another   [7][8][1][7][2] and [7][8].")]
    [InlineData("Close up [7]to [7][8]words.")]
    public void Streaming_gives_the_same_text_as_all_at_once(string written)
    {
        string whole = Filter(written, [1, 2]);
        for (int size = 1; size < 6; size++)
        {
            var filter = new CitationFilter([1, 2]);
            string streamed = string.Concat(written.Chunk(size).Select(c => filter.Add(new string(c)))) + filter.Finish();
            Assert.Equal(whole, streamed);
        }
    }

    [Fact]
    public void Holds_back_only_what_could_still_be_a_citation()
    {
        var filter = new CitationFilter([1]);

        Assert.Equal("Leaves are green.", filter.Add("Leaves are green.[1"));
        Assert.Equal("[1] Roots", filter.Add("] Roots "));
        Assert.Equal(" grow.", filter.Add("grow."));
        Assert.Equal("", filter.Finish());
    }

    [Fact]
    public void Reports_the_numbers_cited()
    {
        var filter = new CitationFilter([1, 2, 3]);
        filter.Add("Green.[3] Wet.[1][9]");
        filter.Finish();

        Assert.Equal([1, 3], filter.Cited);
    }

    [Theory]
    [InlineData("Leaves are green.[1] Roots grow.[2][3]", "Leaves are green. Roots grow.")]
    [InlineData("Index arr[1] stays.", "Index arr[1] stays.")]
    public void Strip_takes_citations_out(string text, string expected) =>
        Assert.Equal(expected, CitationFilter.Strip(text));

    private static string Filter(string text, int[] issued)
    {
        var filter = new CitationFilter(issued);
        return filter.Add(text) + filter.Finish();
    }
}
