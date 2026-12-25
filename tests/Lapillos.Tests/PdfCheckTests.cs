using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Lapillos.Tests;

/// <summary>
/// The check that supplied bytes are a whole, unencrypted PDF (issue 92): followed from its end through its
/// cross-reference sections, plain, compressed or updated, to its catalogue and every page its page tree lists, without
/// reading what is on them.
/// </summary>
public sealed class PdfCheckTests
{
    [Fact]
    public void Whole_PDFs_are_taken_whatever_their_cross_reference_sections_are_like()
    {
        Assert.Equal(new CheckedPdf(null), PdfCheck.Read(Pdfs.Plain()));
        Assert.Equal(new CheckedPdf(null), PdfCheck.Read(Pdfs.Compressed()));
        Assert.Equal(new CheckedPdf(null), PdfCheck.Read(Pdfs.Updated()));
        Assert.Equal(new CheckedPdf(null), PdfCheck.Read(Pdfs.Plain(version: "2.0", lineEnd: "\r\n")));
        // Kept in an object stream, beside a table as a hybrid file does, updated with an empty section, its filter's
        // parameters in an array, and a whole number with a sign: all as PDF allows.
        Assert.Equal(new CheckedPdf(null), PdfCheck.Read(Pdfs.Compressed(inStream: true)));
        Assert.Equal(new CheckedPdf(null), PdfCheck.Read(Pdfs.Hybrid()));
        Assert.Equal(new CheckedPdf(null), PdfCheck.Read(Pdfs.Updated(empty: true)));
        Assert.Equal(new CheckedPdf(null), PdfCheck.Read(Pdfs.Compressed(parmsArray: true)));
        Assert.Equal(new CheckedPdf(null), PdfCheck.Read(Pdfs.Plain(size: "+4")));
        // An object stream's length given as a reference, and entries whose value is null, as if they weren't there.
        Assert.Equal(new CheckedPdf(null), PdfCheck.Read(Pdfs.Compressed(inStream: true, indirectLength: true)));
        Assert.Equal(new CheckedPdf(null), PdfCheck.Read(Pdfs.Plain(trailer: "/Encrypt null")));
        Assert.Equal(new CheckedPdf(null), PdfCheck.Read(Pdfs.Hybrid(streamExtra: "/Filter null /DecodeParms null")));
        // Rows given as two samples of two components each: four bytes, as /W [1 2 1] needs.
        Assert.Equal(new CheckedPdf(null), PdfCheck.Read(Pdfs.Compressed(predictor: "/Predictor 12 /Colors 2 /Columns 2")));
        // As two writers make them: ReportLab, and qpdf with compressed objects.
        Assert.Equal(new CheckedPdf(null), PdfCheck.Read(Pdfs.ReportLab));
        Assert.Equal(new CheckedPdf(null), PdfCheck.Read(Pdfs.Qpdf));
        Assert.Equal(new AssetFile(AssetKind.Document, "application/pdf", 0, 0), AssetFile.Read(Pdfs.Plain(), out var problem));
        Assert.Null(problem);
    }

    [Fact]
    public void What_doesnt_begin_as_a_PDF_is_left_to_the_image_check()
    {
        Assert.Null(PdfCheck.Read(Images.Png));
        Assert.Null(PdfCheck.Read("<html>%PDF-1.7"u8));
        Assert.Equal(AssetFile.Of(new CheckedImage("image/png", 1, 1)), AssetFile.Read(Images.Png, out var problem));
        Assert.Null(problem);
    }

    [Fact]
    public void An_encrypted_PDF_is_found_out_in_any_of_its_sections()
    {
        Assert.Equal(PdfProblem.Encrypted, PdfCheck.Read(Pdfs.Plain(trailer: "/Encrypt 9 0 R /ID [<00> <00>]"))!.Problem);
        Assert.Equal(PdfProblem.Encrypted, PdfCheck.Read(Pdfs.Updated(firstTrailer: "/Encrypt 9 0 R"))!.Problem);
        Assert.Equal(PdfProblem.Encrypted, PdfCheck.Read(Pdfs.Compressed(trailer: "/Encrypt 9 0 R"))!.Problem);
        Assert.Equal(PdfProblem.Encrypted, PdfCheck.Read(Pdfs.Hybrid(streamExtra: "/Encrypt 9 0 R"))!.Problem);
        Assert.Null(AssetFile.Read(Pdfs.Plain(trailer: "/Encrypt 9 0 R"), out var problem));
        Assert.Equal(PdfProblem.Encrypted, problem);
    }

    public static TheoryData<string> Damaged =>
    [
        "cut short", "no end", "text after the end", "startxref elsewhere", "an entry past the end", "a root that isn't the catalogue",
        "no root", "a section that is its own Prev", "a version PDF never had", "nested without end", "an unknown filter",
        "a stream cut short", "a page tree that isn't there", "a freed catalogue", "a beside section that isn't there",
        "a root in a stream that isn't the catalogue", "an index past the size", "a stream that unpacks to far more",
        "a catalogue with no end", "a section stream with no end", "a catalogue of another generation",
        "a catalogue of very many values", "a table's object past the highest number", "a stream's object past the highest number",
        "a stream's count that no sum can hold",
        "a stream packed with a dictionary of its own",
    ];

