using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>The whole server, built from configuration, so that tests can run the real thing.</summary>
public static class LapillosApp
{
    public static async Task<WebApplication> BuildAsync(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        if (builder.Configuration["LanguageModel"] == "Scripted")
            builder.Services.AddSingleton<ILanguageModel, ScriptedLanguageModel>();
        else
            builder.Services.AddSingleton<ILanguageModel, OpenAiLanguageModel>();
        if (builder.Configuration.GetValue<bool>("Wikipedia:Scripted"))
            builder.Services.AddSingleton<IWikipedia, ScriptedWikipedia>();
        else
            builder.Services.AddSingleton<IWikipedia>(_ => new WikipediaClient(builder.Configuration["Wikipedia:Contact"]!));
        builder.Services.AddSingleton<ConceptGenerator>();
        builder.Services.AddSingleton<JourneyWriter>();
        builder.Services.AddWritingLimit(builder.Configuration);

        var databasePath = Path.Combine(builder.Environment.ContentRootPath, builder.Configuration["Database:Path"]!);
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
        builder.Services.AddDbContext<LapillosDb>(o =>
            o.UseSqlite(new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString()));

        var app = builder.Build();

        await using (var scope = app.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<LapillosDb>().Database.MigrateAsync();

        app.UseRateLimiter();
        app.MapJourneys();
        app.MapWebApp();
        return app;
    }
}
