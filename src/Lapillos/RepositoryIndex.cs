using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>How much of a repository was read into its index, and what was left out.</summary>
public record IndexSummary(int Files, int Skipped, long Characters, bool Capped);

/// <summary>A piece of one file that matched a search, with its lines counted from 1.</summary>
public record CodeHit(string Path, int StartLine, int EndLine, string Text, string? Language);

/// <summary>
/// Reads one commit of a repository from its .tar.gz straight into a search index: its own SQLite file, apart from the
/// journeys' database, since it can always be built again. Nothing is unpacked to disk, so no name in the archive can
/// reach outside it, and only regular files are read: links, devices and folders are passed over. Secrets, build output,
/// dependencies' own folders, binaries and very large files are left out, and the whole is capped.
/// </summary>
public static partial class RepositoryIndexer
{
    public const int SchemaVersion = 1;
    public const int MaxFiles = 20_000;
    public const long MaxCharacters = 64L * 1024 * 1024;
    public const int MaxFileBytes = 512 * 1024;
    public const int MaxEntries = 200_000;
    public const long MaxUnpackedBytes = 2L * 1024 * 1024 * 1024;
    public const int MaxPath = 400;
    public const int ChunkLines = 40;
    public const int ChunkStep = 30;

    private static readonly HashSet<string> SkippedFolders =
    [
        with(StringComparer.OrdinalIgnoreCase),
        ".git", "node_modules", "bin", "obj", "dist", "build", "out", "target", "vendor", "packages", ".vs", ".idea",
        "coverage", ".next", ".nuget", "__pycache__", ".venv", "venv", ".gradle", ".terraform",
    ];

    private static readonly HashSet<string> SkippedExtensions =
    [
        with(StringComparer.OrdinalIgnoreCase),
        ".pem", ".key", ".pfx", ".p12", ".jks", ".keystore", ".kdbx", ".publishsettings", ".snk",
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".ico", ".bmp", ".svg", ".tif", ".tiff", ".avif", ".psd",
        ".woff", ".woff2", ".ttf", ".otf", ".eot", ".zip", ".gz", ".tgz", ".7z", ".rar", ".tar", ".jar", ".nupkg",
        ".dll", ".exe", ".pdb", ".so", ".dylib", ".a", ".lib", ".o", ".class", ".wasm", ".pdf", ".mp3", ".mp4", ".mov",
        ".wav", ".db", ".sqlite", ".sqlite3", ".bin", ".map",
    ];

    /// <summary>Files that hold secrets more often than not, by name.</summary>
    private static readonly HashSet<string> SecretNames =
    [
with(StringComparer.OrdinalIgnoreCase),         "secrets.json", ".npmrc", ".netrc", ".git-credentials", ".pypirc", ".htpasswd", ".pgpass",
    ];

