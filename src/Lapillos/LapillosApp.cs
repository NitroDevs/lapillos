using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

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

        builder.Services.AddLanguageModel(builder.Configuration);
        if (builder.Configuration.GetValue<bool>("Wikipedia:Scripted"))
            builder.Services.AddSingleton<IWikipedia, ScriptedWikipedia>();
        else
            builder.Services.AddSingleton<IWikipedia>(s => new WikipediaClient(
                builder.Configuration["Wikipedia:Contact"]!, s.GetRequiredService<ILogger<WikipediaClient>>()));
        builder.Services.AddSources(builder.Configuration);
        builder.Services.AddSingleton<ConceptGenerator>();
        builder.Services.AddSingleton(ModelPrices.Read(builder.Configuration));
        builder.Services.AddSingleton<Spending>();
        builder.Services.AddSingleton<JourneyWriter>();
        builder.Services.AddWritingLimit(builder.Configuration);
        builder.Services.AddCloudflareAccess(access);
        builder.Services.AddReaders();

        var databasePath = Path.Combine(builder.Environment.ContentRootPath, builder.Configuration["Database:Path"]!);
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
        builder.Services.AddSingleton(new DatabaseFile(databasePath));
        builder.Services.TryAddSingleton(DatabaseUpgrades.None);
        builder.Services.AddSingleton<DatabaseGate>();
        builder.Services.AddOffsiteBackup(builder.Configuration.BackupSettings());
        builder.Services.AddSingleton(new ModelChoiceFile(Path.ChangeExtension(databasePath, ".model-choice.json")));
        builder.Services.AddDbContext<LapillosDb>(o =>
            o.UseSqlite(new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString()));

        services?.Invoke(builder.Services);

        var app = builder.Build();

        // Opens the database only if its version is one this build reads, and holds the api if not.
        await app.Services.GetRequiredService<DatabaseGate>().OpenAsync(builder.Configuration.WhenUnsupportedSetting(), default);

        app.UseContentSecurityPolicy();
        app.UseCloudflareAccess();
        app.UseSameSiteApi();
        app.UseDatabaseGate();
        app.MapDatabase();
        app.MapJourneys();
        app.MapSources();
        app.MapModels();
        app.MapWebApp();
        return app;
    }
}
