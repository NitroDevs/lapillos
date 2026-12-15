using Microsoft.Extensions.Configuration;

namespace Lapillos.Tests;

/// <summary>How much of the Chat so far, and of the passages its Sources give, each reply in a Chat sends.</summary>
public class ChatLimitsTests
{
    private static ChatLimits Read(params (string Key, string Value)[] settings) =>
        ChatLimits.Read(new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(s => new KeyValuePair<string, string?>(s.Key, s.Value)))
            .Build());

    [Fact]
    public void Unset_each_is_the_most_for_every_provider()
    {
        var limits = Read();

        Assert.Equal((ChatLimits.Most, ChatLimits.Most), limits.For("Anthropic"));
        Assert.Equal((ChatLimits.Most, ChatLimits.Most), limits.For(null));
    }

    [Fact]
    public void A_providers_own_limit_comes_before_the_one_for_every_provider()
    {
        var limits = Read(("Chat:Passages", "12,000"), ("Anthropic:Chat:Passages", "6000"), ("gemini:chat:history", "8000"));

        Assert.Equal((ChatLimits.Most, 6_000), limits.For("Anthropic"));
        Assert.Equal((8_000, 12_000), limits.For("Gemini"));
        Assert.Equal((ChatLimits.Most, 12_000), limits.For("OpenAI"));
        Assert.Equal((ChatLimits.Most, 12_000), limits.For(null));
    }

    [Theory]
    [InlineData("Chat:History", "lots")]
    [InlineData("Chat:Passages", "50000")]
    [InlineData("OpenAI:Chat:History", "500")]
    public void A_limit_that_isnt_a_number_of_characters_within_range_stops_the_server_from_starting(string key, string value)
    {
        var refused = Assert.Throws<SettingsException>(() => Read((key, value)));

        Assert.Contains($"{key} is \"{value}\"", refused.Message);
        Assert.Contains("from 2,000 to 24,000", refused.Message);
    }

    [Fact]
    public async Task The_server_reads_them_when_it_starts()
    {
        var refused = await Assert.ThrowsAsync<SettingsException>(() => RunningApp.StartAsync("--Chat:Passages", "500"));

        Assert.Contains("Chat:Passages is \"500\"", refused.Message);
    }
}
