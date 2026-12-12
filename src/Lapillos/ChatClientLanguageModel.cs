using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace Lapillos;

/// <summary>
/// Writes with any provider that offers an <see cref="IChatClient"/>, so that each provider only builds its client and
/// says what its errors mean.
/// </summary>
/// <param name="provider">The provider's name, as the reader knows it, for messages.</param>
/// <param name="model">The model's name, recorded with everything it writes.</param>
/// <param name="describe">The reader's message for one of the provider's own errors, or null if it isn't one.</param>
/// <param name="checkKey">A call that costs nothing and fails if the key or model is wrong.</param>
public class ChatClientLanguageModel(
    string provider,
    string model,
    IChatClient client,
    Func<Exception, string?> describe,
    Func<CancellationToken, Task> checkKey) : ILanguageModel
{
    public string Name => model;

    public string Provider => provider;

    public async IAsyncEnumerable<string> StreamTextAsync(
        string instructions, string input, [EnumeratorCancellation] CancellationToken ct)
    {
        await using var updates = client.GetStreamingResponseAsync(Messages(input), Options(instructions), ct)
            .GetAsyncEnumerator(ct);

        while (await CallAsync(async () => await updates.MoveNextAsync(), ct))
        {
            // Text holds only the answer: the model's thinking arrives as other content.
            if (updates.Current.Text is { Length: > 0 } text) yield return text;
            CheckFinished(updates.Current.FinishReason);
        }
    }

    public async Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, CancellationToken ct)
    {
        var options = Options(instructions);
        options.ResponseFormat = ChatResponseFormat.ForJsonSchema(JsonElement.Parse(jsonSchema), "result");
        var response = await CallAsync(() => client.GetResponseAsync(Messages(input), options, ct), ct);
        CheckFinished(response.FinishReason);
        return response.Text;
    }

    /// <summary>
    /// Fails with a message for the reader if the key isn't accepted or the model isn't offered. It doesn't show that
    /// the account has credit left.
    /// </summary>
    public Task CheckKeyAsync(CancellationToken ct) => CallAsync(async () =>
    {
        await checkKey(ct);
        return true;
    }, ct);

    private static ChatMessage[] Messages(string input) => [new(ChatRole.User, input)];

    private static ChatOptions Options(string instructions) => new()
    {
        Instructions = instructions,
        // Includes reasoning tokens, so it is well above the length of any answer.
        MaxOutputTokens = 8000,
        Reasoning = new() { Effort = ReasoningEffort.Low },
    };

    private void CheckFinished(ChatFinishReason? reason)
    {
        // Some adapters report a reason they don't know as a content filter, so both read the same.
        if (reason == ChatFinishReason.Length || reason == ChatFinishReason.ContentFilter)
            throw new LanguageModelException($"{provider} stopped before the text was finished.");
    }

    private async Task<T> CallAsync<T>(Func<Task<T>> call, CancellationToken ct)
    {
        try
        {
            return await call();
        }
        catch (OperationCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new LanguageModelException($"{provider} took too long to answer.", e);
        }
        catch (Exception e) when (e is not (LanguageModelException or OperationCanceledException))
        {
            if (describe(e) is { } message) throw new LanguageModelException(message, e);
            if (e is HttpRequestException or IOException)
                throw new LanguageModelException($"Couldn't reach {provider}. Check the internet connection.", e);
            throw;
        }
    }
}
