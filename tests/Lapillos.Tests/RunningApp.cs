using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace Lapillos.Tests;

/// <summary>
/// The real server, started on a free port with the scripted model, scripted Wikipedia and its own new database.
/// </summary>
public sealed class RunningApp : IAsyncDisposable
{
    private readonly WebApplication app;
    private readonly string database;

    public HttpClient Client { get; }

    /// <summary>The server's services, for what a test drives directly, such as a copy of the database.</summary>
    public IServiceProvider Services => app.Services;

    private RunningApp(WebApplication app, string database)
    {
        this.app = app;
        this.database = database;
        Client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        // What the web app sends with every change, which the server asks for when sign-in is on.
        Client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
    }

    /// <param name="settings">More settings, such as <c>"--WritingLimit:PerHour", "2"</c>.</param>
    public static Task<RunningApp> StartAsync(params string[] settings) => StartAsync(null, settings);

    /// <param name="services">Changes to the services, such as what reads Access's keys.</param>
    /// <param name="settings">More settings, such as <c>"--WritingLimit:PerHour", "2"</c>.</param>
    public static async Task<RunningApp> StartAsync(Action<IServiceCollection>? services, params string[] settings)
    {
        string database = Path.Combine(Path.GetTempPath(), $"lapillos-{Guid.NewGuid()}.db");
        var app = await LapillosApp.BuildAsync(
        [
            "--urls", "http://127.0.0.1:0",
            "--AllowedHosts", "127.0.0.1",
            "--LanguageModel", "Scripted",
            "--Wikipedia:Scripted", "true",
            "--Database:Path", database,
            "--Logging:LogLevel:Default", "Warning",
            .. settings,
        ], services);
        await app.StartAsync();
        return new RunningApp(app, database);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await app.StopAsync();
        await app.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (string? file in new[] { database, database + "-wal", database + "-shm", Path.ChangeExtension(database, ".model-choice.json") })
        {
            File.Delete(file);
        }

        string assets = Path.ChangeExtension(database, null) + "-assets";
        if (Directory.Exists(assets))
        {
            Directory.Delete(assets, recursive: true);
        }
    }
}
