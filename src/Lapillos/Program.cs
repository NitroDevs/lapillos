using Lapillos;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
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

var databasePath = Path.Combine(builder.Environment.ContentRootPath, builder.Configuration["Database:Path"]!);
Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
builder.Services.AddDbContext<LapillosDb>(o =>
    o.UseSqlite(new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString()));

var app = builder.Build();

using (var scope = app.Services.CreateScope())
    await scope.ServiceProvider.GetRequiredService<LapillosDb>().Database.MigrateAsync();

app.MapJourneys();

app.Run();
