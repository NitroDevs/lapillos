using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Lapillos;

/// <summary>
/// One provider's settings, from the section named after it: <c>Model</c> and <c>ApiKey</c>, such as
/// <c>Gemini:ApiKey</c> in user secrets or <c>Gemini__ApiKey</c> in the environment.
/// </summary>
public record ProviderSettings(string Name, string Model, string? ApiKey)
{
    public bool HasKey => !string.IsNullOrWhiteSpace(ApiKey);

    public static ProviderSettings Read(IConfiguration config, string name) =>
        new(name, config[$"{name}:Model"]?.Trim() ?? "", config[$"{name}:ApiKey"]?.Trim());
}

/// <summary>Chooses the model that writes, from the <c>LanguageModel</c> setting.</summary>
public static class LanguageModels
{
    public const string Scripted = "Scripted";

    /// <summary>Every provider that <c>LanguageModel</c> can name.</summary>
    public static readonly IReadOnlyList<string> Providers = ["OpenAI", "Anthropic", "Gemini"];

    /// <summary>
    /// Refuses to start with a setting the chosen provider can't work without, rather than failing on the reader's
    /// first Concept. Every other provider with a key and a model can be switched to while the app runs.
    /// </summary>
    public static IServiceCollection AddLanguageModel(this IServiceCollection services, IConfiguration config)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(Configured(config));
        services.AddSingleton(s => new ModelChoice(
            s.GetRequiredService<IReadOnlyList<IProviderModel>>(),
            s.GetService<ModelChoiceFile>(),
            s.GetService<TimeProvider>(),
            s.GetService<ILoggerFactory>()?.CreateLogger<ModelChoice>()));
        services.AddSingleton<ILanguageModel>(s => s.GetRequiredService<ModelChoice>());
        services.AddHostedService<ModelChecks>();
        return services;
    }

    /// <summary>The providers that can write, the one the <c>LanguageModel</c> setting names first.</summary>
    public static IReadOnlyList<IProviderModel> Configured(IConfiguration config)
    {
        string? name = config["LanguageModel"]?.Trim();
        if (string.Equals(name, Scripted, StringComparison.OrdinalIgnoreCase))
        {
            return config.GetValue<bool>("Scripted:Spare")
                ? [new ScriptedLanguageModel(), new ScriptedLanguageModel("Scripted spare")]
                : [new ScriptedLanguageModel()];
        }

        string chosen = Providers.FirstOrDefault(p => string.Equals(p, name, StringComparison.OrdinalIgnoreCase))
            ?? throw new SettingsException(
                $"LanguageModel is {(string.IsNullOrEmpty(name) ? "not set" : $"\"{name}\", which Lapillos doesn't know")}. " +
                $"Set it to {string.Join(", ", Providers)} or {Scripted}.");
        var settings = ProviderSettings.Read(config, chosen);
        if (settings.Model.Length == 0)
        {
            throw new SettingsException($"{chosen}:Model is not set. Set it to the model to write with.");
        }

        if (!settings.HasKey)
        {
            throw new SettingsException(
                $"LanguageModel is {chosen}, but {chosen}:ApiKey is not set. docs/ai-providers.md explains how to add it.");
        }

        return
        [
            Create(settings),
            .. Providers.Where(p => p != chosen)
                .Select(p => ProviderSettings.Read(config, p))
                .Where(p => p.HasKey && p.Model.Length > 0)
                .Select(Create),
        ];
    }

    private static IProviderModel Create(ProviderSettings settings) => settings.Name switch
    {
        "Gemini" => Gemini.Create(settings),
        "Anthropic" => AnthropicProvider.Create(settings),
        _ => OpenAiProvider.Create(settings),
    };
}
