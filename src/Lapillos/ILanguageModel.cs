namespace Lapillos;

/// <summary>The seam to the AI provider.</summary>
public interface ILanguageModel
{
    /// <summary>Recorded with everything it writes.</summary>
    string Name { get; }

    IAsyncEnumerable<string> StreamTextAsync(string instructions, string input, CancellationToken ct);

    /// <summary>Returns JSON that matches <paramref name="jsonSchema"/>.</summary>
    Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, CancellationToken ct);
}

/// <summary>A failure whose message is written for the reader.</summary>
public class LanguageModelException(string message, Exception? inner = null) : Exception(message, inner);
