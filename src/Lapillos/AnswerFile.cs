using System.Buffers;
using System.Text;

namespace Lapillos;

/// <summary>
/// The body of an answer from <c>/mcp</c>, which can hold a file as text without the file ever being in memory whole. A tool
/// answers with a marker as its text, and the file is written in the marker's place as the answer is sent.
/// </summary>
/// <remarks>
/// The MCP library takes a tool's text as a string and holds it several times over while it writes it: some 560 MB for a
/// 16 MB file, on a server that has 512 (issue 104).
/// </remarks>
public sealed class AnswerFile(Stream body) : WrittenStream
{
    private static readonly object Key = new();

    private byte[]? marker;
    private Func<Stream, CancellationToken, Task>? write;

    /// <summary>The end of what was written so far, while it may be the start of the marker.</summary>
    private byte[] held = [];

    /// <summary>Lets this request's tool answer with a file.</summary>
    public static void Use(HttpContext http)
    {
        var answer = new AnswerFile(http.Response.Body);
        http.Items[Key] = answer;
        http.Response.Body = answer;
    }

    /// <summary>
    /// The text for a tool to answer with, which the file takes the place of. The marker is made up for this answer, so
    /// nothing kept in a journey can be taken for it.
    /// </summary>
    /// <param name="write">Writes the file, as UTF-8 text. Called once, as the answer is sent.</param>
    public static string Of(HttpContext http, Func<Stream, CancellationToken, Task> write)
    {
        var answer = (AnswerFile)http.Items[Key]!;
        string marker = $"lapillos-file-{Guid.NewGuid():N}";
        answer.write = write;
        answer.marker = Encoding.ASCII.GetBytes(marker);
        return marker;
    }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (marker is null)
        {
            await body.WriteAsync(buffer, cancellationToken);
            return;
        }

        if (held.Length > 0)
        {
            buffer = (byte[])[.. held, .. buffer.Span];
            held = [];
        }

        int at = buffer.Span.IndexOf(marker);
        if (at < 0)
        {
            int kept = StartOfMarkerAtEndOf(buffer.Span);
            held = buffer[^kept..].ToArray();
            await body.WriteAsync(buffer[..^kept], cancellationToken);
            return;
        }

        await body.WriteAsync(buffer[..at], cancellationToken);
        var text = new JsonText(body);
        await write!(text, cancellationToken);
        await text.FlushAsync(cancellationToken);
        buffer = buffer[(at + marker.Length)..];
        marker = null;
        await body.WriteAsync(buffer, cancellationToken);
    }

    /// <summary>How many of the last bytes are how the marker starts.</summary>
    private int StartOfMarkerAtEndOf(ReadOnlySpan<byte> written)
    {
        int length = Math.Min(marker!.Length - 1, written.Length);
        while (!written[^length..].SequenceEqual(marker.AsSpan(0, length)))
        {
            length--;
        }

        return length;
    }

    public override Task FlushAsync(CancellationToken cancellationToken) => body.FlushAsync(cancellationToken);

    /// <summary>Writes UTF-8 text on as what stands between the quotes of a JSON string.</summary>
    private sealed class JsonText(Stream to) : WrittenStream
    {
        private static readonly SearchValues<byte> Escaped =
            SearchValues.Create([.. Enumerable.Range(0, 0x20).Select(b => (byte)b), (byte)'"', (byte)'\\']);

        /// <summary>How each of those is written, by its value.</summary>
        private static readonly byte[][] Escapes =
            [.. Enumerable.Range(0, '\\' + 1).Select(b => Encoding.ASCII.GetBytes(b < 0x20 ? $"\\u{b:x4}" : $"\\{(char)b}"))];

        private readonly byte[] waiting = new byte[32 * 1024];
        private int used;

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            while (!buffer.IsEmpty)
            {
                int plain = buffer.Span.IndexOfAny(Escaped);
                await AddAsync(plain < 0 ? buffer : buffer[..plain], cancellationToken);
                if (plain < 0)
                {
                    return;
                }

                await AddAsync(Escapes[buffer.Span[plain]], cancellationToken);
                buffer = buffer[(plain + 1)..];
            }
        }

        private async ValueTask AddAsync(ReadOnlyMemory<byte> bytes, CancellationToken ct)
        {
            if (bytes.Length > waiting.Length - used)
            {
                await FlushAsync(ct);
                if (bytes.Length > waiting.Length)
                {
                    await to.WriteAsync(bytes, ct);
                    return;
                }
            }

            bytes.CopyTo(waiting.AsMemory(used));
            used += bytes.Length;
        }

        /// <summary>Hands on what waits. The answer itself is flushed by whoever writes it.</summary>
        public override async Task FlushAsync(CancellationToken cancellationToken)
        {
            await to.WriteAsync(waiting.AsMemory(0, used), cancellationToken);
            used = 0;
        }
    }
}
