using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Lapillos;

/// <summary>The whole server, built from configuration, so that tests can run the real thing.</summary>
public static class LapillosApp
{
    /// <summary>Runs the server until it is stopped, starting it again when it asks to be (<see cref="ServerRestart"/>).</summary>
    /// <param name="services">As for <see cref="BuildAsync"/>.</param>
    /// <param name="started">Told of the server each time it has started.</param>
    public static async Task RunAsync(string[] args, Action<IServiceCollection>? services = null, Action<WebApplication>? started = null)
    {
        bool again;
        do
        {
            await using var app = await BuildAsync(args, services);
            var restart = app.Services.GetRequiredService<ServerRestart>();
            var work = app.Services.GetRequiredService<BackgroundWork>();
            app.Lifetime.ApplicationStarted.Register(() => started?.Invoke(app));
            // Not RunAsync, which disposes the services that writing still being ended needs.
            await app.StartAsync();
            await app.WaitForShutdownAsync();
            again = restart.Asked;
            if (again)
            {
                await work.EndedAsync();
            }
        }
        while (again);
    }

    /// <param name="services">Changes to the services, made last, such as tests replacing what reaches outside.</param>
    public static async Task<WebApplication> BuildAsync(string[] args, Action<IServiceCollection>? services = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        var signIn = SignInSettings.Read(builder.Configuration);
        var access = builder.Configuration.AccessSettings(signIn.Mode);
        var email = EmailSettings.Read(builder.Configuration);
        var publicLinks = PublicLinkSettings.Read(builder.Configuration);
        StartupChecks.Check(builder.Configuration, builder.Environment, signIn, access, email, publicLinks);

        builder.Services.AddLanguageModel(builder.Configuration);
        builder.Services.AddSources(builder.Configuration);
        builder.Services.AddSingleton(s => new ConceptGenerator(
            s.GetRequiredService<ILanguageModel>(), s.GetRequiredService<SourceRegistry>(),
            log: s.GetRequiredService<ILogger<ConceptGenerator>>(), pages: s.GetRequiredService<GivenPages>(),
            time: s.GetRequiredService<TimeProvider>()));
        builder.Services.AddSingleton(ModelPrices.Read(builder.Configuration));
        builder.Services.AddSingleton<Spending>();
        builder.Services.AddSingleton(BridgeSettings.Read(builder.Configuration));
        builder.Services.AddSingleton(CitationCheckSettings.Read(builder.Configuration));
        builder.Services.AddSingleton<HopChecks>();
        builder.Services.AddSingleton<JourneyWriter>();
        builder.Services.AddSingleton(ChatLimits.Read(builder.Configuration));
        builder.Services.AddSingleton<ConceptChat>();
        builder.Services.AddWritingLimit(builder.Configuration);
        builder.Services.AddCloudflareAccess(access);
        builder.Services.AddSignIn(signIn);
        builder.Services.AddSingleton<ClientAddresses>();
        builder.Services.AddEmail(email);
        builder.Services.AddPublicLinks(publicLinks);
        builder.Services.AddPasskeys(signIn);
        builder.Services.AddMcpSettings(builder.Configuration);
        builder.Services.AddLapillosMcp();
        builder.Services.AddHealthChecks();

        string databasePath = Path.Combine(builder.Environment.ContentRootPath, builder.Configuration["Database:Path"]!);
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
        builder.Services.AddSingleton(new DatabaseFile(databasePath));
        builder.Services.AddSingleton(new AssetStore(
            AssetSettings.Folder(builder.Configuration, builder.Environment.ContentRootPath, databasePath),
            AssetSettings.TotalBytes(builder.Configuration)));
        builder.Services.TryAddSingleton(DatabaseUpgrades.BuiltIn);
        builder.Services.AddSingleton<DatabaseGate>();
        builder.Services.AddSingleton<DatabaseCopy>();
        builder.Services.AddSingleton<BackupArchive>();
        builder.Services.AddSingleton<DatabaseRestore>();
        builder.Services.AddSingleton<ServerRestart>();
        builder.Services.AddSingleton<BackgroundWork>();
        builder.Services.AddOffsiteBackup(builder.Configuration.BackupSettings());
        builder.Services.AddHostedService<AssetFileCheck>();
        builder.Services.AddSingleton(new ModelChoiceFile(Path.ChangeExtension(databasePath, ".model-choice.json")));
        builder.Services.AddDbContext<LapillosDb>(o =>
            o.UseSqlite(new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString()));

        services?.Invoke(builder.Services);

        var app = builder.Build();
        CheckPricesForDailyCap(app.Services, TrustedWebsitesSettings.From(builder.Configuration));

        // A backup an admin confirmed goes into place first, while nothing has the database open.
        var restore = app.Services.GetRequiredService<DatabaseRestore>();
        await restore.FinishAsync(default);
        // Opens the database only if its version is one this build reads, and holds the api if not.
        var gate = app.Services.GetRequiredService<DatabaseGate>();
        await gate.OpenAsync(builder.Configuration.WhenUnsupportedSetting(), default);
        // Before anything can be deleted: a database a restore replaced needs its files for the undo.
        await restore.KeepFilesAsync(default);
        // Once the server has started, the databases older upgrades set aside, past the newest few, go: the disk may be small.
        int keepBeforeUpgrade = builder.Configuration.KeepBeforeUpgradeSetting();
        app.Lifetime.ApplicationStarted.Register(() => restore.ClearOldCopies(keepBeforeUpgrade));
        // While it is held, nobody can be looked up, so its choices need a code from the log; otherwise the sign-in is
        // got ready, and the setup link made if no admin can sign in.
        if (gate.IsHeld)
        {
            app.Services.GetRequiredService<HeldDatabaseCode>().Make();
        }
        else
        {
            await app.Services.GetRequiredService<SignInSetup>().PrepareAsync(default);
        }

        app.UseContentSecurityPolicy();
        // Whether the server answers, for Aspire and the like: before Access and sign-in, which would refuse it. It says
        // only "Healthy", also while the database is held, as the web app can then explain.
        app.UseHealthChecks("/health");
        app.UseCloudflareAccess();
        app.UsePublicLinks();
        app.UseSameSiteApi();
        app.UseDatabaseGate();
        app.UseSignIn();
        app.UseMcpServer();
        app.MapDatabase();
        app.MapBackup();
        app.MapRestore();
        app.MapSignIn();
        app.MapPeople();
        app.MapRuntimeSettings();
        app.MapJourneys();
        app.MapPost("/api/diagrams", Diagrams.PreviewAsync)
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(32_768));
        app.MapChats();
        app.MapLinkedPages();
        app.MapTimelines();
        app.MapTopicJourneys();
        app.MapBridges();
        app.MapAssets();
        app.MapPublicLinks();
        PublicPreview.Map(app);
        app.MapPublicList();
        app.MapPasskeys();
        app.MapAgentTokens();
        app.MapAsks();
        app.MapLapillosMcp();
        app.MapSources();
        app.MapModels();
        app.MapWebApp();
        return app;
    }

    /// <summary>
    /// Refuses to start with a Daily cap and a model whose calls can't be counted against it: every provider that can be
    /// switched to, and the one trusted websites are searched with.
    /// </summary>
    private static void CheckPricesForDailyCap(IServiceProvider services, TrustedWebsitesSettings? websites)
    {
        var models = services.GetRequiredService<ModelChoice>().Providers.Select(p => (p.Provider, p.Name));
        if (websites is { Scripted: false })
        {
            models = models.Append((websites.Provider, websites.Model));
        }

        var problems = services.GetRequiredService<DailyCapSettings>().UnpricedProblems(
            models, services.GetRequiredService<ModelPrices>(), services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime).ToList();
        if (problems.Count > 0)
        {
            throw new SettingsException(problems);
        }
    }
}
