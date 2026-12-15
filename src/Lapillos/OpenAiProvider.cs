using System.ClientModel;
using System.ClientModel.Primitives;
using System.Text.Json;

using Microsoft.Extensions.AI;

using OpenAI;
using OpenAI.Responses;

namespace Lapillos;

/// <summary>OpenAI, through its Responses API.</summary>
public static class OpenAiProvider
{
    /// <summary>Where OpenAI's API is, whatever the environment says.</summary>
    public static readonly Uri Endpoint = new("https://api.openai.com/v1");

    /// <param name="connection">Replaces the client's HTTP connection, so tests can see what is sent.</param>
    public static ChatClientLanguageModel Create(ProviderSettings settings, HttpMessageHandler? connection = null)
    {
        var options = new OpenAIClientOptions { Endpoint = Endpoint };
        if (connection is not null)
        {
            options.Transport = new HttpClientPipelineTransport(new HttpClient(connection, false));
        }

        var client = new OpenAIClient(new ApiKeyCredential(settings.ApiKey!), options);

        return new ChatClientLanguageModel(
            "OpenAI",
            settings.Model,
            client.GetResponsesClient().AsIChatClient(settings.Model),
            e => Describe(e, settings.Model),
            ct => client.GetOpenAIModelClient().GetModelAsync(settings.Model, ct),
            o =>
            {
                // Nothing is kept at OpenAI after it answers.
                o.RawRepresentationFactory = _ => new CreateResponseOptions { StoredOutputEnabled = false };
                // OpenAI then holds the answer to the schema while writing, rather than only aiming for it.
                (o.AdditionalProperties ??= [])["strict"] = true;
            },
            Stopped,
            keep: (o, _, key) =>
                // OpenAI keeps the start of every request it can by itself. The key sends those that start the same way to
                // the same place, where what it kept is.
                o.RawRepresentationFactory = _ => new CreateResponseOptions { StoredOutputEnabled = false, PromptCacheKey = key });
    }

    /// <summary>The reader's message for one of OpenAI's errors. It never repeats the key.</summary>
    private static Described? Describe(Exception e, string model) => e is not ClientResultException api ? null : api.Status switch
    {
        401 => new("OpenAI rejected the API key. Check the OpenAI key in the settings.", ModelProblem.NotAccepted),
        403 => new(
            "OpenAI rejected the API key, or it isn't allowed to use this model. Check the OpenAI key in the settings.",
            ModelProblem.NotAccepted),
        404 => new($"OpenAI doesn't offer the configured model, {model}, to this API key.", ModelProblem.NotAccepted),
        429 when ErrorCode(api) is "insufficient_quota" => new(
            "OpenAI says this account is out of credit or quota.", ModelProblem.OutOfQuota),
        429 => new("OpenAI is refusing requests: too many at once. Try again in a moment.", ModelProblem.Unavailable),
        >= 500 => new($"OpenAI had a problem of its own ({api.Status}). Try again in a moment.", ModelProblem.Unavailable),
        _ => new($"OpenAI returned an error ({api.Status})."),
    };

    /// <summary>A stop that the adapter passes on as an ordinary answer, or as an update with nothing in it.</summary>
    private static Described? Stopped(object? raw) => raw switch
    {
        StreamingResponseIncompleteUpdate => new("OpenAI stopped before the text was finished."),
        StreamingResponseFailedUpdate failed => Failed(failed.Response),
        ResponseResult { Status: ResponseStatus.Failed } failed => Failed(failed),
        _ => null,
    };

    private static Described Failed(ResponseResult response) => new(
        $"OpenAI stopped with an error{(response.Error?.Message is { Length: > 0 } message ? $": {message}" : ".")}",
        ModelProblem.Unavailable);

    /// <summary>The code in OpenAI's error, such as insufficient_quota, if it gave one.</summary>
    private static string? ErrorCode(ClientResultException e)
    {
        try
        {
            var body = e.GetRawResponse()?.Content;
            if (body is null)
            {
                return null;
            }

            using var json = JsonDocument.Parse(body.ToMemory());
            return json.RootElement.TryGetProperty("error", out var error)
                && error.ValueKind == JsonValueKind.Object
                && error.TryGetProperty("code", out var code)
                && code.ValueKind == JsonValueKind.String
                    ? code.GetString()
                    : null;
        }
        catch (Exception x) when (x is JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}
