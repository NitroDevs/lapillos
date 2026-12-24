namespace Lapillos.Tests;

/// <summary>
/// The server finds a Section's completed Mermaid fences as the web app does (src/web/src/mermaidFence.ts and its tests),
/// so that a Diagram a reader chooses there is the one the server keeps.
/// </summary>
public sealed class MermaidFencesTests
{
    private const string Flowchart = "flowchart LR\nA --> B";

    private static List<string> Diagrams(string markdown) => [.. MermaidFences.Find(markdown).Select(f => f.Text)];

    [Theory]
    [InlineData("```mermaid\nflowchart LR\nA --> B\n```", Flowchart)]
    [InlineData("~~~~mermaid\nflowchart LR\nA --> B\n~~~~", Flowchart)]
    [InlineData("```mermaid\r\nflowchart LR\r\nA --> B\r\n```\r\n", "flowchart LR\r\nA --> B")]
    [InlineData("```mermaid\rflowchart LR\rA --> B\r```", "flowchart LR\rA --> B")]
    // A blank line inside a list item's fence keeps what is past the item's indent.
    [InlineData("- ~~~mermaid\n  flowchart LR\n      \n  A --> B\n  ~~~", "flowchart LR\n    \nA --> B")]
    public void A_closed_Mermaid_fence_gives_its_diagram_text(string markdown, string diagram) =>
        Assert.Equal([diagram], Diagrams(markdown));

    [Theory]
    [InlineData("``` mermaid\nflowchart LR\nA --> B\n```")]
    [InlineData("```mermaid\nflowchart LR\nA --> B\n`````\n\nAfter")]
    [InlineData("  ```mermaid\n  flowchart LR\n  A --> B\n  ```")]
    public void CommonMarks_info_strings_and_closing_fences_are_followed(string markdown) =>
        Assert.Equal([Flowchart], Diagrams(markdown));

    [Theory]
    [InlineData("- Item\n\n  ```mermaid\n  flowchart LR\n  A --> B\n  ```\n- Next")]
    [InlineData("> ```mermaid\n> flowchart LR\n> A --> B\n> ```")]
    [InlineData("1. One\n2. ```mermaid\n   flowchart LR\n   A --> B\n   ```\n3. Three")]
    public void Fences_inside_lists_and_quotes_lose_their_containers_indentation(string markdown) =>
        Assert.Equal([Flowchart], Diagrams(markdown));

    [Theory]
    [InlineData("```mermaid\ntimeline\n235 : An event")]
    [InlineData("```mermaid\ntimeline\n235 : An event\n\n\n")]
    // Four spaces make a line of text, not a closing fence.
    [InlineData("```mermaid\nflowchart LR\nA --> B\n    ```")]
    [InlineData("```mermaid\nflowchart LR\nA --> B\n~~~")]
    [InlineData("````mermaid\nflowchart LR\nA --> B\n```")]
    [InlineData("- Item\n\n  ```mermaid\n  flowchart LR\n  A --> B\n- Next")]
    // A quote's fence is ended by a line outside the quote.
    [InlineData("> ```mermaid\nflowchart LR\n> A --> B\n> ```")]
    public void An_unclosed_fence_stays_source(string markdown) => Assert.Empty(Diagrams(markdown));

    [Theory]
    [InlineData("```js\nconst a = 1;\n```")]
    [InlineData("    flowchart LR\n    A --> B")]
    [InlineData("```Mermaid\nflowchart LR\n```")]
    // An escaped ampersand starts no character reference.
    [InlineData("```m\\&#101;rmaid\nflowchart LR\n```")]
    // Whitespace from a reference before the language leaves it empty.
    [InlineData("```&Tab;mermaid\nflowchart LR\nA --> B\n```")]
    // A list can't start at any number straight after indented code.
    [InlineData("    code\n2. ~~~mermaid\n   flowchart LR\n   A --> B\n   ~~~")]
    public void Other_code_is_not_a_diagram(string markdown) => Assert.Empty(Diagrams(markdown));

