using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Lapillos;

/// <summary>Reading a local folder failed, in words for the reader.</summary>
public sealed class LocalFolderException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>A file a scan found to read, by its path in the folder and where it is on disk.</summary>
/// <param name="FullPath">Where it is read from: the file itself, or what a link inside the folder leads to.</param>
public record FoundFile(string Path, string FullPath, long Length, long Written);

/// <summary>
/// What a local folder holds now, as a scan found it: the files to read, and a fingerprint that changes whenever any of
/// them is added, removed, changed or written to, or another commit is checked out.
/// </summary>
/// <param name="Head">The commit checked out, when the folder is a git clone.</param>
/// <param name="Branch">The branch checked out, when one is.</param>
/// <param name="Skipped">Files and folders left out.</param>
/// <param name="GitHub">
/// The public GitHub repository the clone's <c>origin</c> remote names, when it names one on github.com. Only its owner
/// and name are kept, never the rest of the remote's address, which may hold a token.
/// </param>
public record FolderScan(
    IReadOnlyList<FoundFile> Files, int Skipped, bool Capped, string Fingerprint, string? Head, string? Branch,
    RepositoryName? GitHub = null)
{
    /// <summary>What the index calls its commit: the commit checked out, or the fingerprint's first 40 digits.</summary>
    public string Version => Head ?? Fingerprint[..40];
}

/// <summary>
/// Reads a folder on the server's own disk, for a journey to be written from the code in it. It never writes there, and
/// never runs git: a clone's commit is read from its <c>.git</c> folder. Links to folders aren't followed, and a link to a
/// file is followed only when the file is inside the folder. The same files are left out as from a GitHub repository,
/// and also any that <c>.gitignore</c> files and <c>.git/info/exclude</c> name, as git would.
/// </summary>
public static partial class LocalFolder
{
    private static readonly StringComparison PathComparison =
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    private static readonly EnumerationOptions Listing = new()
    {
        // Hidden files, such as .gitignore and .github, are read as GitHub's archives have them.
        AttributesToSkip = 0,
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
    };

