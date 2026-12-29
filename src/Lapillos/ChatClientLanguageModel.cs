using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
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
/// <param name="reasoningApart">
/// True where the adapter counts the model's thinking apart from its output, rather than as part of it as
/// Microsoft.Extensions.AI asks. Providers charge for thinking as output either way.
/// </param>
/// <param name="keep">
/// Asks the provider to keep the start of an input given in parts, where it can't see for itself what repeats: given the
/// request's options, the parts, all but the last of which are likely sent again, and a name for the start they make.
/// </param>
public class ChatClientLanguageModel(
    string provider,
    string model,
    IChatClient client,
    Func<Exception, Described?> describe,
    Func<CancellationToken, Task> checkKey,
    Action<ChatOptions>? adjust = null,
    Func<object?, Described?>? stopped = null,
    bool reasoningApart = false,
    Action<ChatOptions, IList<AIContent>, string>? keep = null) : IProviderModel
{
    public string Name => model;

    public string Provider => provider;

    public ILanguageModel ForRequest(Action<ModelUsage>? used = null) => used is null ? this : new Metered(this, used);

    public IAsyncEnumerable<string> StreamTextAsync(string instructions, string input, CancellationToken ct) =>
        StreamTextAsync(instructions, [input], null, ct);

    public IAsyncEnumerable<string> StreamTextAsync(string instructions, IReadOnlyList<string> parts, CancellationToken ct) =>
        StreamTextAsync(instructions, parts, null, ct);

    public Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, CancellationToken ct) =>
        GetJsonAsync(instructions, input, jsonSchema, (Action<ModelUsage>?)null, ct);

    public Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, Thinking thinking, CancellationToken ct) =>
        GetJsonAsync(instructions, Messages(input), jsonSchema, null, ct, thinking);

    public Task<string> GetJsonAsync(string instructions, string input, Picture picture, string jsonSchema, CancellationToken ct) =>
        GetJsonAsync(instructions, Messages(input, picture), jsonSchema, null, ct);

    public Task<string> GetJsonAsync(string instructions, string input, Picture picture, string jsonSchema, Thinking thinking, CancellationToken ct) =>
        GetJsonAsync(instructions, Messages(input, picture), jsonSchema, null, ct, thinking);

    public Task CheckKeyAsync(CancellationToken ct) => CallAsync(async () =>
    {
        await checkKey(ct);
        return true;
    }, ct);

    public Task CheckCreditAsync(Action<ModelUsage>? used, CancellationToken ct) => CallAsync(async () =>
    {
        var options = Options("Reply with the one word OK.");
        // Enough for a word after a little thinking. An answer cut short still shows that the account can pay for one.
        options.MaxOutputTokens = 64;
        var response = await client.GetResponseAsync(Messages("Are you there?"), options, ct);
        Report(response.Usage, used);
        return true;
    }, ct);

    private async IAsyncEnumerable<string> StreamTextAsync(
        string instructions, IReadOnlyList<string> parts, Action<ModelUsage>? used, [EnumeratorCancellation] CancellationToken ct)
    {
        var options = Options(instructions);
        List<AIContent> contents = [.. parts.Where(p => p.Length > 0).Select(p => new TextContent(p))];
        if (keep is not null && contents.Count > 1)
        {
            keep(options, contents, KeyOf(instructions, parts[0]));
        }

        await using var updates = client.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, contents)], options, ct)
            .GetAsyncEnumerator(ct);

        UsageDetails? usage = null;
        while (await CallAsync(async () => await updates.MoveNextAsync(), ct))
        {
            // Text holds only the answer: the model's thinking arrives as other content.
            if (updates.Current.Text is { Length: > 0 } text)
            {
                yield return text;
            }
            // Each part of a stream counts only what is new, so the parts add up to the whole.
            foreach (var part in updates.Current.Contents.OfType<UsageContent>())
            {
                usage ??= new UsageDetails();
                usage.Add(part.Details);
            }
            CheckFinished(updates.Current.FinishReason, updates.Current.RawRepresentation, updates.Current.Contents);
        }
        Report(usage, used);
    }

    private Task<string> GetJsonAsync(
        string instructions, string input, string jsonSchema, Action<ModelUsage>? used, CancellationToken ct) =>
        GetJsonAsync(instructions, Messages(input), jsonSchema, used, ct);

    private async Task<string> GetJsonAsync(
        string instructions, ChatMessage[] messages, string jsonSchema, Action<ModelUsage>? used, CancellationToken ct,
        Thinking? thinking = null)
    {
        var options = Options(instructions, thinking);
        options.ResponseFormat = ChatResponseFormat.ForJsonSchema(JsonElement.Parse(jsonSchema), "result");
        var response = await CallAsync(() => client.GetResponseAsync(messages, options, ct), ct);
        // Paid for even if the answer turns out to be no use.
        Report(response.Usage, used);
        CheckFinished(response.FinishReason, response.RawRepresentation, response.Messages.SelectMany(m => m.Contents));
        return response.Text;
    }

    private void Report(UsageDetails? usage, Action<ModelUsage>? used)
    {
        if (usage is null || used is null)
        {
            return;
        }

        long reasoning = usage.ReasoningTokenCount ?? 0;
        long output = usage.OutputTokenCount ?? 0;
        used(new ModelUsage(
            provider,
            model,
            usage.InputTokenCount ?? 0,
            reasoningApart ? output + reasoning : output,
            usage.CachedInputTokenCount ?? 0,
            reasoning));
    }

    private static ChatMessage[] Messages(string input) => [new(ChatRole.User, input)];

    /// <summary>
    /// A name for requests that start the same way, from the instructions and the first part, which says nothing of what
    /// they hold.
    /// </summary>
    private static string KeyOf(string instructions, string first) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{instructions}\n{first}")))[..32];

    private static ChatMessage[] Messages(string input, Picture picture) =>
        [new(ChatRole.User, [new DataContent(picture.Bytes, picture.MediaType), new TextContent(input)])];

    private ChatOptions Options(string instructions, Thinking? thinking = null)
    {
        thinking ??= Thinking.Usual;
        var options = new ChatOptions
        {
            Instructions = instructions,
            // Includes reasoning tokens, so it is well above the length of any answer.
            MaxOutputTokens = thinking.MaxOutputTokens,
            Reasoning = new()
            {
                Effort = thinking.Effort switch
                {
                    ThinkingEffort.High => ReasoningEffort.High,
                    ThinkingEffort.Medium => ReasoningEffort.Medium,
                    _ => ReasoningEffort.Low,
                },
            },
        };
        adjust?.Invoke(options);
        return options;
    }

    private void CheckFinished(ChatFinishReason? reason, object? raw, IEnumerable<AIContent> contents)
    {
        // Some adapters report a reason they don't know as a content filter, so both read the same.
        if (reason == ChatFinishReason.Length || reason == ChatFinishReason.ContentFilter)
        {
            throw new LanguageModelException($"{provider} stopped before the text was finished.", provider: provider);
        }

        if (stopped?.Invoke(raw) is { } described)
        {
            throw new LanguageModelException(described.Message, problem: described.Problem, provider: provider);
        }

        if (contents.OfType<ErrorContent>().FirstOrDefault() is { } error)
        {
            throw new LanguageModelException($"{provider} stopped with an error: {error.Message}", provider: provider);
        }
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
            {
                throw new LanguageModelException(described.Message, e, described.Problem, provider);
            }

            if (e is HttpRequestException or IOException)
            {
                throw new LanguageModelException(
                    $"Couldn't reach {provider}. Check the internet connection.", e, ModelProblem.Unavailable, provider);
            }

            throw;
        }
    }

    /// <summary>One request's model, which tells what each call used.</summary>
    private sealed class Metered(ChatClientLanguageModel model, Action<ModelUsage> used) : ILanguageModel
    {
        public string Name => model.Name;

        public ILanguageModel ForRequest(Action<ModelUsage>? used = null) => model.ForRequest(used);

        public IAsyncEnumerable<string> StreamTextAsync(string instructions, string input, CancellationToken ct) =>
            model.StreamTextAsync(instructions, [input], used, ct);

        public IAsyncEnumerable<string> StreamTextAsync(string instructions, IReadOnlyList<string> parts, CancellationToken ct) =>
            model.StreamTextAsync(instructions, parts, used, ct);

        public Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, CancellationToken ct) =>
            model.GetJsonAsync(instructions, input, jsonSchema, used, ct);

        public Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, Thinking thinking, CancellationToken ct) =>
            model.GetJsonAsync(instructions, Messages(input), jsonSchema, used, ct, thinking);

        public Task<string> GetJsonAsync(string instructions, string input, Picture picture, string jsonSchema, CancellationToken ct) =>
            model.GetJsonAsync(instructions, Messages(input, picture), jsonSchema, used, ct);

        public Task<string> GetJsonAsync(string instructions, string input, Picture picture, string jsonSchema, Thinking thinking, CancellationToken ct) =>
            model.GetJsonAsync(instructions, Messages(input, picture), jsonSchema, used, ct, thinking);
    }
}
