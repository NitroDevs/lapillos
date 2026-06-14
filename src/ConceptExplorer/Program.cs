using ConceptExplorer.AI;
using ConceptExplorer.AI.Providers;
using ConceptExplorer.Components;
using ConceptExplorer.Services;
using ConceptExplorer.Storage;
using ConceptExplorer.Storage.FileSystem;
using MudBlazor.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddMudServices();

builder.Services.AddScoped<IJourneyRepository, FileJourneyRepository>();
builder.Services.AddScoped<IConceptRepository, FileConceptRepository>();
builder.Services.AddScoped<ISettingsRepository, FileSettingsRepository>();
builder.Services.AddScoped<IConceptContentGeneratorFactory, ConceptContentGeneratorFactory>();
builder.Services.AddScoped<JourneyService>();
builder.Services.AddScoped<ConceptService>();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
