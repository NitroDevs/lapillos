namespace Lapillos;

/// <summary>
/// Refuses requests to the api that another site's page made, so that a page open in the same browser can't start,
/// change, delete or download a journey, or spend money on writing, with the reader's sign-in. .NET's own protection
/// against such requests leaves JSON endpoints alone, and the api is all JSON.
/// </summary>
public static class CrossSiteRequests
{
    /// <summary>
    /// Refuses another site's requests to the api. With sign-in on, a request that changes something must also carry
    /// <c>X-Requested-With: XMLHttpRequest</c>, which the web app sends and no other site's page can add without the browser
    /// asking the server first.
    /// </summary>
    public static void UseSameSiteApi(this WebApplication app)
    {
        var signIn = app.Services.GetRequiredService<SignInSettings>();
        app.Use(async (http, next) =>
        {
            if (http.Request.Path.StartsWithSegments("/api"))
            {
                if (IsFromAnotherSite(http.Request))
                {
                    http.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
                if (signIn.Mode != SignInMode.None && !IsReadOrFromScript(http.Request))
                {
                    await SignIn.RefuseAsync(http, StatusCodes.Status403Forbidden, SignInCodes.RequestRefused,
                        "Lapillos refused this request: it didn't come from the app.");
                    return;
                }
            }
            await next(http);
        });
    }

    /// <summary>True for a request that only reads, or that says it comes from a script, as the web app's do.</summary>
    public static bool IsReadOrFromScript(HttpRequest request) =>
        HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)
        || string.Equals(request.Headers["X-Requested-With"].ToString(), "XMLHttpRequest", StringComparison.Ordinal);

    /// <summary>
    /// True when a browser says another page made the request. Browsers send <c>Sec-Fetch-Site</c> with every request,
    /// and a page can't change it. Older browsers send only <c>Origin</c>, which must then name this server. A request
    /// with neither didn't come from a page, so no other site can have made it.
    /// </summary>
    public static bool IsFromAnotherSite(HttpRequest request)
    {
        // same-origin: this app's own page. none: the reader typed the address, or opened a bookmark.
        // same-site and cross-site: a page of another address, even one under the same domain.
        string site = request.Headers["Sec-Fetch-Site"].ToString();
        if (site.Length > 0)
        {
            return site is not ("same-origin" or "none");
        }

        string origin = request.Headers.Origin.ToString();
        if (origin.Length == 0)
        {
            return false;
        }
        // Behind the tunnel the server hears plain http, so the host and port are compared, not the scheme.
        return !Uri.TryCreate(origin, UriKind.Absolute, out var from)
            || !string.Equals(from.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase);
    }
}
