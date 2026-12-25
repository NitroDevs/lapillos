namespace Lapillos;

/// <summary>
/// Which Sources, and which of their items, a Person may write from and browse. Personal Sources, such as a Zotero library,
/// and the personal items of a Source that holds both kinds, such as a folder on the server's disk, are admins' only,
/// unless <c>Sources:{id}:Everyone</c> opens one to everyone.
/// </summary>
/// <param name="All">An admin's: everything.</param>
/// <param name="Everyone">The ids of the personal Sources opened to everyone.</param>
public sealed record SourceGrant(bool All, IReadOnlySet<string> Everyone)
{
    /// <summary>Every Source and item, as an admin has.</summary>
    public static SourceGrant Everything { get; } = new(true, new HashSet<string>());

    /// <summary>Whether the Source may be used at all. A Source this build doesn't know is taken to be personal.</summary>
    public bool MayUse(string? sourceId) =>
        All || (sourceId is not null && (Everyone.Contains(sourceId)
            || SourceCatalog.Find(sourceId) is { Data.Kind: DataKind.Public } or { HeldByJourney: true }));

    /// <summary>Whether an item of the Source, or a Passage with that item key, may be used.</summary>
    public bool MayUseItem(string? sourceId, string? itemKey) =>
        All || (MayUse(sourceId) && (Everyone.Contains(sourceId!) || SourceCatalog.Find(sourceId)?.HeldByJourney == true
            || !SourceCatalog.IsPersonal(sourceId, itemKey)));
}

/// <summary>Reads <c>Sources:{id}:Everyone</c> for each Source, and gives each Person their <see cref="SourceGrant"/>.</summary>
public sealed class SourceAccess(IConfiguration config)
{
    private readonly SourceGrant readers = new(false, new HashSet<string>(
        SourceCatalog.All.Select(m => m.Id).Where(id => bool.TryParse(config[Key(id)], out bool open) && open), StringComparer.Ordinal));

    /// <summary>The ids of the personal Sources opened to everyone.</summary>
    public IReadOnlySet<string> Everyone => readers.Everyone;

    public SourceGrant For(CurrentPerson? person) => person?.IsAdmin == true ? SourceGrant.Everything : readers;

    /// <summary>What stops the server using these settings: a value that is neither true nor false.</summary>
    public static IEnumerable<string> Problems(IConfiguration config) =>
        from id in SourceCatalog.All.Select(m => m.Id)
        let text = config[Key(id)]
        where !string.IsNullOrWhiteSpace(text) && !bool.TryParse(text, out _)
        select $"{Key(id)} is \"{text}\". Set it to true to let readers use this Source, or false.";

    private static string Key(string id) => $"Sources:{id}:Everyone";
}
