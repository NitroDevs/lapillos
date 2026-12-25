using System.Globalization;
using System.Text.RegularExpressions;

namespace Lapillos;

/// <summary>
/// The PDFs kept with a journey as Document Assets, as material to cite (ADR 0026). A reader chooses them for one Question,
/// and an agent searches them, so this is no Source a journey uses, and it isn't in <see cref="SourceRegistry"/>. The
/// journey holds them, so whoever may read the journey may cite them, whatever Sources they may use. Their text is always
/// personal: a public link, an export without personal text and an agent without it get neither a Passage's words nor which
/// PDF they are from.
/// </summary>
public static partial class SuppliedDocuments
{
    /// <summary>The id its Passages carry.</summary>
    public const string Id = "documents";

    /// <summary>The most PDFs one Question is answered from.</summary>
    public const int MostChosen = 3;

    /// <summary>What a Passage whose text is kept back is called, in place of the PDF's title.</summary>
    public const string KeptBackTitle = "A PDF kept with this journey";

    public static SourceManifest Manifest { get; } = new(
        Id, "PDFs in this journey", "PDFs kept with this journey", [], [Presentation.Prose], [], [],
        new(DataKind.Personal, ToModel.Text, SourceHosting.Anywhere), null, TimeSpan.FromSeconds(1), Concurrency: 1)
    {
        HeldByJourney = true,
        CitingNote = """
            The reader chose these PDFs for this question: draw on them, and cite them, even where they are not about the
            Concept. You are given each one's start and the parts closest to the question, not the whole of it. Where those
            do not answer the question, say so, and do not guess at what the rest says.
            """,
        PromptLabel = p => $"PDF \"{p.Title}\"{(p.Heading is null ? "" : $", {p.Heading.ToLowerInvariant()}")}",
    };

    /// <summary>A PDF's Passage, from one page of it.</summary>
    public static Passage Passage(DocumentText document, DocumentPart part, int number, DateTime now) =>
        new(number, document.Title, $"Page {part.Page.ToString(CultureInfo.InvariantCulture)}", part.Text,
            $"p{part.Page.ToString(CultureInfo.InvariantCulture)}", now)
        {
            SourceId = Id,
            ItemKey = KeyOf(document.AssetId),
            Presentation = Presentation.Prose,
            Visibility = Visibility.Personal,
        };

    /// <summary>What a Passage knows its PDF by.</summary>
    public static string KeyOf(Guid assetId) => assetId.ToString("N", CultureInfo.InvariantCulture);

    /// <summary>The Asset a Passage is from. It may have been deleted since: the Passage keeps its own text.</summary>
    public static Guid? AssetOf(Passage p) => p.SourceId == Id && Guid.TryParseExact(p.ItemKey, "N", out var id) ? id : null;

    /// <summary>The page a Passage is on, counted from 1 as a PDF viewer counts, not as the pages are numbered in print.</summary>
    public static int? PageOf(Passage p) =>
        p.SourceId == Id && p.Locator is { } locator && Page().IsMatch(locator)
            ? int.Parse(locator.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture)
            : null;

    /// <summary>Whether a Passage names its PDF and page as this server would.</summary>
    public static bool IsPassage(string? itemKey, string? locator) =>
        (itemKey is null || Guid.TryParseExact(itemKey, "N", out _)) && (locator is null || Page().IsMatch(locator));

    /// <summary>
    /// Passages from the PDFs within a number of characters shared between them: each one's start, and the parts that
    /// share most words with what is asked, rare ones counting for more, in the PDF's order.
    /// </summary>
    public static SourceFinding Find(IReadOnlyList<DocumentText> documents, string wanted, int maxCharacters)
    {
        var now = DateTime.UtcNow;
        var passages = new List<Passage>();
        foreach (var document in documents)
        {
            foreach (var part in document.Closest(wanted, maxCharacters / documents.Count))
            {
                passages.Add(Passage(document, part, passages.Count + 1, now));
            }
        }

        return new(passages);
    }

    [GeneratedRegex(@"\Ap[1-9][0-9]{0,4}\z")]
    private static partial Regex Page();
}

/// <summary>A piece of a PDF's text, short enough to check, all on one page.</summary>
public sealed record DocumentPart(int Page, string Text);