    [Theory]
    [MemberData(nameof(Damaged))]
    public void A_damaged_PDF_is_found_out_and_nothing_throws(string how)
    {
        byte[] pdf = how switch
        {
            "cut short" => Pdfs.Plain()[..200],
            "no end" => Pdfs.Plain()[..^6],
            "text after the end" => [.. Pdfs.Plain(), .. "<script>"u8.ToArray()],
            "startxref elsewhere" => Pdfs.Plain(startxrefShift: 3),
            "an entry past the end" => Pdfs.Plain(entryShift: 100_000),
            "a root that isn't the catalogue" => Pdfs.Plain(root: 3),
            "no root" => Pdfs.Plain(root: null),
            "a section that is its own Prev" => Pdfs.Plain(selfPrev: true),
            "a version PDF never had" => Pdfs.Plain(version: "9.9"),
            "nested without end" => Pdfs.Plain(trailer: new string('[', 10_000)),
            "an unknown filter" => Pdfs.Compressed(filter: "/LZWDecode"),
            "a stream cut short" => Pdfs.Compressed(lengthShift: 5),
            "a page tree that isn't there" => Pdfs.Plain(catalogue: "<< /Type /Catalog /Pages 9 0 R >>"),
            "a freed catalogue" => Pdfs.Updated(freeRoot: true),
            "a beside section that isn't there" => Pdfs.Hybrid(xrefStmShift: 7),
            "a root in a stream that isn't the catalogue" => Pdfs.Compressed(inStream: true, root: 3),
            "an index past the size" => Pdfs.Compressed(index: "[0 9999]"),
            "a stream that unpacks to far more" => Pdfs.Compressed(bomb: true),
            "a catalogue of another generation" => Pdfs.Plain(catalogueGeneration: 1),
            "a catalogue of very many values" => Pdfs.Plain(
                catalogue: $"<< /Type /Catalog /Pages 2 0 R /Extra [{string.Join(' ', Enumerable.Repeat('0', 200_000))}] >>"),
            "a catalogue with no end" => Without(Pdfs.Plain(), "endobj\n2 0 obj", "%ndobj\n2 0 obj"),
            "a section stream with no end" => Without(Pdfs.Compressed(), "endstream\nendobj\nstartxref", "endstream\n%ndobj\nstartxref"),
            "a table's object past the highest number" => Without(Pdfs.Plain(padding: 20), "trailer\n<<",
                "8388608 1\n0000000016 00000 n \ntrailer\n<<", sameLength: false),
            "a stream's object past the highest number" => Pdfs.Compressed(index: "[0 5 8388608 1]", size: 9_000_000),
            "a stream's count that no sum can hold" => Pdfs.Compressed(index: "[2 9223372036854775807]", size: int.MaxValue),
            "a stream packed with a dictionary of its own" => PresetDictionary(),
            _ => throw new ArgumentOutOfRangeException(nameof(how)),
        };

        Assert.Equal(PdfProblem.Malformed, PdfCheck.Read(pdf)!.Problem);
    }

    [Fact]
    public void The_highest_number_an_object_may_have_is_taken()
    {
        byte[] pdf = Without(Pdfs.Plain(), "trailer\n<<", "8388607 1\n0000000016 00000 n \ntrailer\n<<", sameLength: false);
        Assert.Equal(new CheckedPdf(null), PdfCheck.Read(pdf));
    }

    [Fact]
    public void A_PDF_that_lists_very_many_objects_is_checked_in_little_memory()
    {
        // One byte for each object, all at offset 16, which pack to almost nothing.
        Assert.InRange(MemoryToCheck(Pdfs.Listing(290_000)), 0, 20 * 1024 * 1024);
        // One that lists more than is taken is refused before any of them is read.
        Assert.InRange(MemoryToCheck(Pdfs.Listing(310_000)), 0, 100 * 1024);

        static long MemoryToCheck(byte[] pdf)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(PdfProblem.Malformed, PdfCheck.Read(pdf)!.Problem);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
    }

    // The page tree (issue 99).

    private const string Page = "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] >>";

    private static string Tree(params int[] kids) =>
        $"<< /Type /Pages /Count {kids.Length} /Kids [{string.Join(' ', kids.Select(k => $"{k} 0 R"))}] >>";

    public static TheoryData<string> Whole => [.. WholeTrees.Keys];

    public static TheoryData<string> Broken => [.. DamagedTrees.Keys];

    /// <summary>Page trees, as the objects from 2 on, the root of the tree first.</summary>
    private static readonly Dictionary<string, string[]> WholeTrees = new()
    {
        { "one page", [Tree(3), Page] },
        { "trees inside the tree", [Tree(3, 6), Tree(4, 5), Page, Page, Tree(7), Page] },
        { "a page listed twice", [Tree(3, 3, 4), Page, Tree(3)] },
        { "its kids in an object of their own", ["<< /Type /Pages /Count 1 /Kids 3 0 R >>", "[4 0 R]", Page] },
        { "a tree with no page yet", [Tree(3, 4), Page, Tree()] },
        { "as deep as a tree may be", Chain(256) },
    };

    [Theory]
    [MemberData(nameof(Whole))]
    public void A_PDF_whose_every_page_is_there_is_taken(string how)
    {
        string[] tree = WholeTrees[how];
        Assert.True(Taken(Pdfs.Of(tree)));
        Assert.True(Taken(Pdfs.Of(tree, perStream: 100)));
        Assert.True(Taken(Pdfs.Of(tree, perStream: 1)));
    }

