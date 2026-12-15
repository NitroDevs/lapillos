using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Lapillos;

/// <summary>
/// A repository on GitHub, by its owner and name, such as <c>NitroDevs/lapillos</c>, or a local folder, by the name the
/// settings give it after <c>~/</c>, such as <c>~/lapillos</c>. GitHub has no owner named <c>~</c>, so the two never meet.
/// </summary>
public sealed partial record RepositoryName(string Owner, string Repo)
{
    /// <summary>The owner every local folder has.</summary>
    public const string LocalOwner = "~";

    /// <summary>A folder on the server's own disk, not a repository on GitHub.</summary>
    public bool IsLocal => Owner == LocalOwner;

    public static RepositoryName Local(string name) => new(LocalOwner, name);

    public override string ToString() => $"{Owner}/{Repo}";

    /// <summary>GitHub's names don't tell case apart, so neither does a RepositoryName.</summary>
    public bool Equals(RepositoryName? other) =>
        other is not null && string.Equals(Owner, other.Owner, StringComparison.OrdinalIgnoreCase)
        && string.Equals(Repo, other.Repo, StringComparison.OrdinalIgnoreCase);

    public override int GetHashCode() => HashCode.Combine(Owner.ToLowerInvariant(), Repo.ToLowerInvariant());

    /// <summary>
    /// A repository written as <c>owner/name</c>, or a local folder as <c>~/name</c>, or nothing when it is neither one GitHub
    /// could have nor a local folder's name.
    /// </summary>
    public static RepositoryName? Parse(string? text)
    {
        if (text?.Split('/') is not [var owner, var repo])
        {
            return null;
        }

        return (owner == LocalOwner || OwnerShape().IsMatch(owner)) && IsName(repo)
            ? new(owner, repo)
            : null;
    }

    /// <summary>Whether a repository's or a local folder's name is one that may be used.</summary>
    public static bool IsName(string name) =>
        RepoShape().IsMatch(name) && name is not "." and not ".." && !name.EndsWith(".git", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex("^[A-Za-z0-9](?:[A-Za-z0-9]|-(?=[A-Za-z0-9])){0,38}$")]
    private static partial Regex OwnerShape();

    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,100}$")]
    private static partial Regex RepoShape();
}

/// <summary>Reading a repository failed, in a way the Source reports rather than throws.</summary>
/// <param name="limited">GitHub said it had been asked too much lately.</param>
/// <param name="notFound">GitHub has no such public repository, or no such branch, tag or commit in it.</param>
public sealed class GitHubException(string message, bool limited = false, bool notFound = false, Exception? inner = null)
    : Exception(message, inner)
{
    public bool Limited { get; } = limited;
    public bool NotFound { get; } = notFound;
}

/// <summary>
/// What the Git repository Source reads from GitHub: a commit for a branch or tag, one archive per commit, and for a local
/// clone the list of its commit's files.
/// </summary>
public interface IGitHub
{
    /// <summary>The commit a branch, tag or commit names now, as 40 hexadecimal digits.</summary>
    /// <exception cref="GitHubException">GitHub couldn't say.</exception>
    public Task<string> CommitOfAsync(RepositoryName repository, string gitRef, CancellationToken ct);

    /// <summary>The repository's files at one commit, as a gzipped tar archive, cut off past <see cref="GitHubClient.MaxArchiveBytes"/>.</summary>
    /// <exception cref="GitHubException">GitHub couldn't give it.</exception>
    public Task<Stream> ArchiveAsync(RepositoryName repository, string commit, CancellationToken ct);

    /// <summary>
    /// The files of one commit and the id of each one's content, or nothing when this GitHub can't say. Used to tell
    /// whether a local clone's commit, and each of its files, is on GitHub as it is on disk.
    /// </summary>
    /// <exception cref="GitHubException">GitHub couldn't say, or hasn't the commit (<see cref="GitHubException.NotFound"/>).</exception>
    public Task<GitHubTree?> TreeAsync(RepositoryName repository, string commit, CancellationToken ct) =>
        Task.FromResult<GitHubTree?>(null);
}

