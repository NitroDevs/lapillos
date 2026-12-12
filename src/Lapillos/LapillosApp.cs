using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>The whole server, built from configuration, so that tests can run the real thing.</summary>
public static class LapillosApp
{
    /// <param name="services">Changes to the services, made last, such as tests replacing what reaches outside.</param>
    public static async Task<WebApplication> BuildAsync(string[] args, Action<IServiceCollection>? services = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        var access = builder.Configuration.AccessSettings();
        StartupChecks.Check(builder.Configuration, builder.Environment, access);

        if (builder.Configuration["LanguageModel"] == "Scripted")
            builder.Services.AddSingleton<ILanguageModel, ScriptedLanguageModel>();
        else
            builder.Services.AddSingleton<ILanguageModel, OpenAiLanguageModel>();
        if (builder.Configuration.GetValue<bool>("Wikipedia:Scripted"))
            builder.Services.AddSingleton<IWikipedia, ScriptedWikipedia>();
        else
            builder.Services.AddSingleton<IWikipedia>(s => new WikipediaClient(
                builder.Configuration["Wikipedia:Contact"]!, s.GetRequiredService<ILogger<WikipediaClient>>()));
        builder.Services.AddSingleton<ConceptGenerator>();
        builder.Services.AddSingleton<JourneyWriter>();
        builder.Services.AddWritingLimit(builder.Configuration);
        builder.Services.AddCloudflareAccess(access);

        var databasePath = Path.Combine(builder.Environment.ContentRootPath, builder.Configuration["Database:Path"]!);
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
        builder.Services.AddDbContext<LapillosDb>(o =>
            o.UseSqlite(new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString()));

        services?.Invoke(builder.Services);

        var app = builder.Build();

        await using (var scope = app.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<LapillosDb>().Database.MigrateAsync();

        app.UseCloudflareAccess();
        app.UseSameSiteApi();
        app.MapJourneys();
        app.MapWebApp();
        return app;
    }
}
