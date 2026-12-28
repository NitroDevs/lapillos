namespace Lapillos;

/// <summary>The seam to the AI provider.</summary>
public interface ILanguageModel
{
    /// <summary>Recorded with everything it writes.</summary>
    public string Name { get; }

    public IAsyncEnumerable<string> StreamTextAsync(string instructions, string input, CancellationToken ct);

    /// <summary>
    /// Streams text from an input given in parts, which together read as one. All but the last part are likely to be sent
    /// again unchanged, at the start of a later request, so a provider that can keep them a while may do so, and charge
    /// less for them when they come again.
    /// </summary>
    public IAsyncEnumerable<string> StreamTextAsync(string instructions, IReadOnlyList<string> parts, CancellationToken ct) =>
        StreamTextAsync(instructions, string.Concat(parts), ct);

    /// <summary>Returns JSON that matches <paramref name="jsonSchema"/>.</summary>
    public Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, CancellationToken ct);

    /// <summary>
    /// Returns JSON that matches <paramref name="jsonSchema"/>, from a call given more thought and room than others, for a
    /// hard answer such as a Bridge. A model that can't be told how hard to think answers as it always does.
    /// </summary>
    public Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, Thinking thinking, CancellationToken ct) =>
        GetJsonAsync(instructions, input, jsonSchema, ct);

    /// <summary>Returns JSON that matches <paramref name="jsonSchema"/>, from the input and a Picture sent with it.</summary>
    /// <exception cref="LanguageModelException">The model can't look at pictures.</exception>
    public Task<string> GetJsonAsync(string instructions, string input, Picture picture, string jsonSchema, CancellationToken ct) =>
        throw new LanguageModelException($"{Name} can't look at pictures.");

    public Task<string> GetJsonAsync(string instructions, string input, Picture picture, string jsonSchema, Thinking thinking, CancellationToken ct) =>
        GetJsonAsync(instructions, input, picture, jsonSchema, ct);

    /// <summary>
    /// The model that writes one request from start to end. A choice among several gives the one chosen now, so that a
    /// switch while a request is being written doesn't finish it with another model.
    /// </summary>
    /// <param name="used">
    /// Told what each call to the provider used, once the call has finished, where the provider says. Calls that fail or
    /// are stopped part way may go untold.
    /// </param>
    public ILanguageModel ForRequest(Action<ModelUsage>? used = null) => this;
}

/// <summary>How hard the model thinks before it answers.</summary>
public enum ThinkingEffort { Low, Medium, High }

/// <summary>How hard the model thinks, and how much it may write, thinking included, for one call.</summary>
/// <param name="MaxOutputTokens">Everything it may write, its thinking included.</param>
public record Thinking(ThinkingEffort Effort, int MaxOutputTokens)
{
    /// <summary>What every call is given unless it asks for more.</summary>
    public static readonly Thinking Usual = new(ThinkingEffort.Low, 8_000);
}

/// <summary>What one call to an AI provider used, as the provider counted it.</summary>
/// <param name="InputTokens">Everything sent, <paramref name="CachedInputTokens"/> included.</param>
/// <param name="CachedInputTokens">Input the provider had kept from an earlier call, which some charge less for.</param>
/// <param name="OutputTokens">Everything written, <paramref name="ReasoningTokens"/> included, as providers charge for both.</param>
/// <param name="ReasoningTokens">The model's thinking, which the reader never sees, where the provider counts it apart.</param>
/// <param name="WebSearches">Searches the provider made with its own web search, which it charges a fee for beside the tokens.</param>
public record ModelUsage(
    string Provider, string Model, long InputTokens, long OutputTokens, long CachedInputTokens = 0, long ReasoningTokens = 0,
    long WebSearches = 0);

/// <summary>One provider's model, which the reader can switch to while the app runs.</summary>
public interface IProviderModel : ILanguageModel
{
    /// <summary>The provider's name, as the reader knows it and the settings name it, such as Gemini.</summary>
    public string Provider { get; }

    /// <summary>
    /// Fails with a <see cref="LanguageModelException"/> if the key isn't accepted or the model isn't offered. Costs
    /// nothing, and doesn't show that the account has credit left.
    /// </summary>
    public Task CheckKeyAsync(CancellationToken ct);

    /// <summary>
    /// Asks for a few words, which costs a small fraction of a cent, to show that the account has credit or quota again.
    /// </summary>
    /// <param name="used">Told what the words used, where the provider says.</param>
    public Task CheckCreditAsync(Action<ModelUsage>? used, CancellationToken ct);
}

/// <summary>What kind of failure a <see cref="LanguageModelException"/> is, for what can be done about it.</summary>
public enum ModelProblem
{
    /// <summary>Anything else, such as an answer that couldn't be read.</summary>
    Other,

    /// <summary>The provider refused the key, or doesn't offer the model to it: the settings need changing.</summary>
    NotAccepted,

    /// <summary>The account is out of credit or quota, until more is added or the quota resets.</summary>
    OutOfQuota,

    /// <summary>For now: the provider couldn't be reached, was busy, or had a problem of its own.</summary>
    Unavailable,
}

/// <summary>A failure whose message is written for the reader.</summary>
/// <param name="provider">The provider that failed, when one did.</param>
public class LanguageModelException(
    string message, Exception? inner = null, ModelProblem problem = ModelProblem.Other, string? provider = null)
    : Exception(message, inner)
{
    public ModelProblem Problem => problem;

    public string? Provider => provider;
}

/// <summary>A Picture as the reader sent it, checked to be an image of a kind every provider reads.</summary>
/// <param name="MediaType">image/jpeg, image/png, image/webp or image/gif.</param>
public record Picture(byte[] Bytes, string MediaType);
