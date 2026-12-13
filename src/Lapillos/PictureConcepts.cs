using System.Text.Json;

namespace Lapillos;

/// <summary>A Picture as the browser sends it, in base64.</summary>
/// <param name="MediaType">image/jpeg, image/png, image/webp or image/gif.</param>
public record PictureUpload(string? MediaType, string? Data);

/// <summary>
/// Names the starting Concept of a Knowledge Journey from a Picture the reader gives, and the question they ask about
/// it, if they ask one. The Picture is only looked at, never kept.
/// </summary>
public static class PictureConcepts
{
    /// <summary>The most a Picture may be, once decoded. The web app makes them much smaller before sending.</summary>
    public const int MaxBytes = 5 * 1024 * 1024;

    /// <summary>The most a question about a Picture may be.</summary>
    public const int MaxQuestion = 200;

    /// <summary>What each kind of image starts with, so that a file is taken for what it is, not what it says it is.</summary>
    private static readonly (string MediaType, byte?[] Start)[] Kinds =
    [
        ("image/jpeg", [0xFF, 0xD8, 0xFF]),
        ("image/png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]),
        ("image/gif", [0x47, 0x49, 0x46, 0x38]),
        // RIFF, four bytes of length, then WEBP.
        ("image/webp", [0x52, 0x49, 0x46, 0x46, null, null, null, null, 0x57, 0x45, 0x42, 0x50]),
    ];

    /// <summary>The Picture, or nothing when it isn't one of the kinds every provider reads, or is too big.</summary>
    public static Picture? Read(PictureUpload upload)
    {
        if (upload.Data is not { Length: > 0 } data || data.Length > (MaxBytes + 2) / 3 * 4)
        {
            return null;
        }

        byte[] bytes = new byte[data.Length * 3 / 4];
        if (!Convert.TryFromBase64String(data, bytes, out int written) || written > MaxBytes)
        {
            return null;
        }

        bytes = bytes[..written];
        foreach (var (mediaType, start) in Kinds)
        {
            if (string.Equals(upload.MediaType, mediaType, StringComparison.OrdinalIgnoreCase) && Starts(bytes, start))
            {
                return new Picture(bytes, mediaType);
            }
        }

        return null;
    }

    private static bool Starts(byte[] bytes, byte?[] start) =>
        bytes.Length >= start.Length && start.Select((b, i) => b is null || bytes[i] == b).All(x => x);

    private const string Instructions = """
        The reader is starting to explore a topic from a picture they took or found. Name the one Concept the picture
        shows, as an encyclopedia would title its article on it: specific, but not more than the picture shows. A
        photograph of a flower is named for its species or genus, such as "Common sunflower"; a building for the
        building, if it is a known one, or else its style; a dish for the dish. When the reader asks a question about the
        picture, name the Concept that answers it: asked "What flower is this?", name the flower. Use at most six words,
        in the reader's language, with a capital only where the name has one. If the picture shows nothing you can name,
        give an empty name.
        """;

    private const string Schema = """
        {
          "type": "object",
          "properties": { "name": { "type": "string" } },
          "required": ["name"],
          "additionalProperties": false
        }
        """;

    /// <summary>The name of the Concept the Picture shows, or answers the question with, or nothing when it shows none.</summary>
    /// <exception cref="LanguageModelException">The model failed, or can't look at pictures.</exception>
    public static async Task<string?> NameAsync(ILanguageModel model, Picture picture, string? question, CancellationToken ct)
    {
        string input = question is { Length: > 0 } ? $"The reader asks: {question}" : "The reader asks nothing: name what the picture shows.";
        string json = await model.GetJsonAsync(Instructions, input, picture, Schema, ct);
        try
        {
            using var answer = JsonDocument.Parse(json);
            return answer.RootElement.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
                && MapLimits.Line(name.GetString(), MapLimits.StartName) is { Length: > 0 } line
                ? line
                : null;
        }
        catch (JsonException e)
        {
            throw new LanguageModelException("The AI's answer about the picture couldn't be read.", e);
        }
    }
}
