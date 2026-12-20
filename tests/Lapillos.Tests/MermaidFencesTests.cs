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
    public void Other_code_is_not_a_diagram(string markdown) => Assert.Empty(Diagrams(markdown));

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
