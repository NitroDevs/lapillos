namespace Lapillos;

/// <summary>
/// The Sources this server can read, besides the model, for the start page to offer. Wikipedia is always there.
/// </summary>
/// <param name="Zotero">A Zotero library is set, so a journey can write from it.</param>
public record AvailableSources(bool Zotero)
{
    public bool Wikipedia => true;
}

public static class SourceEndpoints
{
    /// <summary>
    /// Reads the Zotero settings, refusing to start when they are half set or wrong, and registers the library when
    /// they are complete. <c>Zotero:Scripted</c> gives the same passages for every Concept, without going online.
    /// </summary>
    public static IServiceCollection AddSources(this IServiceCollection services, IConfiguration config)
    {
        if (config.GetValue<bool>("Zotero:Scripted"))
        {
            services.AddSingleton<IZotero, ScriptedZotero>();
            return services.AddSingleton(new AvailableSources(Zotero: true));
        }
        if (ZoteroSettings.From(config) is not { } zotero) return services.AddSingleton(new AvailableSources(Zotero: false));
        services.AddSingleton<IZotero>(s => new ZoteroClient(zotero, s.GetRequiredService<ILogger<ZoteroClient>>()));
        return services.AddSingleton(new AvailableSources(Zotero: true));
    }

    public static void MapSources(this IEndpointRouteBuilder app) =>
        app.MapGet("/api/sources", (AvailableSources sources) => Results.Json(sources));
}
