using System.Globalization;
using System.IO.Compression;

namespace Lapillos;

/// <summary>Why bytes that start as a PDF aren't one Lapillos keeps.</summary>
public enum PdfProblem
{
    /// <summary>Its header, cross-reference table or trailer can't be followed to its catalogue.</summary>
    Malformed,
    /// <summary>It is encrypted, so nobody could open it without its password.</summary>
    Encrypted,
}

/// <summary>Bytes found to be a PDF, or why they aren't one Lapillos keeps.</summary>
/// <param name="Problem">Nothing when the PDF can be kept.</param>
public sealed record CheckedPdf(PdfProblem? Problem);

/// <summary>
/// Whether bytes are a whole, unencrypted PDF (issue 92), taken for what its bytes are, not what it is called. Its
/// structure is followed, as a reader would, from its header and the end of the file through its cross-reference
/// sections, plain or compressed, to its trailer and the catalogue that trailer names. Nothing on its pages is read or
/// drawn: the server neither renders PDFs nor takes text from them.
/// </summary>
public static class PdfCheck
{
    public const string MediaType = "application/pdf";

    /// <summary>The most cross-reference sections followed through <c>/Prev</c>.</summary>
    private const int MaxSections = 64;

    /// <summary>How deep arrays and dictionaries may nest in what is read.</summary>
    private const int MaxDepth = 32;

    /// <summary>The most a compressed cross-reference section may unpack to.</summary>
    private const int MaxXrefStream = 16 * 1024 * 1024;

    /// <summary>Whether the bytes begin as a PDF does, so that they are checked as one rather than as an image.</summary>
    public static bool Claims(ReadOnlySpan<byte> bytes) => bytes.StartsWith("%PDF-"u8);

    /// <summary>What the bytes are found to be, or nothing when they don't begin as a PDF does.</summary>
    public static CheckedPdf? Read(ReadOnlySpan<byte> bytes)
    {
        if (!Claims(bytes))
        {
            return null;
        }

        try
        {
            return new(Problem(bytes.ToArray()));
        }
        catch (Exception e) when (e is FormatException or InvalidDataException or OverflowException or ArgumentException
            or IndexOutOfRangeException or InvalidCastException)
        {
            return new(PdfProblem.Malformed);
        }
    }

    private static PdfProblem? Problem(byte[] bytes)
    {
        if (bytes.Length is < 16 or > AssetLimits.MaxBytes
            || !(Digit(bytes[5]) && bytes[6] == '.' && Digit(bytes[7]) && (bytes[5] == '1' || (bytes[5] == '2' && bytes[7] == '0'))))
        {
            return PdfProblem.Malformed;
        }

        // The end of the file: %%EOF, after startxref and where the last cross-reference section starts.
        int end = bytes.Length;
        while (end > 0 && Space(bytes[end - 1]))
        {
            end--;
        }

        var tail = bytes.AsSpan(0, end);
        if (!tail.EndsWith("%%EOF"u8))
        {
            return PdfProblem.Malformed;
        }

        int startxref = tail[Math.Max(0, end - 1024)..].LastIndexOf("startxref"u8);
        if (startxref < 0)
        {
            return PdfProblem.Malformed;
        }

        startxref += Math.Max(0, end - 1024);
        var reader = new Reader(bytes, startxref + "startxref".Length);
        long first = reader.Integer();
        reader.SkipSpace();
        if (reader.At != end - 5 || first < 8 || first >= startxref)
        {
            return PdfProblem.Malformed;
        }

        // Each section, newest first: the objects it says where to find, and its trailer.
        var objects = new Dictionary<long, long>();
        Dictionary<string, object>? newest = null;
        var seen = new HashSet<long>();
        long? next = first;
        bool hybrid = false;
        while (next is { } at)
        {
            if (!seen.Add(at) || seen.Count > MaxSections || at < 8 || at >= startxref)
            {
                return PdfProblem.Malformed;
            }

            var trailer = Section(bytes, (int)at, objects);
            if (trailer.ContainsKey("Encrypt"))
            {
                return PdfProblem.Encrypted;
            }

            newest ??= trailer;
            hybrid |= trailer.ContainsKey("XRefStm");
            next = trailer.TryGetValue("Prev", out object? prev) ? prev is long p ? p : throw new FormatException() : null;
        }

        if (newest is null || !newest.TryGetValue("Root", out object? root) || root is not Ref catalogue
            || newest.GetValueOrDefault("Size") is not long size || size < 1)
        {
            return PdfProblem.Malformed;
        }

        if (!objects.TryGetValue(catalogue.Number, out long offset))
        {
            // A hybrid file lists some objects only in a compressed section beside its table.
            return hybrid ? null : PdfProblem.Malformed;
        }

        if (offset < 0)
        {
            // Kept inside a compressed object stream, which isn't unpacked here.
            return null;
        }

        var found = new Reader(bytes, (int)offset);
        if (found.Integer() != catalogue.Number || found.Integer() != catalogue.Generation || !found.Keyword("obj"u8)
            || found.Value(0) is not Dictionary<string, object> dictionary
            || dictionary.GetValueOrDefault("Type") is not Name { Text: "Catalog" } || !dictionary.ContainsKey("Pages"))
        {
            return PdfProblem.Malformed;
        }

        return null;
    }