/// <summary>One commit's files on GitHub, each by its path and the id git gives its content.</summary>
/// <param name="Truncated">GitHub listed only some of the files, as it does for very large repositories.</param>
public record GitHubTree(IReadOnlyDictionary<string, string> Blobs, bool Truncated);

/// <summary>
/// GitHub's REST API, without a token, so for public repositories only, at 60 requests an hour from one address. Only two
/// hosts are ever asked: api.github.com, and codeload.github.com, which an archive's one redirect must lead to. No other
/// redirect is followed.
/// </summary>
public sealed partial class GitHubClient : IGitHub
{
    public const string ApiHost = "api.github.com";
    public const string ArchiveHost = "codeload.github.com";
    /// <summary>The largest archive read, gzipped. Larger repositories aren't indexed.</summary>
    public const long MaxArchiveBytes = 100L * 1024 * 1024;

    private static readonly TimeSpan AskWait = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ArchiveWait = TimeSpan.FromMinutes(5);
    private readonly HttpClient http;

    public GitHubClient(HttpMessageHandler? handler = null)
    {
        http = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        })
        { Timeout = Timeout.InfiniteTimeSpan };
        // GitHub refuses requests without a User-Agent.
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Lapillos/0.1");
        http.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
    }

    /// <summary>A branch or tag name, or a commit, as one that may be put in an address. Paths of names, such as release/1.0, are.</summary>
    public static bool IsRef(string gitRef) =>
        RefShape().IsMatch(gitRef) && !gitRef.Contains("..") && !gitRef.Contains("//") && !gitRef.StartsWith('/')
        && !gitRef.EndsWith('/') && !gitRef.StartsWith('-') && !gitRef.EndsWith(".lock", StringComparison.Ordinal);

    public static bool IsCommit(string text) => CommitShape().IsMatch(text);

    public async Task<string> CommitOfAsync(RepositoryName repository, string gitRef, CancellationToken ct)
    {
        if (!IsRef(gitRef))
        {
            throw new GitHubException($"\"{gitRef}\" isn't a branch, tag or commit name.");
        }

        string escaped = string.Join('/', gitRef.Split('/').Select(Uri.EscapeDataString));
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
        wait.CancelAfter(AskWait);
        using var request = new HttpRequestMessage(HttpMethod.Get, Api(repository, $"commits/{escaped}"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github.sha"));
        using var response = await SendAsync(request, wait.Token, ct);
        await ThrowUnlessOkAsync(response, repository, gitRef);
        string body = (await ReadShortAsync(response, wait.Token)).Trim();
        return IsCommit(body) ? body.ToLowerInvariant() : throw new GitHubException("GitHub's answer wasn't a commit.");
    }

    public async Task<Stream> ArchiveAsync(RepositoryName repository, string commit, CancellationToken ct)
    {
        if (!IsCommit(commit))
        {
            throw new GitHubException("An archive is read only for one commit.");
        }

        var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
        wait.CancelAfter(ArchiveWait);
        try
        {
            Uri download;
            using (var ask = new HttpRequestMessage(HttpMethod.Get, Api(repository, $"tarball/{commit}")))
            using (var redirect = await SendAsync(ask, wait.Token, ct))
            {
                if (redirect.StatusCode is not (HttpStatusCode.Found or HttpStatusCode.MovedPermanently or HttpStatusCode.TemporaryRedirect))
                {
                    await ThrowUnlessOkAsync(redirect, repository, commit);
                    throw new GitHubException("GitHub answered with something other than the archive's address.");
                }
                download = redirect.Headers.Location is { IsAbsoluteUri: true } location
                    && location.Scheme == Uri.UriSchemeHttps && location.Host == ArchiveHost && location.IsDefaultPort
                    && location.UserInfo.Length == 0
                    ? location
                    : throw new GitHubException($"GitHub sent the archive somewhere other than {ArchiveHost}.");
            }

            var request = new HttpRequestMessage(HttpMethod.Get, download);
            var response = await SendAsync(request, wait.Token, ct);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                response.Dispose();
                throw new GitHubException($"GitHub's archive answered {(int)response.StatusCode}.", limited: response.StatusCode == HttpStatusCode.TooManyRequests);
            }
            if (response.Content.Headers.ContentLength > MaxArchiveBytes)
            {
                response.Dispose();
                throw new GitHubException($"The archive is larger than {MaxArchiveBytes / 1024 / 1024} MB, the most read.");
            }
            return new CappedStream(await response.Content.ReadAsStreamAsync(wait.Token), MaxArchiveBytes, response, wait);
        }
        catch
        {
            wait.Dispose();
            throw;
        }
    }

    /// <summary>The most bytes of a tree read: enough for about 100,000 files, the most GitHub lists in one.</summary>
    public const int MaxTreeBytes = 32 * 1024 * 1024;

    public async Task<GitHubTree?> TreeAsync(RepositoryName repository, string commit, CancellationToken ct)
    {
        if (!IsCommit(commit))
        {
            throw new GitHubException("A tree is read only for one commit.");
        }

        using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
        wait.CancelAfter(AskWait);
        using var request = new HttpRequestMessage(HttpMethod.Get, Api(repository, $"git/trees/{commit}?recursive=1"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await SendAsync(request, wait.Token, ct);
        await ThrowUnlessOkAsync(response, repository, commit);
        if (response.Content.Headers.ContentLength > MaxTreeBytes)
        {
            throw new GitHubException("GitHub's list of the commit's files is too large to read.");
        }

        await using var body = new CappedStream(await response.Content.ReadAsStreamAsync(wait.Token), MaxTreeBytes);
        using var json = await JsonDocument.ParseAsync(body, cancellationToken: wait.Token);
        var blobs = new Dictionary<string, string>(StringComparer.Ordinal);
        if (json.RootElement.TryGetProperty("tree", out var tree) && tree.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in tree.EnumerateArray())
            {
                if (entry.TryGetProperty("type", out var type) && type.GetString() == "blob"
                    && entry.TryGetProperty("path", out var path) && path.GetString() is { Length: > 0 and <= RepositoryIndexer.MaxPath } p
                    && entry.TryGetProperty("sha", out var sha) && sha.GetString() is { } id && IsCommit(id))
                {
                    blobs[p] = id.ToLowerInvariant();
                }
            }
        }
        bool truncated = json.RootElement.TryGetProperty("truncated", out var cut) && cut.ValueKind == JsonValueKind.True;
        return new GitHubTree(blobs, truncated);
    }

    private static Uri Api(RepositoryName repository, string path) =>
        new($"https://{ApiHost}/repos/{Uri.EscapeDataString(repository.Owner)}/{Uri.EscapeDataString(repository.Repo)}/{path}");

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken wait, CancellationToken ct)
    {
        try
        {
            return await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, wait);
        }
        catch (OperationCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new GitHubException("GitHub didn't answer in time.", inner: e);
        }
        catch (HttpRequestException e)
        {
            throw new GitHubException($"GitHub couldn't be reached: {e.Message}", inner: e);
        }
    }

    private static async Task ThrowUnlessOkAsync(HttpResponseMessage response, RepositoryName repository, string gitRef)
    {
        if (response.StatusCode == HttpStatusCode.OK)
        {
            return;
        }

        bool limited = response.StatusCode == HttpStatusCode.TooManyRequests
            || (response.StatusCode == HttpStatusCode.Forbidden
                && response.Headers.TryGetValues("x-ratelimit-remaining", out var left) && left.FirstOrDefault() == "0");
        if (limited)
        {
            throw new GitHubException("GitHub has been asked too much from here lately. It allows 60 requests an hour without a token.", limited: true);
        }

        bool notFound = response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.UnprocessableEntity;
        if (notFound)
        {
            throw new GitHubException($"GitHub has no public repository {repository} with \"{gitRef}\" in it.", notFound: true);
        }
        // What GitHub said is left out: the reason shows in the app, and only the status is ours to word.
        await Task.CompletedTask;
        throw new GitHubException($"GitHub answered {(int)response.StatusCode}.");
    }

    /// <summary>The start of a short answer, never more than a few kilobytes, whatever the server sends.</summary>
    private static async Task<string> ReadShortAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await using var body = await response.Content.ReadAsStreamAsync(ct);
        byte[] buffer = new byte[4096];
        int read = 0;
        while (read < buffer.Length && await body.ReadAsync(buffer.AsMemory(read), ct) is var n and > 0)
        {
            read += n;
        }

        return Encoding.UTF8.GetString(buffer, 0, read);
    }

    [GeneratedRegex(@"^[A-Za-z0-9._/\-]{1,200}$")]
    private static partial Regex RefShape();

    [GeneratedRegex("^[0-9a-fA-F]{40}$")]
    private static partial Regex CommitShape();
}

