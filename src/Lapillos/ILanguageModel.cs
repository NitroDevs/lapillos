namespace Lapillos;

/// <summary>The seam to the AI provider.</summary>
public interface ILanguageModel
{
    /// <summary>Recorded with everything it writes.</summary>
    string Name { get; }

    IAsyncEnumerable<string> StreamTextAsync(string instructions, string input, CancellationToken ct);

    /// <summary>Returns JSON that matches <paramref name="jsonSchema"/>.</summary>
    Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, CancellationToken ct);

    /// <summary>
    /// The model that writes one request from start to end. A choice among several gives the one chosen now, so that a
    /// switch while a request is being written doesn't finish it with another model.
    /// </summary>
    ILanguageModel ForRequest() => this;
}

/// <summary>One provider's model, which the reader can switch to while the app runs.</summary>
public interface IProviderModel : ILanguageModel
{
    /// <summary>The provider's name, as the reader knows it and the settings name it, such as Gemini.</summary>
    string Provider { get; }

    /// <summary>
    /// Fails with a <see cref="LanguageModelException"/> if the key isn't accepted or the model isn't offered. Costs
    /// nothing, and doesn't show that the account has credit left.
    /// </summary>
    Task CheckKeyAsync(CancellationToken ct);

    /// <summary>
    /// Asks for a few words, which costs a small fraction of a cent, to show that the account has credit or quota again.
    /// </summary>
    Task CheckCreditAsync(CancellationToken ct);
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
