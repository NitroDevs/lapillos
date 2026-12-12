namespace Lapillos;

/// <summary>
/// Gives the same two passages for any Concept, without going online, so that the app can be tried and tested with
/// a Zotero library. Chosen with the setting <c>Zotero:Scripted</c> set to <c>true</c>.
/// </summary>
public class ScriptedZotero : IZotero
{
    public const string ItemKey = "SCRIPTED";
    public const string CitationKey = "scripted2026";

    public Task<ZoteroFinding> FindAsync(string concept, string? question, CancellationToken ct) => Task.FromResult(new ZoteroFinding(
    [
        new(1, $"A scripted paper on {concept}", "Abstract",
            $"A scripted abstract about {concept}. It stands in for a paper in your Zotero library.", 1, DateTime.UtcNow)
        {
            Source = Source.Zotero, ItemKey = ItemKey, CitationKey = CitationKey, Reference = "Scripted, 2026",
        },
        new(2, $"A scripted paper on {concept}", "Full text",
            $"A scripted part of the paper's text about {concept}, as if from its PDF.", 1, DateTime.UtcNow)
        {
            Source = Source.Zotero, ItemKey = ItemKey, CitationKey = CitationKey, Reference = "Scripted, 2026",
        },
    ]));
}
