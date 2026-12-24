using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace Lapillos;

/// <summary>
/// A completed Mermaid fence in a Section's Markdown: where its opening fence starts in the text, and its diagram's text, as
/// the web app's <c>completedMermaid</c> (src/web/src/mermaidFence.ts) gives it.
/// </summary>
/// <param name="At">
/// Where its opening fence's first backtick or tilde is in the Section's text, counted in UTF-16 code units, as the web app's
/// Markdown parser counts it. Two identical fences are told apart by it.
/// </param>
/// <param name="Text">
/// Its lines without the indentation, quote markers or list indentation of the blocks it is in, joined by the line endings
/// they had.
/// </param>
public sealed record MermaidFence(int At, string Text);

/// <summary>
/// Finds the completed Mermaid fences in Markdown, following CommonMark's rules for block quotes, list items and fenced code
/// as far as a fence depends on them: a fence counts only when its info string's first word is <c>mermaid</c> and a closing
/// fence ends it inside the same blocks. One that its blocks, or the text, end first is not completed, and stays source.
/// Raw HTML, which Sections never show, is read as text.
/// </summary>
public static partial class MermaidFences
{
    private enum Kind
    {
        Quote,
        Item,
    }

    /// <param name="indent">For a list item, the columns its content is indented by.</param>
    /// <param name="empty">A list item that began with no content: a blank line ends it while it is still empty.</param>
    private sealed class Container(Kind kind, int indent, bool empty = false)
    {
        public Kind Kind { get; } = kind;
        public int Indent { get; } = indent;
        public bool Empty { get; set; } = empty;
    }

    private sealed class Fence(char marker, int length, int indent, int at, bool mermaid)
    {
        public char Marker { get; } = marker;
        public int Length { get; } = length;
        public int Indent { get; } = indent;
        public int At { get; } = at;
        public bool Mermaid { get; } = mermaid;
        public List<(string Text, string Ending)> Content { get; } = [];
    }

    /// <summary>One line of the text, from <see cref="Start"/>, without its ending, and where reading it has got to.</summary>
    private sealed class Line(string text, int start)
    {
        public string Text { get; } = text;
        public int Start { get; } = start;
        public int Position { get; set; }
        public int Column { get; set; }

        public bool Blank => SpacesAndTabs(Text.AsSpan(Position));

        public char Next => Position < Text.Length ? Text[Position] : '\0';

        /// <summary>The columns of spaces and tabs from where reading has got to, a tab reaching the next multiple of 4.</summary>
        public int Indent
        {
            get
            {
                int column = Column;
                for (int i = Position; i < Text.Length && Text[i] is ' ' or '\t'; i++)
                {
                    column = Text[i] == '\t' ? column + 4 - (column % 4) : column + 1;
                }

                return column - Column + Overshoot;
            }
        }

        /// <summary>
        /// The columns of a tab read past further than <see cref="SkipColumns"/> was asked to go, which count as spaces before
        /// the rest of the line.
        /// </summary>
        public int Overshoot { get; set; }

        /// <summary>The rest of the line, from where reading has got to, a partly read tab's columns as spaces.</summary>
        public string Rest => new string(' ', Overshoot) + Text[Position..];

        /// <summary>Reads past up to <paramref name="columns"/> columns of spaces and tabs. A tab is read whole.</summary>
        public void SkipColumns(int columns)
        {
            // Columns left of a tab read before come first.
            int taken = Math.Min(Overshoot, columns);
            Overshoot -= taken;
            if (Overshoot > 0)
            {
                return;
            }

            int until = Column + columns - taken;
            while (Column < until && Position < Text.Length && Text[Position] is ' ' or '\t')
            {
                Column = Text[Position] == '\t' ? Column + 4 - (Column % 4) : Column + 1;
                Position++;
            }

            Overshoot = Math.Max(0, Column - until);
        }