/// <summary>A PDF's text, cut into the pieces it is cited by.</summary>
/// <param name="Pages">How many pages it has.</param>
/// <param name="PagesRead">How many of them were read, from the first.</param>
public sealed record DocumentText(Guid AssetId, string Title, int Pages, int PagesRead, IReadOnlyList<DocumentPart> Parts)
{
    /// <summary>Its start, and the parts closest to what is wanted, in order, within a number of characters.</summary>
    public IEnumerable<DocumentPart> Closest(string wanted, int maxCharacters)
    {
        var words = WikipediaClient.WordsOf(wanted);
        var found = Parts.Select(p => WikipediaClient.WordsOf(p.Text)).ToList();
        var weights = words.ToDictionary(w => w, w => 1.0 / Math.Max(1, found.Count(f => f.Contains(w))));
        var chosen = new SortedSet<int>();
        int room = maxCharacters;
        foreach (int i in Enumerable.Range(0, Parts.Count)
            .OrderByDescending(i => i == 0 ? double.MaxValue : found[i].Where(weights.ContainsKey).Sum(w => weights[w])))
        {
            // Never one cut short: it may be the very piece that answers.
            if (Parts[i].Text.Length > room)
            {
                break;
            }

            chosen.Add(i);
            room -= Parts[i].Text.Length;
        }

        return chosen.Select(i => Parts[i]);
    }
}

/// <summary>Why a PDF can't be cited now. It stays an Asset of its journey all the same.</summary>
public enum DocumentProblem
{
    /// <summary>It holds next to no text, as a scan doesn't: its words, if any, are pictures.</summary>
    NoText,
    /// <summary>Its text couldn't be read within the time and memory a PDF may take, or its file is missing.</summary>
    Unreadable,
    /// <summary>The server is reading other PDFs. Asking again may work.</summary>
    Busy,
}

/// <summary>A PDF's text, or why there is none to cite.</summary>
public sealed record DocumentReading(DocumentText? Text, DocumentProblem? Problem = null, int Pages = 0);

/// <summary>
/// Reads the text of the PDFs kept with journeys, when someone asks for it: not when one is supplied, and nothing is kept in
/// the database. One is read at a time, as the server may have little memory, and the last few read are kept in memory, for
/// the next question about them.
/// </summary>
public sealed partial class DocumentTexts(AssetStore store, ILogger<DocumentTexts> log, TimeProvider? time = null)
{
    /// <summary>Fewer letters and digits than this in all is no text to cite: a scan may hold a stamp.</summary>
    public const int LeastText = 200;

    /// <summary>
    /// Nor is fewer than this for each page: a long scan may have "Page 12 of 340" put on every one. Slides of a few words
    /// each have more.
    /// </summary>
    public const int LeastTextPerPage = 20;

    /// <summary>How many PDFs' text is kept in memory: each at most a few megabytes.</summary>
    private const int Kept = 4;

    /// <summary>How long to wait for other PDFs to be read.</summary>
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long one that couldn't be read is said to be so before it is tried again: it may have been the server that was
    /// busy, but one made to take long mustn't be read for every request.
    /// </summary>
    public static readonly TimeSpan TryAgainAfter = TimeSpan.FromMinutes(5);

    private readonly TimeProvider clock = time ?? TimeProvider.System;
    private readonly SemaphoreSlim oneAtATime = new(1);
    private readonly Lock gate = new();

    /// <summary>What was read, the most recently used last. An Asset's file never changes, so its id is enough.</summary>
    private readonly List<(Guid Id, Read Found, DateTimeOffset At)> kept = [];

    private sealed record Read(DocumentProblem? Problem, int Pages, int PagesRead, IReadOnlyList<DocumentPart> Parts);

    /// <summary>The text of a Document Asset, cut into parts, or why it can't be cited.</summary>
    public async Task<DocumentReading> ReadAsync(JourneyAsset asset, CancellationToken ct)
    {
        if (Known(asset.Id) is not { } read)
        {
            if (!await oneAtATime.WaitAsync(Wait, ct))
            {
                return new(null, DocumentProblem.Busy);
            }

            try
            {
                read = Known(asset.Id) ?? Keep(asset.Id, await ReadFileAsync(asset, ct));
            }
            finally
            {
                oneAtATime.Release();
            }
        }

        return read.Problem is { } problem
            ? new(null, problem, read.Pages)
            : new(new(asset.Id, asset.Title, read.Pages, read.PagesRead, read.Parts), Pages: read.Pages);
    }

    private async Task<Read> ReadFileAsync(JourneyAsset asset, CancellationToken ct)
    {
        if (await ReadPagesAsync(asset, ct) is not { } pages)
        {
            // Its id alone: its title may say what it is about.
            log.LogInformation("The text of the PDF {Asset} couldn't be read", asset.Id);
            return new(DocumentProblem.Unreadable, 0, 0, []);
        }

        if (pages.Text.Sum(t => t.Count(char.IsLetterOrDigit)) < Math.Max(LeastText, LeastTextPerPage * pages.Text.Count))
        {
            return new(DocumentProblem.NoText, pages.Pages, pages.Text.Count, []);
        }

        try
        {
            return new(null, pages.Pages, pages.Text.Count, PartsOf(pages.Text));
        }
        catch (RegexMatchTimeoutException)
        {
            log.LogInformation("The text of the PDF {Asset} took too long to cut into parts", asset.Id);
            return new(DocumentProblem.Unreadable, pages.Pages, 0, []);
        }
    }

