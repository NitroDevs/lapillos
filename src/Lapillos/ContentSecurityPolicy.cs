namespace Lapillos;

/// <summary>
/// Tells the browser what the web app may load, so that text written by the model, or brought in from Wikipedia, Zotero
/// or a shared journey, can't make the page load anything else even if it got past the web app. Scripts, styles, fonts
/// and requests come from the app only, images from the app and the hosts the Sources serve media from only, sound and
/// film from those hosts only, and nothing may be framed, or frame the app. In development Vite serves the pages, so only this server's own answers carry it.
/// </summary>
public static class ContentSecurityPolicy
{
    private static IEnumerable<string> Hosts => MediaHosts.All.Select(host => $"https://{host}");

    /// <summary>
    /// Images may come from the hosts that the Sources declare in <see cref="MediaHosts"/>, and no others, besides the
    /// blob: of a Picture the reader has chosen, which the start page previews before sending it. Sound and film may come
    /// from those hosts only. A document is opened as a link in a tab of its own, never framed, so it needs nothing here.
    /// </summary>
    public static readonly string Policy =
        "default-src 'none'; script-src 'self'; style-src 'self'; font-src 'self'; connect-src 'self'; manifest-src 'self'; "
        + $"img-src {string.Join(' ', ["'self'", "blob:", .. Hosts])}; "
        + $"media-src {string.Join(' ', Hosts.DefaultIfEmpty("'none'"))}; "
        + "base-uri 'none'; form-action 'self'; frame-ancestors 'none'";

    /// <summary>
    /// First in the pipeline, so that every answer carries it, a refusal as well. With it goes
    /// <c>Referrer-Policy: same-origin</c>, so that a link or image to another site never learns which page it was on.
    /// A public link's own answers tighten that to <c>no-referrer</c>.
    /// </summary>
    public static void UseContentSecurityPolicy(this WebApplication app) => app.Use((http, next) =>
    {
        http.Response.Headers.ContentSecurityPolicy = Policy;
        http.Response.Headers["Referrer-Policy"] = "same-origin";
        return next(http);
    });
}