        public void Skip(int characters)
        {
            Overshoot = 0;
            Position += characters;
            Column += characters;
        }
    }

    /// <summary>The most quotes and list items followed inside one another, far more than any Section needs.</summary>
    public const int MaxDepth = 32;

    /// <summary>The completed Mermaid fences in the text, in order.</summary>
    /// <remarks>
    /// Blocks nested deeper than <see cref="MaxDepth"/> aren't followed: their markers are read as text, so a fence inside
    /// them isn't found. Each line is read in time proportional to the blocks open, which this bounds.
    /// </remarks>
    public static IReadOnlyList<MermaidFence> Find(string markdown, CancellationToken ct = default)
    {
        var found = new List<MermaidFence>();
        var open = new List<Container>();
        Fence? fence = null;
        int? html = null;
        bool paragraph = false, indentedCode = false;

        foreach (var (text, start, ending) in Lines(markdown))
        {
            ct.ThrowIfCancellationRequested();
            var line = new Line(text, start);
            int matched = Match(line, open);
            bool all = matched == open.Count;
            if (!line.Blank)
            {
                foreach (var container in open.Take(matched))
                {
                    container.Empty = false;
                }
            }

            if (fence is not null)
            {
                if (all)
                {
                    if (Closes(line, fence))
                    {
                        string diagram = Join(fence.Content);
                        // As the web app counts a fence's lines by its text, one holding only an empty line isn't completed.
                        if (fence.Mermaid && !(diagram.Length == 0 && fence.Content.Count > 0))
                        {
                            found.Add(new(fence.At, diagram));
                        }

                        fence = null;
                    }
                    else
                    {
                        line.SkipColumns(fence.Indent);
                        fence.Content.Add((line.Rest, ending));
                    }

                    continue;
                }

                // Its blocks ended before it did: it was never completed.
                fence = null;
            }

            if (html is { } kind)
            {
                if (all && !(kind >= 6 && line.Blank))
                {
                    // An HTML block goes on, as text no fence can start in, until its end condition.
                    if (kind < 6 && HtmlEnds(kind, line.Text.AsSpan(line.Position)))
                    {
                        html = null;
                    }

                    continue;
                }

                html = null;
            }

            if (indentedCode && all && (line.Blank || line.Indent >= 4))
            {
                continue;
            }

            // The web app's parser lets a list break into indented code only as it would into a paragraph.
            bool afterCode = indentedCode;
            indentedCode = false;
            bool started = false;
            while (true)
            {
                int indent = line.Indent;
                // A line of nothing but spaces and tabs is blank, however far they reach.
                if (indent >= 4 && !line.Blank)
                {
                    if (paragraph)
                    {
                        // A paragraph's continuation, lazily if its blocks weren't all matched.
                        break;
                    }

                    if (!line.Blank)
                    {
                        Close(open, ref matched, ref paragraph);
                        indentedCode = true;
                    }

                    break;
                }

                line.SkipColumns(indent);
                // The blocks this line didn't match are closed before another opens, so only those it matched count.
                bool room = matched < MaxDepth;
                if (room && line.Next == '>')
                {
                    Close(open, ref matched, ref paragraph);
                    line.Skip(1);
                    if (line.Next is ' ' or '\t')
                    {
                        line.SkipColumns(1);
                    }

                    open.Add(new(Kind.Quote, 0));
                    matched = open.Count;
                    paragraph = false;
                    started = true;
                    continue;
                }

                if (paragraph && all && !started && SetextUnderline(line))
                {
                    // It makes the paragraph above a heading, which ends it.
                    paragraph = false;
                    break;
                }

                if (ThematicBreak(line))
                {
                    Close(open, ref matched, ref paragraph);
                    paragraph = false;
                    break;
                }

                // A list breaks into a paragraph only under its rules. A line outside the quote or item that holds the
                // paragraph starts its own.
                bool interrupts = (paragraph || afterCode) && !started && all;
                if (room && ListMarker(line, interrupts) is { } width)
                {
                    Close(open, ref matched, ref paragraph);
                    line.Skip(width);
                    int after = line.Blank ? 1 : line.Indent;
                    int content = after is >= 1 and <= 4 ? after : 1;
                    // Its content's lines are indented as far as its text starts, from where its own blocks' markers end.
                    open.Add(new(Kind.Item, indent + width + content, empty: line.Blank));
                    line.SkipColumns(content);
                    matched = open.Count;
                    paragraph = false;
                    started = true;
                    continue;
                }

                if (Opens(line, indent) is { } opened)
                {
                    Close(open, ref matched, ref paragraph);
                    paragraph = false;
                    fence = opened;
                    break;
                }

                if (HtmlStarts(line, paragraph && !started) is { } htmlKind)
                {
                    Close(open, ref matched, ref paragraph);
                    paragraph = false;
                    html = htmlKind < 6 && HtmlEnds(htmlKind, line.Text.AsSpan(line.Position)) ? null : htmlKind;
                    break;
                }

                if (line.Blank)
                {
                    if (all || started)
                    {
                        paragraph = false;
                    }
                    else
                    {
                        // A blank line ends the blocks it didn't match, such as a quote.
                        Close(open, ref matched, ref paragraph);
                        paragraph = false;
                    }

                    break;
                }

                bool heading = Heading(line);
                if (heading || !(paragraph && !all && !started))
                {
                    // Not a lazy continuation of a paragraph: blocks this line didn't match end.
                    Close(open, ref matched, ref paragraph);
                }

                paragraph = !heading;
                break;
            }
        }

        return found;
    }