/// <summary>A download that fails, rather than goes on, past a number of bytes, and lets go of its response when done.</summary>
public sealed class CappedStream(Stream inner, long max, IDisposable? owner = null, IDisposable? wait = null) : Stream
{
    private long _read;

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => _read; set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count) => Counted(inner.Read(buffer, offset, count));

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) =>
        Counted(await inner.ReadAsync(buffer, ct));

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
        ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();

    private int Counted(int n)
    {
        _read += n;
        return _read > max ? throw new GitHubException($"The archive is larger than {max / 1024 / 1024} MB, the most read.") : n;
    }

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
            owner?.Dispose();
            wait?.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>
/// Gives the same small repository for any name and ref, without going online, for trying the app and tests. Chosen with
/// <c>Sources:Git:Scripted</c> set to true.
/// </summary>
public sealed class ScriptedGitHub : IGitHub
{
    public const string Commit = "5c41b7ed0a1f3e2d4c6b8a9e7f1d2c3b4a5e6f70";

    public Task<string> CommitOfAsync(RepositoryName repository, string gitRef, CancellationToken ct) => Task.FromResult(Commit);

    public Task<Stream> ArchiveAsync(RepositoryName repository, string commit, CancellationToken ct) =>
        Task.FromResult<Stream>(new MemoryStream(Archive($"{repository.Owner}-{repository.Repo}-{commit[..7]}", Files)));