    private static readonly Dictionary<string, string[]> DamagedTrees = new()
    {
        { "a page that isn't there", [Tree(3, 9), Page] },
        { "a page past the highest number", [Tree(3, 8_388_608), Page] },
        { "a page missing further down", [Tree(3, 4), Page, Tree(5, 9), Page] },
        { "a page of another generation", ["<< /Type /Pages /Count 1 /Kids [3 1 R] >>", Page] },
        { "a page listed again by another generation", ["<< /Type /Pages /Count 2 /Kids [3 0 R 3 1 R] >>", Page] },
        { "a kid that is neither a page nor a tree", [Tree(3), "<< /Type /Font >>"] },
        { "a kid that isn't a dictionary", [Tree(3), "[4 0 R]", Page] },
        { "a kid that isn't a reference", [$"<< /Type /Pages /Count 1 /Kids [{Page}] >>"] },
        { "a page that is cut short", [Tree(3), "<< /Type /Page /MediaBox [0 0"] },
        { "a page with a name of very many characters", [Tree(3), $"<< /Type /Page /{new string('n', 5_000)} 1 >>"] },
        { "a page cut short before an object that would finish it", [Tree(3), "<< /Type /Page", ">>"] },
        { "no kids", ["<< /Type /Pages /Count 0 >>"] },
        { "kids that aren't an array", ["<< /Type /Pages /Count 1 /Kids 3 0 R >>", Page] },
        { "a page as the tree", [Page] },
        { "a tree inside itself", [Tree(3, 2), Page] },
        { "two trees inside each other", [Tree(3), Tree(4), Tree(3)] },
        { "a tree too deep", Chain(257) },
        { "a page of very many values", [Tree(3), $"<< /Type /Page /Extra [{string.Join(' ', Enumerable.Repeat('0', 200_000))}] >>"] },
        { "pages of very many values together", [Tree([.. Enumerable.Range(3, 6)]), .. Enumerable.Repeat($"<< /Type /Page /Extra [{string.Join(' ', Enumerable.Repeat('0', 90_000))}] >>", 6)] },
    };

