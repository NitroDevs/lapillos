using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Lapillos.Tests;

public class LanguageModelsTests
{
    [Theory]
    [InlineData("Gemini")]
    [InlineData("gemini")]
    [InlineData(" GEMINI ")]
    public void Gemini_writes_when_chosen_and_given_a_key(string chosen)
    {
        var model = Chosen(new() { ["LanguageModel"] = chosen, ["Gemini:ApiKey"] = "k", ["Gemini:Model"] = "gemini-3.8-flash" });

        var gemini = Assert.IsType<ChatClientLanguageModel>(model);
        Assert.Equal("Gemini", gemini.Provider);
        Assert.Equal("gemini-3.8-flash", gemini.Name);
    }

    [Fact]
    public void OpenAI_writes_through_the_shared_class()
    {
        var model = Chosen(new() { ["LanguageModel"] = "OpenAI", ["OpenAI:ApiKey"] = "k", ["OpenAI:Model"] = "gpt-6.2-sol" });

        var openAi = Assert.IsType<ChatClientLanguageModel>(model);
        Assert.Equal("OpenAI", openAi.Provider);
        Assert.Equal("gpt-6.2-sol", openAi.Name);
    }

    [Fact]
    public void Anthropic_writes_through_the_shared_class()
    {
        var model = Chosen(new()
        {
            ["LanguageModel"] = "Anthropic",
            ["Anthropic:ApiKey"] = "k",
            ["Anthropic:Model"] = "claude-sonnet-5-5",
        });

        var anthropic = Assert.IsType<ChatClientLanguageModel>(model);
        Assert.Equal("Anthropic", anthropic.Provider);
        Assert.Equal("claude-sonnet-5-5", anthropic.Name);
    }

    [Fact]
    public void Scripted_needs_no_key() => Assert.IsType<ScriptedLanguageModel>(Chosen(new() { ["LanguageModel"] = "Scripted" }));

    [Theory]
    [InlineData("Mistral", "LanguageModel is \"Mistral\", which Lapillos doesn't know. Set it to OpenAI, Anthropic, Gemini or Scripted.")]
    [InlineData(null, "LanguageModel is not set. Set it to OpenAI, Anthropic, Gemini or Scripted.")]
    public void An_unknown_choice_stops_the_server(string? chosen, string message)
    {
        var e = Assert.Throws<SettingsException>(() => Chosen(new() { ["LanguageModel"] = chosen }));

        Assert.Contains(message, e.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void A_chosen_provider_without_a_key_stops_the_server(string? key)
    {
        var e = Assert.Throws<SettingsException>(
            () => Chosen(new() { ["LanguageModel"] = "Gemini", ["Gemini:Model"] = "gemini-3.8-flash", ["Gemini:ApiKey"] = key }));

        Assert.Contains("LanguageModel is Gemini, but Gemini:ApiKey is not set. docs/ai-providers.md explains how to add it.", e.Message);
    }

    [Fact]
    public void A_chosen_provider_without_a_model_stops_the_server()
    {
        var e = Assert.Throws<SettingsException>(
            () => Chosen(new() { ["LanguageModel"] = "Gemini", ["Gemini:ApiKey"] = "k" }));

        Assert.Contains("Gemini:Model is not set. Set it to the model to write with.", e.Message);
    }

    [Fact]
    public void Only_the_chosen_provider_needs_a_key()
    {
        var model = Chosen(new() { ["LanguageModel"] = "Gemini", ["Gemini:ApiKey"] = "k", ["Gemini:Model"] = "m" });

        Assert.Equal("m", model.Name);
    }

    [Fact]
    public void The_settings_shipped_name_a_model_for_every_provider()
    {
        var shipped = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"))
            .Build();

        Assert.Equal("gemini-3.8-flash", ProviderSettings.Read(shipped, "Gemini").Model);
        Assert.All(LanguageModels.Providers, p => Assert.NotEmpty(ProviderSettings.Read(shipped, p).Model));
        Assert.All(LanguageModels.Providers, p => Assert.False(ProviderSettings.Read(shipped, p).HasKey));
    }

    [Fact]
    public void Every_provider_with_a_key_can_be_switched_to_and_the_setting_names_the_first()
    {
        var choice = Choice(new()
        {
            ["LanguageModel"] = "Gemini",
            ["Gemini:ApiKey"] = "g",
            ["Gemini:Model"] = "gemini-3.8-flash",
            ["OpenAI:ApiKey"] = "o",
            ["OpenAI:Model"] = "gpt-6.2-sol",
            ["Anthropic:Model"] = "claude-sonnet-5-5",
        });

        Assert.Equal(["Gemini", "OpenAI"], choice.Providers.Select(p => p.Provider));
        Assert.Equal("Gemini", choice.Current.Provider);
    }

    [Fact]
    public void The_choice_is_the_model_that_writes()
    {
        var services = Services(new() { ["LanguageModel"] = "Scripted" });

        Assert.Same(services.GetRequiredService<ModelChoice>(), services.GetRequiredService<ILanguageModel>());
    }

    [Fact]
    public void A_provider_with_a_key_but_no_model_is_left_out()
    {
        var choice = Choice(new()
        {
            ["LanguageModel"] = "Gemini",
            ["Gemini:ApiKey"] = "g",
            ["Gemini:Model"] = "gemini-3.8-flash",
            ["OpenAI:ApiKey"] = "o",
        });

        Assert.Equal(["Gemini"], choice.Providers.Select(p => p.Provider));
    }

    [Fact]
    public void Scripted_can_have_a_spare_to_switch_to()
    {
        Assert.Equal(["Scripted"], Choice(new() { ["LanguageModel"] = "Scripted" }).Providers.Select(p => p.Provider));
        Assert.Equal(
            ["Scripted", "Scripted spare"],
            Choice(new() { ["LanguageModel"] = "Scripted", ["Scripted:Spare"] = "true" }).Providers.Select(p => p.Provider));
    }

    private static ILanguageModel Chosen(Dictionary<string, string?> settings) => Choice(settings).Current;

    private static ModelChoice Choice(Dictionary<string, string?> settings) =>
        Services(settings).GetRequiredService<ModelChoice>();

    private static ServiceProvider Services(Dictionary<string, string?> settings)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new ServiceCollection()
            .AddSingleton<IConfiguration>(config)
            .AddLanguageModel(config)
            .BuildServiceProvider();
    }
}
