using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Lapillos.Tests;

/// <summary>
/// The check that supplied bytes are a whole, unencrypted PDF (issue 92): followed from its end through its
/// cross-reference sections, plain, compressed or updated, to its catalogue, without reading its pages.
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
        Assert.Null(AssetFile.Read(Pdfs.Plain(trailer: "/Encrypt 9 0 R"), out var problem));
        Assert.Equal(PdfProblem.Encrypted, problem);
    }

    public static TheoryData<string> Damaged =>
    [
        "cut short", "no end", "text after the end", "startxref elsewhere", "an entry past the end", "a root that isn't the catalogue",
        "no root", "a section that is its own Prev", "a version PDF never had", "nested without end", "an unknown filter",
        "a stream cut short",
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
            _ => throw new ArgumentOutOfRangeException(nameof(how)),
        };

        Assert.Equal(PdfProblem.Malformed, PdfCheck.Read(pdf)!.Problem);
    }

    [Fact]
    public void Every_byte_changed_or_cut_leaves_an_answer_and_never_an_exception()
    {
        var random = new Random(92);
        foreach (byte[] good in new[] { Pdfs.Plain(), Pdfs.Compressed(), Pdfs.Updated(), Pdfs.Qpdf })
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

    /// <summary>The same, as qpdf writes it with compressed objects and a compressed cross-reference section.</summary>
    public static readonly byte[] Qpdf = Convert.FromBase64String("JVBERi0xLjUKJb/3ov4KMSAwIG9iago8PCAvVHlwZSAvT2JqU3RtIC9MZW5ndGggNDE4IC9GaWx0ZXIgL0ZsYXRlRGVjb2RlIC9OIDcgL0ZpcnN0IDM5ID4+CnN0cmVhbQp4nNVTwU7jMBC98xVzI9UK7LikSVeoEm2pFlFQVbraQ+HgJrPFqLUj2wH694ydVluxB85Ike15M+/5ZSYRwKELaQ8uIOUFZCD6AijKc8gh63IoIM+7J5eXwCYpVXKYw2AQ46F0ODHaA/uFm1f0qpTArnVpKqXXwP4ofaWd+gfcyy1GFfbQrPyupmBBa9pulAlae+0RnVF7B/14I7vDSsmheYclxRyyfnYu8qwHxUV6XhT9Ap6AzaQlChmOjDk609gSHUTvQVu0mZk15QN6kmKz8YRux3d6h5utXONwv4/2+w3pDgYkZrz0SHS2sFJHyQC3vmdU+J/vlH8v4+F8ZypCfzu8N3qfdgdXLWMkvdyY9YF01fhnYyGR2ujd1jSuQyUWpVdGj8O9yfin4KKXClpF1kv5D85P6TnUfSbf4u7N2MpBQgHZ+UqEOlI1JZLKHGtj/VSuILRmqlZW2h2cwWNiatRtRx87nfjtvWDpIWm0q7FUfxVWBC+U32AAfThExMq6xopGIDfuaMBNHAi7VWRzSb9NaE8W16fjxrrA+ABLSfVhCmVuZHN0cmVhbQplbmRvYmoKOSAwIG9iago8PCAvTGVuZ3RoIDc2IC9GaWx0ZXIgL0ZsYXRlRGVjb2RlID4+CnN0cmVhbQp4nDNUMABCQzCZnKug4BSioO9mqGBopBCSpmBoomeiEOKj4BrCBRQ3hCo1NDBQMDc1UAjJVdDwSM3JyddUCMlSCNECKVPgAgChOREKCmVuZHN0cmVhbQplbmRvYmoKMTAgMCBvYmoKPDwgL0xlbmd0aCA3NCAvRmlsdGVyIC9GbGF0ZURlY29kZSA+PgpzdHJlYW0KeJwzVDAAQkMwmZyroOAUoqDvZqhgaKQQkqZgaKJnohDio+AawgUUN4QqNTQwUDA3NVAIyVXQCCnP11QIyVII0QIpUuACAHuREFAKZW5kc3RyZWFtCmVuZG9iagoxMSAwIG9iago8PCAvVHlwZSAvWFJlZiAvTGVuZ3RoIDM3IC9GaWx0ZXIgL0ZsYXRlRGVjb2RlIC9EZWNvZGVQYXJtcyA8PCAvQ29sdW1ucyA0IC9QcmVkaWN0b3IgMTIgPj4gL1cgWyAxIDIgMSBdIC9JbmZvIDcgMCBSIC9Sb290IDYgMCBSIC9TaXplIDEyIC9JRCBbPDQ4ZDFkYzg3NjQ2YjUwZWUyZWQzYWRhZTk4ZDA5MWE0PjxkYzJhNjRkZjg1NzVlNjcwODgxN2VkN2ViNjVjNTRlYT5dID4+CnN0cmVhbQp4nGNiAAImRgZ+EPGJgQnIY8RN/GcS/QVkTQaqY5zEAABSxgRYCmVuZHN0cmVhbQplbmRvYmoKc3RhcnR4cmVmCjgyNwolJUVPRgo=");

    private static readonly string[] Objects =
    [
        "<< /Type /Catalog /Pages 2 0 R >>",
        "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
        "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Annots [(a \\) string (with) brackets) <4869>] >>",
    ];

    /// <summary>A PDF with a plain cross-reference table, in Latin-1 as a PDF's syntax is.</summary>
    public static byte[] Plain(
        string version = "1.7", string trailer = "", string lineEnd = "\n", int? root = 1, int startxrefShift = 0,
        int entryShift = 0, bool selfPrev = false, int padding = 0)
    {
        var text = new StringBuilder($"%PDF-{version}{lineEnd}%\u00e2\u00e3\u00cf\u00d3{lineEnd}");
        var offsets = new List<int>();
        foreach (var (body, number) in Objects.Select((o, i) => (o, i + 1)))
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
        foreach (int offset in offsets)
        {
            text.Append(CultureInfo.InvariantCulture, $"{offset + entryShift:D10} 00000 n{Entry(lineEnd)}");
        }

        string rootEntry = root is { } r ? $"/Root {r} 0 R" : "";
        string prev = selfPrev ? $"/Prev {xref}" : "";
        text.Append(CultureInfo.InvariantCulture,
            $"trailer{lineEnd}<< /Size {Objects.Length + 1} {rootEntry} {prev} {trailer} >>{lineEnd}startxref{lineEnd}{xref + startxrefShift}{lineEnd}%%EOF{lineEnd}");
        return Encoding.Latin1.GetBytes(text.ToString());
    }

    /// <summary>
    /// A PDF updated once: the plain one, then the page again and a second table, whose trailer points back to the first.
    /// </summary>
    public static byte[] Updated(string firstTrailer = "")
    {
        byte[] first = Plain(trailer: firstTrailer);
        string text = Encoding.Latin1.GetString(first);
        int previous = int.Parse(text[(text.LastIndexOf("startxref", StringComparison.Ordinal) + 10)..].Split('\n')[0], CultureInfo.InvariantCulture);
        var more = new StringBuilder(text);
        int page = more.Length;
        more.Append("3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] >>\nendobj\n");
        int xref = more.Length;
        more.Append(CultureInfo.InvariantCulture,
            $"xref\n3 1\n{page:D10} 00000 n \ntrailer\n<< /Size 4 /Root 1 0 R /Prev {previous} >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(more.ToString());
    }

    /// <summary>A PDF whose cross-reference section is a stream, compressed, through the PNG Up predictor.</summary>
    public static byte[] Compressed(string trailer = "", string filter = "/FlateDecode", int lengthShift = 0)
    {
        var text = new StringBuilder("%PDF-1.5\n%\u00e2\u00e3\u00cf\u00d3\n");
        var offsets = new List<int>();
        foreach (var (body, number) in Objects.Select((o, i) => (o, i + 1)))
        {
            offsets.Add(text.Length);
            text.Append(CultureInfo.InvariantCulture, $"{number} 0 obj\n{body}\nendobj\n");
        }

        int xref = text.Length;
        offsets.Add(xref);
        // Rows of a type byte, two of offset and one of generation, for objects 0 to 4, each led by the Up predictor's 2.
        var rows = new List<byte[]> { new byte[] { 0, 0, 0, 255 } };
        rows.AddRange(offsets.Select(o => new byte[] { 1, (byte)(o >> 8), (byte)o, 0 }));
        var predicted = new List<byte>();
        byte[] above = new byte[4];
        foreach (byte[] row in rows)
        {
            predicted.Add(2);
            predicted.AddRange(row.Select((b, i) => (byte)(b - above[i])));
            above = row;
        }

        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write([.. predicted]);
        }

        byte[] data = packed.ToArray();
        string head = $"4 0 obj\n<< /Type /XRef /Size 5 /Index [0 5] /W [1 2 1] /Root 1 0 R /Filter {filter} " +
            $"/DecodeParms << /Predictor 12 /Columns 4 >> /Length {data.Length + lengthShift} {trailer} >>\nstream\n";
        // Object 4 is this section itself, which the stream lists by its own offset.
        var bytes = new List<byte>(Encoding.Latin1.GetBytes(text.ToString() + head));
        bytes.AddRange(data);
        bytes.AddRange(Encoding.Latin1.GetBytes($"\nendstream\nendobj\nstartxref\n{xref}\n%%EOF\n"));
        return [.. bytes];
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

    /// <summary>A table entry's end: a space and a line feed, or a carriage return and line feed.</summary>
    private static string Entry(string lineEnd) => lineEnd == "\r\n" ? "\r\n" : " \n";
}