    [Theory]
    [MemberData(nameof(Broken))]
    public void A_PDF_whose_page_tree_cant_be_followed_to_every_page_is_found_out(string how)
    {
        string[] tree = DamagedTrees[how];
        Assert.True(PdfCheck.Read(Pdfs.Of(tree)) is { Problem: PdfProblem.Malformed });
        Assert.True(PdfCheck.Read(Pdfs.Of(tree, perStream: 100)) is { Problem: PdfProblem.Malformed });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void A_PDF_of_thousands_of_pages_is_taken_and_one_page_missing_from_it_is_found_out(int perStream)
    {
        // Pages as a writer makes them, with their resources and links.
        string page = "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 1 0 R /Rotate 0 /Resources << /Font 1 0 R "
            + "/ProcSet [/PDF /Text /ImageB /ImageC /ImageI] >> /Annots [1 0 R 1 0 R 1 0 R 1 0 R] >>";
        string[] tree = [Tree([.. Enumerable.Range(3, 6_000)]), .. Enumerable.Repeat(page, 6_000)];

        Assert.True(Taken(Pdfs.Of(tree, perStream)));
        Assert.Equal(PdfProblem.Malformed, PdfCheck.Read(Pdfs.Of(tree[..^1], perStream))!.Problem);
    }

    [Fact]
    public void A_page_tree_that_leads_through_the_same_bytes_over_and_over_is_stopped_early()
    {
        // Every page is given the same place in one object stream, a long one.
        const int Pages = 5_000;
        string shared = $"<< /Type /Page /Extra ({new string('x', 1024 * 1024)}) >>";
        byte[] pdf = Pdfs.Of([Tree([.. Enumerable.Range(3, Pages)]), .. Enumerable.Repeat(shared, Pages)], perStream: Pages + 2, share: true);
        Assert.True(pdf.Length < 200 * 1024);

        Assert.Equal(PdfProblem.Malformed, PdfCheck.Read(pdf)!.Problem);
        Assert.True(Taken(Pdfs.Of([Tree(3, 4), shared, shared], perStream: 4, share: true)));
    }

    /// <summary>A page at the bottom of so many trees, each inside the one before.</summary>
    private static string[] Chain(int trees) => [.. Enumerable.Range(3, trees).Select(next => Tree(next)), Page];

    private static bool Taken(byte[] pdf) => PdfCheck.Read(pdf) is { Problem: null };

    /// <summary>The compressed PDF with its section's zlib header asking for a dictionary, which PDF has no way to give.</summary>
    private static byte[] PresetDictionary()
    {
        byte[] pdf = Pdfs.Compressed();
        int data = Encoding.Latin1.GetString(pdf).IndexOf("stream\n", StringComparison.Ordinal) + "stream\n".Length;
        (pdf[data], pdf[data + 1]) = (0x78, 0x20);
        return pdf;
    }

    /// <summary>The PDF with one run of text replaced by another, as long unless said, so that every offset before it holds.</summary>
    private static byte[] Without(byte[] pdf, string text, string instead, bool sameLength = true)
    {
        Assert.True(!sameLength || text.Length == instead.Length);
        string whole = Encoding.Latin1.GetString(pdf);
        Assert.Contains(text, whole, StringComparison.Ordinal);
        return Encoding.Latin1.GetBytes(whole.Replace(text, instead, StringComparison.Ordinal));
    }

    [Fact]
    public void Every_byte_changed_or_cut_leaves_an_answer_and_never_an_exception()
    {
        var random = new Random(92);
        foreach (byte[] good in new[] { Pdfs.Plain(), Pdfs.Compressed(), Pdfs.Compressed(inStream: true), Pdfs.Hybrid(), Pdfs.Updated(), Pdfs.Qpdf,
            Pdfs.Of([Tree(3, 6), Tree(4, 5), Page, Page, Tree(7), Page]), Pdfs.Of([Tree(3, 6), Tree(4, 5), Page, Page, Tree(7), Page], perStream: 3) })
        {
            for (int i = 0; i < 500; i++)
            {
                byte[] bytes = (byte[])good.Clone();
                bytes[random.Next(bytes.Length)] = (byte)random.Next(256);
                if (i % 5 == 0)
                {
                    bytes = bytes[..random.Next(5, bytes.Length)];
                }

                _ = PdfCheck.Read(bytes);
            }
        }
    }
}

/// <summary>Small PDFs: built here, of each shape the check follows, and two as real writers made them.</summary>
internal static class Pdfs
{
    /// <summary>One empty page, as ReportLab writes it.</summary>
    public static readonly byte[] ReportLab = Convert.FromBase64String("JVBERi0xLjMKJZOMi54gUmVwb3J0TGFiIEdlbmVyYXRlZCBQREYgZG9jdW1lbnQgKG9wZW5zb3VyY2UpCjEgMCBvYmoKPDwKL0YxIDIgMCBSCj4+CmVuZG9iagoyIDAgb2JqCjw8Ci9CYXNlRm9udCAvSGVsdmV0aWNhIC9FbmNvZGluZyAvV2luQW5zaUVuY29kaW5nIC9OYW1lIC9GMSAvU3VidHlwZSAvVHlwZTEgL1R5cGUgL0ZvbnQKPj4KZW5kb2JqCjMgMCBvYmoKPDwKL0NvbnRlbnRzIDggMCBSIC9NZWRpYUJveCBbIDAgMCA1OTUuMjc1NiA4NDEuODg5OCBdIC9QYXJlbnQgNyAwIFIgL1Jlc291cmNlcyA8PAovRm9udCAxIDAgUiAvUHJvY1NldCBbIC9QREYgL1RleHQgL0ltYWdlQiAvSW1hZ2VDIC9JbWFnZUkgXQo+PiAvUm90YXRlIDAgL1RyYW5zIDw8Cgo+PiAKICAvVHlwZSAvUGFnZQo+PgplbmRvYmoKNCAwIG9iago8PAovQ29udGVudHMgOSAwIFIgL01lZGlhQm94IFsgMCAwIDU5NS4yNzU2IDg0MS44ODk4IF0gL1BhcmVudCA3IDAgUiAvUmVzb3VyY2VzIDw8Ci9Gb250IDEgMCBSIC9Qcm9jU2V0IFsgL1BERiAvVGV4dCAvSW1hZ2VCIC9JbWFnZUMgL0ltYWdlSSBdCj4+IC9Sb3RhdGUgMCAvVHJhbnMgPDwKCj4+IAogIC9UeXBlIC9QYWdlCj4+CmVuZG9iago1IDAgb2JqCjw8Ci9QYWdlTW9kZSAvVXNlTm9uZSAvUGFnZXMgNyAwIFIgL1R5cGUgL0NhdGFsb2cKPj4KZW5kb2JqCjYgMCBvYmoKPDwKL0F1dGhvciAoYW5vbnltb3VzKSAvQ3JlYXRpb25EYXRlIChEOjIwMjYxMjIwMjI1NjEwKzAwJzAwJykgL0NyZWF0b3IgKGFub255bW91cykgL0tleXdvcmRzICgpIC9Nb2REYXRlIChEOjIwMjYxMjIwMjI1NjEwKzAwJzAwJykgL1Byb2R1Y2VyIChSZXBvcnRMYWIgUERGIExpYnJhcnkgLSBcKG9wZW5zb3VyY2VcKSkgCiAgL1N1YmplY3QgKHVuc3BlY2lmaWVkKSAvVGl0bGUgKHVudGl0bGVkKSAvVHJhcHBlZCAvRmFsc2UKPj4KZW5kb2JqCjcgMCBvYmoKPDwKL0NvdW50IDIgL0tpZHMgWyAzIDAgUiA0IDAgUiBdIC9UeXBlIC9QYWdlcwo+PgplbmRvYmoKOCAwIG9iago8PAovRmlsdGVyIFsgL0FTQ0lJODVEZWNvZGUgL0ZsYXRlRGVjb2RlIF0gL0xlbmd0aCA5Nwo+PgpzdHJlYW0KR2FwUWgwRT1GLDBVXEgzVFxwTllUXlFLaz90Yz5JUCw7VyNVMV4yM2loUEVNXz9DVzRLSVNpOTBNakdeMixGUyM8UkM1K2MsbilaPCFeVEQjZ2ldJjtyQF1XVGZFXGx+PmVuZHN0cmVhbQplbmRvYmoKOSAwIG9iago8PAovRmlsdGVyIFsgL0FTQ0lJODVEZWNvZGUgL0ZsYXRlRGVjb2RlIF0gL0xlbmd0aCA5NQo+PgpzdHJlYW0KR2FwUWgwRT1GLDBVXEgzVFxwTllUXlFLaz90Yz5JUCw7VyNVMV4yM2loUEVNXz9DVzRLSVNpOTBNakdeMixGUyM8UjsiI2NkdSwlYVxpRGwhXCUlKiFXW1MwJjVXfj5lbmRzdHJlYW0KZW5kb2JqCnhyZWYKMCAxMAowMDAwMDAwMDAwIDY1NTM1IGYgCjAwMDAwMDAwNjEgMDAwMDAgbiAKMDAwMDAwMDA5MiAwMDAwMCBuIAowMDAwMDAwMTk5IDAwMDAwIG4gCjAwMDAwMDA0MDIgMDAwMDAgbiAKMDAwMDAwMDYwNSAwMDAwMCBuIAowMDAwMDAwNjczIDAwMDAwIG4gCjAwMDAwMDA5MzQgMDAwMDAgbiAKMDAwMDAwMDk5OSAwMDAwMCBuIAowMDAwMDAxMTg1IDAwMDAwIG4gCnRyYWlsZXIKPDwKL0lEIApbPDQ4ZDFkYzg3NjQ2YjUwZWUyZWQzYWRhZTk4ZDA5MWE0Pjw0OGQxZGM4NzY0NmI1MGVlMmVkM2FkYWU5OGQwOTFhND5dCiUgUmVwb3J0TGFiIGdlbmVyYXRlZCBQREYgZG9jdW1lbnQgLS0gZGlnZXN0IChvcGVuc291cmNlKQoKL0luZm8gNiAwIFIKL1Jvb3QgNSAwIFIKL1NpemUgMTAKPj4Kc3RhcnR4cmVmCjEzNjkKJSVFT0YK");

