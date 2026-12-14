using System.Net;
using System.Text.Json;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Lapillos;

/// <summary>What a tool on an MCP server answered: its text blocks, and its structured content when it gave some.</summary>
/// <param name="IsError">The tool says it failed, such as for a question it couldn't answer.</param>
public record McpToolResult(bool IsError, IReadOnlyList<string> Texts, JsonElement? Structured = null);

/// <summary>Calls tools on one MCP server. A seam, so that tests and the scripted Sources need no server.</summary>
public interface IMcpTools
{
    /// <summary>Calls one tool. Throws when the server can't be reached or breaks the protocol.</summary>
    public Task<McpToolResult> CallAsync(string tool, IReadOnlyDictionary<string, object?> arguments, CancellationToken ct);
}

/// <summary>
/// A client for one remote MCP server over Streamable HTTP, through the official C# SDK. It goes to that one address and
/// no other: redirects are not followed, and a server's answer larger than <see cref="MaxResponseBytes"/> is cut off
/// with an error. Only the tools named in <paramref name="allowed"/> are called. Each call is a session of its own, so a
/// server that forgets its sessions costs nothing but a handshake. Anything a server offers besides tool results, such
/// as UI, prompts or requests to the client, is ignored: the client advertises no capabilities.
/// </summary>
/// <param name="token">Sent as a bearer token with every request, for a server that asks for a key. Empty for none.</param>
public sealed class McpTools(
    Uri endpoint, IReadOnlySet<string> allowed, ILoggerFactory logs, HttpMessageHandler? handler = null, string? token = null)
    : IMcpTools
{
    /// <summary>The most a server's answer to one request may be.</summary>
    public const int MaxResponseBytes = 2 * 1024 * 1024;

    /// <summary>
    /// Asks for this version of the protocol, which begins with the initialize handshake, instead of the SDK's newest,
    /// which first probes for a method most servers don't know yet. The server may answer with an older one.
    /// </summary>
    public const string ProtocolVersion = "2025-11-25";

    private readonly HttpClient http = new(new LimitedResponses(handler ?? new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    }))
    {
        Timeout = TimeSpan.FromSeconds(20),
    };

    public async Task<McpToolResult> CallAsync(string tool, IReadOnlyDictionary<string, object?> arguments, CancellationToken ct)
    {
        if (!allowed.Contains(tool))
        {
            throw new InvalidOperationException($"The tool {tool} is not one this server is asked for.");
        }

        var transport = new HttpClientTransport(new()
        {
            Endpoint = endpoint,
            TransportMode = HttpTransportMode.StreamableHttp,
            EnableStandaloneGetStream = false,
            MaxReconnectionAttempts = 0,
            Name = endpoint.Host,
            AdditionalHeaders = token is null ? null : new Dictionary<string, string> { ["Authorization"] = $"Bearer {token}" },
        }, http, logs, ownsHttpClient: false);
        await using var client = await McpClient.CreateAsync(transport, new()
        {
            ClientInfo = new() { Name = "lapillos", Version = "1" },
            ProtocolVersion = ProtocolVersion,
            InitializationTimeout = TimeSpan.FromSeconds(10),
        }, logs, ct);
        var result = await client.CallToolAsync(tool, arguments, cancellationToken: ct);
        return new(
            result.IsError == true,
            [.. result.Content.OfType<TextContentBlock>().Select(t => t.Text)],
            result.StructuredContent is { } structured ? JsonSerializer.SerializeToElement(structured) : null);
    }

    /// <summary>Cuts off an answer that runs past <see cref="MaxResponseBytes"/>, however it is sent.</summary>
    private sealed class LimitedResponses(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var response = await base.SendAsync(request, ct);
            if (response.Content.Headers.ContentLength > MaxResponseBytes)
            {
                response.Dispose();
                throw new HttpRequestException("The MCP server's answer is larger than Lapillos takes.");
            }
            var content = response.Content;
            var limited = new StreamContent(new LimitedStream(await content.ReadAsStreamAsync(ct)));
            foreach (var header in content.Headers)
            {
                limited.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            response.Content = limited;
            return response;
        }
    }

    private sealed class LimitedStream(Stream inner) : Stream
    {
        private long read;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => read; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) =>
            Count(await inner.ReadAsync(buffer, ct));

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
            ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();

        private int Count(int n)
        {
            read += n;
            if (read > MaxResponseBytes)
            {
                throw new IOException("The MCP server's answer is larger than Lapillos takes.");
            }

            return n;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
