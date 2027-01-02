using System.Text;

namespace Lapillos.Tests;

public class JourneyMarkdownTests
{
    [Fact]
    public void Walks_whole_branches_and_keeps_citations_local_to_each_section()
    {
        var wiki = new JourneyExport.PassagePart(1, WikipediaSource.Id, "Lava [rock]", null, "", default,
            Link: "https://en.wikipedia.org/wiki/Lava_(rock)");
        var zotero = new JourneyExport.PassagePart(2, ZoteroSource.Id, "Book", null, "", default, Handle: "smith:2020");
        var section = new JourneyExport.SectionPart(0,
            "Lava.[1] A book. [2]\n\n```mermaid title\nflowchart LR\nA[1] --> B\n```", "", default, default, null,
            [], [wiki, zotero], new("Picture", "", 0, 0, null, "", ""), default,
            Media: [new("Audio", "", 0, 0, null, "", "")]);
        var more = section with
        {
            Text = "### Question\n\nAgain.[1] Code: `[1]`\n\n# Fake\n\n    ```abc\nxyz```\n\n```",
            Passages = [zotero with { Number = 1, Handle = "bad]key" }],
        };
        var start = new JourneyExport.ConceptPart("a", "Start", "", null, default, 0, 0, default, "",
            default, null, null, [section, more]);
        var branch = start with { Id = "b", Name = "*Branch*", ParentId = "a", Side = 1, Sections = [] };
        using var export = new JourneyExport("", 0, default,
            new(Guid.Empty, "Start", default, default, null, true, null, true),
            [start, branch, branch with { Id = "c", Name = "Last" }, branch with { Id = "d", Name = "Child", ParentId = "b" }],
            [new("link", "a", "b", "", "", default)], [],
            Assets: [new("pic", AssetKind.Image, default, "[Photo]", "", 0, 0, default, ["b"], null)]);

        string text = Encoding.UTF8.GetString(JourneyMarkdown.Write(export)).ReplaceLineEndings("\n");
        Assert.Contains("Lava.[^1] A book. [@smith:2020]", text);
        Assert.Contains(@"[^1]: [Lava \[rock\]](<https://en.wikipedia.org/wiki/Lava_(rock)>)", text);
        Assert.Contains("Again.[^2] Code: `[1]`", text);
        Assert.Contains("[^2]: Book", text);
        Assert.Contains("```mermaid\nflowchart LR\nA[1] --> B\n```", text);
        Assert.Contains(@"\# Fake", text);
        Assert.Contains("Picture\n\nAudio", text);
        Assert.Contains("```\nabc\nxyz\n```", text);
        Assert.Contains(@"See also: \*Branch\*", text);
        Assert.Contains(@"\[Photo\]", text);
        Assert.Contains("See also: Start", text);
        Assert.Equal(["## Start", @"## \*Branch\*", "## Child", "## Last"],
            text.Split('\n').Where(line => line.StartsWith("## ", StringComparison.Ordinal)));
    }
}
