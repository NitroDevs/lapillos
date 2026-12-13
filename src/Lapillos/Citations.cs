using System.Text;
using System.Text.RegularExpressions;

namespace Lapillos;

/// <summary>
/// Keeps only the citations the server can stand behind. A citation is a Passage's number in square brackets,
/// such as <c>[2]</c>, straight after punctuation or a space. The text streams through as it is written: anything
/// that might still turn out to be a citation is held back until it is clear, so the reader never sees a number
/// that is later taken away.
/// </summary>
public partial class CitationFilter(IReadOnlyCollection<int> issued)
{
    /// <summary>Longer than any citation the model could write, such as "[12, 13, 14]".</summary>
    private const int MaxHeld = 40;

    private readonly HashSet<int> _issued = [.. issued];
    private readonly StringBuilder _held = new();
    private char _before = '\n';
    private bool _inCode;
    private bool _inFence;

    /// <summary>The issued numbers the text has cited so far.</summary>
    public SortedSet<int> Cited { get; } = [];

    /// <summary>Returns what can be passed on now.</summary>
    public string Add(string chunk)
    {
        _held.Append(chunk);
        return Release(final: false);
    }

    /// <summary>Returns the rest, once the text is complete.</summary>
    public string Finish() => Release(final: true);

    private string Release(bool final)
    {
        string text = _held.ToString();
        var output = new StringBuilder();
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '`')
            {
                int run = 1;
                while (i + run < text.Length && text[i + run] == '`')
                {
                    run++;
                }

                if (i + run == text.Length && !final && run < 3)
                {
                    break;
                }

                if (run >= 3)
                {
                    _inFence = !_inFence;
                }
                else if (!_inFence)
                {
                    _inCode = !_inCode;
                }

                Emit(output, text.AsSpan(i, run));
                i += run;
                continue;
            }
            if (_inCode || _inFence || (c != '[' && !char.IsWhiteSpace(c)))
            {
                Emit(output, text.AsSpan(i, 1));
                i++;
                continue;
            }

            // A space, or a bracket: perhaps the start of a citation.
            int start = i;
            while (i < text.Length && char.IsWhiteSpace(text[i]) && text[i] != '\n')
            {
                i++;
            }

            bool spaced = i > start;
            if (i == text.Length && !final)
            { i = start; break; }
            if (i < text.Length && text[i] == '[' && (spaced || CanPrecede(_before)))
            {
                var (state, numbers, end) = Parse(text, i);
                if (state == Citation.Unfinished && !final && text.Length - start < MaxHeld)
                { i = start; break; }
                if (state == Citation.Complete)
                {
                    var kept = numbers.Where(_issued.Contains).Distinct().ToList();
                    Cited.UnionWith(kept);
                    // A citation that keeps nothing goes with the space before it.
                    if (kept.Count > 0)
                    {
                        Emit(output, text.AsSpan(start, i - start).ToString() + string.Concat(kept.Select(n => $"[{n}]")));
                    }

                    i = end;
                    continue;
                }
            }
            if (!spaced)
            {
                Emit(output, text.AsSpan(i, 1));
                i++;
            }
            else
            {
                Emit(output, text.AsSpan(start, i - start));
            }
        }
        _held.Remove(0, i);
        return output.ToString();
    }

    private void Emit(StringBuilder output, ReadOnlySpan<char> text)
    {
        if (text.IsEmpty)
        {
            return;
        }

        output.Append(text);
        _before = text[^1];
    }

    private enum Citation { NotOne, Unfinished, Complete }

    /// <summary>Reads "[1]" or "[1, 2]" starting at the bracket.</summary>
    private static (Citation, List<int>, int End) Parse(string text, int at)
    {
        var numbers = new List<int>();
        int i = at + 1;
        while (true)
        {
            while (i < text.Length && text[i] == ' ')
            {
                i++;
            }

            int digits = i;
            while (i < text.Length && char.IsAsciiDigit(text[i]) && i - digits < 3)
            {
                i++;
            }

            if (i == text.Length)
            {
                return (Citation.Unfinished, numbers, i);
            }

            if (i == digits || char.IsAsciiDigit(text[i]))
            {
                return (Citation.NotOne, numbers, i);
            }

            numbers.Add(int.Parse(text.AsSpan(digits, i - digits)));
            while (i < text.Length && text[i] == ' ')
            {
                i++;
            }

            if (i == text.Length)
            {
                return (Citation.Unfinished, numbers, i);
            }

            if (text[i] == ']')
            {
                return (Citation.Complete, numbers, i + 1);
            }

            if (text[i] != ',')
            {
                return (Citation.NotOne, numbers, i);
            }

            i++;
        }
    }

    /// <summary>What a citation may follow without a space: the end of a sentence or clause, or another citation.</summary>
    private static bool CanPrecede(char c) => c is '.' or ',' or ';' or ':' or '!' or '?' or ')' or '"' or '\'' or '”' or '’' or '*' or '_' or ']' or '\n';

    /// <summary>
    /// Text without its citations, for prompts and search. Numbers count from 1 in every Section, so a later Section's
    /// prompt must not see the earlier ones.
    /// </summary>
    public static string Strip(string text) => Citations().Replace(text, "");

    [GeneratedRegex(@"(?<=^|[\s.,;:!?)""'”’*_])(?:\[\d{1,3}\])+", RegexOptions.Multiline)]
    private static partial Regex Citations();
}
