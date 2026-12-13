namespace Lapillos;

/// <summary>
/// Gives the same two passages for any Concept, without going online, so that the app can be tried and tested with
/// Wikipedia switched on. Chosen with the setting <c>Wikipedia:Scripted</c> set to <c>true</c>.
/// </summary>
public class ScriptedWikipedia : IWikipedia
{
    public const long Revision = 1;

    public Task<WikipediaFinding> FindAsync(string concept, string? start, string? question, CancellationToken ct) => Task.FromResult(new WikipediaFinding(
    [
        new(1, concept, null, $"A scripted passage that introduces {concept}. It stands in for Wikipedia's introduction.",
            Revision.ToString(), DateTime.UtcNow) { SourceId = WikipediaSource.Id },
        new(2, concept, "History", $"A second scripted passage, as if from the History section of the article on {concept}.",
            Revision.ToString(), DateTime.UtcNow) { SourceId = WikipediaSource.Id },
    ], ImageFile: "Scripted.png"));

    public Task<Asset?> ImageAsync(string fileName, string article, CancellationToken ct) => Task.FromResult<Asset?>(new(
        article, fileName, $"https://upload.wikimedia.org/{fileName}", 960, 640, "The scripted author", "CC BY-SA 4.0"));
}
