using System.Net;
using System.Text.Json;

using Anthropic;
using Anthropic.Core;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;

using Microsoft.Extensions.AI;

namespace Lapillos;

/// <summary>Anthropic's Claude, through the Messages API.</summary>
public static class AnthropicProvider
{
    /// <summary>Where Anthropic's API is, whatever the environment says.</summary>
    public const string Endpoint = "https://api.anthropic.com";

    /// <param name="connection">Replaces the client's HTTP connection, so tests can see what is sent.</param>
    public static ChatClientLanguageModel Create(ProviderSettings settings, HttpMessageHandler? connection = null)
    {
        // The key and address always come from settings. Left to itself, the SDK would read ANTHROPIC_API_KEY,
        // ANTHROPIC_BASE_URL and ANTHROPIC_CUSTOM_HEADERS, and could send the text, or spend, somewhere nobody chose.
        var options = new ClientOptions
        {
            ApiKey = settings.ApiKey,
            BaseUrl = Endpoint,
            ExtraHeaders = new Dictionary<string, string>(),
            // Its spans could otherwise record the text, if the environment asked for that.
            OpenTelemetry = false,
        };
        if (connection is not null)
        {
            // Tests answer at once, so the SDK's waits between tries would only slow them.
            options = options with { HttpClient = new HttpClient(connection, false), MaxRetries = 0 };
        }

        var client = new AnthropicClient(options);

        return new ChatClientLanguageModel(
            "Anthropic",
            settings.Model,
            // Adaptive thinking, with the low effort that ChatClientLanguageModel asks for, as current models take it.
            client.AsIChatClient(settings.Model, thinkingMode: AnthropicThinkingMode.Adaptive),
            e => Describe(e, settings.Model),
            ct => client.Models.Retrieve(settings.Model, cancellationToken: ct),
            keep: Keep);
    }

    /// <summary>
    /// Anthropic keeps a request's start for five minutes only where it is marked, and finds it again only at a mark, or
    /// a part's end not far before one. So the first part, which holds what changes least, and the last part likely sent
    /// again are marked, and each later request, sent with one or two parts more, meets the earlier mark at a part's end.
    /// A start shorter than the model's least is sent as it is, and not kept.
    /// </summary>
    private static void Keep(ChatOptions options, IList<AIContent> parts, string key)
    {
        parts[0].WithCacheControl(new CacheControlEphemeral());
        parts[^2].WithCacheControl(new CacheControlEphemeral());
    }

    /// <summary>The reader's message for one of Anthropic's errors. It never repeats the key.</summary>
    private static Described? Describe(Exception e, string model)
    {
        if (e is AnthropicIOException)
        {
            return new("Couldn't reach Anthropic. Check the internet connection.", ModelProblem.Unavailable);
        }

        if (e is not AnthropicServiceException service)
        {
            return null;
        }

        int? status = service is AnthropicApiException { StatusCode: { } code } ? (int)code : null;
        string? kind = ErrorType(service);
        string message = service.ApiMessage ?? "";

        if (kind is "billing_error" || status is (int)HttpStatusCode.PaymentRequired
            || message.Contains("credit balance", StringComparison.OrdinalIgnoreCase)
            || message.Contains("usage limit", StringComparison.OrdinalIgnoreCase)
            || message.Contains("spend limit", StringComparison.OrdinalIgnoreCase))
        {
            return new("Anthropic says this account is out of credit or has reached its spending limit.", ModelProblem.OutOfQuota);
        }

        return (kind, status) switch
        {
            ("authentication_error", _) or (_, 401) => new(
                "Anthropic rejected the API key. Check the Anthropic key in the settings.", ModelProblem.NotAccepted),
            ("permission_error", _) or (_, 403) => new(
                "Anthropic rejected the API key, or it isn't allowed to use this model. Check the Anthropic key in the settings.",
                ModelProblem.NotAccepted),
            ("not_found_error", _) or (_, 404) => new(
                $"Anthropic doesn't offer the configured model, {model}, to this API key.", ModelProblem.NotAccepted),
            ("rate_limit_error", _) or (_, 429) => new(
                "Anthropic is refusing requests: too many at once. Try again in a moment.", ModelProblem.Unavailable),
            ("overloaded_error", _) or (_, 529) => new(
                "Anthropic is busy with other requests. Try again in a moment.", ModelProblem.Unavailable),
            (_, >= 500) => new($"Anthropic had a problem of its own ({status}). Try again in a moment.", ModelProblem.Unavailable),
            ("api_error" or "timeout_error", _) => new(
                "Anthropic had a problem of its own. Try again in a moment.", ModelProblem.Unavailable),
            (_, { } s) => new($"Anthropic returned an error ({s}{(kind is null ? "" : $" {kind}")})."),
            _ => new($"Anthropic stopped with an error{(kind is null ? "." : $" ({kind}).")}"),
        };
    }

    /// <summary>The type in Anthropic's error, such as billing_error, from the answer or the stream's error event.</summary>
    private static string? ErrorType(AnthropicServiceException e)
    {
        try
        {
            var body = e.Body;
            if (body.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (body.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
            {
                body = error;
            }

            return body.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String
                ? type.GetString()
                : null;
        }
        catch (Exception x) when (x is InvalidOperationException or JsonException or FormatException)
        {
            return null;
        }
    }
}