    /// <summary>Reads the cross-reference section at an offset into the objects not yet found, and gives its trailer.</summary>
    private static Dictionary<string, object> Section(byte[] bytes, int at, Dictionary<long, long> objects)
    {
        var reader = new Reader(bytes, at);
        if (reader.Keyword("xref"u8))
        {
            return Table(reader, objects);
        }

        // A compressed section: an object whose dictionary is the trailer, and whose stream lists the objects.
        reader = new Reader(bytes, at);
        reader.Integer();
        reader.Integer();
        if (!reader.Keyword("obj"u8) || reader.Value(0) is not Dictionary<string, object> trailer
            || trailer.GetValueOrDefault("Type") is not Name { Text: "XRef" })
        {
            throw new FormatException();
        }

        Compressed(bytes, reader, trailer, objects);
        return trailer;
    }

    /// <summary>A plain table: subsections of fixed-width entries, then the word trailer and its dictionary.</summary>
    private static Dictionary<string, object> Table(Reader reader, Dictionary<long, long> objects)
    {
        int entries = 0;
        while (true)
        {
            reader.Skip();
            if (reader.Keyword("trailer"u8))
            {
                return entries > 0 && reader.Value(0) is Dictionary<string, object> trailer ? trailer : throw new FormatException();
            }

            long start = reader.Integer(), count = reader.Integer();
            if (start < 0 || count < 0 || count > AssetLimits.MaxBytes / 18)
            {
                throw new FormatException();
            }

            reader.Line();
            for (long number = start; number < start + count; number++)
            {
                // Ten digits of offset, five of generation, then n or f: 18 bytes and an end of line of one or two.
                long offset = reader.Digits(10);
                reader.Expect((byte)' ');
                reader.Digits(5);
                reader.Expect((byte)' ');
                byte kind = reader.Take();
                if (kind is not ((byte)'n' or (byte)'f'))
                {
                    throw new FormatException();
                }

                reader.EndOfEntry();
                entries++;
                if (kind == 'n' && number > 0)
                {
                    if (offset < 8 || offset >= reader.Length)
                    {
                        throw new FormatException();
                    }

                    objects.TryAdd(number, offset);
                }
            }
        }
    }

