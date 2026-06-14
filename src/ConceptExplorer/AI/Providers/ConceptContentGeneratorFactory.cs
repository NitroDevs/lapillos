using Anthropic.SDK;
using ConceptExplorer.Storage;
using GenerativeAI.Microsoft;
using Microsoft.Extensions.AI;
using OpenAI;

namespace ConceptExplorer.AI.Providers;

public class ConceptContentGeneratorFactory(ISettingsRepository settings) : IConceptContentGeneratorFactory
{
    private IConceptContentGenerator? _cached;
    private Domain.ProviderType? _cachedProvider;

    public async Task<IConceptContentGenerator> GetCurrentAsync(CancellationToken ct = default)
    {
        var appSettings = await settings.GetAsync(ct);

        if (_cached is not null && _cachedProvider == appSettings.Provider)
            return _cached;

        _cached = appSettings.Provider switch
        {
            Domain.ProviderType.Claude => BuildClaude(appSettings.ApiKey),
            Domain.ProviderType.OpenAI => BuildOpenAI(appSettings.ApiKey),
            Domain.ProviderType.Gemini => BuildGemini(appSettings.ApiKey),
            _ => throw new InvalidOperationException($"Unknown provider: {appSettings.Provider}")
        };
        _cachedProvider = appSettings.Provider;
        return _cached;
    }

    private static MeaiConceptContentGenerator BuildClaude(string apiKey)
    {
        // APIAuthentication has implicit cast from string
        IChatClient chatClient = new AnthropicClient(apiKey).Messages;
        return new MeaiConceptContentGenerator(chatClient);
    }

    private static MeaiConceptContentGenerator BuildOpenAI(string apiKey)
    {
        IChatClient chatClient = new OpenAIClient(apiKey).GetChatClient("gpt-4o").AsIChatClient();
        return new MeaiConceptContentGenerator(chatClient);
    }

    private static MeaiConceptContentGenerator BuildGemini(string apiKey)
    {
        IChatClient chatClient = new GenerativeAIChatClient(apiKey, "gemini-1.5-flash");
        return new MeaiConceptContentGenerator(chatClient);
    }
}