    /// <summary>Lock files list every package at every version: true, and of no use to search.</summary>
    private static readonly HashSet<string> LockFiles =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "package-lock.json", "yarn.lock", "pnpm-lock.yaml", "packages.lock.json", "Cargo.lock", "poetry.lock", "go.sum",
        "composer.lock", "Gemfile.lock", "bun.lockb", "npm-shrinkwrap.json",
    ];

    /// <summary>Whether a path in a repository is left out of its index, by the rules above and the extra patterns given.</summary>
    public static bool IsSkipped(string path, IReadOnlyList<string>? skip = null)
    {
        string[] parts = path.Split('/');
        string name = parts[^1];
        if (parts.SkipLast(1).Any(SkippedFolders.Contains))
        {
            return true;
        }

        for (int i = 1; i < parts.Length - 1; i++)
        {
            if (parts[i] == "lib" && parts[i - 1] == "wwwroot")
            {
                return true;
            }
        }

        if (SkippedExtensions.Contains(Path.GetExtension(name)) || SecretNames.Contains(name) || LockFiles.Contains(name))
        {
            return true;
        }

        if (name.StartsWith(".env", StringComparison.OrdinalIgnoreCase) && name != ".env.example" && name != ".env.sample")
        {
            return true;
        }

        if (name.StartsWith("id_rsa", StringComparison.Ordinal) || name.StartsWith("id_ed25519", StringComparison.Ordinal)
            || name.StartsWith("id_ecdsa", StringComparison.Ordinal) || name.StartsWith("credentials", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (name.Contains(".min.", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return skip?.Any(pattern => Matches(pattern, path)) == true;
    }

    /// <summary>A pattern with <c>*</c> for any characters but a slash, matched against the whole path or a folder in it.</summary>
    public static bool Matches(string pattern, string path)
    {
        string regex = "^" + Regex.Escape(pattern.Trim('/')).Replace(@"\*", "[^/]*") + "(/.*)?$";
        return Regex.IsMatch(path, regex, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100))
            || path.Split('/').Any(p => Regex.IsMatch(p, regex, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100)));
    }

    /// <summary>The path an archive's entry names, without GitHub's top folder, or nothing when it is not a plain path.</summary>
    public static string? PathOf(string name)
    {
        int slash = name.IndexOf('/');
        if (slash <= 0 || name[..slash] is "." or "..")
        {
            return null;
        }

        string path = name[(slash + 1)..];
        if (path.Length is 0 or > MaxPath || path.StartsWith('/') || path.Contains('\\') || path.Any(char.IsControl))
        {
            return null;
        }

        return path.Split('/').Any(p => p is "" or "." or "..") ? null : path;
    }

    /// <summary>Builds an index at <paramref name="file"/>, replacing any there, from a .tar.gz the stream gives.</summary>
    public static async Task<IndexSummary> BuildAsync(
        Stream archive, string file, RepositoryName repository, string commit, IReadOnlyList<string>? skip, CancellationToken ct)
    {
        await using var writer = await IndexWriter.CreateAsync(file, ct);
        await using var unpacked = new CappedStream(new GZipStream(archive, CompressionMode.Decompress), MaxUnpackedBytes);
        await using var reader = new TarReader(unpacked);
        byte[] buffer = new byte[MaxFileBytes];
        string? top = null;
        int entries = 0;
        while (await reader.GetNextEntryAsync(copyData: false, ct) is { } entry)
        {
            if (++entries > MaxEntries)
            {
                writer.Capped = true;
                break;
            }
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile))
            {
                continue;
            }

            top ??= entry.Name.Split('/')[0];
            if (!entry.Name.StartsWith(top + "/", StringComparison.Ordinal)
                || PathOf(entry.Name) is not { } path || IsSkipped(path, skip) || entry.Length > MaxFileBytes || entry.DataStream is null)
            {
                writer.Skipped++;
                continue;
            }
            if (writer.Full)
            {
                writer.Skip(capped: true);
                continue;
            }

            int length = 0;
            while (length < entry.Length && await entry.DataStream.ReadAsync(buffer.AsMemory(length, (int)entry.Length - length), ct) is var read and > 0)
            {
                length += read;
            }

            await writer.AddAsync(path, buffer.AsMemory(0, length), ct);
        }
        return await writer.FinishAsync(repository, commit, [], ct);
    }

    /// <summary>
    /// Builds an index at <paramref name="file"/>, replacing any there, from the files a scan of a local folder found. Each
    /// file is read again as it is now, and passed over if it has grown past the largest read or is no longer a plain file.
    /// </summary>
    public static async Task<IndexSummary> BuildAsync(FolderScan scan, string file, RepositoryName repository, CancellationToken ct)
    {
        await using var writer = await IndexWriter.CreateAsync(file, ct);
        writer.Skipped = scan.Skipped;
        writer.Capped = scan.Capped;
        foreach (var found in scan.Files)
        {
            ct.ThrowIfCancellationRequested();
            if (writer.Full)
            {
                writer.Skip(capped: true);
                continue;
            }
            if (LocalFolder.Read(found) is not { } bytes)
            {
                writer.Skipped++;
                continue;
            }
            await writer.AddAsync(found.Path, bytes, ct);
        }
        return await writer.FinishAsync(repository, scan.Version, [
            ("fingerprint", scan.Fingerprint), ("head", scan.Head ?? ""), ("branch", scan.Branch ?? "")], ct);
    }

    /// <summary>Writes one index: its files, their pieces for searching, the outline and what it was read from.</summary>
    private sealed class IndexWriter : IAsyncDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly SqliteTransaction _transaction;
        private readonly SqliteCommand addFile;
        private readonly SqliteCommand addChunk;
        private readonly OutlineBuilder _outline = new();
        private int _files;
        private long _characters;
        private bool finished;

        public int Skipped { get; set; }
        public bool Capped { get; set; }

        /// <summary>As many files or characters are read as an index takes.</summary>
        public bool Full => _files >= MaxFiles || _characters >= MaxCharacters;

        private IndexWriter(SqliteConnection connection, SqliteTransaction transaction)
        {
            (_connection, _transaction) = (connection, transaction);
            addFile = Command(connection, transaction,
                "INSERT INTO Files(Path, Language, Lines, Text) VALUES ($path, $language, $lines, $text) RETURNING Id",
                "$path", "$language", "$lines", "$text");
            addChunk = Command(connection, transaction,
                "INSERT INTO Chunks(Path, Words, Text, FileId, StartLine, EndLine) VALUES ($path, $words, $text, $file, $start, $end)",
                "$path", "$words", "$text", "$file", "$start", "$end");
        }

        public static async Task<IndexWriter> CreateAsync(string file, CancellationToken ct)
        {
            if (File.Exists(file))
            {
                File.Delete(file);
            }

            var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString());
            await connection.OpenAsync(ct);
            Execute(connection, """
                PRAGMA journal_mode = OFF;
                PRAGMA synchronous = OFF;
                CREATE TABLE Meta(Key TEXT PRIMARY KEY, Value TEXT NOT NULL);
                CREATE TABLE Files(Id INTEGER PRIMARY KEY, Path TEXT NOT NULL UNIQUE, Language TEXT, Lines INTEGER NOT NULL, Text TEXT NOT NULL);
                CREATE VIRTUAL TABLE Chunks USING fts5(Path, Words, Text, FileId UNINDEXED, StartLine UNINDEXED, EndLine UNINDEXED);
                CREATE TABLE Items(Key TEXT PRIMARY KEY, Kind INTEGER NOT NULL, Name TEXT NOT NULL, Parent TEXT NOT NULL,
                    Detail TEXT, Path TEXT, Line INTEGER, Position INTEGER NOT NULL);
                CREATE INDEX ItemsByParent ON Items(Parent, Position);
                CREATE TABLE Links(FromKey TEXT NOT NULL, ToKey TEXT NOT NULL, Detail TEXT, Path TEXT NOT NULL, Line INTEGER NOT NULL);
                CREATE INDEX LinksFrom ON Links(FromKey);
                CREATE INDEX LinksTo ON Links(ToKey);
                """);
            return new IndexWriter(connection, (SqliteTransaction)await connection.BeginTransactionAsync(ct));
        }

        public void Skip(bool capped)
        {
            Skipped++;
            Capped |= capped;
        }

        /// <summary>Adds one file, if it is text. A file that looks binary or minified is counted as left out.</summary>
        public async Task AddAsync(string path, ReadOnlyMemory<byte> bytes, CancellationToken ct)
        {
            if (TextOf(bytes.Span) is not { } text)
            {
                Skipped++;
                return;
            }
            string[] lines = text.Split('\n');
            Set(addFile, path, CodeLanguage.Of(path), lines.Length, text);
            long id = (long)(await addFile.ExecuteScalarAsync(ct))!;
            for (int start = 0; start < lines.Length; start += ChunkStep)
            {
                int end = Math.Min(lines.Length, start + ChunkLines);
                string chunk = string.Join('\n', lines[start..end]);
                if (string.IsNullOrWhiteSpace(chunk))
                {
                    continue;
                }

                Set(addChunk, path, WordsOf(path, chunk), chunk, id, start + 1, end);
                await addChunk.ExecuteNonQueryAsync(ct);
                if (end == lines.Length)
                {
                    break;
                }
            }
            _outline.Read(path, text);
            _files++;
            _characters += text.Length;
        }

        /// <summary>Writes the outline and what the index was read from, and keeps it all.</summary>
        public async Task<IndexSummary> FinishAsync(
            RepositoryName repository, string commit, IEnumerable<(string Key, string Value)> more, CancellationToken ct)
        {
            _outline.Finish();
            var addItem = Command(_connection, _transaction,
                "INSERT INTO Items(Key, Kind, Name, Parent, Detail, Path, Line, Position) VALUES ($key, $kind, $name, $parent, $detail, $path, $line, $position)",
                "$key", "$kind", "$name", "$parent", "$detail", "$path", "$line", "$position");
            int position = 0;
            foreach (var item in _outline.Items.OrderBy(i => i.Parent, StringComparer.Ordinal).ThenBy(i => i.Kind)
                         .ThenBy(i => Array.IndexOf(OutlineBuilder.Groups, i.Key))
                         .ThenBy(i => IsAside(i.Path)).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase))
            {
                Set(addItem, item.Key, (int)item.Kind, item.Name, item.Parent, item.Detail, item.Path, item.Line, position++);
                await addItem.ExecuteNonQueryAsync(ct);
            }
            var addLink = Command(_connection, _transaction,
                "INSERT INTO Links(FromKey, ToKey, Detail, Path, Line) VALUES ($from, $to, $detail, $path, $line)",
                "$from", "$to", "$detail", "$path", "$line");
            foreach (var link in _outline.Links)
            {
                Set(addLink, link.From, link.To, link.Detail, link.Path, link.Line);
                await addLink.ExecuteNonQueryAsync(ct);
            }

            var meta = Command(_connection, _transaction, "INSERT INTO Meta(Key, Value) VALUES ($key, $value)", "$key", "$value");
            var culture = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var (key, value) in new[]
                     {
                         ("schema", SchemaVersion.ToString(culture)), ("repository", repository.ToString()), ("commit", commit),
                         ("indexedAt", DateTime.UtcNow.ToString("O")), ("files", _files.ToString(culture)),
                         ("capped", Capped ? "true" : "false"),
                     }.Concat(more))
            {
                Set(meta, key, value);
                await meta.ExecuteNonQueryAsync(ct);
            }
            await _transaction.CommitAsync(ct);
            finished = true;
            Execute(_connection, "INSERT INTO Chunks(Chunks) VALUES('optimize');");
            return new IndexSummary(_files, Skipped, _characters, Capped);
        }

        public async ValueTask DisposeAsync()
        {
            if (!finished)
            {
                await _transaction.DisposeAsync();
            }

            await addFile.DisposeAsync();
            await addChunk.DisposeAsync();
            await _connection.DisposeAsync();
        }
    }

    /// <summary>
    /// Whether a path is in an example, a sample or a test rather than in what the repository makes, so that it comes after
    /// it in lists and searches.
    /// </summary>
    public static bool IsAside(string? path) =>
        path is not null && (OutlineBuilder.IsTestPath(path)
            || path.Split('/').SkipLast(1).Any(p => p.Equals("examples", StringComparison.OrdinalIgnoreCase)
                || p.Equals("samples", StringComparison.OrdinalIgnoreCase) || p.Equals("example", StringComparison.OrdinalIgnoreCase)
                || p.Equals("sample", StringComparison.OrdinalIgnoreCase) || p.Equals("demo", StringComparison.OrdinalIgnoreCase)));

    /// <summary>The text of a file, or nothing when it looks binary or minified.</summary>
    public static string? TextOf(ReadOnlySpan<byte> bytes)
    {
        if (bytes[..Math.Min(bytes.Length, 8000)].Contains((byte)0))
        {
            return null;
        }

        string text = Encoding.UTF8.GetString(bytes.StartsWith(Encoding.UTF8.Preamble) ? bytes[3..] : bytes).Replace("\r\n", "\n");
        int lines = text.Count(c => c == '\n') + 1;
        if (text.Length > 20_000 && text.Length / lines > 400)
        {
            return null;
        }

        return text;
    }

    /// <summary>
    /// The words of names in a chunk and its path, split where their case changes, so that a search for "search service"
    /// finds <c>SearchService</c>. The text column already has the names whole.
    /// </summary>
    public static string WordsOf(string path, string text)
    {
        var words = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match name in Identifier().Matches(path + " " + text))
        {
            var parts = CaseChange().Split(name.Value).Where(p => p.Length > 1).ToList();
            if (parts.Count > 1)
            {
                foreach (string? part in parts)
                {
                    words.Add(part.ToLowerInvariant());
                }
            }

            if (words.Count > 400)
            {
                break;
            }
        }
        return string.Join(' ', words);
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static SqliteCommand Command(SqliteConnection connection, SqliteTransaction transaction, string sql, params string[] names)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (string name in names)
        {
            command.Parameters.Add(new SqliteParameter { ParameterName = name });
        }

        return command;
    }

    private static void Set(SqliteCommand command, params object?[] values)
    {
        for (int i = 0; i < values.Length; i++)
        {
            command.Parameters[i].Value = values[i] ?? DBNull.Value;
        }
    }

    [GeneratedRegex(@"[A-Za-z_][A-Za-z0-9_]{2,63}")]
    private static partial Regex Identifier();

    [GeneratedRegex(@"(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])|_")]
    internal static partial Regex CaseChange();
}

