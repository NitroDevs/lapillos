using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Net.Http.Headers;

namespace Lapillos;

/// <summary>
/// Serves the built web app from the web root (<c>wwwroot</c>, or the setting <c>webroot</c>), so that one process runs
/// everything once deployed. In development the web root has no <c>index.html</c>, and Vite's dev server serves the web
/// app instead, sending <c>/api</c> on to this server.
/// </summary>
public static class WebApp
{
    public static void MapWebApp(this WebApplication app)
    {
        if (!app.Environment.WebRootFileProvider.GetFileInfo("index.html").Exists)
            return;

        // Vite names every file under assets/ by its content, so a file there never changes.
        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = c => c.Context.Response.Headers.CacheControl =
                c.Context.Request.Path.StartsWithSegments("/assets") ? "public, max-age=31536000, immutable" : "no-cache",
        });

        // An address under /api that the server doesn't know is a mistake, not a page of the web app.
        app.MapFallback("/api/{**rest}", () => Results.NotFound());

        // Any other address without a file extension is a page of the web app, which reads the address itself.
        app.MapFallbackToFile("index.html", new StaticFileOptions
        {
            OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "no-cache",
        });
    }
}
