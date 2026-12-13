using System.Net;
using System.Text.Json;

using Google.GenAI;
using Google.GenAI.Types;

using Microsoft.Extensions.AI;

namespace Lapillos;

/// <summary>Google's Gemini, through the Gemini API (Google AI Studio's keys).</summary>
public static class Gemini
{
    /// <param name="connection">Replaces the client's HTTP connection, so tests can see what is sent.</param>
    public static ChatClientLanguageModel Create(ProviderSettings settings, HttpMessageHandler? connection = null)
    {
        // The key always comes from settings, and only the Gemini API is used. Left to itself, the SDK would read
        // GEMINI_API_KEY or GOOGLE_API_KEY, or switch to Google Cloud, and could spend from an account nobody chose.
        var client = new Client(
            enterprise: false,
            vertexAI: false,
            apiKey: settings.ApiKey,
            clientOptions: new ClientOptions
            {
                HttpClientFactory = () => new HttpClient(
                    new QuotaReader { InnerHandler = connection ?? new SocketsHttpHandler() }, disposeHandler: connection is null),
            });

        return new ChatClientLanguageModel(
            "Gemini",
            settings.Model,
            client.AsIChatClient(settings.Model),
            e => Describe(e, settings.Model),
            ct => client.Models.GetAsync(settings.Model, cancellationToken: ct),
            // The adapter passes on Gemini's count of the answer, which leaves out the thinking that Gemini charges for.
            reasoningApart: true);
    }

    /// <summary>The reader's message for one of Gemini's errors. It never repeats the key.</summary>
    private static Described? Describe(Exception e, string model) => e is not ApiException api ? null : api.StatusCode switch
    {
        400 when api.Message.Contains("API_KEY_INVALID") || api.Message.Contains("API key not valid") =>
            new("Gemini rejected the API key. Check the Gemini key in the settings.", ModelProblem.NotAccepted),
        401 or 403 => new(
            "Gemini rejected the API key, or it isn't allowed to use the Gemini API. Check the Gemini key in the settings.",
            ModelProblem.NotAccepted),
        404 => new($"Gemini doesn't offer the configured model, {model}, to this API key.", ModelProblem.NotAccepted),
        429 => new("Gemini is refusing requests: too many at once. Try again in a moment.", ModelProblem.Unavailable),
        >= 500 => new($"Gemini had a problem of its own ({api.StatusCode}). Try again in a moment.", ModelProblem.Unavailable),
        _ => new($"Gemini returned an error ({api.StatusCode}{(string.IsNullOrEmpty(api.Status) ? "" : $" {api.Status}")})."),
    };

    /// <summary>
    /// Gemini answers 429 both for too many requests in a minute, which pass in a moment, and for a quota that lasts
    /// longer, such as a day's, or spent credit. Only the names of the quotas in the error tell them apart, and the SDK
    /// keeps only the error's message, so they are read here, from Gemini's answer itself.
    /// </summary>
    private sealed class QuotaReader : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var response = await base.SendAsync(request, ct);
            if (response.StatusCode != HttpStatusCode.TooManyRequests)
            {
                return response;
            }

            // Kept, so that the SDK can still read it.
            await response.Content.LoadIntoBufferAsync(ct);
            if (OnlyPerMinute(await response.Content.ReadAsStringAsync(ct)))
            {
                return response;
            }

            response.Dispose();
            throw new LanguageModelException(
                "Gemini says this key is out of quota or credit for now.", problem: ModelProblem.OutOfQuota, provider: "Gemini");
        }

        /// <summary>True when every quota the error names is counted by the minute. An error naming none counts as out of quota.</summary>
        private static bool OnlyPerMinute(string body)
        {
            try
            {
                using var json = JsonDocument.Parse(body);
                var quotas = new List<string>();
                if (json.RootElement.TryGetProperty("error", out var error) && error.TryGetProperty("details", out var details)
                    && details.ValueKind == JsonValueKind.Array)
                {
                    foreach (var detail in details.EnumerateArray())
                    {
                        if (detail.ValueKind == JsonValueKind.Object && detail.TryGetProperty("violations", out var violations)
                            && violations.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var violation in violations.EnumerateArray())
                            {
                                if (violation.ValueKind == JsonValueKind.Object && violation.TryGetProperty("quotaId", out var id)
                                    && id.ValueKind == JsonValueKind.String)
                                {
                                    quotas.Add(id.GetString()!);
                                }
                            }
                        }
                    }
                }
                return quotas.Count > 0 && quotas.All(q => q.Contains("PerMinute", StringComparison.OrdinalIgnoreCase));
            }
            catch (JsonException)
            {
                return false;
            }
        }
    }
}
