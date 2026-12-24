namespace Lapillos;

/// <summary>
/// Lets only a few of an agent's calls that send or answer a whole file be in memory at once, across all tokens: such a
/// call holds its file several times over, as bytes, base64 and JSON, on a server that may have 512 MB. Others wait
/// their turn for a while, and are then refused.
/// </summary>
public sealed class LargeCalls
{
    /// <summary>How many are in memory at once.</summary>
    public const int AtOnce = 2;

    /// <summary>A request to <c>/mcp</c> with a longer body is a large one.</summary>
    public const long LargeRequest = 256 * 1024;

    /// <summary>The tools whose answer may be a whole file, whatever the length of the request.</summary>
    public static readonly IReadOnlySet<string> Tools = new HashSet<string>(["get_asset", "export_journey"], StringComparer.Ordinal);

    /// <summary>How long a call waits for its turn.</summary>
    public TimeSpan Patience { get; set; } = TimeSpan.FromSeconds(30);

    private static readonly object Key = new();

    private readonly SemaphoreSlim turns = new(AtOnce, AtOnce);

    /// <summary>
    /// Whether the request's body is a long one. A client may send it in chunks without saying, as the MCP SDK's does: then
    /// what has come is looked at, up to the length that would make it one, and left to be read.
    /// </summary>
    public static async Task<bool> IsLargeAsync(HttpRequest request, CancellationToken ct)
    {
        if (request.ContentLength is { } length)
        {
            return length > LargeRequest;
        }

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

        if (!await turns.WaitAsync(Patience, ct))
        {
            return false;
        }

        http.Items[Key] = true;
        http.Response.RegisterForDispose(new Turn(turns));
        return true;
    }

    private sealed class Turn(SemaphoreSlim turns) : IDisposable
    {
        public void Dispose() => turns.Release();
    }
}
