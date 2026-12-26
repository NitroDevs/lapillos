using System.Xml.Linq;

namespace Lapillos.Tests;

public sealed class DiagramSvgTests
{
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";

    private static XElement Drawing() => new(Svg + "svg",
        new XAttribute("width", "4096"), new XAttribute("height", "28.5"),
        new XElement(Svg + "path", new XAttribute("fill", "none"), new XAttribute("stroke", "#252b29")));

    [Fact]
    public async Task A_drawing_is_kept_to_show_again_and_the_oldest_goes_first()
    {
        const string text = "flowchart LR\nKept --> Shown";
        Diagrams.Keep(text, "<svg/>");
        // The same text by other line ends is the same Diagram.
        var shown = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.JsonHttpResult<string>>(
            await Diagrams.PreviewAsync(new(text.ReplaceLineEndings("\r\n")), default));
        Assert.Equal("<svg/>", shown.Value);

        for (int i = 0; i < Diagrams.MostKept; i++)
        {
            Diagrams.Keep($"one more {i}", "<svg/>");
        }

        Assert.False(Diagrams.IsKept(text));
        Assert.True(Diagrams.IsKept($"one more {Diagrams.MostKept - 1}"));
    }

    [Fact]
    public void Accepts_a_drawing_at_the_size_limit() => Assert.True(Diagrams.IsSupportedSvg(Drawing()));

    [Theory]
    [InlineData("script")]
    [InlineData("image")]
    [InlineData("foreignObject")]
    public void Rejects_forbidden_elements_even_when_nested(string name)
    {
        var svg = Drawing();
        svg.Add(new XElement(Svg + "g", new XElement(Svg + name)));
        Assert.False(Diagrams.IsSupportedSvg(svg));
    }

    [Fact]
    public void Rejects_a_drawing_element_in_another_namespace()
    {
        var svg = Drawing();
        svg.Add(new XElement(XNamespace.Get("urn:other") + "path"));
        Assert.False(Diagrams.IsSupportedSvg(svg));
    }

    [Theory]
    [InlineData("onload", "handler")]
    [InlineData("style", "fill:red")]
    [InlineData("{urn:other}fill", "#252b29")]
    [InlineData("fill", "url(https://example.invalid/paint.svg#colour)")]
    [InlineData("stroke", "url(https://example.invalid/paint.svg#colour)")]
    public void Rejects_forbidden_attributes_or_external_paint(string attribute, string value)
    {
        var svg = Drawing();
        svg.Element(Svg + "path")!.SetAttributeValue(attribute, value);
        Assert.False(Diagrams.IsSupportedSvg(svg));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("12px")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-1")]
    [InlineData("0")]
    [InlineData("4096.1")]
    public void Rejects_missing_invalid_or_oversized_dimensions(string? value)
    {
        foreach (string dimension in new[] { "width", "height" })
        {
            var svg = Drawing();
            svg.SetAttributeValue(dimension, value);
            Assert.False(Diagrams.IsSupportedSvg(svg));
        }
    }
}