    /// <summary>The same, as qpdf writes it, with its catalogue kept in a compressed object stream.</summary>
    public static readonly byte[] Qpdf = Convert.FromBase64String("JVBERi0xLjUKJb/3ov4KMSAwIG9iago8PCAvVHlwZSAvT2JqU3RtIC9MZW5ndGggNDE4IC9GaWx0ZXIgL0ZsYXRlRGVjb2RlIC9OIDcgL0ZpcnN0IDM5ID4+CnN0cmVhbQp4nNVTwU7jMBC98xVzI9UK7LikSVeoEm2pFlFQVbraQ+HgJrPFqLUj2wH694ydVluxB85Ike15M+/5ZSYRwKELaQ8uIOUFZCD6AijKc8gh63IoIM+7J5eXwCYpVXKYw2AQ46F0ODHaA/uFm1f0qpTArnVpKqXXwP4ofaWd+gfcyy1GFfbQrPyupmBBa9pulAlae+0RnVF7B/14I7vDSsmheYclxRyyfnYu8qwHxUV6XhT9Ap6AzaQlChmOjDk609gSHUTvQVu0mZk15QN6kmKz8YRux3d6h5utXONwv4/2+w3pDgYkZrz0SHS2sFJHyQC3vmdU+J/vlH8v4+F8ZypCfzu8N3qfdgdXLWMkvdyY9YF01fhnYyGR2ujd1jSuQyUWpVdGj8O9yfin4KKXClpF1kv5D85P6TnUfSbf4u7N2MpBQgHZ+UqEOlI1JZLKHGtj/VSuILRmqlZW2h2cwWNiatRtRx87nfjtvWDpIWm0q7FUfxVWBC+U32AAfThExMq6xopGIDfuaMBNHAi7VWRzSb9NaE8W16fjxrrA+ABLSfVhCmVuZHN0cmVhbQplbmRvYmoKOSAwIG9iago8PCAvTGVuZ3RoIDc2IC9GaWx0ZXIgL0ZsYXRlRGVjb2RlID4+CnN0cmVhbQp4nDNUMABCQzCZnKug4BSioO9mqGBopBCSpmBoomeiEOKj4BrCBRQ3hCo1NDBQMDc1UAjJVdDwSM3JyddUCMlSCNECKVPgAgChOREKCmVuZHN0cmVhbQplbmRvYmoKMTAgMCBvYmoKPDwgL0xlbmd0aCA3NCAvRmlsdGVyIC9GbGF0ZURlY29kZSA+PgpzdHJlYW0KeJwzVDAAQkMwmZyroOAUoqDvZqhgaKQQkqZgaKJnohDio+AawgUUN4QqNTQwUDA3NVAIyVXQCCnP11QIyVII0QIpUuACAHuREFAKZW5kc3RyZWFtCmVuZG9iagoxMSAwIG9iago8PCAvVHlwZSAvWFJlZiAvTGVuZ3RoIDM3IC9GaWx0ZXIgL0ZsYXRlRGVjb2RlIC9EZWNvZGVQYXJtcyA8PCAvQ29sdW1ucyA0IC9QcmVkaWN0b3IgMTIgPj4gL1cgWyAxIDIgMSBdIC9JbmZvIDcgMCBSIC9Sb290IDYgMCBSIC9TaXplIDEyIC9JRCBbPDQ4ZDFkYzg3NjQ2YjUwZWUyZWQzYWRhZTk4ZDA5MWE0PjxkYzJhNjRkZjg1NzVlNjcwODgxN2VkN2ViNjVjNTRlYT5dID4+CnN0cmVhbQp4nGNiAAImRgZ+EPGJgQnIY8RN/GcS/QVkTQaqY5zEAABSxgRYCmVuZHN0cmVhbQplbmRvYmoKc3RhcnR4cmVmCjgyNwolJUVPRgo=");

