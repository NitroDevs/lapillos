using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Lapillos;

/// <summary>
/// Runs a library that isn't Lapillos's own on material a reader or a model gave, in a process of its own: this program
/// again, started with one argument. A limit on its memory, its time or a crash ends that process and nothing else, and it
/// is given none of the server's settings, so none of its keys and tokens.
/// </summary>
internal static class WorkerProcess
{
    /// <summary>What a worker reads and writes, whatever the console's code page.</summary>
    public static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// Starts the worker, gives it its input and returns what it writes, or nothing when it fails or writes more than it may.
    /// Cancelling stops it at once.
    /// </summary>
    /// <param name="argument">What <c>Program</c> runs in place of the server, such as <c>--render-diagram</c>.</param>
    /// <param name="heapMegabytes">The most memory its objects may take.</param>
    /// <param name="mostCharacters">The most it may write.</param>
    /// <param name="give">Writes its input.</param>
    public static async Task<string?> RunAsync(
        string argument, int heapMegabytes, int mostCharacters, Func<Stream, CancellationToken, Task> give, CancellationToken ct)
    {
        string host = Environment.ProcessPath!;
        // A native host such as testhost.exe would restart the runner instead of Lapillos.
        bool dotnet = Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase);
        if (!dotnet && System.Reflection.Assembly.GetEntryAssembly() != typeof(WorkerProcess).Assembly)
        {
            host = Path.ChangeExtension(typeof(WorkerProcess).Assembly.Location, OperatingSystem.IsWindows() ? ".exe" : null);
        }

        var start = new ProcessStartInfo(host)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            StandardOutputEncoding = Utf8,
        };
        foreach (string name in start.Environment.Keys.Where(name => !Inherited(name)).ToList())
        {
            start.Environment.Remove(name);
        }

        if (dotnet)
        {
            start.ArgumentList.Add(typeof(WorkerProcess).Assembly.Location);
        }

        start.ArgumentList.Add(argument);
        start.Environment["DOTNET_GCHeapHardLimit"] = (heapMegabytes * 1024L * 1024).ToString("X", CultureInfo.InvariantCulture);
        start.Environment["DOTNET_gcServer"] = "0";
        using var worker = Process.Start(start)!;
        try
        {
            try
            {
                await using var input = worker.StandardInput.BaseStream;
                await give(input, ct);
            }
            catch (IOException) when (!ct.IsCancellationRequested)
            {
                // It ended before it had read everything: its exit code says whether it failed.
            }

            string? written = await ReadAsync(worker.StandardOutput, mostCharacters, ct);
            if (written is null)
            {
                return null;
            }

            await worker.WaitForExitAsync(ct);
            return worker.ExitCode == 0 ? written : null;
        }
        finally
        {
            if (!worker.HasExited)
            {
                worker.Kill();
            }
        }
    }

    private static async Task<string?> ReadAsync(StreamReader from, int most, CancellationToken ct)
    {
        var text = new StringBuilder();
        char[] piece = new char[16 * 1024];
        int read;
        while ((read = await from.ReadAsync(piece, ct)) > 0)
        {
            if (text.Length + read > most)
            {
                return null;
            }

            text.Append(piece, 0, read);
        }

        return text.ToString();
    }

    /// <summary>What the runtime needs to start, and nothing else.</summary>
    private static bool Inherited(string name) =>
        name.StartsWith("DOTNET_", StringComparison.OrdinalIgnoreCase)
        || name.ToUpperInvariant() is "PATH" or "HOME" or "USERPROFILE" or "TMPDIR" or "TMP" or "TEMP"
            or "LANG" or "LC_ALL" or "SYSTEMROOT" or "WINDIR";
}
