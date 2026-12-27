using Microsoft.Extensions.Configuration;

namespace Lapillos.Tests;

public class ModelPricesTests
{
    private static ModelPrices Read(params (string Key, string Value)[] settings) =>
        ModelPrices.Read(new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(s => new KeyValuePair<string, string?>(s.Key, s.Value)))
            .Build());

    [Fact]
    public void A_price_counts_cached_input_at_its_own_price_and_thinking_as_output()
    {
        var price = new ModelPrice(Input: 2m, Output: 10m, CachedInput: 0.5m);

        decimal cost = price.CostOf(new ModelUsage("OpenAI", "gpt-6.2-sol", 1_000_000, 500_000, CachedInputTokens: 400_000, ReasoningTokens: 200_000));

        Assert.Equal((0.6m * 2) + (0.4m * 0.5m) + (0.5m * 10), cost);
    }

    [Fact]
    public void Cached_input_is_charged_as_other_input_when_it_has_no_price()
    {
        var price = new ModelPrice(2m, 10m);

        Assert.Equal(2m, price.CostOf(new ModelUsage("OpenAI", "gpt-6.2-sol", 1_000_000, 0, CachedInputTokens: 600_000)));
    }

    [Fact]
    public void A_models_price_changes_on_the_day_set_for_it()
    {
        var prices = Read(
            ("Prices:gemini-3.8-flash:Input", "0.75"), ("Prices:gemini-3.8-flash:Output", "3.75"),
            ("Prices:gemini-3.8-flash:Changes:2027-01-01:Input", "1.50"), ("Prices:gemini-3.8-flash:Changes:2027-01-01:Output", "7.50"));

        Assert.Equal(new ModelPrice(0.75m, 3.75m), prices.For("Gemini", "gemini-3.8-flash", new DateTime(2026, 12, 31, 23, 59, 0, DateTimeKind.Utc)));
        Assert.Equal(new ModelPrice(1.50m, 7.50m), prices.For("Gemini", "GEMINI-3.8-FLASH", new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void A_providers_price_comes_before_its_models()
    {
        var prices = Read(
            ("Prices:claude-sonnet-5-5:Input", "2"), ("Prices:claude-sonnet-5-5:Output", "10"),
            ("Anthropic:Prices:Input", "3"), ("Anthropic:Prices:Output", "15"), ("Anthropic:Prices:CachedInput", "0.3"));

        Assert.Equal(new ModelPrice(3m, 15m, 0.3m), prices.For("Anthropic", "claude-sonnet-5-5", DateTime.UtcNow));
        Assert.Equal(new ModelPrice(2m, 10m), prices.For("OpenAI", "claude-sonnet-5-5", DateTime.UtcNow));
    }

    [Fact]
    public void A_model_with_no_price_has_none() => Assert.Null(Read().For("OpenAI", "gpt-6.2-sol", DateTime.UtcNow));

    [Theory]
    [InlineData(0, "3")]
    [InlineData(1, "3.01")]
    [InlineData(2, "3.02")]
    public void A_providers_fee_for_each_web_search_is_added_to_the_tokens(int searches, string cost)
    {
        var prices = Read(("OpenAI:Prices:Input", "1"), ("OpenAI:Prices:Output", "2"), ("WebSearchPrices:OpenAI", "10"));

        Assert.Equal(
            decimal.Parse(cost, System.Globalization.CultureInfo.InvariantCulture),
            prices.CostOf(new("OpenAI", "m", 1_000_000, 1_000_000, WebSearches: searches), DateTime.UtcNow));
    }

    [Fact]
    public void A_web_search_with_no_fee_set_costs_its_tokens_and_a_model_with_no_price_has_no_cost()
    {
        var prices = Read(("Anthropic:Prices:Input", "1"), ("Anthropic:Prices:Output", "2"), ("WebSearchPrices:OpenAI", "10"));

        Assert.Equal(1m, prices.CostOf(new("Anthropic", "m", 1_000_000, 0, WebSearches: 2), DateTime.UtcNow));
        Assert.Null(prices.CostOf(new("OpenAI", "m", 1_000_000, 0, WebSearches: 2), DateTime.UtcNow));
    }

    [Fact]
    public void The_prices_in_the_app_settings_can_be_read()
    {
        var settings = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"), optional: false)
            .Build();

        var prices = ModelPrices.Read(settings);

        foreach (string provider in LanguageModels.Providers)
        {
            Assert.NotNull(prices.For(provider, settings[$"{provider}:Model"]!, DateTime.UtcNow));
        }

        foreach (string provider in new[] { "OpenAI", "Anthropic" })
        {
            Assert.Equal(0.01m, prices.CostOf(new(provider, settings[$"{provider}:Model"]!, 0, 0, WebSearches: 1), DateTime.UtcNow));
        }
    }

    [Fact]
    public void Every_price_that_cant_be_read_is_named()
    {
        var e = Assert.Throws<SettingsException>(() => Read(
            ("Prices:a:Input", "cheap"), ("Prices:a:Output", "1"),
            ("Prices:b:Input", "1"),
            ("Prices:c:Input", "1"), ("Prices:c:Output", "1"), ("Prices:c:Changes:next year:Input", "2"),
            ("Gemini:Prices:Input", "-1"), ("Gemini:Prices:Output", "1"),
            ("WebSearchPrices:OpenAI", "a cent")));

        Assert.Contains("Prices:a:Input", e.Message);
        Assert.Contains("Prices:b needs both Input and Output", e.Message);
        Assert.Contains("Prices:c:Changes:next year is not a day", e.Message);
        Assert.Contains("Gemini:Prices:Input", e.Message);
        Assert.Contains("WebSearchPrices:OpenAI is \"a cent\". Set it to the price in US dollars for a thousand web searches", e.Message);
    }
}