    /// <summary>
    /// A compressed section's stream: rows of fields as wide as <c>/W</c> says, for the objects <c>/Index</c> names,
    /// unpacked from Flate, through a PNG predictor if <c>/DecodeParms</c> gives one.
    /// </summary>
    private static void Compressed(byte[] bytes, Reader reader, Dictionary<string, object> trailer, Dictionary<long, long> objects)
    {
        if (trailer.GetValueOrDefault("W") is not List<object> { Count: 3 } w || w.Any(f => f is not long)
            || trailer.GetValueOrDefault("Size") is not long size || size is < 1 or > AssetLimits.MaxBytes
            || trailer.GetValueOrDefault("Length") is not long length)
        {
            throw new FormatException();
        }

        int[] widths = [.. w.Select(f => (int)(long)f)];
        if (widths.Any(f => f is < 0 or > 8) || widths[1] == 0)
        {
            throw new FormatException();
        }

        var index = trailer.GetValueOrDefault("Index") is List<object> pairs ? pairs.Select(p => (long)p).ToList() : [0, size];
        if (index.Count % 2 != 0 || index.Any(n => n < 0) || index.Chunk(2).Sum(p => p[1]) * widths.Sum() > MaxXrefStream)
        {
            throw new FormatException();
        }

        byte[] data = reader.Stream(length);
        object? filter = trailer.GetValueOrDefault("Filter");
        bool flate = filter is Name { Text: "FlateDecode" } || (filter is List<object> { Count: 1 } one && one[0] is Name { Text: "FlateDecode" });
        if (filter is not null && !flate)
        {
            throw new FormatException();
        }

        if (flate)
        {
            data = Inflate(data);
        }

        int row = widths.Sum();
        if (trailer.GetValueOrDefault("DecodeParms") is Dictionary<string, object> parms
            && parms.GetValueOrDefault("Predictor") is long predictor and > 1)
        {
            long columns = parms.GetValueOrDefault("Columns") as long? ?? 1;
            if (predictor < 10 || columns != row)
            {
                throw new FormatException();
            }

            data = Unpredict(data, row);
        }

        long rows = index.Chunk(2).Sum(p => p[1]);
        if (data.Length < rows * row)
        {
            throw new FormatException();
        }

        int at = 0;
        foreach (long[] pair in index.Chunk(2))
        {
            for (long number = pair[0]; number < pair[0] + pair[1]; number++)
            {
                long kind = widths[0] == 0 ? 1 : Field(data, ref at, widths[0]);
                long second = Field(data, ref at, widths[1]);
                Field(data, ref at, widths[2]);
                if (kind == 1 && number > 0)
                {
                    if (second < 8 || second >= bytes.Length)
                    {
                        throw new FormatException();
                    }

                    objects.TryAdd(number, second);
                }
                else if (kind == 2)
                {
                    objects.TryAdd(number, -1);
                }
                else if (kind is not (0 or 1))
                {
                    throw new FormatException();
                }
            }
        }

        static long Field(byte[] data, ref int at, int width)
        {
            long value = 0;
            for (int i = 0; i < width; i++)
            {
                value = (value << 8) | data[at++];
            }

            return value;
        }
    }

    private static byte[] Inflate(byte[] data)
    {
        using var unpacked = new MemoryStream();
        using (var zlib = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress))
        {
            byte[] buffer = new byte[81920];
            int read;
            while ((read = zlib.Read(buffer)) > 0)
            {
                if (unpacked.Length + read > MaxXrefStream)
                {
                    throw new InvalidDataException();
                }

                unpacked.Write(buffer, 0, read);
            }
        }

