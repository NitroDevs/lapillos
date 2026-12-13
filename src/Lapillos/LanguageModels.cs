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
    /// first Concept.
    /// </summary>
    public static IServiceCollection AddLanguageModel(this IServiceCollection services, IConfiguration config)
    {
        var name = config["LanguageModel"]?.Trim();
        if (string.Equals(name, Scripted, StringComparison.OrdinalIgnoreCase))
            return services.AddSingleton<ILanguageModel, ScriptedLanguageModel>();

        var chosen = Providers.FirstOrDefault(p => string.Equals(p, name, StringComparison.OrdinalIgnoreCase))
            ?? throw new SettingsException(
                $"LanguageModel is {(string.IsNullOrEmpty(name) ? "not set" : $"\"{name}\", which Lapillos doesn't know")}. " +
                $"Set it to {string.Join(", ", Providers)} or {Scripted}.");
        var settings = ProviderSettings.Read(config, chosen);
        if (settings.Model.Length == 0)
            throw new SettingsException($"{chosen}:Model is not set. Set it to the model to write with.");
        if (!settings.HasKey)
            throw new SettingsException(
                $"LanguageModel is {chosen}, but {chosen}:ApiKey is not set. The README explains how to add it.");

        return chosen switch
        {
            "Gemini" => services.AddSingleton<ILanguageModel>(Gemini.Create(settings)),
            "Anthropic" => services.AddSingleton<ILanguageModel>(AnthropicProvider.Create(settings)),
            _ => services.AddSingleton<ILanguageModel>(OpenAiProvider.Create(settings)),
        };
    }
}
