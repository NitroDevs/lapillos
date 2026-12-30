namespace Lapillos;

/// <summary>
/// Gives the same two passages for any Concept, without going online, so that the app can be tried and tested with
/// Wikipedia switched on. Chosen with the setting <c>Wikipedia:Scripted</c> set to <c>true</c>.
/// </summary>
public class ScriptedWikipedia : IWikipedia
{
    public Task<bool?[]> LinksAsync(IReadOnlyList<string> names, CancellationToken ct) =>
        Task.FromResult(Enumerable.Range(0, names.Count - 1).Select(i => (bool?)(i % 2 == 0)).ToArray());

    public const long Revision = 1;

    public Task<WikipediaFinding> FindAsync(string concept, string? start, string? question, CancellationToken ct, ChooseArticle? choose = null) => Task.FromResult(new WikipediaFinding(
    [
        new(1, concept, null, $"A scripted passage that introduces {concept}. It stands in for Wikipedia's introduction.",
            Revision.ToString(), DateTime.UtcNow) { SourceId = WikipediaSource.Id },
        new(2, concept, "History", $"A second scripted passage, as if from the History section of the article on {concept}.",
            Revision.ToString(), DateTime.UtcNow) { SourceId = WikipediaSource.Id },
    ], ImageFile: "Scripted.png"));

    public Task<Asset?> ImageAsync(string fileName, string article, CancellationToken ct) => Task.FromResult<Asset?>(new(
        article, fileName, $"https://upload.wikimedia.org/{fileName}", 960, 640, "The scripted author", "CC BY-SA 4.0"));

    /// <summary>One recording, as if the article played a sound.</summary>
    public Task<IReadOnlyList<Asset>> MediaAsync(string article, CancellationToken ct) => Task.FromResult<IReadOnlyList<Asset>>(
    [
        new(article, "Scripted.ogg", "https://upload.wikimedia.org/Scripted.ogg", 0, 0, "The scripted recordist", "CC BY-SA 4.0")
        {
            Kind = AssetKind.Audio,
            MediaType = "audio/ogg",
        },
    ]);
}
