using System.Text.RegularExpressions;

namespace Lapillos;

/// <summary>
/// What the model may put on the map, and what an imported journey may bring to it. A topic name enters the prompt of
/// every Concept below it, and every line here shows on the map, so each is kept to one short line with no web address
/// in it. The model's schema controls only the shape of its answer: these limits control what is in it.
/// </summary>
public static partial class MapLimits
{
    /// <summary>A Related Topic's name, or one the model gave to a Section or highlighted words: 1 to 4 words asked for.</summary>
    public const int Name = 60;
    /// <summary>The name the reader starts a journey with, typed by them.</summary>
    public const int StartName = 200;
    /// <summary>Why a Related Topic is worth a look: at most 7 words asked for.</summary>
    public const int Why = 80;
    /// <summary>A journey's goal, typed by its owner: one line on what they want the journey to help them understand.</summary>
    public const int Goal = 300;
    /// <summary>How many other names a Concept keeps.</summary>
    public const int OtherNames = 5;
    /// <summary>How many names of Concepts merged into it a Concept keeps.</summary>
    public const int MergedNames = 50;

    /// <summary>A Concept's summary: one sentence of at most 14 words asked for.</summary>
    public const int Summary = 160;
    /// <summary>A Cross-link's label: a verb phrase of at most 6 words asked for.</summary>
    public const int Label = 60;
    /// <summary>The longest link a Passage may lead to.</summary>
    public const int Link = 2_000;

    /// <summary>
    /// The longest key a Passage may keep, as an imported journey's must be. A page's address used as its key, as trusted
    /// websites' are, is kept within it.
    /// </summary>
    public const int ItemKey = 1_000;

    /// <summary>
    /// The model's words as one line, with runs of spaces and line breaks made one space, or nothing if they are longer
    /// than <paramref name="max"/> or hold a web address.
    /// </summary>
    public static string? Line(string? words, int max)
    {
        if (words is null)
        {
            return null;
        }

        string line = string.Join(' ', words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return Fits(line, max) ? line : null;
    }

    /// <summary>
    /// Whether text is already one line of at most <paramref name="max"/> characters with no web address and nothing
    /// unprintable in it, as an imported journey's must be. Nothing is tidied: a file that breaks a limit is refused.
    /// </summary>
    public static bool Fits(string text, int max) =>
        text.Length <= max && !text.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029')
        && !HasAddress(text);

    /// <summary>
    /// A web address: one with a scheme such as https://, one starting www., or a domain followed by a path. A bare
    /// domain, such as Amazon.com or Node.js, is a name, and an email address is not a web address.
    /// </summary>
    public static bool HasAddress(string text) => Address().IsMatch(text);

    [GeneratedRegex(@"[a-z][a-z0-9+.\-]*://|\bwww\.|\b[a-z0-9\-]+(\.[a-z0-9\-]+)*\.[a-z]{2,}/", RegexOptions.IgnoreCase)]
    private static partial Regex Address();
}