    /// <summary>Finds what to read in a folder, without reading it, within the same caps as an archive.</summary>
    /// <exception cref="LocalFolderException">The folder isn't there or can't be opened.</exception>
    public static FolderScan Scan(string folder, IReadOnlyList<string>? skip, CancellationToken ct)
    {
        string root;
        try
        {
            root = RealPath(folder);
            if (!Directory.Exists(root))
            {
                throw new LocalFolderException("The folder isn't there, or the server can't open it.");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new LocalFolderException("The folder isn't there, or the server can't open it.", e);
        }

        string? git = GitFolder(root);
        var (head, branch) = git is null ? (null, null) : HeadOf(git, root);
        var top = new IgnoreRules("");
        if (git is not null && ReadSmall(Path.Combine(git, "info", "exclude"), 64 * 1024) is { } exclude)
        {
            top.Add(exclude);
        }

        var files = new List<FoundFile>();
        int skipped = 0, entries = 0;
        bool capped = false;
        var pending = new Stack<(string Path, string Full, IReadOnlyList<IgnoreRules> Rules)>();
        pending.Push(("", root, [top]));
        while (pending.Count > 0 && !capped)
        {
            ct.ThrowIfCancellationRequested();
            var (dir, full, rules) = pending.Pop();
            var here = rules;
            if (ReadSmall(Path.Combine(full, ".gitignore"), 256 * 1024) is { } gitignore)
            {
                var own = new IgnoreRules(dir);
                own.Add(gitignore);
                here = [.. rules, own];
            }

            FileSystemInfo[] listed;
            try
            {
                listed = [.. new DirectoryInfo(full).EnumerateFileSystemInfos("*", Listing).OrderBy(e => e.Name, StringComparer.Ordinal)];
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                skipped++;
                continue;
            }

            var folders = new List<(string, string, IReadOnlyList<IgnoreRules>)>();
            foreach (var entry in listed)
            {
                if (++entries > RepositoryIndexer.MaxEntries)
                {
                    capped = true;
                    break;
                }
                string path = dir.Length == 0 ? entry.Name : $"{dir}/{entry.Name}";
                bool isFolder = entry is DirectoryInfo;
                if (RepositoryIndexer.PathOf("x/" + path) is null || IgnoreRules.Ignored(here, path, isFolder))
                {
                    skipped++;
                    continue;
                }
                if (isFolder)
                {
                    if (entry.LinkTarget is not null || IsSkippedFolder(path, skip))
                    {
                        skipped++;
                    }
                    else
                    {
                        folders.Add((path, entry.FullName, here));
                    }

                    continue;
                }
                if (RepositoryIndexer.IsSkipped(path, skip) || FileOf(entry, root) is not { } file
                    || file.Length is 0 or > RepositoryIndexer.MaxFileBytes)
                {
                    skipped++;
                    continue;
                }
                if (files.Count >= RepositoryIndexer.MaxFiles)
                {
                    capped = true;
                    skipped++;
                    continue;
                }
                files.Add(new FoundFile(path, file.FullName, file.Length, file.LastWriteTimeUtc.Ticks));
            }
            // Popped in order, so that files are read folder by folder, as an archive gives them.
            foreach (var next in Enumerable.Reverse(folders))
            {
                pending.Push(next);
            }
        }

        var fingerprint = new StringBuilder(head ?? "").Append('\n');
        foreach (var f in files.OrderBy(f => f.Path, StringComparer.Ordinal))
        {
            fingerprint.Append(f.Path).Append('\0').Append(f.Length).Append('\0').Append(f.Written).Append('\n');
        }

        string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprint.ToString())));
        return new FolderScan(files, skipped, capped, hash, head, branch, git is null ? null : GitHubRemoteOf(git, root));
    }

    /// <summary>
    /// A file's bytes as they are now, or nothing when it is no longer a plain file inside the folder, is empty, or has
    /// grown past the largest read.
    /// </summary>
    public static byte[]? Read(FoundFile file)
    {
        try
        {
            var info = new FileInfo(file.FullPath);
            if (!info.Exists || info.LinkTarget is not null || info.Length is 0 or > RepositoryIndexer.MaxFileBytes)
            {
                return null;
            }

            using var stream = new FileStream(file.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
            byte[] buffer = new byte[RepositoryIndexer.MaxFileBytes + 1];
            int length = 0;
            while (length < buffer.Length && stream.Read(buffer, length, buffer.Length - length) is var read and > 0)
            {
                length += read;
            }

            return length is 0 or > RepositoryIndexer.MaxFileBytes ? null : buffer[..length];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// The file to read for an entry: the entry itself, or the file a link leads to when that is inside the folder.
    /// Nothing for a link elsewhere or to a folder. Special files, such as pipes, show as empty, and are left out.
    /// </summary>
    private static FileInfo? FileOf(FileSystemInfo entry, string root)
    {
        try
        {
            if (entry.LinkTarget is null)
            {
                return entry as FileInfo;
            }

            if (entry.ResolveLinkTarget(returnFinalTarget: true) is not FileInfo { Exists: true } target)
            {
                return null;
            }

            string real = RealPath(target.FullName);
            return IsInside(real, root) && new FileInfo(real) is { Exists: true, LinkTarget: null } file ? file : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static bool IsSkippedFolder(string path, IReadOnlyList<string>? skip) =>
        RepositoryIndexer.IsSkipped(path + "/x", skip) || skip?.Any(pattern => RepositoryIndexer.Matches(pattern, path)) == true;

    /// <summary>Whether a real path is the folder or inside it.</summary>
    public static bool IsInside(string path, string root) =>
        path.Equals(root, PathComparison)
        || path.StartsWith(root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar, PathComparison);

    /// <summary>A path with every link along it followed, as the operating system would.</summary>
    /// <exception cref="IOException">The links go round in a circle.</exception>
    public static string RealPath(string path)
    {
        var rest = new Queue<string>();
        string full = Path.GetFullPath(path);
        string current = Path.GetPathRoot(full)!;
        foreach (string part in full[current.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            rest.Enqueue(part);
        }

        int hops = 0;
        while (rest.TryDequeue(out string? part))
        {
            string next = Path.Combine(current, part);
            if (new FileInfo(next).LinkTarget is not { } target)
            {
                current = next;
                continue;
            }
            if (++hops > 40)
            {
                throw new IOException($"{path} has links that go round in a circle.");
            }

            string resolved = Path.GetFullPath(target, current);
            var remaining = rest.ToList();
            rest.Clear();
            current = Path.GetPathRoot(resolved)!;
            foreach (string p in resolved[current.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                rest.Enqueue(p);
            }

            foreach (string? p in remaining)
            {
                rest.Enqueue(p);
            }
        }
        return current;
    }

    /// <summary>A clone's git folder, when it is inside the folder: <c>.git</c>, or where a <c>.git</c> file says it is.</summary>
    private static string? GitFolder(string root)
    {
        try
        {
            string dotGit = Path.Combine(root, ".git");
            var info = new FileInfo(dotGit);
            if (info.LinkTarget is not null)
            {
                return null;
            }

            if (Directory.Exists(dotGit))
            {
                return dotGit;
            }

            if (ReadSmall(dotGit, 4096) is not { } text || !text.StartsWith("gitdir:", StringComparison.Ordinal))
            {
                return null;
            }

            string real = RealPath(Path.GetFullPath(text[7..].Trim(), root));
            return IsInside(real, root) && Directory.Exists(real) ? real : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The commit and branch checked out, read from the git folder's files. Nothing when they can't be read.</summary>
    private static (string? Head, string? Branch) HeadOf(string git, string root)
    {
        try
        {
            if (ReadSmall(Path.Combine(git, "HEAD"), 4096)?.Trim() is not { } head)
            {
                return (null, null);
            }

            if (GitHubClient.IsCommit(head))
            {
                return (head.ToLowerInvariant(), null);
            }

            if (!head.StartsWith("ref: ", StringComparison.Ordinal))
            {
                return (null, null);
            }

            string name = head[5..].Trim();
            if (!name.StartsWith("refs/", StringComparison.Ordinal) || !GitHubClient.IsRef(name))
            {
                return (null, null);
            }

            string? branch = name.StartsWith("refs/heads/", StringComparison.Ordinal) ? name[11..] : null;

            // A worktree keeps its branches in the clone it was made from, which its commondir file names.
            var places = new List<string> { git };
            if (ReadSmall(Path.Combine(git, "commondir"), 4096)?.Trim() is { Length: > 0 } common
                && RealPath(Path.GetFullPath(common, git)) is var shared && IsInside(shared, root))
            {
                places.Add(shared);
            }

            foreach (string place in places)
            {
                if (ReadSmall(Path.Combine([place, .. name.Split('/')]), 4096)?.Trim() is { } loose && GitHubClient.IsCommit(loose))
                {
                    return (loose.ToLowerInvariant(), branch);
                }

                if (PackedRef(Path.Combine(place, "packed-refs"), name) is { } packed)
                {
                    return (packed, branch);
                }
            }
            return (null, branch);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return (null, null);
        }
    }

    /// <summary>
    /// The GitHub repository a clone's <c>origin</c> remote names, read from its config file, or, without an origin, the one
    /// remote on github.com when there is only one. Nothing when none is on github.com.
    /// </summary>
    private static RepositoryName? GitHubRemoteOf(string git, string root)
    {
        try
        {
            var places = new List<string> { git };
            if (ReadSmall(Path.Combine(git, "commondir"), 4096)?.Trim() is { Length: > 0 } common
                && RealPath(Path.GetFullPath(common, git)) is var shared && IsInside(shared, root))
            {
                places.Add(shared);
            }

            foreach (string place in places)
            {
                if (ReadSmall(Path.Combine(place, "config"), 256 * 1024) is { } config)
                {
                    return GitHubRemote(config);
                }
            }
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The GitHub repository that a git config file's <c>origin</c> remote names, as <see cref="GitHubRemoteOf"/> says.</summary>
    public static RepositoryName? GitHubRemote(string config)
    {
        var remotes = new List<(string Name, RepositoryName Repository)>();
        string? remote = null;
        foreach (string raw in config.Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith('['))
            {
                var section = RemoteSection().Match(line);
                remote = section.Success ? section.Groups[1].Value : null;
            }
            else if (remote is not null && UrlLine().Match(line) is { Success: true } url
                && GitHubRepositoryOf(url.Groups[1].Value.Trim().Trim('"')) is { } repository)
            {
                remotes.Add((remote, repository));
            }
        }

        return remotes.FirstOrDefault(r => r.Name == "origin").Repository
            ?? (remotes.Select(r => r.Repository).Distinct().Count() == 1 ? remotes[0].Repository : null);
    }

    /// <summary>
    /// The repository a remote's address names on github.com, in any of the forms git takes: https, ssh, scp-like
    /// (<c>git@github.com:owner/repo.git</c>) or git. Nothing for any other host.
    /// </summary>
    private static RepositoryName? GitHubRepositoryOf(string url)
    {
        string? path = null;
        if (ScpLike().Match(url) is { Success: true } scp)
        {
            path = scp.Groups[1].Value;
        }
        else if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" or "ssh" or "git"
            && string.Equals(uri.Host, GitRepositorySource.Host, StringComparison.OrdinalIgnoreCase))
        {
            path = uri.AbsolutePath.Trim('/');
        }

        if (path is null)
        {
            return null;
        }

        path = path.TrimEnd('/');
        if (path.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
        {
            path = path[..^4];
        }

        return path.Count(c => c == '/') == 1 && RepositoryName.Parse(path) is { IsLocal: false } name ? name : null;
    }

    /// <summary>
    /// The id git gives a file's content, as a blob: the SHA-1 of its header and bytes. Also, when the file has CRLF line
    /// ends, the id of the same file with LF ends, which is what a clone made with <c>core.autocrlf</c> holds. Nothing when
    /// the file can't be read.
    /// </summary>
    public static (string Id, string? WithLf)? BlobIdsOf(string file, long max = RepositoryIndexer.MaxFileBytes)
    {
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists || info.Length > max)
            {
                return null;
            }

            byte[] bytes = File.ReadAllBytes(file);
            string id = BlobId(bytes);
            if (bytes.AsSpan().IndexOf("\r\n"u8) < 0)
            {
                return (id, null);
            }

            var lf = new List<byte>(bytes.Length);
            for (int i = 0; i < bytes.Length; i++)
            {
                if (!(bytes[i] == (byte)'\r' && i + 1 < bytes.Length && bytes[i + 1] == (byte)'\n'))
                {
                    lf.Add(bytes[i]);
                }
            }
            return (id, BlobId([.. lf]));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The id git gives these bytes as a blob.</summary>
    public static string BlobId(ReadOnlySpan<byte> bytes)
    {
        byte[] header = Encoding.ASCII.GetBytes($"blob {bytes.Length}\0");
#pragma warning disable S4790 // Git names content by SHA-1; this only matches that name, it secures nothing.
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
#pragma warning restore S4790
        sha.AppendData(header);
        sha.AppendData(bytes);
        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    [GeneratedRegex("""^\[\s*remote\s+"([^"\\]{1,100})"\s*\]$""")]
    private static partial Regex RemoteSection();

    [GeneratedRegex(@"^url\s*=\s*(.{1,1000})$", RegexOptions.IgnoreCase)]
    private static partial Regex UrlLine();

    [GeneratedRegex(@"^(?:[A-Za-z0-9._-]{1,100}@)?github\.com:([^/\s]{1,100}/[^/\s]{1,200})$", RegexOptions.IgnoreCase)]
    private static partial Regex ScpLike();

    private static string? PackedRef(string file, string name)
    {
        var info = new FileInfo(file);
        if (!info.Exists || info.LinkTarget is not null || info.Length > 32 * 1024 * 1024)
        {
            return null;
        }

        foreach (string line in File.ReadLines(file))
        {
            if (line.Length > 41 && line[40] == ' ' && line[41..] == name && GitHubClient.IsCommit(line[..40]))
            {
                return line[..40].ToLowerInvariant();
            }
        }

        return null;
    }

    /// <summary>A small text file, or nothing when it isn't a plain file, is larger, or can't be read.</summary>
    private static string? ReadSmall(string file, int max)
    {
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists || info.LinkTarget is not null || info.Length is 0 || info.Length > max)
            {
                return null;
            }

            return File.ReadAllText(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>
/// The patterns of one <c>.gitignore</c> file, or of <c>.git/info/exclude</c>, which apply to paths under the folder it
/// is in, as git reads them: <c>#</c> for a comment, <c>!</c> to take a path back, a slash at the start or in the middle
/// to match from that folder only, a slash at the end for folders only, and <c>*</c>, <c>?</c>, <c>[...]</c> and
/// <c>**</c>. The last pattern that matches decides, and a deeper file's patterns come after a shallower one's.
/// </summary>
public sealed class IgnoreRules(string folder)
{
    private const int MaxRules = 2_000;
    private static readonly TimeSpan MatchWait = TimeSpan.FromMilliseconds(50);

    private sealed record Rule(Regex Pattern, bool Negated, bool FoldersOnly);

    private readonly List<Rule> _rules = [];

    /// <summary>The folder the patterns are in, within the folder read, or empty for its top.</summary>
    public string Folder { get; } = folder;

    /// <summary>Adds the patterns in a file's text. A pattern that can't be read is passed over.</summary>
    public void Add(string text)
    {
        foreach (string raw in text.Split('\n'))
        {
            if (_rules.Count >= MaxRules)
            {
                return;
            }

            if (RuleOf(raw.TrimEnd('\r')) is { } rule)
            {
                _rules.Add(rule);
            }
        }
    }

    /// <summary>Whether the patterns, shallowest first, leave out a path in the folder read.</summary>
    public static bool Ignored(IEnumerable<IgnoreRules> levels, string path, bool isFolder)
    {
        bool ignored = false;
        foreach (var level in levels)
        {
            if (level.Folder.Length > 0 && !path.StartsWith(level.Folder + "/", StringComparison.Ordinal))
            {
                continue;
            }

            string relative = level.Folder.Length == 0 ? path : path[(level.Folder.Length + 1)..];
            foreach (var rule in level._rules)
            {
                if (rule.FoldersOnly && !isFolder)
                {
                    continue;
                }

                try
                {
                    if (rule.Pattern.IsMatch(relative))
                    {
                        ignored = !rule.Negated;
                    }
                }
                catch (RegexMatchTimeoutException)
                {
                    // A pattern too slow to match is taken as not matching.
                }
            }
        }
        return ignored;
    }

    private static Rule? RuleOf(string line)
    {
        if (line.Length == 0 || line[0] == '#' || line.Length > 1_000)
        {
            return null;
        }
        // Spaces at the end don't count, unless the last is written with a backslash before it.
        int end = line.Length;
        while (end > 0 && line[end - 1] == ' ' && !(end > 1 && line[end - 2] == '\\'))
        {
            end--;
        }

        line = line[..end];
        bool negated = line.StartsWith('!');
        if (negated || line.StartsWith("\\!", StringComparison.Ordinal) || line.StartsWith("\\#", StringComparison.Ordinal))
        {
            line = line[1..];
        }

        bool foldersOnly = line.EndsWith('/');
        line = line.TrimEnd('/');
        if (line.Length == 0)
        {
            return null;
        }

        bool anchored = line.Contains('/');
        line = line.TrimStart('/');
        if (line.Length == 0)
        {
            return null;
        }

        var regex = new StringBuilder(anchored ? "^" : "^(?:.*/)?");
#pragma warning disable S127 // A glob is read a character at a time, and an escape or a [set] takes the characters after it too.
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '*' && i + 1 < line.Length && line[i + 1] == '*'
                && (i == 0 || line[i - 1] == '/') && (i + 2 == line.Length || line[i + 2] == '/'))
            {
                if (i + 2 == line.Length)
                {
                    regex.Append(".*");
                }
                else
                {
                    regex.Append("(?:.*/)?");
                }

                i += 2;
                continue;
            }
            switch (c)
            {
                case '*':
                    regex.Append("[^/]*");
                    break;
                case '?':
                    regex.Append("[^/]");
                    break;
                case '\\' when i + 1 < line.Length:
                    regex.Append(Regex.Escape(line[++i].ToString()));
                    break;
                case '[' when line.IndexOf(']', i + 2) is var close and > 0:
                    string inside = line[(i + 1)..close];
                    bool negate = inside.StartsWith('!') || inside.StartsWith('^');
                    if (negate)
                    {
                        inside = inside[1..];
                    }

                    regex.Append('[').Append(negate ? "^/" : "")
                        .Append(inside.Replace("\\", "\\\\").Replace("[", "\\[").Replace("^", "\\^")).Append(']');
                    i = close;
                    break;
                default:
                    regex.Append(Regex.Escape(c.ToString()));
                    break;
            }
        }
#pragma warning restore S127
        regex.Append('$');
        try
        {
            return new Rule(new Regex(regex.ToString(), RegexOptions.CultureInvariant, MatchWait), negated, foldersOnly);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