    [Theory]
    // An HTML block holds what looks like a fence, and the one after it is the Diagram.
    [InlineData("<!--\n~~~mermaid\n-->\n\n~~~mermaid\nflowchart LR\nA --> B\n~~~")]
    // A setext heading ends its paragraph, so a list after it may start at any number.
    [InlineData("Title\n===\n2. ```mermaid\n   flowchart LR\n   A --> B\n   ```")]
    // The info string's character references are read.
    [InlineData("```m&#101;rmaid\nflowchart LR\nA --> B\n```")]
    [InlineData("```mermaid\u00a0\nflowchart LR\nA --> B\n```")]
    // HTML5's references for whitespace end the language as the whitespace itself would.
    [InlineData("```mermaid&Tab;extra\nflowchart LR\nA --> B\n```")]
    [InlineData("```mermaid&ThickSpace;\nflowchart LR\nA --> B\n```")]
    [InlineData("```mermaid&NewLine;\nflowchart LR\nA --> B\n```")]
    // A blank line of four spaces is still blank, so the list after it may start at any number.
    [InlineData("Text\n    \n2. ```mermaid\n   flowchart LR\n   A --> B\n   ```")]
    // A list after a quote may start at any number, as it breaks into no paragraph of its own container.
    [InlineData("> A quote.\n2. ```mermaid\n   flowchart LR\n   A --> B\n   ```")]
    // A heading ends the list above it, which no lazy line continues.
    [InlineData("- a\n# H\n~~~mermaid\nflowchart LR\nA --> B\n~~~")]
    // A list item that began empty ends at a blank line.
    [InlineData("-\n\n  ~~~mermaid\n  flowchart LR\n  A --> B\n  ~~~")]
    // A tab partly read by a list item is put back when the line turns out not to be its quote's.
    [InlineData("- > text\n\t~~~mermaid\n\tflowchart LR\n\tA --> B\n\t~~~")]
    // Tag names that only begin like script or pre open a type 7 HTML block, which can't interrupt a paragraph and ends at a blank line.
    [InlineData("<pre-custom>\n\n~~~mermaid\nflowchart LR\nA --> B\n~~~")]
    [InlineData("<script-box>\n\n~~~mermaid\nflowchart LR\nA --> B\n~~~")]
    // A list of another type still starts a new list, so the fence is the new item's.
    [InlineData("- a\n2. ~~~mermaid\n   flowchart LR\n   A --> B\n   ~~~")]
    public void Blocks_around_a_fence_and_its_info_string_are_read_as_CommonMark_reads_them(string markdown) =>
        Assert.Equal([Flowchart], Diagrams(markdown));

    // A no-break space isn't blank, so the list item's fence ends at it, unclosed.
    [Fact]
    public void Only_spaces_and_tabs_are_blank() => Assert.Empty(Diagrams("- a\n\n  ```mermaid\n\u00a0\n  flowchart LR\n  ```"));

    [Fact]
    public void Blocks_nested_past_the_limit_are_read_as_text_and_a_long_text_is_read_quickly()
    {
        string deep = string.Concat(Enumerable.Repeat("> ", MermaidFences.MaxDepth + 1)) + "```mermaid\nflowchart LR\n```";
        Assert.Empty(Diagrams(deep));
        // Blocks a line doesn't match are closed, so they don't count toward the limit for the blocks it opens.
        Assert.Equal([Flowchart], Diagrams(string.Concat(Enumerable.Repeat("- ", MermaidFences.MaxDepth)) + "x\n> ~~~mermaid\n> flowchart LR\n> A --> B\n> ~~~"));

        // Thirty thousand items inside one another, then a hundred thousand blank lines.
        string huge = string.Concat(Enumerable.Repeat("- ", 30_000)) + "x" + new string('\n', 100_000) + "```mermaid\nflowchart LR\nA --> B\n```";
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var found = MermaidFences.Find(huge);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(5), $"Reading took {timer.Elapsed}.");
        Assert.Equal([Flowchart], found.Select(f => f.Text));

        Assert.Throws<OperationCanceledException>(() => MermaidFences.Find(huge, new CancellationToken(canceled: true)));
    }

    [Fact]
    public void Identical_fences_are_told_apart_by_where_they_start()
    {
        const string fence = "```mermaid\nflowchart LR\nA --> B\n```";
        string markdown = $"Before\n\n{fence}\n\nBetween\n\n> {fence.Replace("\n", "\n> ", StringComparison.Ordinal)}";

        var found = MermaidFences.Find(markdown);

        Assert.Equal([Flowchart, Flowchart], found.Select(f => f.Text));
        Assert.Equal([8, markdown.IndexOf("> ```", StringComparison.Ordinal) + 2], found.Select(f => f.At));
        Assert.All(found, f => Assert.StartsWith("```mermaid", markdown[f.At..], StringComparison.Ordinal));
    }
}