    /// <summary>Reads the markers of the blocks the line continues, and says how many it does.</summary>
    private static int Match(Line line, List<Container> open)
    {
        int matched = 0;
        foreach (var container in open)
        {
            if (container.Kind == Kind.Quote)
            {
                int indent = line.Indent;
                if (indent > 3)
                {
                    break;
                }

                int position = line.Position, column = line.Column, overshoot = line.Overshoot;
                line.SkipColumns(indent);
                if (line.Next != '>')
                {
                    line.Position = position;
                    line.Column = column;
                    line.Overshoot = overshoot;
                    break;
                }

                line.Skip(1);
                if (line.Next is ' ' or '\t')
                {
                    line.SkipColumns(1);
                }
            }
            else if (line.Blank)
            {
                if (container.Empty)
                {
                    break;
                }

                // Only its indentation is its own: spaces beyond it belong to what it holds, such as a fence's line.
                line.SkipColumns(container.Indent);
            }
            else if (line.Indent >= container.Indent)
            {
                line.SkipColumns(container.Indent);
            }
            else
            {
                break;
            }

            matched++;
        }

        return matched;
    }

    /// <summary>Ends the blocks a line didn't match, once something else starts.</summary>
    private static void Close(List<Container> open, ref int matched, ref bool paragraph)
    {
        if (matched < open.Count)
        {
            open.RemoveRange(matched, open.Count - matched);
            paragraph = false;
        }
    }

    /// <summary>A fenced code block's opening fence, read with its info string, or nothing.</summary>
    private static Fence? Opens(Line line, int indent)
    {
        char marker = line.Next;
        if (marker is not ('`' or '~'))
        {
            return null;
        }

        int length = 0;
        while (line.Position + length < line.Text.Length && line.Text[line.Position + length] == marker)
        {
            length++;
        }

        if (length < 3)
        {
            return null;
        }

        string info = line.Text[(line.Position + length)..].Trim(' ', '\t');
        if (marker == '`' && info.Contains('`', StringComparison.Ordinal))
        {
            return null;
        }

        // The info string's backslash escapes and character references are read as CommonMark reads them.
        string language = Decode(info.Split([' ', '\t'], 2)[0]);
        // The web app's renderer names the code's language by the part before any of JavaScript's whitespace.
        return new(marker, length, indent, line.Start + line.Position, ScriptWhitespace().Split(language)[0] == "mermaid");
    }

