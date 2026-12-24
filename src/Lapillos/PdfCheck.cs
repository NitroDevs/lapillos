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

    /// <summary>The most all the streams read to follow one PDF may unpack to, together.</summary>
    private const long MaxDecoded = 16 * 1024 * 1024;

    /// <summary>
    /// The most values, such as numbers, names and arrays, read for one PDF, together: far more than its trailers,
    /// catalogue and page tree hold.
    /// </summary>
    private const int MaxValues = 100_000;

    /// <summary>The most cross-reference entries and object-stream objects read for one PDF, together.</summary>
    private const long MaxEntries = 300_000;

    /// <summary>
    /// The highest number an object may have, as PDF's own limits say. Numbers this small also spread evenly in the
    /// tables they are looked up in, whichever ones a file chooses.
    /// </summary>
    private const long MaxObject = 8_388_607;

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
        // An IOException is zlib's, for a stream it can't unpack: nothing else here reads or writes.
        catch (Exception e) when (e is FormatException or InvalidDataException or OverflowException or ArgumentException
            or IndexOutOfRangeException or InvalidCastException or IOException)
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
        var reader = new Reader(bytes, startxref + "startxref".Length, new Budget());
        long first = reader.Integer();
        reader.SkipSpace();
        if (reader.At != end - 5 || first < 8 || first >= startxref)
        {
            return PdfProblem.Malformed;
        }

        // Each section, newest first: where its objects are, the newest saying of each standing, and its trailer.
        var file = new Structure(bytes, startxref);
        Dictionary<string, object>? newest = null;
        var seen = new HashSet<long>();
        long? next = first;
        while (next is { } at)
        {
            if (!seen.Add(at) || seen.Count > MaxSections)
            {
                return PdfProblem.Malformed;
            }

            var trailer = file.Section(at);
            if (trailer.ContainsKey("Encrypt"))
            {
                return PdfProblem.Encrypted;
            }

            newest ??= trailer;
            next = trailer.TryGetValue("Prev", out object? prev) ? prev is long p ? p : throw new FormatException() : null;
        }

        if (newest is null || newest.GetValueOrDefault("Root") is not Ref root
            || newest.GetValueOrDefault("Size") is not long size || size < 1
            || file.Resolve(root) is not { } catalogue || catalogue.GetValueOrDefault("Type") is not Name { Text: "Catalog" }
            || catalogue.GetValueOrDefault("Pages") is not Ref pages
            || file.Resolve(pages) is not { } tree || tree.GetValueOrDefault("Type") is not Name { Text: "Pages" })
        {
            return PdfProblem.Malformed;
        }

        return null;
    }

    /// <summary>What a cross-reference section says of an object: free, at an offset, or kept in an object stream.</summary>
    /// <remarks>Kept small, as a small file can list very many: offsets and objects are held to what fits.</remarks>
    private readonly record struct Entry(int Offset, int Stream = 0, int Index = 0, int Generation = 0)
    {
        public static Entry None { get; } = new(0);

        /// <summary>Neither at an offset nor in a stream.</summary>
        public bool Free => Offset == 0 && Stream == 0;
    }

    /// <summary>
    /// A PDF being followed: the objects its sections place, newest first, and the budgets that keep a small file from
    /// asking for much work or memory, shared by every section and stream read.
    /// </summary>
    private sealed class Structure(byte[] bytes, int startxref)
    {
        private readonly Dictionary<int, Entry> objects = [];
        private readonly Budget values = new();
        private long entries;
        private long decoded;

        /// <summary>
        /// Reads the cross-reference section at an offset, with the compressed one a hybrid file adds beside its table,
        /// whose entries come first. A newer section's entries, free ones too, stand over an older one's.
        /// </summary>
        public Dictionary<string, object> Section(long at)
        {
            // A plain table's entries wait until the section beside it has been read. A compressed one's go straight in.
            var table = new Dictionary<int, Entry>();
            var trailer = ReadSection(at, table);
            if (trailer.ContainsKey("XRefStm"))
            {
                var beside = ReadSection(trailer["XRefStm"] is long offset ? offset : throw new FormatException(), null);
                // Encryption said in either trailer counts.
                if (beside.TryGetValue("Encrypt", out object? encrypt))
                {
                    trailer.TryAdd("Encrypt", encrypt);
                }
            }

            foreach (var (number, entry) in table)
            {
                objects.TryAdd(number, entry);
            }

            return trailer;
        }

        /// <param name="table">Where a plain table's entries go, or nothing when only a compressed section will do.</param>
        private Dictionary<string, object> ReadSection(long at, Dictionary<int, Entry>? table)
        {
            if (at < 8 || at >= startxref)
            {
                throw new FormatException();
            }

            var reader = new Reader(bytes, (int)at, values);
            if (table is not null && reader.Keyword("xref"u8))
            {
                return Table(reader, table);
            }

            // A compressed section: an object whose dictionary is the trailer, and whose stream lists the objects.
            reader = new Reader(bytes, (int)at, values);
            reader.Integer();
            reader.Integer();
            if (!reader.Keyword("obj"u8) || reader.Value(0) is not Dictionary<string, object> trailer
                || trailer.GetValueOrDefault("Type") is not Name { Text: "XRef" })
            {
                throw new FormatException();
            }

            Compressed(reader, trailer);
            return reader.Keyword("endobj"u8) ? trailer : throw new FormatException();
        }

        /// <summary>A plain table: subsections of fixed-width entries, then the word trailer and its dictionary.</summary>
        private Dictionary<string, object> Table(Reader reader, Dictionary<int, Entry> found)
        {
            while (true)
            {
                reader.Skip();
                if (reader.Keyword("trailer"u8))
                {
                    // An update may list no object at all, and lean wholly on the sections before it.
                    return reader.Value(0) as Dictionary<string, object> ?? throw new FormatException();
                }

                long start = reader.Integer(), count = reader.Integer();
                Count(count);
                Numbered(start, count);
                reader.Line();
                for (int number = (int)start; number < start + count; number++)
                {
                    // Ten digits of offset, five of generation, then n or f: 18 bytes and an end of line of one or two.
                    long offset = reader.Digits(10);
                    reader.Expect((byte)' ');
                    long generation = reader.Digits(5);
                    reader.Expect((byte)' ');
                    byte kind = reader.Take();
                    if (kind is not ((byte)'n' or (byte)'f'))
                    {
                        throw new FormatException();
                    }

                    reader.EndOfEntry();
                    found.TryAdd(number, kind == 'f' ? Entry.None : new(InFile(offset), Generation: (int)generation));
                }
            }
        }

        /// <summary>
        /// A compressed section's stream: rows of fields as wide as <c>/W</c> says, for the objects <c>/Index</c> names,
        /// all below <c>/Size</c>.
        /// </summary>
        private void Compressed(Reader reader, Dictionary<string, object> trailer)
        {
            if (trailer.GetValueOrDefault("W") is not List<object> { Count: 3 } w || w.Any(f => f is not long)
                || trailer.GetValueOrDefault("Size") is not long size || size < 1
                || trailer.GetValueOrDefault("Length") is not long length)
            {
                throw new FormatException();
            }

            int[] widths = [.. w.Select(f => (long)f is >= 0 and <= 8 ? (int)(long)f : throw new FormatException())];
            if (widths[1] == 0)
            {
                throw new FormatException();
            }

            var index = trailer.GetValueOrDefault("Index") is List<object> pairs
                ? pairs.Select(p => p is long n and >= 0 ? n : throw new FormatException()).ToList()
                : [0, size];
            if (index.Count % 2 != 0 || index.Chunk(2).Any(p => p[0] + p[1] > size))
            {
                throw new FormatException();
            }

            foreach (long[] pair in index.Chunk(2))
            {
                Numbered(pair[0], pair[1]);
            }

            long rows = index.Chunk(2).Sum(p => p[1]);
            Count(rows);
            int row = widths.Sum();
            byte[] data = Decode(trailer, reader.Stream(length), (rows * row) + rows);
            if (data.Length < rows * row)
            {
                throw new FormatException();
            }

            objects.EnsureCapacity(objects.Count + (int)rows);
            int at = 0;
            foreach (long[] pair in index.Chunk(2))
            {
                for (int number = (int)pair[0]; number < pair[0] + pair[1]; number++)
                {
                    long kind = widths[0] == 0 ? 1 : Field(data, ref at, widths[0]);
                    long second = Field(data, ref at, widths[1]);
                    long third = Field(data, ref at, widths[2]);
                    objects.TryAdd(number, kind switch
                    {
                        0 => Entry.None,
                        1 => new(InFile(second), Generation: Small(third)),
                        2 => new(0, Small(second), Small(third)),
                        _ => throw new FormatException(),
                    });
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

        /// <summary>The dictionary an indirect reference points to, wherever its section placed it, or nothing.</summary>
        public Dictionary<string, object>? Resolve(Ref reference)
        {
            if (!Find(reference.Number, out var entry) || entry.Free)
            {
                return null;
            }

            if (entry.Offset > 0)
            {
                if (entry.Generation != reference.Generation)
                {
                    return null;
                }

                var reader = new Reader(bytes, entry.Offset, values);
                // The whole object, to its end: a dictionary standing alone, as a catalogue and a page tree do.
                return reader.Integer() == reference.Number && reader.Integer() == reference.Generation && reader.Keyword("obj"u8)
                    && reader.Value(0) is Dictionary<string, object> found && reader.Keyword("endobj"u8)
                    ? found
                    : null;
            }

            // Kept in an object stream, itself an object in the file: its header pairs each object's number with
            // where it starts after /First.
            if (reference.Generation != 0 || !Find(entry.Stream, out var holder) || holder.Offset == 0)
            {
                return null;
            }

            var stream = new Reader(bytes, holder.Offset, values);
            if (stream.Integer() != entry.Stream || stream.Integer() < 0 || !stream.Keyword("obj"u8)
                || stream.Value(0) is not Dictionary<string, object> dictionary
                || dictionary.GetValueOrDefault("Type") is not Name { Text: "ObjStm" }
                || dictionary.GetValueOrDefault("N") is not long count || count < 1 || entry.Index >= count
                || dictionary.GetValueOrDefault("First") is not long first || first < 0
                || LengthOf(dictionary.GetValueOrDefault("Length")) is not { } length)
            {
                return null;
            }

            Count(count);
            byte[] raw = stream.Stream(length);
            if (!stream.Keyword("endobj"u8))
            {
                return null;
            }

            byte[] data = Decode(dictionary, raw, MaxDecoded);
            var header = new Reader(data, 0, values);
            long number = -1, offset = -1;
            for (long i = 0; i <= entry.Index; i++)
            {
                number = header.Integer();
                offset = header.Integer();
            }

            return number == reference.Number && first + offset < data.Length
                ? new Reader(data, (int)(first + offset), values).Value(0) as Dictionary<string, object>
                : null;
        }

        /// <summary>
        /// An object stream's length: a whole number, or a reference to one kept as an object of its own in the file,
        /// which is followed one step and no further.
        /// </summary>
        private long? LengthOf(object? value)
        {
            if (value is long direct)
            {
                return direct;
            }

            if (value is not Ref reference || !Find(reference.Number, out var entry) || entry.Offset == 0
                || entry.Generation != reference.Generation)
            {
                return null;
            }

            var reader = new Reader(bytes, entry.Offset, values);
            return reader.Integer() == reference.Number && reader.Integer() == reference.Generation && reader.Keyword("obj"u8)
                && reader.Value(0) is long length && reader.Keyword("endobj"u8)
                ? length
                : null;
        }

        /// <summary>
        /// A stream's data as its dictionary says to unpack it: as it is, or from Flate, then through a PNG predictor if
        /// <c>/DecodeParms</c> gives one. No more than <paramref name="most"/> bytes, and what is left of the file's budget.
        /// </summary>
        private byte[] Decode(Dictionary<string, object> dictionary, byte[] data, long most)
        {
            object? filter = Only(dictionary.GetValueOrDefault("Filter"));
            if (filter is not null and not Name { Text: "FlateDecode" })
            {
                throw new FormatException();
            }

            long allowed = Math.Min(most, MaxDecoded - decoded);
            if (filter is not null)
            {
                data = Inflate(data, allowed);
            }
            else if (data.Length > allowed)
            {
                throw new InvalidDataException();
            }

            decoded += data.Length;
            if (Only(dictionary.GetValueOrDefault("DecodeParms")) is Dictionary<string, object> parms
                && parms.GetValueOrDefault("Predictor") is long predictor and > 1)
            {
                // A row is Columns samples of Colors components, each BitsPerComponent bits; a pixel's bytes are what
                // the Sub, Average and Paeth predictors step back by.
                long columns = parms.GetValueOrDefault("Columns") as long? ?? 1;
                long colors = parms.GetValueOrDefault("Colors") as long? ?? 1;
                long bits = parms.GetValueOrDefault("BitsPerComponent") as long? ?? 8;
                if (predictor < 10 || columns is < 1 or > 4096 || colors is < 1 or > 32 || bits is not (1 or 2 or 4 or 8 or 16))
                {
                    throw new FormatException();
                }

                data = Unpredict(data, (int)(((colors * bits * columns) + 7) / 8), (int)Math.Max(1, ((colors * bits) + 7) / 8));
            }

            return data;

            // A filter or its parameters, alone or as an array of one.
            static object? Only(object? value) => value is List<object> list
                ? list.Count == 1 ? list[0] : list.Count == 0 ? null : throw new FormatException()
                : value;
        }

        /// <summary>Counts entries read against what the whole file may ask for.</summary>
        private void Count(long more)
        {
            if (more < 0 || (entries += more) > MaxEntries)
            {
                throw new InvalidDataException();
            }
        }

        /// <summary>Checks that a run of objects has only numbers an object may have.</summary>
        private static void Numbered(long start, long count)
        {
            // Compared without adding, as a file can give a count that a sum would wrap round.
            if (start is < 0 or > MaxObject || count < 0 || count > MaxObject - start + 1)
            {
                throw new FormatException();
            }
        }

        private bool Find(long number, out Entry entry)
        {
            entry = Entry.None;
            return number is >= 0 and <= MaxObject && objects.TryGetValue((int)number, out entry);
        }

        /// <summary>A generation, a stream's number or a place in it: no larger than an object's number may be.</summary>
        private static int Small(long value) => value is >= 0 and <= MaxObject ? (int)value : throw new FormatException();

        private int InFile(long offset) => offset is >= 8 && offset < startxref ? (int)offset : throw new FormatException();

        private static byte[] Inflate(byte[] data, long most)
        {
            using var unpacked = new MemoryStream();
            using (var zlib = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress))
            {
                byte[] buffer = new byte[81920];
                int read;
                while ((read = zlib.Read(buffer)) > 0)
                {
                    if (unpacked.Length + read > most)
                    {
                        throw new InvalidDataException();
                    }

                    unpacked.Write(buffer, 0, read);
                }
            }

            return unpacked.ToArray();
        }

        /// <summary>Undoes the PNG predictors, each row led by a byte that says which.</summary>
        private static byte[] Unpredict(byte[] data, int row, int pixel)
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
                    int left = i >= pixel ? current[i - pixel] : 0, up = previous[i], upLeft = i >= pixel ? previous[i - pixel] : 0;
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
    }

    private static bool Digit(byte b) => b is >= (byte)'0' and <= (byte)'9';

    /// <summary>PDF's white space: NUL, tab, line feed, form feed, carriage return and space.</summary>
    private static bool Space(byte b) => b is 0 or 9 or 10 or 12 or 13 or 32;

    /// <summary>A name, such as <c>/Type</c>, without its slash and with its #xx escapes undone.</summary>
    private sealed record Name(string Text);

    /// <summary>An indirect reference, such as <c>3 0 R</c>.</summary>
    private sealed record Ref(long Number, long Generation);

    /// <summary>Reads PDF's objects from a place in its bytes: as much of its syntax as its structure needs.</summary>
    /// <summary>How many more values every <see cref="Reader"/> of one PDF may read, together.</summary>
    private sealed class Budget
    {
        public int Left { get; set; } = MaxValues;
    }

    private sealed class Reader(byte[] bytes, int at, Budget values)
    {
        public int At { get; private set; } = at;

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

            // Counted before anything is made, so that a long array or dictionary costs no more than the budget allows.
            if (--values.Left < 0)
            {
                throw new InvalidDataException();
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

                    // An entry whose value is null is as if it weren't there.
                    object value = Value(depth + 1);
                    if (!ReferenceEquals(value, Null))
                    {
                        dictionary[key.Text] = value;
                    }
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
            if (text.Contains((byte)'.'))
            {
                return double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
            }

            // A whole number may carry a sign, such as /Size +4; only one without may begin a reference.
            long number = long.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            if (text[0] is (byte)'+' or (byte)'-')
            {
                return number;
            }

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
