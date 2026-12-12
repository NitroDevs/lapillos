namespace Lapillos;

/// <summary>
/// Refuses requests to the api that another site's page made, so that a page open in the same browser can't start,
/// change, delete or download a journey, or spend money on writing, with the reader's sign-in. .NET's own protection
/// against such requests leaves JSON endpoints alone, and the api is all JSON.
/// </summary>
public static class CrossSiteRequests
{
    public static void UseSameSiteApi(this WebApplication app) => app.Use(async (http, next) =>
    {
        if (http.Request.Path.StartsWithSegments("/api") && IsFromAnotherSite(http.Request))
        {
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        await next(http);
    });

    /// <summary>
    /// True when a browser says another page made the request. Browsers send <c>Sec-Fetch-Site</c> with every request,
    /// and a page can't change it. Older browsers send only <c>Origin</c>, which must then name this server. A request
    /// with neither didn't come from a page, so no other site can have made it.
    /// </summary>
    public static bool IsFromAnotherSite(HttpRequest request)
    {
        // same-origin: this app's own page. none: the reader typed the address, or opened a bookmark.
        // same-site and cross-site: a page of another address, even one under the same domain.
        var site = request.Headers["Sec-Fetch-Site"].ToString();
        if (site.Length > 0) return site is not ("same-origin" or "none");

        var origin = request.Headers.Origin.ToString();
        if (origin.Length == 0) return false;
        // Behind the tunnel the server hears plain http, so the host and port are compared, not the scheme.
        return !Uri.TryCreate(origin, UriKind.Absolute, out var from)
            || !string.Equals(from.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase);
    }
}