    /// <summary>Whether the line is a closing fence for the open one: indented less than 4, as long or longer, then nothing.</summary>
    private static bool Closes(Line line, Fence fence)
    {
        int indent = line.Indent;
        if (indent > 3)
        {
            return false;
        }

        var rest = line.Text.AsSpan(line.Position).TrimStart([' ', '\t']);
        int length = 0;
        while (length < rest.Length && rest[length] == fence.Marker)
        {
            length++;
        }

        return length >= fence.Length && SpacesAndTabs(rest[length..]);
    }

    /// <summary>
    /// A list item's marker, a bullet or a number of up to nine digits then a dot or bracket, followed by a space, a tab or the
    /// line's end, as its width; or nothing. One that would break into a paragraph must have text, and a number must be 1.
    /// </summary>
    private static int? ListMarker(Line line, bool inParagraph)
    {
        var rest = line.Text.AsSpan(line.Position);
        int width;
        bool first = true;
        if (rest.Length > 0 && rest[0] is '-' or '+' or '*')
        {
            width = 1;
        }
        else
        {
            int digits = 0;
            while (digits < rest.Length && digits < 10 && char.IsAsciiDigit(rest[digits]))
            {
                digits++;
            }

            if (digits is 0 or > 9 || digits >= rest.Length || rest[digits] is not ('.' or ')'))
            {
                return null;
            }

            first = int.Parse(rest[..digits], System.Globalization.CultureInfo.InvariantCulture) == 1;
            width = digits + 1;
        }

        if (width < rest.Length && rest[width] is not (' ' or '\t'))
        {
            return null;
        }

        if (inParagraph && (SpacesAndTabs(rest[width..]) || !first))
        {
            return null;
        }

        return width;
    }

    /// <summary>Three or more of one of <c>-</c>, <c>*</c> and <c>_</c>, with nothing else but spaces and tabs.</summary>
    private static bool ThematicBreak(Line line)
    {
        var rest = line.Text.AsSpan(line.Position);
        if (rest.Length == 0 || rest[0] is not ('-' or '*' or '_'))
        {
            return false;
        }

        char marker = rest[0];
        int count = 0;
        foreach (char c in rest)
        {
            if (c == marker)
            {
                count++;
            }
            else if (c is not (' ' or '\t'))
            {
                return false;
            }
        }

        return count >= 3;
    }

    /// <summary>Whether text holds nothing but spaces and tabs, which is all CommonMark counts as blank.</summary>
    private static bool SpacesAndTabs(ReadOnlySpan<char> text) => !text.ContainsAnyExcept(' ', '\t');

    /// <summary>A setext heading's underline: <c>=</c> or <c>-</c> repeated, then nothing but spaces and tabs.</summary>
    private static bool SetextUnderline(Line line)
    {
        var rest = line.Text.AsSpan(line.Position);
        if (rest.Length == 0 || rest[0] is not ('=' or '-'))
        {
            return false;
        }

        int length = 0;
        while (length < rest.Length && rest[length] == rest[0])
        {
            length++;
        }

        return SpacesAndTabs(rest[length..]);
    }

    private static readonly string[] RawTags = ["script", "pre", "style", "textarea"];