    /// <summary>A gzipped tar archive shaped as GitHub's are: every file under one folder named for the commit.</summary>
    public static byte[] Archive(string top, IEnumerable<(string Path, string Text)> files)
    {
        using var gzipped = new MemoryStream();
        using (var gzip = new GZipStream(gzipped, CompressionLevel.Fastest, leaveOpen: true))
        using (var tar = new TarWriter(gzip, TarEntryFormat.Pax, leaveOpen: true))
        {
            tar.WriteEntry(new PaxTarEntry(TarEntryType.Directory, $"{top}/"));
            foreach (var (path, text) in files)
            {
                tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, $"{top}/{path}")
                {
                    DataStream = new MemoryStream(Encoding.UTF8.GetBytes(text)),
                });
            }
        }
        return gzipped.ToArray();
    }

    public static readonly (string Path, string Text)[] Files =
    [
        ("README.md", """
            # Scripted example

            A small repository that stands in for a real one, so that the app can be tried without going online.

            ## Searching

            The search service reads its settings through the options pattern, and searches with Lucene.NET.

            ## The web app

            A React app shows the results.
            """),
        ("src/Example/Example.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Lucene.Net" Version="4.8.0-beta00017" />
                <PackageReference Include="Microsoft.Extensions.Options" Version="11.0.1" />
              </ItemGroup>
            </Project>
            """),
        ("src/Example/SearchOptions.cs", """
            namespace Example;

            /// <summary>Where the index is kept, read from settings with the options pattern.</summary>
            public sealed class SearchOptions
            {
                public string IndexPath { get; set; } = "index";
            }
            """),
        ("src/Example/SearchService.cs", """
            using Lucene.Net.Store;
            using Microsoft.Extensions.Options;

            namespace Example;

            /// <summary>Searches the index, with its settings given by dependency injection.</summary>
            public sealed class SearchService(IOptions<SearchOptions> options)
            {
                public FSDirectory Open() => FSDirectory.Open(options.Value.IndexPath);
            }
            """),
        ("web/package.json", """
            {
              "name": "example-web",
              "dependencies": { "react": "19.3.1" },
              "devDependencies": { "vite": "8.0.0" }
            }
            """),
        ("web/src/App.tsx", """
            export function App() {
              return <h1>Search</h1>;
            }
            """),
    ];
}