/// <summary>A repository's index, opened to read. Safe to use from many requests at once.</summary>
public sealed class RepositoryIndex
{
    public RepositoryIndex(string file)
    {
        File = file;
        connectionString = new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString();
        var meta = Query("SELECT Key, Value FROM Meta", r => (r.GetString(0), r.GetString(1))).ToDictionary();
        if (meta.GetValueOrDefault("schema") != RepositoryIndexer.SchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)
            || RepositoryName.Parse(meta.GetValueOrDefault("repository")) is not { } repository
            || !GitHubClient.IsCommit(meta.GetValueOrDefault("commit") ?? ""))
        {
            throw new InvalidDataException($"{file} isn't a repository index this build can read.");
        }

        Repository = repository;
        Commit = meta["commit"];
        IndexedAt = DateTime.Parse(meta["indexedAt"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind);
        Files = int.Parse(meta["files"], System.Globalization.CultureInfo.InvariantCulture);
        Capped = meta.GetValueOrDefault("capped") == "true";
        Fingerprint = meta.GetValueOrDefault("fingerprint") is { Length: > 0 } fingerprint ? fingerprint : null;
        Head = meta.GetValueOrDefault("head") is { Length: > 0 } head && GitHubClient.IsCommit(head) ? head : null;
        Branch = meta.GetValueOrDefault("branch") is { Length: > 0 } branch ? branch : null;
    }

