namespace Lapillos;

/// <summary>
/// The hosts each Source serves media from, such as an Asset's image, which the browser loads straight from there. The
/// content security policy lets the page load images from these hosts and no others, and an Asset is kept only when its
/// address is on a host its own Source declares. A new Source that brings media declares its hosts here.
/// </summary>
public static class MediaHosts
{
    /// <summary>The https hosts a Source serves media from. None for a Source that brings no media.</summary>
    public static IReadOnlyList<string> Of(Source source) => source switch
    {
        Source.Wikipedia => [WikipediaClient.ImageHost],
        Source.Zotero => [],
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, "A Source must say which hosts it serves media from."),
    };

    /// <summary>Every host any Source serves media from, for the content security policy.</summary>
    public static IEnumerable<string> All => Enum.GetValues<Source>().SelectMany(Of).Distinct(StringComparer.Ordinal);

    /// <summary>
    /// Whether an address is one the Source could have given: https, on one of its hosts, on the default port and with
    /// no user name in it. The caller keeps only the address's path, dropping any query.
    /// </summary>
    public static bool Serves(Source source, Uri url) =>
        url.Scheme == Uri.UriSchemeHttps && Of(source).Contains(url.Host, StringComparer.Ordinal)
        && url.IsDefaultPort && url.UserInfo.Length == 0;
}
