using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace Lapillos;

/// <summary>The words on a PDF's pages, as <see cref="PdfText"/> read them.</summary>
/// <param name="Pages">How many pages the PDF has.</param>
/// <param name="Text">The text of each page read, from the first. Fewer than its pages when it is longer than is read.</param>
public sealed record PdfPages(int Pages, IReadOnlyList<string> Text);

/// <summary>
/// Reads the words on a PDF's pages with PdfPig, in a process of its own (<see cref="WorkerProcess"/>), since a small file
/// can ask for much time or memory, or nest deeply enough to end the process that reads it (ADR 0026). Only the text a PDF
/// holds is read: nothing is drawn, and words in a picture, as in a scan, aren't found.
/// </summary>
public static partial class PdfText
{
    /// <summary>What <c>Program</c> is started with to read a PDF rather than to serve.</summary>
    public const string Argument = "--read-pdf";

    /// <summary>The most pages read, from the first.</summary>
    public const int MostPages = 500;

    /// <summary>The most characters read, over all the pages.</summary>
    public const int MostCharacters = 1_000_000;

    /// <summary>The most memory the reading may take. A 5 MB PDF of plain text takes under half of it.</summary>
    private const int HeapMegabytes = 96;

    /// <summary>After this, the worker gives the pages it has read. Checked between pages.</summary>
    private static readonly TimeSpan Enough = TimeSpan.FromSeconds(20);

    /// <summary>After this, the worker is stopped, with nothing read: one page asks for too much.</summary>
    private static readonly TimeSpan TooLong = TimeSpan.FromSeconds(40);

    /// <summary>
    /// A wider gap than this between two letters, as a share of their size, is a space. PDFs often place words without
    /// writing the spaces between them. Letters are kerned by less than 0.1, and even tight lines space words by 0.15.
    /// </summary>
    private const double SpaceGap = 0.13;

    /// <summary>The words on the pages, or nothing when the PDF can't be read within the limits.</summary>
    public static async Task<PdfPages?> ReadAsync(Stream pdf, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TooLong);
        try
        {
            // Room for every character escaped in JSON.
            string? read = await WorkerProcess.RunAsync(
                Argument, HeapMegabytes, (6 * (MostCharacters + MostPages)) + 1024, (input, stop) => pdf.CopyToAsync(input, stop), limit.Token);
            return read is null ? null : JsonSerializer.Deserialize<PdfPages>(read);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception e) when (e is JsonException or IOException or Win32Exception)
        {
            // What it wrote was cut short, the file couldn't be read, or no process could be started.
            return null;
        }
    }

    /// <summary>The worker: a PDF comes in, and its pages' text goes out as JSON. Anything wrong is an exit code of 1.</summary>
    public static async Task<int> RunWorkerAsync()
    {
        try
        {
            using var bytes = new MemoryStream();
            await using (var input = Console.OpenStandardInput())
            {
                await input.CopyToAsync(bytes);
            }

            var read = Read(bytes.ToArray());
            await using var output = Console.OpenStandardOutput();
            await JsonSerializer.SerializeAsync(output, read);
            return 0;
        }
        catch (Exception)
        {
            // PdfPig throws many kinds for a file it can't follow, and running out of memory is one more. Nothing is said of
            // which, as a message could hold the PDF's own words.
            return 1;
        }
    }

    /// <summary>The words on the pages, read here, with no limit but the pages', the characters' and the time's.</summary>
    private static PdfPages Read(byte[] bytes)
    {
        var watch = Stopwatch.StartNew();
        using var document = PdfDocument.Open(bytes, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true });
        var pages = new List<string>();
        int room = MostCharacters;
        for (int number = 1; number <= Math.Min(document.NumberOfPages, MostPages) && room > 0 && (number == 1 || watch.Elapsed < Enough); number++)
        {
            string text = PageText(document, number);
            pages.Add(text.Length <= room ? text : text[..room]);
            room -= pages[^1].Length;
        }

        return new(document.NumberOfPages, pages);
    }

    /// <summary>One page's words, or none when PdfPig can't follow that page: the others may still be read.</summary>
    private static string PageText(PdfDocument document, int number)
    {
        try
        {
            return Tidy(TextOf(document.GetPage(number).Letters));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return "";
        }
    }

    /// <summary>
    /// The letters as lines of words, in the order the PDF draws them, which for text set in columns is one column after
    /// the other. A gap makes a space, a step to another line a line break, and a longer step a paragraph.
    /// </summary>
    private static string TextOf(IReadOnlyList<Letter> letters)
    {
        var text = new StringBuilder();
        Letter? before = null;
        foreach (var letter in letters)
        {
            if (string.IsNullOrEmpty(letter.Value))
            {
                continue;
            }

            if (before is not null)
            {
                text.Append(Between(before, letter));
            }

            text.Append(letter.Value);
            before = letter;
        }

        return text.ToString();
    }

    /// <summary>What separates two letters drawn one after the other, along the line the first is on, whichever way it runs.</summary>
    private static string Between(Letter before, Letter after)
    {
        double size = Math.Max(1, Math.Max(before.PointSize, after.PointSize));
        var (from, to) = (before.StartBaseLine, before.EndBaseLine);
        double angle = Math.Atan2(to.Y - from.Y, to.X - from.X);
        double x = after.StartBaseLine.X - to.X, y = after.StartBaseLine.Y - to.Y;
        double along = (x * Math.Cos(angle)) + (y * Math.Sin(angle));
        double up = (y * Math.Cos(angle)) - (x * Math.Sin(angle));
        // Half a line up or down is another line, which a small raised number isn't. So is going back.
        return up > size / 2 || up < -1.7 * size ? "\n\n"
            : up < -size / 2 || along < -size ? "\n"
            : along > SpaceGap * size && !char.IsWhiteSpace(before.Value[^1]) && !char.IsWhiteSpace(after.Value[0]) ? " "
            : "";
    }

    /// <summary>
    /// The text without what a font left as no real character, with ligatures as the letters they join and words cut at the
    /// end of a line whole again.
    /// </summary>
    public static string Tidy(string text)
    {
        var tidy = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            switch (Rune.GetUnicodeCategory(rune))
            {
                case System.Globalization.UnicodeCategory.PrivateUse or System.Globalization.UnicodeCategory.OtherNotAssigned
                    or System.Globalization.UnicodeCategory.Surrogate or System.Globalization.UnicodeCategory.Format:
                case System.Globalization.UnicodeCategory.Control when rune.Value is not ('\n' or '\t'):
                    break;
                default:
                    if (rune.Value == Rune.ReplacementChar.Value)
                    {
                        break;
                    }

                    tidy.Append(rune.Value is >= 0xFB00 and <= 0xFB06
                        ? rune.ToString().Normalize(NormalizationForm.FormKC)
                        : rune.ToString());
                    break;
            }
        }

        return CutWord().Replace(tidy.ToString(), "").Trim();
    }

    /// <summary>The hyphen and line break within a word cut at the end of a line, such as "com-" and "pile".</summary>
    [GeneratedRegex(@"(?<=\p{Ll})-[ \t]*\n(?=\p{Ll})", RegexOptions.None, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex CutWord();
}
