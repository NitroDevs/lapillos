using System.Text.Json;
using System.Text.Json.Serialization;
using Lapillos;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<ILanguageModel, OpenAiLanguageModel>();
builder.Services.AddSingleton<ConceptGenerator>();
builder.Services.AddSingleton<JourneyWriter>();

var databasePath = Path.Combine(builder.Environment.ContentRootPath, builder.Configuration["Database:Path"]!);
Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
builder.Services.AddDbContext<LapillosDb>(o =>
    o.UseSqlite(new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString()));

builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));

var app = builder.Build();

using (var scope = app.Services.CreateScope())
    await scope.ServiceProvider.GetRequiredService<LapillosDb>().Database.MigrateAsync();

app.MapJourneys();

// Streams one JSON event per line.
app.MapPost("/api/concepts/stream", async (
    ConceptRequest request, ConceptGenerator generator, HttpResponse response, ILogger<Program> log, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.Concept) || request.Concept.Length > 200)
    {
        response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }

    response.ContentType = "application/x-ndjson";
    try
    {
        await foreach (var e in generator.StreamAsync(request, ct)) await Send(e);
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
        // The reader left.
    }
    catch (Exception e)
    {
        log.LogError(e, "Generation failed ({Kind})", request.Kind);
        await Send(new ErrorEvent(e is LanguageModelException ? e.Message : "Something went wrong while writing this."));
    }

    async Task Send(ConceptEvent e)
    {
        await response.WriteAsync(JsonSerializer.Serialize(e, JsonSerializerOptions.Web) + "\n", ct);
        await response.Body.FlushAsync(ct);
    }
});

app.Run();
