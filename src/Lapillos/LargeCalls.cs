using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Core.Features;

namespace Lapillos;

/// <summary>
/// Lets only a few of an agent's calls that send a whole file, or a whole journey either way, be in memory at once, across
/// all tokens: such a call holds it several times over, as bytes, base64 and JSON, on a server that may have 512 MB. Others
/// wait their turn for a while, and are then refused. <c>get_asset</c> needs none, as its file is read as it is sent.
/// </summary>
public sealed class LargeCalls
{
    /// <summary>How many are in memory at once.</summary>
    public const int AtOnce = 2;

    /// <summary>A request to <c>/mcp</c> with a longer body is a large one.</summary>
    public const long LargeRequest = 256 * 1024;

    /// <summary>How many wait for their turn at once: any more are refused at once, as each holds what it has sent.</summary>
    public const int MostWaiting = 16;

    /// <summary>The tools that read or answer a whole journey, whatever the length of the request.</summary>
    public static readonly IReadOnlySet<string> Tools =
        new HashSet<string>(["export_journey", "import_journey"], StringComparer.Ordinal);

    /// <summary>
    /// The slowest a request may be sent, or its answer read, while it has its turn: 32 KB a second. Kestrel ends a slower
    /// one, and others get the turn.
    /// </summary>
    private const double SlowestBytesPerSecond = 32 * 1024;

    /// <summary>How long a call waits for its turn.</summary>
    public TimeSpan Patience { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>How long a call with its turn may be slower than that before it is ended.</summary>
    public TimeSpan Grace { get; set; } = TimeSpan.FromSeconds(10);

    private static readonly object Key = new();

    private readonly SemaphoreSlim turns = new(AtOnce, AtOnce);
    private int waiting;

    /// <summary>
    /// Whether the request's body is a long one. A client may send it in chunks without saying, as the MCP SDK's does: then
    /// what has come is looked at, up to the length that would make it one, and left to be read.
    /// </summary>
    public async Task<bool> IsLargeAsync(HttpRequest request, CancellationToken ct)
    {
        if (request.ContentLength is { } length)
        {
            return length > LargeRequest;
        }

        // Kestrel goes by the rate it finds at the first read, which is this one.
        HoldToRate(request.HttpContext);
        var come = await request.BodyReader.ReadAtLeastAsync((int)LargeRequest + 1, ct);
        bool large = come.Buffer.Length > LargeRequest;
        request.BodyReader.AdvanceTo(come.Buffer.Start);
        return large;
    }

    /// <summary>
    /// Waits for the request's turn, which it keeps until its answer has been sent. A request takes one turn, however often
    /// it asks.
    /// </summary>
    /// <returns>False when none came.</returns>
    public async Task<bool> EnterAsync(HttpContext http, CancellationToken ct)
    {
        if (http.Items.ContainsKey(Key))
        {
            return true;
        }

        try
        {
            if (Interlocked.Increment(ref waiting) > MostWaiting || !await turns.WaitAsync(Patience, ct))
            {
                return false;
            }
        }
        finally
        {
            Interlocked.Decrement(ref waiting);
        }

        http.Items[Key] = true;
        http.Response.RegisterForDispose(new Turn(turns));
        HoldToRate(http);
        return true;
    }

    private void HoldToRate(HttpContext http)
    {
        // HTTP/2 has no rate of its own for a request. The proxies in front of the server speak HTTP/1.1 to it.
        if (HttpProtocol.IsHttp11(http.Request.Protocol))
        {
            var slowest = new MinDataRate(SlowestBytesPerSecond, Grace);
            http.Features.Get<IHttpMinRequestBodyDataRateFeature>()?.MinDataRate = slowest;
            http.Features.Get<IHttpMinResponseDataRateFeature>()?.MinDataRate = slowest;
        }
    }

    private sealed class Turn(SemaphoreSlim turns) : IDisposable
    {
        public void Dispose() => turns.Release();
    }
}
