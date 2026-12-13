namespace Lapillos;

/// <summary>
/// The hosts each Source serves media from, such as an Asset's image, which the browser loads straight from there. The
/// content security policy lets the page load images from these hosts and no others, and an Asset is kept only when its
/// address is on a host its own Source declares. A Source that brings media declares its hosts in its manifest.
/// </summary>
public static class MediaHosts
{
    /// <summary>The https hosts a Source serves media from, as its manifest declares. None for a Source this build doesn't know.</summary>
    public static IReadOnlyList<string> Of(string sourceId) => SourceCatalog.Find(sourceId)?.MediaHosts ?? [];

    /// <summary>Every host any Source this build knows serves media from, for the content security policy.</summary>
    public static IEnumerable<string> All => SourceCatalog.All.SelectMany(m => m.MediaHosts).Distinct(StringComparer.Ordinal);

    /// <summary>
    /// Whether an address is one the Source could have given: https, on one of its hosts, on the default port and with
    /// no user name in it. The caller keeps only the address's path, dropping any query.
    /// </summary>
    public static bool Serves(string sourceId, Uri url) =>
        url.Scheme == Uri.UriSchemeHttps && Of(sourceId).Contains(url.Host, StringComparer.Ordinal)
        && url.IsDefaultPort && url.UserInfo.Length == 0;
}