    private const string Catalogue = "<< /Type /Catalog /Pages 2 0 R >>";

    private static readonly string[] Objects =
    [
        Catalogue,
        "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
        "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Annots [(a \\) string (with) brackets) <4869>] >>",
    ];

    /// <summary>A PDF with a plain cross-reference table, in Latin-1 as a PDF's syntax is.</summary>
    public static byte[] Plain(
        string version = "1.7", string trailer = "", string lineEnd = "\n", int? root = 1, int startxrefShift = 0,
        int entryShift = 0, bool selfPrev = false, int padding = 0, string catalogue = Catalogue, string? size = null,
        int catalogueGeneration = 0)
    {
        var text = new StringBuilder($"%PDF-{version}{lineEnd}%\u00e2\u00e3\u00cf\u00d3{lineEnd}");
        var offsets = new List<int>();
        foreach (var (body, number) in Objects.Select((o, i) => (i == 0 ? catalogue : o, i + 1)))
        {
            offsets.Add(text.Length);
            text.Append(CultureInfo.InvariantCulture, $"{number} 0 obj{lineEnd}{body}{lineEnd}endobj{lineEnd}");
        }

        if (padding > 0)
        {
            text.Append('%').Append('x', padding).Append(lineEnd);
        }

        int xref = text.Length;
        text.Append(CultureInfo.InvariantCulture, $"xref{lineEnd}0 {Objects.Length + 1}{lineEnd}0000000000 65535 f{Entry(lineEnd)}");
        foreach (var (offset, i) in offsets.Select((o, i) => (o, i)))
        {
            int generation = i == 0 ? catalogueGeneration : 0;
            text.Append(CultureInfo.InvariantCulture, $"{offset + entryShift:D10} {generation:D5} n{Entry(lineEnd)}");
        }

        string rootEntry = root is { } r ? $"/Root {r} 0 R" : "";
        string prev = selfPrev ? $"/Prev {xref}" : "";
        text.Append(CultureInfo.InvariantCulture,
            $"trailer{lineEnd}<< /Size {size ?? (Objects.Length + 1).ToString(CultureInfo.InvariantCulture)} {rootEntry} {prev} {trailer} >>{lineEnd}startxref{lineEnd}{xref + startxrefShift}{lineEnd}%%EOF{lineEnd}");
        return Encoding.Latin1.GetBytes(text.ToString());
    }

    /// <summary>
    /// A PDF with these pages, each with these lines in Helvetica. A line may hold more than its words, as PDF writes text in
    /// brackets, such as <c>[(cut) -300 (apart)] TJ</c>, when it starts with a bracket.
    /// </summary>
    public static byte[] Pages(params string[][] pages) => PagesOf([.. pages.Select(lines => Encoding.Latin1.GetBytes(
        "BT /F1 11 Tf 14 TL 72 720 Td\n" + string.Concat(lines.Select(l => (l.StartsWith('[') ? l : $"({l}) Tj") + " T*\n")) + "ET"))]);