    /// <summary>The words on its pages, or nothing when they can't be read, or its file is missing or can't be opened.</summary>
    private async Task<PdfPages?> ReadPagesAsync(JourneyAsset asset, CancellationToken ct)
    {
        try
        {
            await using var file = store.Open(asset.JourneyId, asset.Id);
            return file is null ? null : await PdfText.ReadAsync(file, ct);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Each page's text in parts of about 1,000 characters, between sentences.</summary>
    public static List<DocumentPart> PartsOf(IEnumerable<string> pages) =>
        [.. pages.SelectMany((text, i) => ZoteroClient.Pieces(text).Select(piece => new DocumentPart(i + 1, piece)))];

    private Read? Known(Guid id)
    {
        lock (gate)
        {
            int at = kept.FindIndex(k => k.Id == id);
            if (at < 0)
            {
                return null;
            }

            var found = kept[at];
            kept.RemoveAt(at);
            if (found.Found.Problem == DocumentProblem.Unreadable && clock.GetUtcNow() - found.At >= TryAgainAfter)
            {
                return null;
            }

            kept.Add(found);
            return found.Found;
        }
    }

    private Read Keep(Guid id, Read read)
    {
        lock (gate)
        {
            kept.Add((id, read, clock.GetUtcNow()));
            if (kept.Count > Kept)
            {
                kept.RemoveAt(0);
            }
        }

        return read;
    }
}

/// <summary>Only the journey's owner may put on the map what a personal answer from its PDFs says.</summary>
public sealed class PersonalAnswerException() : Exception(DocumentCodes.PersonalMessage);

/// <summary>Why a request about a PDF's text was refused, or can't be, as the api and the MCP server answer it.</summary>
public static class DocumentCodes
{
    /// <summary>400: more PDFs than one Question is answered from.</summary>
    public const string TooMany = "documentsTooMany";

    /// <summary>404: the journey keeps no such PDF.</summary>
    public const string NotFound = "documentNotFound";

    /// <summary>422: the PDF holds next to no text, as a scan doesn't.</summary>
    public const string NoText = "documentNoText";

    /// <summary>422: the PDF's text couldn't be read.</summary>
    public const string Unreadable = "documentUnreadable";

    /// <summary>503: the server is reading other PDFs.</summary>
    public const string Busy = "documentBusy";

    /// <summary>409: only the owner may name a topic from a personal answer written from PDFs, or from a Chat told of one.</summary>
    public const string Personal = "documentPersonal";

    public const string PersonalMessage =
        "An answer here is personal, as it was written from a PDF, and a topic made from it would show on the map. Only the journey's owner can do that, or make the answer public first.";

    public static string Of(DocumentProblem problem) => problem switch
    {
        DocumentProblem.NoText => NoText,
        DocumentProblem.Busy => Busy,
        _ => Unreadable,
    };

    public static int StatusOf(DocumentProblem problem) =>
        problem == DocumentProblem.Busy ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status422UnprocessableEntity;

    public static string MessageOf(DocumentProblem problem, string title) => problem switch
    {
        DocumentProblem.NoText =>
            $"\"{title}\" has no text to read, as a scan of pages doesn't, so it can't be cited. It stays with the journey, to open and link.",
        DocumentProblem.Busy => "Other PDFs are being read. Try again in a moment.",
        _ => $"The text of \"{title}\" couldn't be read, so it can't be cited. It stays with the journey, to open and link.",
    };
}

/// <summary>Whether a PDF kept with a journey can be cited, for the web app to say before a Question is asked of it.</summary>
/// <param name="Citable">Whether it has text to cite.</param>
/// <param name="Pages">How many pages it has, when that is known.</param>
/// <param name="PagesRead">How many can be cited, from the first: fewer than all for a very long one.</param>
/// <param name="Code">Why it can't be cited, as a Question about it would be refused.</param>
/// <param name="Message">The same, for the reader.</param>
public record DocumentTextView(bool Citable, int Pages, int PagesRead, string? Code = null, string? Message = null)
{
    public static DocumentTextView Of(DocumentReading reading, string title) => reading switch
    {
        { Text: { } text } => new(true, text.Pages, text.PagesRead),
        { Problem: { } problem } => new(false, reading.Pages, 0, DocumentCodes.Of(problem), DocumentCodes.MessageOf(problem, title)),
        _ => throw new InvalidOperationException("A PDF has text or a reason it has none."),
    };
}