    private static readonly HashSet<string> BlockTags = new(
    [
        "address", "article", "aside", "base", "basefont", "blockquote", "body", "caption", "center", "col", "colgroup", "dd",
        "details", "dialog", "dir", "div", "dl", "dt", "fieldset", "figcaption", "figure", "footer", "form", "frame", "frameset",
        "h1", "h2", "h3", "h4", "h5", "h6", "head", "header", "hr", "html", "iframe", "legend", "li", "link", "main", "menu",
        "menuitem", "nav", "noframes", "ol", "optgroup", "option", "p", "param", "search", "section", "summary", "table", "tbody",
        "td", "tfoot", "th", "thead", "title", "tr", "track", "ul",
    ], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Which of CommonMark's seven kinds of HTML block the line starts, or nothing. Sections never show raw HTML, but its
    /// blocks still decide where a fence can start, as they do for the web app's parser. The seventh kind can't break into a
    /// paragraph.
    /// </summary>
    private static int? HtmlStarts(Line line, bool inParagraph)
    {
        var rest = line.Text.AsSpan(line.Position);
        if (rest.Length < 2 || rest[0] != '<')
        {
            return null;
        }

        foreach (string tag in RawTags)
        {
            if (rest.Length > tag.Length && rest[1..].StartsWith(tag, StringComparison.OrdinalIgnoreCase)
                && (rest.Length == tag.Length + 1 || rest[tag.Length + 1] is ' ' or '\t' or '>'))
            {
                return 1;
            }
        }

        if (rest.StartsWith("<!--"))
        {
            return 2;
        }

        if (rest.StartsWith("<?"))
        {
            return 3;
        }

        if (rest.StartsWith("<![CDATA["))
        {
            return 5;
        }

        if (rest[1] == '!' && rest.Length > 2 && char.IsAsciiLetter(rest[2]))
        {
            return 4;
        }

        int name = rest[1] == '/' ? 2 : 1;
        int end = name;
        while (end < rest.Length && char.IsAsciiLetterOrDigit(rest[end]))
        {
            end++;
        }

        if (end > name && BlockTags.Contains(rest[name..end].ToString())
            && (end == rest.Length || rest[end] is ' ' or '\t' or '>' || rest[end..].StartsWith("/>")))
        {
            return 6;
        }

        return !inParagraph && CompleteTag().IsMatch(rest) ? 7 : null;
    }

    /// <summary>Whether a line holds the end of an HTML block of the first five kinds.</summary>
    private static bool HtmlEnds(int kind, ReadOnlySpan<char> text) => kind switch
    {
        1 => text.Contains("</script>", StringComparison.OrdinalIgnoreCase) || text.Contains("</pre>", StringComparison.OrdinalIgnoreCase)
            || text.Contains("</style>", StringComparison.OrdinalIgnoreCase) || text.Contains("</textarea>", StringComparison.OrdinalIgnoreCase),
        2 => text.Contains("-->", StringComparison.Ordinal),
        3 => text.Contains("?>", StringComparison.Ordinal),
        4 => text.Contains('>'),
        _ => text.Contains("]]>", StringComparison.Ordinal),
    };

    /// <summary>A whole opening or closing tag, other than the raw ones, alone on its line.</summary>
    [GeneratedRegex(
        """^(?:<(?!(?:script|pre|style|textarea)(?:[ \t/>]|$))[A-Za-z][A-Za-z0-9-]*(?:[ \t]+[A-Za-z_:][A-Za-z0-9_.:-]*(?:[ \t]*=[ \t]*(?:[^ \t"'=<>`]+|'[^']*'|"[^"]*"))?)*[ \t]*/?>|</[A-Za-z][A-Za-z0-9-]*[ \t]*>)[ \t]*$""",
        RegexOptions.IgnoreCase)]
    private static partial Regex CompleteTag();

    /// <summary>What JavaScript's <c>\s</c> matches.</summary>
    [GeneratedRegex("[\t\n\v\f\r \u00a0\u1680\u2000-\u200a\u2028\u2029\u202f\u205f\u3000\ufeff]+")]
    private static partial Regex ScriptWhitespace();

    /// <summary>
    /// Text with its backslash escapes and character references read in one pass, as CommonMark reads an info string: an
    /// escaped character is taken as it is, never as the start of a reference.
    /// </summary>
    private static string Decode(string text)
    {
        var read = new System.Text.StringBuilder(text.Length);
        int at = 0;
        while (at < text.Length)
        {
            if (text[at] == '\\' && at + 1 < text.Length
                && text[at + 1] is (>= '!' and <= '/') or (>= ':' and <= '@') or (>= '[' and <= '`') or (>= '{' and <= '~'))
            {
                read.Append(text[at + 1]);
                at += 2;
            }
            else if (text[at] == '&' && CharacterReference().Match(text, at) is { Success: true } reference
                && ReferenceOf(reference.Value) is { } decoded)
            {
                read.Append(decoded);
                at += reference.Length;
            }
            else
            {
                read.Append(text[at]);
                at++;
            }
        }

        return read.ToString();
    }

    /// <summary>What a character reference stands for, or nothing when it is no reference HTML knows.</summary>
    private static string? ReferenceOf(string reference)
    {
        if (Spaces.TryGetValue(reference, out string? space))
        {
            return space;
        }

        string decoded = System.Net.WebUtility.HtmlDecode(reference);
        return decoded == reference ? null : decoded;
    }

    /// <summary>
    /// The HTML5 character references for whitespace that <see cref="System.Net.WebUtility.HtmlDecode(string)"/>, which knows
    /// only HTML 4's, leaves as they are. Whitespace ends an info string's language, so these decide whether it is mermaid;
    /// other HTML5 references only ever make a word that isn't.
    /// </summary>
    private static readonly FrozenDictionary<string, string> Spaces = new Dictionary<string, string>
    {
        ["&Tab;"] = "\t",
        ["&NewLine;"] = "\n",
        ["&NonBreakingSpace;"] = "\u00a0",
        ["&emsp13;"] = "\u2004",
        ["&emsp14;"] = "\u2005",
        ["&numsp;"] = "\u2007",
        ["&puncsp;"] = "\u2008",
        ["&ThinSpace;"] = "\u2009",
        ["&hairsp;"] = "\u200a",
        ["&VeryThinSpace;"] = "\u200a",
        ["&MediumSpace;"] = "\u205f",
        ["&ThickSpace;"] = "\u205f\u200a",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>A named, decimal or hexadecimal character reference.</summary>
    [GeneratedRegex("\\G&(?:#[0-9]{1,7}|#[xX][0-9a-fA-F]{1,6}|[A-Za-z][A-Za-z0-9]{1,31});")]
    private static partial Regex CharacterReference();

    /// <summary>An ATX heading, which is a block of its own and no paragraph.</summary>
    private static bool Heading(Line line)
    {
        var rest = line.Text.AsSpan(line.Position);
        int hashes = 0;
        while (hashes < rest.Length && rest[hashes] == '#')
        {
            hashes++;
        }

        return hashes is >= 1 and <= 6 && (hashes == rest.Length || rest[hashes] is ' ' or '\t');
    }

    /// <summary>The lines, each with where it starts and the line ending after it: CR LF, LF, a lone CR, or none at the end.</summary>
    private static IEnumerable<(string Text, int Start, string Ending)> Lines(string markdown)
    {
        int start = 0;
        while (markdown.AsSpan(start).IndexOfAny('\r', '\n') is var found and >= 0)
        {
            int end = start + found;
            string ending = markdown[end] == '\r' && end + 1 < markdown.Length && markdown[end + 1] == '\n' ? "\r\n" : markdown[end].ToString();
            yield return (markdown[start..end], start, ending);
            start = end + ending.Length;
        }

        yield return (markdown[start..], start, "");
    }

    /// <summary>The fence's lines joined by their own endings, the last one's left off, as the web app reads them.</summary>
    private static string Join(List<(string Text, string Ending)> lines)
    {
        var text = new System.Text.StringBuilder();
        for (int i = 0; i < lines.Count; i++)
        {
            text.Append(lines[i].Text);
            if (i < lines.Count - 1)
            {
                text.Append(lines[i].Ending);
            }
        }

        return text.ToString();
    }
}
