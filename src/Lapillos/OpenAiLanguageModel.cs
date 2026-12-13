using System.ClientModel;
using System.Runtime.CompilerServices;
using OpenAI;
using OpenAI.Responses;

namespace Lapillos;

public class OpenAiLanguageModel(IConfiguration config, Func<HttpClient>? httpClient = null) : ILanguageModel
{
    private readonly string _model = config["OpenAI:Model"] ?? throw new InvalidOperationException("OpenAI:Model is not set.");
    private readonly Lazy<ResponsesClient> _client = new(() =>
        config["OpenAI:ApiKey"] is { Length: > 0 } key
            ? new ResponsesClient(new ApiKeyCredential(key), Options(httpClient))
            : throw new LanguageModelException("No OpenAI API key is set. The README explains how to add one."),
        LazyThreadSafetyMode.PublicationOnly);

    public string Name => _model;

    private static ResponsesClientOptions Options(Func<HttpClient>? httpClient) => httpClient is null
        ? new()
        : new() { Transport = new System.ClientModel.Primitives.HttpClientPipelineTransport(httpClient()) };

    public async IAsyncEnumerable<string> StreamTextAsync(
        string instructions, string input, [EnumeratorCancellation] CancellationToken ct)
    {
        var options = Options(instructions, input);
        options.StreamingEnabled = true;
        await using var result = await CallAsync(() => _client.Value.CreateResponseStreamingAsync(options, ct));
        await using var updates = ((IAsyncEnumerable<StreamingResponseUpdate>)result).GetAsyncEnumerator(ct);

        while (await CallAsync(async () => await updates.MoveNextAsync()))
        {
            switch (updates.Current)
            {
                case StreamingResponseOutputTextDeltaUpdate text:
                    yield return text.Delta;
                    break;
                case StreamingResponseErrorUpdate error:
                    throw new LanguageModelException($"OpenAI stopped with an error: {error.Message}");
                case StreamingResponseFailedUpdate failed:
                    throw new LanguageModelException($"OpenAI stopped with an error: {failed.Response.Error?.Message}");
                case StreamingResponseIncompleteUpdate:
                    throw new LanguageModelException("OpenAI stopped before the text was finished.");
            }
        }
    }

    public async Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, CancellationToken ct)
    {
        var options = Options(instructions, input);
        options.TextOptions = new ResponseTextOptions
        {
            TextFormat = ResponseTextFormat.CreateJsonSchemaFormat("result", BinaryData.FromString(jsonSchema), null, true),
        };
        ResponseResult response = await CallAsync(() => _client.Value.CreateResponseAsync(options, ct));
        return response.Status == ResponseStatus.Completed
            ? response.GetOutputText()
            : throw new LanguageModelException("OpenAI did not finish its answer.");
    }

    private CreateResponseOptions Options(string instructions, string input) =>
        new(_model, [ResponseItem.CreateUserMessageItem(input)])
        {
            Instructions = instructions,
            StoredOutputEnabled = false,
            // Includes reasoning tokens, so it is well above the length of any answer.
            MaxOutputTokenCount = 8000,
            ReasoningOptions = new() { ReasoningEffortLevel = ResponseReasoningEffortLevel.Low },
        };

    private static async Task<T> CallAsync<T>(Func<Task<T>> call)
    {
        try
        {
            return await call();
        }
        catch (ClientResultException e)
        {
            throw new LanguageModelException(e.Status switch
            {
                401 => "OpenAI rejected the API key. Check the one saved in user secrets.",
                404 => "OpenAI doesn't offer the configured model to this API key.",
                429 => "OpenAI is refusing requests: too many at once, or the account is out of credit.",
                _ => $"OpenAI returned an error ({e.Status}).",
            }, e);
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            throw new LanguageModelException("Couldn't reach OpenAI. Check the internet connection.", e);
        }
    }
}