    private readonly string connectionString;

    public string File { get; }
    public RepositoryName Repository { get; }
    public string Commit { get; }
    public DateTime IndexedAt { get; }
    public int Files { get; }
    public bool Capped { get; }

    /// <summary>
    /// For a local folder, what its files were when read, so that a check can tell whether any changed. Its first 40
    /// digits are the <see cref="Commit"/> of a folder that isn't a git clone. Empty for a GitHub repository.
    /// </summary>
    public string? Fingerprint { get; }

    /// <summary>For a local git clone, the commit checked out when it was read, edits not yet committed aside.</summary>
    public string? Head { get; }

    /// <summary>For a local git clone, the branch checked out when it was read. Empty when none was.</summary>
    public string? Branch { get; }

    /// <summary>Whether <see cref="Commit"/> is a git commit, rather than a local folder's fingerprint.</summary>
    public bool HasCommit => !Repository.IsLocal || Head is not null;

    /// <summary>Where a Passage from this index comes from, in a few words, such as <c>NitroDevs/lapillos at 5c41b7e</c>.</summary>
    public string Label => Repository.IsLocal
        ? $"{Repository.Repo}, a local folder" + (Head is null ? "" : $", at {Head[..7]}")
        : $"{Repository} at {Commit[..7]}";

    /// <summary>
    /// The pieces of files that best match the words, best first, at most two from a file. Every word is quoted, as
    /// <see cref="ConceptSearch.QueryOf"/> does; all of them are looked for first, then any.
    /// </summary>
    /// <param name="within">Only files under this folder, or only this file.</param>
    public List<CodeHit> Search(string text, int limit, string? within = null, string? notIn = null)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new string([.. w.Where(c => char.IsLetterOrDigit(c) || c is '_' or '.' or '-' or '+' or '#')]).Trim('.', '-'))
            .Where(w => w.Length > 1 && !StopWords.Contains(w))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .Select(w => $"\"{w.Replace("\"", "\"\"")}\"")
            .ToList();
        if (words.Count == 0)
        {
            return [];
        }

        var hits = Matches(string.Join(" AND ", words), limit, within, notIn);
        if (hits.Count < limit && words.Count > 1)
        {
            hits.AddRange(Matches(string.Join(" OR ", words), limit, within, notIn)
                .Where(h => !hits.Any(k => k.Path == h.Path && k.StartLine == h.StartLine)));
        }

        return [.. hits.GroupBy(h => h.Path).SelectMany(g => g.Take(2)).Take(limit)];
    }

    private sealed record Scored(CodeHit Hit, double Score);

    private List<CodeHit> Matches(string query, int limit, string? within, string? notIn)
    {
        string scope = within ?? "";
        // bm25 is lower for a better match. Examples and tests count for less than what the repository makes, and its
        // documentation for a little more.
        return [.. Query("""
            SELECT Chunks.Path, StartLine, EndLine, Chunks.Text, Files.Language, bm25(Chunks, 3.0, 1.0, 1.0) FROM Chunks
            JOIN Files ON Files.Id = Chunks.FileId
            WHERE Chunks MATCH $query
              AND ($within = '' OR Chunks.Path = $within OR substr(Chunks.Path, 1, length($within) + 1) = $within || '/')
              AND ($notIn = '' OR Chunks.Path <> $notIn)
            ORDER BY bm25(Chunks, 3.0, 1.0, 1.0)
            LIMIT $limit
            """,
            r => new Scored(new CodeHit(r.GetString(0), r.GetInt32(1), r.GetInt32(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4)),
                r.GetDouble(5)),
            ("$query", query), ("$within", scope), ("$notIn", notIn ?? ""), ("$limit", limit * 6))
            .OrderBy(s => s.Score * (RepositoryIndexer.IsAside(s.Hit.Path) ? 0.4 : s.Hit.Language == "markdown" ? 1.2 : 1.0))
            .Select(s => s.Hit)];
    }

    private static readonly HashSet<string> StopWords =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "the", "and", "for", "with", "what", "how", "why", "does", "this", "that", "from", "into", "about", "are", "is", "of",
        "to", "in", "on", "an", "or", "it", "its", "be", "by", "as", "at", "use", "used", "using",
    ];

    /// <summary>An item of the outline, by its local key.</summary>
    public OutlineItem? Item(string key) =>
        Query("SELECT Key, Kind, Name, Parent, Detail, Path, Line FROM Items WHERE Key = $key", ItemOf, ("$key", key)).FirstOrDefault();

    /// <summary>The items listed under one, in order. The groups are listed under the empty key.</summary>
    public List<OutlineItem> Children(string parent, int limit = 200) =>
        Query("SELECT Key, Kind, Name, Parent, Detail, Path, Line FROM Items WHERE Parent = $parent ORDER BY Position LIMIT $limit",
            ItemOf, ("$parent", parent), ("$limit", limit));

    public int CountChildren(string parent) =>
        Query("SELECT count(*) FROM Items WHERE Parent = $parent", r => r.GetInt32(0), ("$parent", parent)).Single();

    /// <summary>Items whose names are among those given, for tying the model's topics to the repository.</summary>
    public List<(string Asked, OutlineItem Item)> Named(IEnumerable<string> names)
    {
        var list = names.Select(n => n.Trim()).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(50).ToList();
        var found = new List<(string, OutlineItem)>();
        foreach (string name in list)
        {
            var exact = Query("SELECT Key, Kind, Name, Parent, Detail, Path, Line FROM Items WHERE Name = $name COLLATE NOCASE AND Kind > 1 LIMIT 3",
                ItemOf, ("$name", name));
            found.AddRange((exact.Count > 0 ? exact : Loosely(name)).Select(i => (name, i)));
        }

        return found;
    }

    /// <summary>
    /// The items a name of more than one word stands for when its words are run together, as code names them: "Lucene
    /// queue worker" for <c>LuceneQueueWorker</c>, with or without an interface's leading I, and in the singular.
    /// </summary>
    private List<OutlineItem> Loosely(string name)
    {
        if (WordCount(name) < 2 || Compact(name) is not { Length: >= 4 } compact)
        {
            return [];
        }

        string one = compact switch
        {
            _ when compact.EndsWith("ies", StringComparison.Ordinal) => $"{compact[..^3]}y",
            _ when compact.EndsWith('s') && !compact.EndsWith("ss", StringComparison.Ordinal) => compact[..^1],
            _ => compact,
        };
        return Query("""
            SELECT Key, Kind, Name, Parent, Detail, Path, Line FROM Items
            WHERE Kind > 1 AND lower(replace(replace(replace(replace(Name, '.', ''), '-', ''), '_', ''), ' ', '')) IN ($a, $b, $c, $d)
            LIMIT 3
            """, ItemOf, ("$a", compact), ("$b", $"i{compact}"), ("$c", one), ("$d", $"i{one}"));
    }

    /// <summary>How many words a name has, counting each part of a run-together code name as one.</summary>
    private static int WordCount(string name) =>
        name.Split([' ', '.', '-', '_'], StringSplitOptions.RemoveEmptyEntries).Sum(w => RepositoryIndexer.CaseChange().Split(w).Count(p => p.Length > 0));

    /// <summary>A name's letters and digits, in lower case, as the loose match compares them.</summary>
    private static string Compact(string name) => string.Concat(name.Where(char.IsAsciiLetterOrDigit)).ToLowerInvariant();

    /// <summary>Where a project or dependency is declared: a project's dependencies, or a dependency's projects.</summary>
    public List<OutlineLink> LinksFrom(string key) =>
        Query("SELECT FromKey, ToKey, Detail, Path, Line FROM Links WHERE FromKey = $key LIMIT 500", LinkOf, ("$key", key));

    public List<OutlineLink> LinksTo(string key) =>
        Query("SELECT FromKey, ToKey, Detail, Path, Line FROM Links WHERE ToKey = $key LIMIT 500", LinkOf, ("$key", key));

    /// <summary>Whether a file is in the index.</summary>
    public bool HasFile(string path) => Query("SELECT 1 FROM Files WHERE Path = $path", _ => true, ("$path", path)).Any();

    /// <summary>Whether any file in the index is under a folder.</summary>
    public bool HasFolder(string folder) =>
        Query("SELECT 1 FROM Files WHERE substr(Path, 1, length($folder) + 1) = $folder || '/' LIMIT 1", _ => true, ("$folder", folder)).Any();

    /// <summary>Lines of one file, from 1, and how many it has. Nothing when the file isn't in the index.</summary>
    public (string Text, int Lines, string? Language)? Lines(string path, int from, int to)
    {
        var file = Query("SELECT Text, Lines, Language FROM Files WHERE Path = $path",
            r => (r.GetString(0), r.GetInt32(1), r.IsDBNull(2) ? null : r.GetString(2)), ("$path", path)).FirstOrDefault();
        if (file.Item1 is null)
        {
            return null;
        }

        string[] lines = file.Item1.Split('\n');
        from = Math.Clamp(from, 1, lines.Length);
        to = Math.Clamp(to, from, lines.Length);
        return (string.Join('\n', lines[(from - 1)..to]), lines.Length, file.Item3);
    }

    /// <summary>The folders and files directly in a folder, folders first, for browsing the repository as it is laid out.</summary>
    public List<(string Path, bool IsFolder)> Listing(string folder, int limit = 300)
    {
        string prefix = folder.Length == 0 ? "" : folder + "/";
        var paths = Query("""
            SELECT Path FROM Files WHERE $prefix = '' OR substr(Path, 1, length($prefix)) = $prefix ORDER BY Path LIMIT 50000
            """, r => r.GetString(0), ("$prefix", prefix));
        var entries = new SortedDictionary<string, bool>(StringComparer.Ordinal);
        foreach (string? path in paths)
        {
            string rest = path[prefix.Length..];
            int slash = rest.IndexOf('/');
            if (slash < 0)
            {
                entries.TryAdd(path, false);
            }
            else
            {
                entries[prefix + rest[..slash]] = true;
            }
        }
        return [.. entries.OrderByDescending(e => e.Value).ThenBy(e => e.Key, StringComparer.OrdinalIgnoreCase).Take(limit).Select(e => (e.Key, e.Value))];
    }

    private static OutlineItem ItemOf(SqliteDataReader r) => new(
        r.GetString(0), (RepositoryItemKind)r.GetInt32(1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4),
        r.IsDBNull(5) ? null : r.GetString(5), r.IsDBNull(6) ? null : r.GetInt32(6));

    private static OutlineLink LinkOf(SqliteDataReader r) => new(
        r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.GetString(3), r.GetInt32(4));

    private List<T> Query<T>(string sql, Func<SqliteDataReader, T> read, params (string Name, object Value)[] parameters)
    {
        using var connection = new SqliteConnection(connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        using var reader = command.ExecuteReader();
        var list = new List<T>();
        while (reader.Read())
        {
            list.Add(read(reader));
        }

        return list;
    }
}