        return unpacked.ToArray();
    }

    /// <summary>Undoes the PNG predictors, each row led by a byte that says which.</summary>
    private static byte[] Unpredict(byte[] data, int row)
    {
        int stride = row + 1;
        if (data.Length % stride != 0)
        {
            throw new FormatException();
        }

        byte[] output = new byte[data.Length / stride * row];
        byte[] previous = new byte[row];
        for (int r = 0; r < data.Length / stride; r++)
        {
            byte type = data[r * stride];
            var current = output.AsSpan(r * row, row);
            for (int i = 0; i < row; i++)
            {
                int raw = data[(r * stride) + 1 + i];
                int left = i > 0 ? current[i - 1] : 0, up = previous[i], upLeft = i > 0 ? previous[i - 1] : 0;
                current[i] = (byte)(type switch
                {
                    0 => raw,
                    1 => raw + left,
                    2 => raw + up,
                    3 => raw + ((left + up) / 2),
                    4 => raw + Paeth(left, up, upLeft),
                    _ => throw new FormatException(),
                });
            }

            current.CopyTo(previous);
        }

        return output;

        static int Paeth(int a, int b, int c)
        {
            int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
            return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
        }
    }

    private static bool Digit(byte b) => b is >= (byte)'0' and <= (byte)'9';

    /// <summary>PDF's white space: NUL, tab, line feed, form feed, carriage return and space.</summary>
    private static bool Space(byte b) => b is 0 or 9 or 10 or 12 or 13 or 32;

    /// <summary>A name, such as <c>/Type</c>, without its slash and with its #xx escapes undone.</summary>
    private sealed record Name(string Text);

    /// <summary>An indirect reference, such as <c>3 0 R</c>.</summary>
    private sealed record Ref(long Number, long Generation);

    /// <summary>Reads PDF's objects from a place in its bytes: as much of its syntax as its structure needs.</summary>
    private sealed class Reader(byte[] bytes, int at)
    {
        public int At { get; private set; } = at;

        public int Length => bytes.Length;

        /// <summary>Skips white space only.</summary>
        public void SkipSpace()
        {
            while (At < bytes.Length && Space(bytes[At]))
            {
                At++;
            }
        }

        /// <summary>Skips white space and comments.</summary>
        public void Skip()
        {
            while (At < bytes.Length)
            {
                if (Space(bytes[At]))
                {
                    At++;
                }
                else if (bytes[At] == '%')
                {
                    while (At < bytes.Length && bytes[At] is not (10 or 13))
                    {
                        At++;
                    }
                }
                else
                {
                    return;
                }
            }
        }

        public byte Take() => bytes[At++];

        public void Expect(byte b)
        {
            if (Take() != b)
            {
                throw new FormatException();
            }
        }

        /// <summary>Exactly so many digits.</summary>
        public long Digits(int count)
        {
            long value = 0;
            for (int i = 0; i < count; i++)
            {
                byte b = Take();
                value = Digit(b) ? (value * 10) + (b - '0') : throw new FormatException();
            }

            return value;
        }

        /// <summary>The end of a table's entry: a space and a carriage return or line feed, or both of those.</summary>
        public void EndOfEntry()
        {
            byte first = Take();
            if (first == ' ')
            {
                if (Take() is not (10 or 13))
                {
                    throw new FormatException();
                }
            }
            else if (first == 13)
            {
                if (At < bytes.Length && bytes[At] == 10)
                {
                    At++;
                }
            }
            else if (first != 10)
            {
                throw new FormatException();
            }
        }

        /// <summary>The rest of a line, with the end of line.</summary>
        public void Line()
        {
            while (At < bytes.Length && bytes[At] is 32 or 9)
            {
                At++;
            }

            if (At < bytes.Length && bytes[At] == 13)
            {
                At++;
            }

            if (At < bytes.Length && bytes[At] == 10)
            {
                At++;
            }
        }

        /// <summary>The keyword next, if it is, standing alone; nothing is read when it isn't.</summary>
        public bool Keyword(ReadOnlySpan<byte> word)
        {
            Skip();
            if (!bytes.AsSpan(At).StartsWith(word)
                || (At + word.Length < bytes.Length && !Space(bytes[At + word.Length]) && !Delimiter(bytes[At + word.Length])))
            {
                return false;
            }

            At += word.Length;
            return true;
        }

        /// <summary>A whole number with no sign.</summary>
        public long Integer()
        {
            Skip();
            int start = At;
            while (At < bytes.Length && Digit(bytes[At]) && At - start < 18)
            {
                At++;
            }

            return At > start
                ? long.Parse(bytes.AsSpan(start, At - start), NumberStyles.None, CultureInfo.InvariantCulture)
                : throw new FormatException();
        }

        /// <summary>A stream's data after its dictionary: the word stream, its end of line, its bytes, then endstream.</summary>
        public byte[] Stream(long length)
        {
            if (!Keyword("stream"u8) || length < 0 || length > bytes.Length)
            {
                throw new FormatException();
            }

            if (At < bytes.Length && bytes[At] == 13)
            {
                At++;
            }

            Expect(10);
            if (At + length > bytes.Length)
            {
                throw new FormatException();
            }

            byte[] data = bytes[At..(At + (int)length)];
            At += (int)length;
            return Keyword("endstream"u8) ? data : throw new FormatException();
        }

        /// <summary>One object: a dictionary, array, name, number, reference, string, boolean or null.</summary>
        public object Value(int depth)
        {
            if (depth > MaxDepth)
            {
                throw new FormatException();
            }

            Skip();
            byte b = bytes[At];
            if (b == '<' && At + 1 < bytes.Length && bytes[At + 1] == '<')
            {
                At += 2;
                var dictionary = new Dictionary<string, object>(StringComparer.Ordinal);
                while (true)
                {
                    Skip();
                    if (bytes[At] == '>' && bytes[At + 1] == '>')
                    {
                        At += 2;
                        return dictionary;
                    }

                    if (Value(depth + 1) is not Name key)
                    {
                        throw new FormatException();
                    }

                    dictionary[key.Text] = Value(depth + 1);
                }
            }

            if (b == '[')
            {
                At++;
                var array = new List<object>();
                while (true)
                {
                    Skip();
                    if (bytes[At] == ']')
                    {
                        At++;
                        return array;
                    }

                    array.Add(Value(depth + 1));
                }
            }

            if (b == '/')
            {
                At++;
                var name = new System.Text.StringBuilder();
                while (At < bytes.Length && !Space(bytes[At]) && !Delimiter(bytes[At]))
                {
                    if (bytes[At] == '#' && At + 2 < bytes.Length)
                    {
                        name.Append((char)Convert.ToByte(System.Text.Encoding.ASCII.GetString(bytes, At + 1, 2), 16));
                        At += 3;
                    }
                    else
                    {
                        name.Append((char)bytes[At++]);
                    }
                }

                return new Name(name.ToString());
            }

            if (b == '(')
            {
                LiteralString();
                return "";
            }

            if (b == '<')
            {
                int close = bytes.AsSpan(At).IndexOf((byte)'>');
                At += close >= 0 ? close + 1 : throw new FormatException();
                return "";
            }

            if (Digit(b) || b is (byte)'+' or (byte)'-' or (byte)'.')
            {
                return Number();
            }

            foreach (var (word, value) in Words)
            {
                if (Keyword(word))
                {
                    return value;
                }
            }

            throw new FormatException();
        }

        private static readonly object Null = new();

        private static readonly (byte[] Word, object Value)[] Words = [("true"u8.ToArray(), true), ("false"u8.ToArray(), false), ("null"u8.ToArray(), Null)];

        private static bool Delimiter(byte b) => b is (byte)'(' or (byte)')' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']'
            or (byte)'{' or (byte)'}' or (byte)'/' or (byte)'%';

        /// <summary>A number, or a reference when two whole numbers are followed by R.</summary>
        private object Number()
        {
            int start = At;
            if (bytes[At] is (byte)'+' or (byte)'-')
            {
                At++;
            }

            while (At < bytes.Length && (Digit(bytes[At]) || bytes[At] == '.'))
            {
                At++;
            }

            var text = bytes.AsSpan(start, At - start);
            if (text.Contains((byte)'.') || text[0] is (byte)'+' or (byte)'-')
            {
                return double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
            }

            long number = long.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);
            int after = At;
            Skip();
            if (At < bytes.Length && Digit(bytes[At]))
            {
                int generationAt = At;
                long generation = Integer();
                if (Keyword("R"u8))
                {
                    return new Ref(number, generation);
                }

                At = generationAt;
            }

            At = after;
            return number;
        }

        /// <summary>A string in brackets, which may hold balanced brackets and escapes.</summary>
        private void LiteralString()
        {
            int depth = 0;
            while (At < bytes.Length)
            {
                byte b = bytes[At++];
                if (b == '\\')
                {
                    At++;
                }
                else if (b == '(')
                {
                    depth++;
                }
                else if (b == ')' && --depth == 0)
                {
                    return;
                }
            }

            throw new FormatException();
        }
    }
}