    /// <summary>A PDF whose pages draw what these contents say, compressed.</summary>
    public static byte[] PagesOf(params byte[][] contents)
    {
        using var pdf = new MemoryStream();
        var offsets = new List<long>();
        void Write(string text) => pdf.Write(Encoding.Latin1.GetBytes(text));
        void Add(string dictionary, byte[]? stream = null)
        {
            offsets.Add(pdf.Length);
            Write($"{offsets.Count} 0 obj\n{dictionary}\n");
            if (stream is not null)
            {
                Write("stream\n");
                pdf.Write(stream);
                Write("\nendstream\n");
            }

            Write("endobj\n");
        }

        Write("%PDF-1.7\n");
        Add(Catalogue);
        Add($"<< /Type /Pages /Count {contents.Length} /Kids [{string.Join(' ', contents.Select((_, i) => $"{4 + (2 * i)} 0 R"))}] >>");
        Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
        foreach (byte[] content in contents)
        {
            Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R >> >> /Contents {offsets.Count + 2} 0 R >>");
            using var packed = new MemoryStream();
            using (var zlib = new ZLibStream(packed, CompressionLevel.SmallestSize, leaveOpen: true))
            {
                zlib.Write(content);
            }

            Add($"<< /Length {packed.Length} /Filter /FlateDecode >>", packed.ToArray());
        }

        long xref = pdf.Length;
        Write($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n" + string.Concat(offsets.Select(o => $"{o:D10} 00000 n \n")));
        Write($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return pdf.ToArray();
    }

    /// <summary>
    /// A PDF updated once: the plain one, then a second table, whose trailer points back to the first. The update gives
    /// the page again, or lists nothing, or frees the catalogue.
    /// </summary>
    public static byte[] Updated(string firstTrailer = "", bool empty = false, bool freeRoot = false)
    {
        string text = Encoding.Latin1.GetString(Plain(trailer: firstTrailer));
        int previous = int.Parse(text[(text.LastIndexOf("startxref", StringComparison.Ordinal) + 10)..].Split('\n')[0], CultureInfo.InvariantCulture);
        var more = new StringBuilder(text);
        int page = more.Length;
        if (!empty && !freeRoot)
        {
            more.Append("3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] >>\nendobj\n");
        }

        int xref = more.Length;
        string entries = empty ? "0 0\n" : freeRoot ? "1 1\n0000000000 00001 f \n" : $"3 1\n{page:D10} 00000 n \n";
        more.Append(CultureInfo.InvariantCulture,
            $"xref\n{entries}trailer\n<< /Size 4 /Root 1 0 R /Prev {previous} >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(more.ToString());
    }

    /// <summary>
    /// A PDF whose cross-reference section is a stream, compressed, through the PNG Up predictor. With
    /// <paramref name="inStream"/>, its three objects are kept in a compressed object stream too.
    /// </summary>
    public static byte[] Compressed(
        string trailer = "", string filter = "/FlateDecode", int lengthShift = 0, bool parmsArray = false, string? index = null,
        bool inStream = false, int root = 1, bool bomb = false, bool indirectLength = false,
        string predictor = "/Predictor 12 /Columns 4", int? size = null)
    {
        var text = new StringBuilder("%PDF-1.5\n%\u00e2\u00e3\u00cf\u00d3\n");
        var rows = new List<(int Kind, int Field, int Index)> { (0, 0, 255) };
        var bytes = new List<byte>();
        int? lengthAt = null;
        if (inStream)
        {
            // Object 4 holds objects 1 to 3: its header gives each number and where it starts after the header.
            var header = new StringBuilder();
            var content = new StringBuilder();
            foreach (var (body, number) in Objects.Select((o, i) => (o, i + 1)))
            {
                header.Append(CultureInfo.InvariantCulture, $"{number} {content.Length} ");
                content.Append(body).Append('\n');
                rows.Add((2, 4, number - 1));
            }

            byte[] packed = Zlib(Encoding.Latin1.GetBytes(header.ToString() + content));
            rows.Add((1, text.Length, 0));
            bytes.AddRange(Encoding.Latin1.GetBytes(text.ToString()));
            // Its length may be given as a reference, to object 6, which follows the section's own.
            string length = indirectLength ? "6 0 R" : packed.Length.ToString(CultureInfo.InvariantCulture);
            bytes.AddRange(Encoding.Latin1.GetBytes(
                $"4 0 obj\n<< /Type /ObjStm /N 3 /First {header.Length} /Filter /FlateDecode /Length {length} >>\nstream\n"));
            bytes.AddRange(packed);
            bytes.AddRange(Encoding.Latin1.GetBytes("\nendstream\nendobj\n"));
            if (indirectLength)
            {
                lengthAt = bytes.Count;
                bytes.AddRange(Encoding.Latin1.GetBytes($"6 0 obj\n{packed.Length}\nendobj\n"));
            }
        }
        else
        {
            foreach (var (body, number) in Objects.Select((o, i) => (o, i + 1)))
            {
                rows.Add((1, text.Length, 0));
                text.Append(CultureInfo.InvariantCulture, $"{number} 0 obj\n{body}\nendobj\n");
            }

            // Object 4 is an empty dictionary, so that the section is object 5 either way.
            rows.Add((1, text.Length, 0));
            text.Append("4 0 obj\n<< >>\nendobj\n");
            bytes.AddRange(Encoding.Latin1.GetBytes(text.ToString()));
        }

        int xref = bytes.Count;
        // The section lists itself, by its own offset, then the object that holds a length, if there is one.
        rows.Add((1, xref, 0));
        if (lengthAt is { } held)
        {
            rows.Add((1, held, 0));
        }

        var predicted = new List<byte>();
        byte[] above = new byte[4];
        foreach (var (kind, field, third) in rows)
        {
            byte[] row = [(byte)kind, (byte)(field >> 8), (byte)field, (byte)third];
            predicted.Add(2);
            predicted.AddRange(row.Select((b, i) => (byte)(b - above[i])));
            above = row;
        }

        // A bomb unpacks to far more than the rows it should hold.
        byte[] data = Zlib(bomb ? new byte[8 * 1024 * 1024] : [.. predicted]);
        string parms = parmsArray ? $"[<< {predictor} >>]" : $"<< {predictor} >>";
        bytes.AddRange(Encoding.Latin1.GetBytes(
            $"5 0 obj\n<< /Type /XRef /Size {size ?? rows.Count} /Index {index ?? $"[0 {rows.Count}]"} /W [1 2 1] /Root {root} 0 R /Filter {filter} " +
            $"/DecodeParms {parms} /Length {data.Length + lengthShift} {trailer} >>\nstream\n"));
        bytes.AddRange(data);
        bytes.AddRange(Encoding.Latin1.GetBytes($"\nendstream\nendobj\nstartxref\n{xref}\n%%EOF\n"));
        return [.. bytes];
    }

    /// <summary>
    /// A hybrid PDF: a plain table that lists the catalogue and the page, and a compressed section beside it, named by
    /// <c>/XRefStm</c>, that alone lists the page tree.
    /// </summary>
    public static byte[] Hybrid(int xrefStmShift = 0, string streamExtra = "")
    {
        var text = new StringBuilder("%PDF-1.5\n%\u00e2\u00e3\u00cf\u00d3\n");
        var offsets = new List<int>();
        foreach (var (body, number) in Objects.Select((o, i) => (o, i + 1)))
        {
            offsets.Add(text.Length);
            text.Append(CultureInfo.InvariantCulture, $"{number} 0 obj\n{body}\nendobj\n");
        }

        int stream = text.Length;
        string row = Encoding.Latin1.GetString([1, (byte)(offsets[1] >> 8), (byte)offsets[1], 0]);
        text.Append(CultureInfo.InvariantCulture, $"4 0 obj\n<< /Type /XRef /Size 5 /Index [2 1] /W [1 2 1] /Length 4 {streamExtra} >>\nstream\n{row}\nendstream\nendobj\n");
        int xref = text.Length;
        text.Append(CultureInfo.InvariantCulture,
            $"xref\n0 2\n0000000000 65535 f \n{offsets[0]:D10} 00000 n \n3 1\n{offsets[2]:D10} 00000 n \n" +
            $"trailer\n<< /Size 5 /Root 1 0 R /XRefStm {stream + xrefStmShift} >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(text.ToString());
    }

    /// <summary>
    /// A PDF of a catalogue, object 1, and these objects, from 2 on, the page tree first: each an object of its own beside a
    /// plain table, or kept in object streams of <paramref name="perStream"/> objects with a compressed section.
    /// </summary>
    /// <param name="share">Whether objects given as the very same string have one place in their object stream.</param>
    public static byte[] Of(IReadOnlyList<string> objects, int perStream = 0, bool share = false)
    {
        string[] all = [Catalogue, .. objects];
        var bytes = new List<byte>(Encoding.Latin1.GetBytes("%PDF-1.5\n"));
        void Write(string text) => bytes.AddRange(Encoding.Latin1.GetBytes(text));
        var rows = new List<(int Kind, int Field, int Index)> { (0, 0, 0) };
        if (perStream == 0)
        {
            foreach (string body in all)
            {
                rows.Add((1, bytes.Count, 0));
                Write($"{rows.Count - 1} 0 obj\n{body}\nendobj\n");
            }

            int table = bytes.Count;
            Write($"xref\n0 {rows.Count}\n0000000000 65535 f \n");
            Write(string.Concat(rows.Skip(1).Select(r => string.Create(CultureInfo.InvariantCulture, $"{r.Field:D10} 00000 n \n"))));
            Write($"trailer\n<< /Size {rows.Count} /Root 1 0 R >>\nstartxref\n{table}\n%%EOF\n");
            return [.. bytes];
        }

        var streams = new List<int>();
        foreach (string[] held in all.Chunk(perStream))
        {
            var header = new StringBuilder();
            var content = new StringBuilder();
            var places = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
            foreach (var (body, i) in held.Select((b, i) => (b, i)))
            {
                if (!share || !places.TryGetValue(body, out int place))
                {
                    place = places[body] = content.Length;
                    content.Append(body).Append('\n');
                }

                header.Append(CultureInfo.InvariantCulture, $"{rows.Count} {place} ");
                rows.Add((2, all.Length + 1 + streams.Count, i));
            }

            byte[] packed = Zlib(Encoding.Latin1.GetBytes(header.ToString() + content));
            streams.Add(bytes.Count);
            Write($"{all.Length + streams.Count} 0 obj\n<< /Type /ObjStm /N {held.Length} /First {header.Length} /Filter /FlateDecode /Length {packed.Length} >>\nstream\n");
            bytes.AddRange(packed);
            Write("\nendstream\nendobj\n");
        }

        rows.AddRange(streams.Select(at => (1, at, 0)));
        int section = bytes.Count;
        rows.Add((1, section, 0));
        byte[] data = Zlib([.. rows.SelectMany(r => new[]
        {
            (byte)r.Kind, (byte)(r.Field >> 16), (byte)(r.Field >> 8), (byte)r.Field, (byte)(r.Index >> 8), (byte)r.Index,
        })]);
        Write($"{rows.Count - 1} 0 obj\n<< /Type /XRef /Size {rows.Count} /W [1 3 2] /Root 1 0 R /Filter /FlateDecode /Length {data.Length} >>\nstream\n");
        bytes.AddRange(data);
        Write($"\nendstream\nendobj\nstartxref\n{section}\n%%EOF\n");
        return [.. bytes];
    }

    /// <summary>A PDF that is only a compressed section, which lists this many objects in a byte each.</summary>
    public static byte[] Listing(int objects)
    {
        const string Head = "%PDF-1.5\n";
        byte[] rows = new byte[objects];
        Array.Fill(rows, (byte)16);
        byte[] data = Zlib(rows);
        return
        [
            .. Encoding.Latin1.GetBytes(string.Create(CultureInfo.InvariantCulture,
                $"{Head}1 0 obj\n<< /Type /XRef /Size {objects} /W [0 1 0] /Root 1 0 R /Filter /FlateDecode /Length {data.Length} >>\nstream\n")),
            .. data,
            .. Encoding.Latin1.GetBytes(string.Create(CultureInfo.InvariantCulture, $"\nendstream\nendobj\nstartxref\n{Head.Length}\n%%EOF\n")),
        ];
    }

    /// <summary>A whole PDF of exactly this many bytes, its room taken by a comment.</summary>
    public static byte[] OfSize(int size)
    {
        int padding = 1;
        for (int tries = 0; tries < 3; tries++)
        {
            byte[] pdf = Plain(padding: padding);
            if (pdf.Length == size)
            {
                return pdf;
            }

            padding += size - pdf.Length;
        }

        throw new InvalidOperationException($"Couldn't make a PDF of {size} bytes.");
    }

    private static byte[] Zlib(byte[] data)
    {
        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(data);
        }

        return packed.ToArray();
    }

    /// <summary>A table entry's end: a space and a line feed, or a carriage return and line feed.</summary>
    private static string Entry(string lineEnd) => lineEnd == "\r\n" ? "\r\n" : " \n";
}
