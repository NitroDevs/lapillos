namespace Lapillos;

/// <summary>English Wikipedia as a Source, through <see cref="IWikipedia"/>. Always switched on.</summary>
public sealed class WikipediaSource(IWikipedia wikipedia) : IMediaSource
{
    public const string Id = "wikipedia";

    public static SourceManifest Manifest { get; } = new(
        Id, "Wikipedia", "Wikipedia", [SourceRole.Complements], [Presentation.Prose, Presentation.Image],
        [WikipediaClient.Host], WikipediaClient.ImageHosts, new(DataKind.Public, ToModel.Text, SourceHosting.Anywhere),
        $"Text from Wikipedia, {WikipediaClient.Licence}.", WikipediaClient.SearchWait + ArticleChoice.Wait + TimeSpan.FromSeconds(2), Concurrency: 1)
    {
        // The revision that was read, so that a citation leads to exactly that text.
        Link = p => long.TryParse(p.Locator, out long revision) ? WikipediaClient.RevisionUrl(revision) : WikipediaClient.ArticleUrl(p.Title),
        Licence = _ => WikipediaClient.Licence,
        LegacyName = "Wikipedia",
    };

    SourceManifest ISource.Manifest => Manifest;

    public async Task<SourceFinding> FindAsync(SourceQuery query, CancellationToken ct)
    {
        var found = await wikipedia.FindAsync(query.Concept, query.Start, query.Question, ct, ArticleChoice.For(query));
        return new(found.Passages, found.Failure, found.ImageFile);
    }

    public async Task<Asset?> AssetAsync(SourceFinding finding, CancellationToken ct) =>
        finding is { MediaKey: { } file, Passages: [var first, ..] } ? await wikipedia.ImageAsync(file, first.Title, ct) : null;

    public async Task<IReadOnlyList<Asset>> MediaAsync(SourceFinding finding, CancellationToken ct) =>
        finding is { Passages: [var first, ..] } ? await wikipedia.MediaAsync(first.Title, ct) : [];
}

/// <summary>The reader's Zotero library as a Source, through <see cref="IZotero"/>. On only when a library is set.</summary>
public sealed class ZoteroSource(IZotero zotero) : ISource
{
    public const string Id = "zotero";

    public static SourceManifest Manifest { get; } = new(
        Id, "Your Zotero library", "the reader's own library of papers and books, through Zotero", [SourceRole.Complements],
        [Presentation.Prose], [], [], new(DataKind.Personal, ToModel.Text, SourceHosting.Anywhere), null, TimeSpan.FromSeconds(3),
        Concurrency: 4)
    {
        PromptLabel = p =>
            $"From the reader's library: {(p.Byline is null ? "" : $"{p.Byline}, ")}\"{p.Title}\", {p.Heading?.ToLowerInvariant()}",
        LegacyName = "Zotero",
        // One key for the whole app, so agents share a limit kept well within what Zotero's Web API takes (ADR 0019).
        Agents = new(PerMinute: ZoteroAgentSearches),
    };

    /// <summary>How many agent searches a minute the app makes of Zotero, unless <c>Sources:zotero:Mcp:PerMinute</c> says otherwise.</summary>
    public const int ZoteroAgentSearches = 20;

    SourceManifest ISource.Manifest => Manifest;

    public async Task<SourceFinding> FindAsync(SourceQuery query, CancellationToken ct)
    {
        var found = await zotero.FindAsync(query.Concept, query.Question, ct);
        return new(found.Passages, found.Failure);
    }
}
