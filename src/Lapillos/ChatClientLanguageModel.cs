using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace Lapillos;

/// <summary>The reader's message for one of a provider's own errors, and what kind of failure it is.</summary>
public record Described(string Message, ModelProblem Problem = ModelProblem.Other);

/// <summary>
/// Writes with any provider that offers an <see cref="IChatClient"/>, so that each provider only builds its client and
/// says what its errors mean.
/// </summary>
/// <param name="provider">The provider's name, as the reader knows it, for messages.</param>
/// <param name="model">The model's name, recorded with everything it writes.</param>
/// <param name="describe">The reader's message for one of the provider's own errors, or null if it isn't one.</param>
/// <param name="checkKey">A call that costs nothing and fails if the key or model is wrong.</param>
/// <param name="adjust">Sets what the provider needs beyond the options common to all, on every request.</param>
/// <param name="stopped">
/// Says, from the provider's own form of an answer or a streamed update, that it stopped short, where the adapter doesn't
/// report it.
/// </param>
public class ChatClientLanguageModel(
    string provider,
    string model,
    IChatClient client,
    Func<Exception, Described?> describe,
    Func<CancellationToken, Task> checkKey,
    Action<ChatOptions>? adjust = null,
    Func<object?, Described?>? stopped = null) : IProviderModel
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
            CheckFinished(updates.Current.FinishReason, updates.Current.RawRepresentation, updates.Current.Contents);
        }
    }

    public async Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, CancellationToken ct)
    {
        var options = Options(instructions);
        options.ResponseFormat = ChatResponseFormat.ForJsonSchema(JsonElement.Parse(jsonSchema), "result");
        var response = await CallAsync(() => client.GetResponseAsync(Messages(input), options, ct), ct);
        CheckFinished(response.FinishReason, response.RawRepresentation, response.Messages.SelectMany(m => m.Contents));
        return response.Text;
    }

    public Task CheckKeyAsync(CancellationToken ct) => CallAsync(async () =>
    {
        await checkKey(ct);
        return true;
    }, ct);

    public Task CheckCreditAsync(CancellationToken ct) => CallAsync(async () =>
    {
        var options = Options("Reply with the one word OK.");
        // Enough for a word after a little thinking. An answer cut short still shows that the account can pay for one.
        options.MaxOutputTokens = 64;
        await client.GetResponseAsync(Messages("Are you there?"), options, ct);
        return true;
    }, ct);

    private static ChatMessage[] Messages(string input) => [new(ChatRole.User, input)];

    private ChatOptions Options(string instructions)
    {
        var options = new ChatOptions
        {
            Instructions = instructions,
            // Includes reasoning tokens, so it is well above the length of any answer.
            MaxOutputTokens = 8000,
            Reasoning = new() { Effort = ReasoningEffort.Low },
        };
        adjust?.Invoke(options);
        return options;
    }

    private void CheckFinished(ChatFinishReason? reason, object? raw, IEnumerable<AIContent> contents)
    {
        // Some adapters report a reason they don't know as a content filter, so both read the same.
        if (reason == ChatFinishReason.Length || reason == ChatFinishReason.ContentFilter)
            throw new LanguageModelException($"{provider} stopped before the text was finished.", provider: provider);
        if (stopped?.Invoke(raw) is { } described)
            throw new LanguageModelException(described.Message, problem: described.Problem, provider: provider);
        if (contents.OfType<ErrorContent>().FirstOrDefault() is { } error)
            throw new LanguageModelException($"{provider} stopped with an error: {error.Message}", provider: provider);
    }

    private async Task<T> CallAsync<T>(Func<Task<T>> call, CancellationToken ct)
    {
        try
        {
            return await call();
        }
        catch (OperationCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new LanguageModelException($"{provider} took too long to answer.", e, ModelProblem.Unavailable, provider);
        }
        catch (Exception e) when (e is not (LanguageModelException or OperationCanceledException))
        {
            if (describe(e) is { } described)
                throw new LanguageModelException(described.Message, e, described.Problem, provider);
            if (e is HttpRequestException or IOException)
                throw new LanguageModelException(
                    $"Couldn't reach {provider}. Check the internet connection.", e, ModelProblem.Unavailable, provider);
            throw;
        }
    }
}
