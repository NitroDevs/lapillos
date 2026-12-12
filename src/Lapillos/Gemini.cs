using Google.GenAI;
using Google.GenAI.Types;
using Microsoft.Extensions.AI;

namespace Lapillos;

/// <summary>Google's Gemini, through the Gemini API (Google AI Studio's keys).</summary>
public static class Gemini
{
    /// <param name="httpClient">Replaces the client's HTTP connection, so tests can see what is sent.</param>
    public static ChatClientLanguageModel Create(ProviderSettings settings, Func<HttpClient>? httpClient = null)
    {
        // The key always comes from settings, and only the Gemini API is used. Left to itself, the SDK would read
        // GEMINI_API_KEY or GOOGLE_API_KEY, or switch to Google Cloud, and could spend from an account nobody chose.
        var client = new Client(
            enterprise: false,
            vertexAI: false,
            apiKey: settings.ApiKey,
            clientOptions: httpClient is null ? null : new ClientOptions { HttpClientFactory = httpClient });

        return new ChatClientLanguageModel(
            "Gemini",
            settings.Model,
            client.AsIChatClient(settings.Model),
            e => Describe(e, settings.Model),
            ct => client.Models.GetAsync(settings.Model, cancellationToken: ct));
    }

    /// <summary>The reader's message for one of Gemini's errors. It never repeats the key.</summary>
    private static string? Describe(Exception e, string model) => e is not ApiException api ? null : api.StatusCode switch
    {
        400 when api.Message.Contains("API_KEY_INVALID") || api.Message.Contains("API key not valid") =>
            "Gemini rejected the API key. Check the Gemini key in the settings.",
        401 or 403 =>
            "Gemini rejected the API key, or it isn't allowed to use the Gemini API. Check the Gemini key in the settings.",
        404 => $"Gemini doesn't offer the configured model, {model}, to this API key.",
        429 => "Gemini is refusing requests: too many at once, or the key is out of quota.",
        >= 500 => $"Gemini had a problem of its own ({api.StatusCode}). Try again in a moment.",
        _ => $"Gemini returned an error ({api.StatusCode}{(string.IsNullOrEmpty(api.Status) ? "" : $" {api.Status}")}).",
    };
}
