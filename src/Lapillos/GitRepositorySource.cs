using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Lapillos;

/// <summary>One repository to read, and the branch, tag or commit to read it at, or a local folder and where it is.</summary>
/// <param name="Folder">For a local folder, its full path on the server's disk. Empty for a GitHub repository.</param>
public record RepositorySpec(RepositoryName Name, string Ref, string? Folder = null)
{
    public override string ToString() => Folder is null ? $"{Name}@{Ref}" : $"{Name} ({Folder})";
}

/// <summary>
/// The settings of the code repositories Source. Off unless <c>Sources:Git:Repositories</c> names at least one public GitHub
/// repository, as <c>owner/repo</c> or <c>owner/repo@ref</c>, in a list or separated by commas, or <c>Sources:Git:Folders</c>
/// names at least one folder on the server's disk, by its full path, in a list or separated by commas or semicolons. A
/// folder is known by its own name, or by the one written before it as <c>name=path</c>.
/// </summary>
/// <param name="Folder">Where the indexes are kept. By default a folder named git beside the database.</param>
/// <param name="Skip">Paths left out of every index besides those always left out, such as <c>docs/archive</c> or <c>*.generated.cs</c>.</param>
/// <param name="Scripted">Read a small made-up repository for every name, without going online, for trying the app and tests.</param>
public record GitSettings(IReadOnlyList<RepositorySpec> Repositories, IReadOnlyList<string> Skip, string? Folder, bool Scripted)
{
    public const int MaxRepositories = 10;
    public const int MaxFolders = 10;

    /// <summary>The settings, or nothing when the Source is off.</summary>
    /// <exception cref="SettingsException">A repository is named in a way GitHub wouldn't know, or a setting is wrong.</exception>
    public static GitSettings? From(IConfiguration configuration)
    {
        var section = configuration.GetSection("Sources:Git");
        bool scripted = section["Scripted"]?.Trim() is { Length: > 0 } flag && (bool.TryParse(flag, out bool value) ? value : throw new SettingsException($"Sources:Git:Scripted is \"{flag}\". Set it to true or false."));
        var names = List(section, "Repositories");
        var folders = List(section, "Folders", [',', ';', '\n']);
        if (names.Count == 0 && folders.Count == 0 && !scripted)
        {
            return null;
        }

        if (names.Count == 0 && folders.Count == 0)
        {
            names = ["example/search@main"];
        }

        if (names.Count > MaxRepositories)
        {
            throw new SettingsException($"Sources:Git:Repositories names {names.Count} repositories. Lapillos reads {MaxRepositories} at most.");
        }

        if (folders.Count > MaxFolders)
        {
            throw new SettingsException($"Sources:Git:Folders names {folders.Count} folders. Lapillos reads {MaxFolders} at most.");
        }

        var problems = new List<string>();
        var repositories = new List<RepositorySpec>();
        foreach (string text in names)
        {
            int at = text.IndexOf('@');
            var name = RepositoryName.Parse(at < 0 ? text : text[..at]);
            string gitRef = at < 0 ? "HEAD" : text[(at + 1)..];
            if (name is null || name.IsLocal || !GitHubClient.IsRef(gitRef))
            {
                problems.Add($"Sources:Git:Repositories has \"{text}\". Write each as owner/repo or owner/repo@branch, such as NitroDevs/lapillos@main.");
            }
            else if (repositories.Any(r => r.Name == name))
            {
                problems.Add($"Sources:Git:Repositories names {name} twice.");
            }
            else
            {
                repositories.Add(new(name, gitRef));
            }
        }
        foreach (string text in folders)
        {
            int equals = text.IndexOf('=');
            string? path = FullPath(equals < 0 ? text : text[(equals + 1)..].Trim());
            string? own = equals < 0 ? NameOf(path) : text[..equals].Trim();
            if (path is null)
            {
                problems.Add($"Sources:Git:Folders has \"{text}\". Write each folder's full path, such as /repos/lapillos or ~/code/lapillos.");
            }
            else if (own is null || !RepositoryName.IsName(own))
            {
                problems.Add($"Sources:Git:Folders has \"{text}\", whose name can't be used. Name it before its path, as lapillos={path}, with letters, digits, dots, dashes and underscores.");
            }
            else if (repositories.Any(r => r.Name == RepositoryName.Local(own)))
            {
                problems.Add($"Sources:Git:Folders has two folders named {own}. Give one another name before its path, as {own}-2={path}.");
            }
            else
            {
                repositories.Add(new(RepositoryName.Local(own), "", path));
            }
        }
        var skip = List(section, "Skip");
        foreach (string? pattern in skip.Where(p => p.Length > 200 || p.Contains("..") || p.Any(char.IsControl)))
        {
            problems.Add($"Sources:Git:Skip has \"{pattern}\", which isn't a path. Write paths in the repository, such as docs/archive or *.generated.cs.");
        }

        if (problems.Count > 0)
        {
            throw new SettingsException(problems);
        }

        return new(repositories, skip, section["Folder"]?.Trim() is { Length: > 0 } folder ? folder : null, scripted);
    }

    /// <summary>A list setting, given as a list or as one value with commas, or with the separators given.</summary>
    private static List<string> List(IConfigurationSection section, string key, char[]? separators = null)
    {
        var list = section.GetSection(key).GetChildren().Select(c => c.Value).OfType<string>().ToList();
        if (section[key] is { } joined)
        {
            list.Add(joined);
        }

        return [.. list.SelectMany(v => v.Split(separators ?? [',', ' ', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))];
    }

    /// <summary>A folder's full path, with <c>~</c> at the start for the home folder, or nothing when it isn't a full path.</summary>
    private static string? FullPath(string text)
    {
        if (text.Length is 0 or > 1_000 || text.Any(char.IsControl))
        {
            return null;
        }

        if (text == "~" || text.StartsWith("~/", StringComparison.Ordinal))
        {
            text = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + text[1..];
        }

        return Path.IsPathFullyQualified(text) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(text)) : null;
    }

    /// <summary>A folder's own name, as a name may be written, or nothing when it can't be made one.</summary>
    private static string? NameOf(string? path)
    {
        if (path is null)
        {
            return null;
        }

        string name = new string([.. Path.GetFileName(path).Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '-')]).Trim('-', '.');
        return name.Length is > 0 and <= 100 ? name : null;
    }
}

/// <summary>How far one repository's index is.</summary>
public enum RepositoryStatus
{
    /// <summary>Not read yet: the server has just started, and it is next.</summary>
    Waiting,
    /// <summary>Being downloaded and read. Journeys use the index read before, if there is one.</summary>
    Indexing,
    Ready,
    /// <summary>Couldn't be read. Journeys use the index read before, if there is one.</summary>
    Failed,
}

/// <summary>One repository or local folder, as the app shows it.</summary>
/// <param name="Ref">The branch, tag or commit named in the settings, or for a local clone the branch checked out. Empty for a plain folder.</param>
/// <param name="Commit">The commit its index was read at. Empty until it is first read, and for a local folder that isn't a git clone.</param>
/// <param name="Problem">Why the last update failed, in words for the reader. Empty when it didn't.</param>
/// <param name="Link">Its page on GitHub. Empty for a local folder.</param>
/// <param name="Local">It is a folder on the server's disk.</param>
/// <param name="Path">Where a local folder is on the server's disk. Empty for a GitHub repository.</param>
public record RepositoryView(
    string Id, string Name, string Ref, RepositoryStatus Status, string? Commit, DateTime? IndexedAt, int Files, bool Capped,
    string? Problem, string? Link, bool Local = false, string? Path = null);

/// <summary>
/// Keeps an index of each repository and local folder in the settings, read once per commit, or for a local folder once
/// per fingerprint of its files. At start it opens the indexes it read before, then asks GitHub which commit each ref is
/// at, and scans each folder, and reads any that changed, one at a time. A repository GitHub can't be reached for, or a
/// folder that can't be opened, keeps the index it had. An update can be asked for, at most once a minute for each.
/// </summary>
public sealed class RepositoryLibrary(GitSettings settings, IGitHub github, string folder, ILogger<RepositoryLibrary> log)
    : BackgroundService
{
    public static readonly TimeSpan UpdateGap = TimeSpan.FromMinutes(1);

    private sealed class State(RepositorySpec spec)
    {
        public RepositorySpec Spec { get; } = spec;
        public RepositoryIndex? Index;
        public RepositoryStatus Status = RepositoryStatus.Waiting;
        public string? Problem;
        public DateTime? LastAsked;
    }

    private readonly Dictionary<RepositoryName, State> states = settings.Repositories.ToDictionary(r => r.Name, r => new State(r));
    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly ConcurrentQueue<RepositoryName> _asked = new();
    private readonly SemaphoreSlim wake = new(0);
    private readonly Lock _lock = new();

    public IReadOnlyList<RepositorySpec> Repositories => settings.Repositories;

    /// <summary>The repositories whose index can be read now, in the settings' order.</summary>
    public IReadOnlyList<RepositoryIndex> Ready
    {
        get
        {
            lock (_lock)
            {
                return [.. settings.Repositories.Select(r => states[r.Name].Index).OfType<RepositoryIndex>()];
            }
        }
    }

    public RepositoryIndex? IndexOf(RepositoryName name)
    {
        lock (_lock)
        {
            return states.GetValueOrDefault(name)?.Index;
        }
    }

    public IReadOnlyList<RepositoryView> Views()
    {
        lock (_lock)
        {
            return [.. settings.Repositories.Select(r =>
            {
                var s = states[r.Name];
                bool local = r.Folder is not null;
                return new RepositoryView(r.Name.ToString(), r.Name.Repo, local ? s.Index?.Branch ?? "" : r.Ref, s.Status,
                    s.Index is { HasCommit: true } i ? i.Commit : null, s.Index?.IndexedAt, s.Index?.Files ?? 0, s.Index?.Capped ?? false,
                    s.Problem, local ? null : $"https://{GitRepositorySource.Host}/{r.Name}", local, r.Folder);
            })];
        }
    }

    public enum Asked { Started, NotListed, TooSoon, Running }

    /// <summary>Asks for a repository to be read again if its ref has moved.</summary>
    public Asked AskUpdate(RepositoryName name, DateTime now)
    {
        lock (_lock)
        {
            if (!states.TryGetValue(name, out var state))
            {
                return Asked.NotListed;
            }

            if (state.Status is RepositoryStatus.Indexing or RepositoryStatus.Waiting)
            {
                return Asked.Running;
            }

            if (state.LastAsked is { } last && now - last < UpdateGap)
            {
                return Asked.TooSoon;
            }

            state.LastAsked = now;
            state.Status = RepositoryStatus.Waiting;
        }
        _asked.Enqueue(name);
        wake.Release();
        return Asked.Started;
    }

    /// <summary>Opens the indexes read before, so that journeys can use them while GitHub is asked about each.</summary>
    public override async Task StartAsync(CancellationToken ct)
    {
        Directory.CreateDirectory(folder);
        foreach (var name in settings.Repositories.Select(spec => spec.Name))
        {
            foreach (string stale in Directory.EnumerateFiles(folder, $"{Prefix(name)}*.building"))
            {
                TryDelete(stale);
            }

            string? newest = Directory.EnumerateFiles(folder, $"{Prefix(name)}*.sqlite")
                .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
            if (newest is null)
            {
                continue;
            }

            try
            {
                var index = new RepositoryIndex(newest);
                if (index.Repository == name)
                {
                    lock (_lock)
                    {
                        states[name].Index = index;
                    }
                }
            }
            catch (Exception e)
            {
                log.LogWarning("Couldn't open the index of {Repository} read before, so it will be read again: {Reason}", name, e.Message);
            }
        }
        await base.StartAsync(ct);
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        foreach (var spec in settings.Repositories)
        {
            await UpdateAsync(spec, ct);
        }

        while (!ct.IsCancellationRequested)
        {
            await wake.WaitAsync(ct);
            if (_asked.TryDequeue(out var name) && states.TryGetValue(name, out var state))
            {
                await UpdateAsync(state.Spec, ct);
            }
        }
    }

    /// <summary>
    /// Reads one repository again if its ref is at another commit than its index, or one folder if its files changed.
    /// Never throws but when stopping.
    /// </summary>
    public async Task UpdateAsync(RepositorySpec spec, CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        var state = states[spec.Name];
        string building = "";
        try
        {
            long started = Stopwatch.GetTimestamp();
            IndexSummary summary;
            string file, version;
            if (spec.Folder is { } folderPath)
            {
                // A scan reads the disk without waiting on anything, so it runs apart from the server's start.
                var scan = await Task.Run(() => LocalFolder.Scan(folderPath, settings.Skip, ct), ct);
                await CheckOnGitHubAsync(spec.Name, scan, ct);
                if (state.Index?.Fingerprint == scan.Fingerprint)
                {
                    lock (_lock)
                    {
                        (state.Status, state.Problem) = (RepositoryStatus.Ready, null);
                    }

                    return;
                }
                lock (_lock)
                {
                    state.Status = RepositoryStatus.Indexing;
                }

                (file, version) = (Path.Combine(folder, $"{Prefix(spec.Name)}{scan.Fingerprint[..40]}.sqlite"), scan.Version);
                building = file + ".building";
                string into = building;
                summary = await Task.Run(() => RepositoryIndexer.BuildAsync(scan, into, spec.Name, ct), ct);
            }
            else
            {
                version = await github.CommitOfAsync(spec.Name, spec.Ref, ct);
                if (state.Index?.Commit == version)
                {
                    lock (_lock)
                    {
                        (state.Status, state.Problem) = (RepositoryStatus.Ready, null);
                    }

                    return;
                }
                lock (_lock)
                {
                    state.Status = RepositoryStatus.Indexing;
                }

                file = Path.Combine(folder, $"{Prefix(spec.Name)}{version}.sqlite");
                building = file + ".building";
                await using var archive = await github.ArchiveAsync(spec.Name, version, ct);
                summary = await RepositoryIndexer.BuildAsync(archive, building, spec.Name, version, settings.Skip, ct);
            }
            File.Move(building, file, overwrite: true);
            var index = new RepositoryIndex(file);
            lock (_lock)
            {
                (state.Index, state.Status, state.Problem) = (index, RepositoryStatus.Ready, null);
            }

            foreach (string? other in Directory.EnumerateFiles(folder, $"{Prefix(spec.Name)}*.sqlite").Where(f => f != file))
            {
                TryDelete(other);
            }

            log.LogInformation("Read {Repository} at {Version}: {Files} files, {Skipped} left out{Capped}, in {Elapsed:0} s",
                spec.Name, version[..7], summary.Files, summary.Skipped, summary.Capped ? ", stopped at the cap" : "",
                Stopwatch.GetElapsedTime(started).TotalSeconds);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            if (building.Length > 0)
            {
                TryDelete(building);
            }

            string problem = e switch
            {
                LocalFolderException l => l.Message,
                _ when spec.Folder is not null => "The folder couldn't be read.",
                GitHubException { NotFound: true } => $"GitHub has no public repository {spec.Name} with \"{spec.Ref}\" in it.",
                GitHubException { Limited: true } => "GitHub has been asked too often from this server lately. Try again in an hour.",
                GitHubException g => g.Message,
                HttpRequestException or TaskCanceledException => "GitHub couldn't be reached.",
                _ => "The repository couldn't be read.",
            };
            log.LogWarning(e, "Couldn't read {Repository}: {Problem}", spec, problem);
            lock (_lock)
            {
                (state.Status, state.Problem) = (RepositoryStatus.Failed, problem);
            }
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>
    /// For a local folder that is a clone of a public GitHub repository, asks GitHub whether it has the commit checked out,
    /// and compares each file read with the commit's, so that a Passage from the folder can link to GitHub, with its lines
    /// only where the file is the same there. One request each time the folder is read or an update is asked for, so a
    /// commit pushed after the server started is found at the next update. Never throws but when stopping.
    /// </summary>
    private async Task CheckOnGitHubAsync(RepositoryName folder, FolderScan scan, CancellationToken ct)
    {
        if (scan.GitHub is not { } remote || scan.Head is not { } head)
        {
            LocalClones.Forget(folder);
            return;
        }

        try
        {
            if (await github.TreeAsync(remote, head, ct) is not { } tree)
            {
                LocalClones.Forget(folder);
                return;
            }

            var (onGitHub, same) = await Task.Run(() =>
            {
                var there = new HashSet<string>(StringComparer.Ordinal);
                var unchanged = new HashSet<string>(StringComparer.Ordinal);
                foreach (var file in scan.Files)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!tree.Blobs.TryGetValue(file.Path, out string? id))
                    {
                        continue;
                    }

                    there.Add(file.Path);
                    if (LocalFolder.BlobIdsOf(file.FullPath) is var (asIs, withLf) && (asIs == id || withLf == id))
                    {
                        unchanged.Add(file.Path);
                    }
                }
                return (there, unchanged);
            }, ct);
            LocalClones.Set(folder, new LocalClone(remote, head, onGitHub, same));
            log.LogInformation(
                "{Folder} is a clone of {GitHub} at {Commit}, which GitHub has: its passages link there, {Same} of its {Files} files with their lines",
                folder, remote, head[..7], same.Count, scan.Files.Count);
        }
        catch (GitHubException e) when (e.NotFound)
        {
            LocalClones.Forget(folder);
            log.LogInformation("{Folder} is a clone of {GitHub}, but GitHub hasn't commit {Commit}, so its passages don't link there until it is pushed",
                folder, remote, head[..7]);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            LocalClones.Forget(folder);
            log.LogWarning("Couldn't ask GitHub about {GitHub} for {Folder}, so its passages don't link there: {Reason}", remote, folder, e.Message);
        }
    }

    private static string Prefix(RepositoryName name) => $"{name.Owner}~{name.Repo}~".ToLowerInvariant();

    private void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (IOException e)
        {
            log.LogWarning("Couldn't delete {File}: {Reason}", file, e.Message);
        }
    }
}

/// <summary>A local clone whose commit GitHub has, and which of the files read from it are there, and the same there.</summary>
/// <param name="GitHub">The repository the clone's origin remote names.</param>
/// <param name="Commit">The commit checked out, which GitHub has.</param>
/// <param name="OnGitHub">The files read from the folder that the commit has on GitHub.</param>
/// <param name="SameOnGitHub">Of those, the ones whose content on disk is the commit's, so that their lines match.</param>
public sealed record LocalClone(
    RepositoryName GitHub, string Commit, IReadOnlySet<string> OnGitHub, IReadOnlySet<string> SameOnGitHub)
{
    public bool Has(string path) => OnGitHub.Contains(path);
    public bool Same(string path) => SameOnGitHub.Contains(path);
}

/// <summary>
/// The local folders that are clones of a public GitHub repository at a commit GitHub has, so that a Passage read from one
/// can link to the file on GitHub when it is shown. Kept for the whole server, since links are built where Passages are
/// shown, from the Passage alone. A folder is known here only after <see cref="RepositoryLibrary"/> has checked it with
/// GitHub, and is forgotten when a check fails or finds the commit isn't there, as when it hasn't been pushed.
/// </summary>
public static class LocalClones
{
    private static readonly ConcurrentDictionary<RepositoryName, LocalClone> Known = new();

    public static LocalClone? Find(RepositoryName folder) => Known.GetValueOrDefault(folder);

    public static void Set(RepositoryName folder, LocalClone clone) => Known[folder] = clone;

    public static void Forget(RepositoryName folder) => Known.TryRemove(folder, out _);
}

/// <summary>
/// Public GitHub repositories, each read at one commit, and local folders, each read as it is on disk, into an index the
/// server searches itself. As a complement, it
/// gives the pieces of code and documentation that best match a Concept. To explore, it lists each repository's projects,
/// dependencies, public types and features, found without AI, and a journey can start from any of them; topics the model
/// suggests that name one of them are tied to it, so that the repository backs each with where it is used.
/// </summary>
public sealed partial class GitRepositorySource(RepositoryLibrary library) : IExplorableSource
{
    public const string Id = "git";
    public const string Host = "github.com";

    public const int MaxPassages = 6;
    public const int MaxCharacters = 12_000;
    public const int MaxPassageCharacters = 3_000;
    private const int MaxListed = 60;

    public static SourceManifest Manifest { get; } = new(
        Id, "Code repositories", "source code and documentation in code repositories, each read at one commit or as it is on disk",
        [SourceRole.Complements, SourceRole.Explorable], [Presentation.Code, Presentation.Prose], [Host], [],
        new(DataKind.Public, ToModel.Text, SourceHosting.Anywhere), "Code and documentation from code repositories.",
        TimeSpan.FromSeconds(3), Concurrency: 4)
    {
        Link = LinkOf,
        IsItemKey = key => Split(key) is not null,
        // A local folder is the reader's own, as their Zotero library is, so its text can be left out of an export.
        PersonalItem = key => Split(key)?.Repository.IsLocal == true,
        // Agents clone a public repository themselves, so they reach only the folders on the server's disk (ADR 0019).
        Agents = new(PerMinute: null, Items: key => Split(key)?.Repository.IsLocal == true),
        // Models tend to cite prose and pass over code that shows the same thing, so they are told code counts as evidence.
        CitingNote = """
            Passages of source code are evidence too. Where a sentence says what a type, method, setting or package does,
            how parts fit together or in what order things happen, and a code passage shows it, cite that passage, even
            when the sentence explains it in general words and not by the code's own names.
            """,
        PromptLabel = p => p.Byline is null ? p.Title : $"{p.Byline}: {p.Title}{(p.Heading is null ? "" : $", {p.Heading}")}",
        LegacyName = "Git",
    };

    SourceManifest ISource.Manifest => Manifest;

    /// <summary>A full item key: the repository, then its own key, such as <c>NitroDevs/lapillos:project:src/Lapillos/Lapillos.csproj</c>.</summary>
    public static string KeyOf(RepositoryName repository, string local) => local.Length == 0 ? repository.ToString() : $"{repository}:{local}";

    /// <summary>The repository and its own key in a full item key, or nothing when it isn't one.</summary>
    public static (RepositoryName Repository, string Local)? Split(string? key)
    {
        if (key is null || key.Length > 1_000 || key.Any(char.IsControl))
        {
            return null;
        }

        int colon = key.IndexOf(':');
        var name = RepositoryName.Parse(colon < 0 ? key : key[..colon]);
        if (name is null)
        {
            return null;
        }

        string local = colon < 0 ? "" : key[(colon + 1)..];
        return colon >= 0 && local.Length == 0 ? null : (name, local);
    }

    /// <summary>Whether a Passage's key and version are ones this Source gives, for a journey read from a file.</summary>
    public static bool IsPassage(string? itemKey, string? locator) =>
        Split(itemKey) is not null && locator is not null && Locator().IsMatch(locator);

    /// <summary>
    /// A Passage's page on GitHub at its commit, built from its key and version, never from its text. For a local folder's,
    /// only while <see cref="LocalClones"/> knows the folder as a clone whose commit is on GitHub: see there.
    /// </summary>
    public static string? LinkOf(Passage p)
    {
        if (Split(p.ItemKey) is not var (repository, local) || p.Locator is null
            || Locator().Match(p.Locator) is not { Success: true } m)
        {
            return null;
        }

        string commit = m.Groups[1].Value;
        // A local clone's Passage leads to GitHub only while the clone is known to be at that commit there, and with its
        // lines only while the file is on GitHub as it is on disk.
        var clone = repository.IsLocal ? LocalClones.Find(repository) : null;
        if (repository.IsLocal && (clone is null || clone.Commit != commit))
        {
            return null;
        }

        var (owner, repo) = clone is null ? (repository.Owner, repository.Repo) : (clone.GitHub.Owner, clone.GitHub.Repo);
        string root = $"https://{Host}/{owner}/{repo}";
        if (local.StartsWith("file:", StringComparison.Ordinal) && RepositoryIndexer.PathOf("x/" + local[5..]) is { } path)
        {
            if (clone is not null && !clone.Has(path))
            {
                return null;
            }

            bool lines = m.Groups[2].Success && (clone is null || clone.Same(path));
            return $"{root}/blob/{commit}/{Escape(path)}" + (lines ? $"#L{m.Groups[2].Value}-L{m.Groups[3].Value}" : "");
        }

        if (local.StartsWith("folder:", StringComparison.Ordinal) && RepositoryIndexer.PathOf("x/" + local[7..]) is { } folder)
        {
            return $"{root}/tree/{commit}/{Escape(folder)}";
        }

        return $"{root}/tree/{commit}";
    }

    private static string Escape(string path) => string.Join('/', path.Split('/').Select(Uri.EscapeDataString));

    [GeneratedRegex("^([0-9a-f]{40})(?::([0-9]{1,7})-([0-9]{1,7}))?$")]
    private static partial Regex Locator();

    public Task<SourceFinding> FindAsync(SourceQuery query, CancellationToken ct)
    {
        int budget = Math.Min(query.MaxCharacters, MaxCharacters);
        var found = new List<Passage>();
        var anchor = query.AnchorKey is { } a && Split(a) is var (anchored, local) ? (anchored, local) : ((RepositoryName, string)?)null;
        var scope = Split(query.ScopeKey)?.Repository ?? anchor?.Item1;
        var indexes = library.Ready
            .Where(i => (scope is null || i.Repository == scope) && query.Reaches?.Invoke(KeyOf(i.Repository, "")) != false).ToList();
        if (indexes.Count == 0)
        {
            return Task.FromResult(new SourceFinding([]));
        }

        var now = DateTime.UtcNow;
        if (anchor is var (repository, item) && library.IndexOf(repository) is { } index)
        {
            foreach (var passage in ItemPassages(index, item, now))
            {
                Add(found, passage, budget / (query.Question is null ? 1 : 2));
            }

            if (query.Question is null)
            {
                return Task.FromResult(new SourceFinding(Numbered(found)));
            }
        }

        string words = query.Question is null ? query.Concept : $"{query.Concept} {query.Question}";
        string? within = anchor is var (_, l) && FolderOf(l) is { } folder ? folder : null;
        var hits = indexes.SelectMany(i =>
                (within is null ? [] : i.Search(words, MaxPassages, within)).Concat(i.Search(words, MaxPassages)).Select(h => (i, h)))
            .DistinctBy(x => (x.i.Repository, x.h.Path, x.h.StartLine))
            .Take(MaxPassages * 2);
        foreach (var (i, hit) in hits)
        {
            Add(found, Chunk(i, hit.Path, hit.StartLine, hit.EndLine, hit.Text, now), budget);
        }

        return Task.FromResult(new SourceFinding(Numbered(found)));
    }

    private static List<Passage> Numbered(List<Passage> found) => [.. found.Take(MaxPassages).Select((p, i) => p.Numbered(i + 1))];

    private static void Add(List<Passage> found, Passage passage, int budget)
    {
        if (found.Count >= MaxPassages || found.Sum(p => p.Text.Length) + passage.Text.Length > budget)
        {
            return;
        }

        if (found.Any(p => p.ItemKey == passage.ItemKey && p.Locator == passage.Locator))
        {
            return;
        }

        found.Add(passage);
    }

    private static string? FolderOf(string local) => local switch
    {
        _ when local.StartsWith("folder:", StringComparison.Ordinal) => local[7..],
        _ when local.StartsWith("project:", StringComparison.Ordinal) && local.LastIndexOf('/') is var s and > 8 => local[8..s],
        _ => null,
    };

    /// <summary>Lines of a file as a Code Passage, cut to fit.</summary>
    private static Passage Chunk(RepositoryIndex index, string path, int from, int to, string text, DateTime now)
    {
        if (text.Length > MaxPassageCharacters)
        {
            string kept = text[..MaxPassageCharacters];
            kept = kept[..Math.Max(kept.LastIndexOf('\n'), 1)];
            to = from + kept.Count(c => c == '\n');
            text = kept;
        }
        return new Passage(0, path, $"Lines {from} to {to}", text, $"{index.Commit}:{from}-{to}", now)
        {
            SourceId = Id,
            ItemKey = KeyOf(index.Repository, $"file:{path}"),
            Byline = index.Label,
            Handle = $"{path}:{from}-{to}",
            Presentation = Presentation.Code,
        };
    }

    private static Passage? Lines(RepositoryIndex index, string path, int from, int to, DateTime now) =>
        index.Lines(path, from, to) is var (text, _, _) && !string.IsNullOrWhiteSpace(text)
            ? Chunk(index, path, Math.Max(from, 1), to, text, now)
            : null;

    /// <summary>What the server itself writes about an item, from the outline, as a Prose Passage.</summary>
    private static Passage Summary(RepositoryIndex index, string local, string title, string text, DateTime now) =>
        new(0, title, null, text, index.Commit, now)
        {
            SourceId = Id,
            ItemKey = KeyOf(index.Repository, local),
            Byline = index.Label,
            Presentation = Presentation.Prose,
        };

    /// <summary>The Passages that show one item: its own lines, what it is listed with, and where it is used.</summary>
    public static IEnumerable<Passage> ItemPassages(RepositoryIndex index, string local, DateTime now)
    {
        string kind = local.Split(':')[0];
        var item = index.Item(local);
        switch (kind)
        {
            case "" or "group":
                var groups = local.Length == 0 ? index.Children("") : [.. index.Item(local) is { } g ? [g] : Array.Empty<OutlineItem>()];
                var text = new StringBuilder();
                if (local.Length == 0)
                {
                    text.AppendLine($"{(index.Repository.IsLocal ? index.Label : $"{index.Repository} at commit {index.Commit[..7]}")}: {index.Files} files read.");
                }

                foreach (var group in groups)
                {
                    var children = index.Children(group.Key, MaxListed);
                    text.AppendLine($"{group.Name} ({group.Detail}): {string.Join(", ", children.Select(c => c.Detail is null || c.Kind is RepositoryItemKind.Type or RepositoryItemKind.Folder ? c.Name : $"{c.Name} ({c.Detail})"))}.");
                }
                yield return Summary(index, local, local.Length == 0 ? index.Repository.ToString() : groups.FirstOrDefault()?.Name ?? local, text.ToString().Trim(), now);
                if (local.Length == 0 && Lines(index, "README.md", 1, 60, now) is { } readme)
                {
                    yield return readme;
                }

                break;

            case "project" when item?.Path is { } path:
                var uses = index.LinksFrom(local);
                if (uses.Count > 0)
                {
                    yield return Summary(index, local, item.Name,
                        $"{item.Name}, {item.Detail}, uses: " + string.Join(", ", uses.Take(MaxListed).Select(u =>
                            (index.Item(u.To)?.Name ?? u.To) + (u.Detail is null ? "" : $" {u.Detail}"))) + ".", now);
                }

                if (Lines(index, path, 1, 60, now) is { } project)
                {
                    yield return project;
                }

                string folder = path.Contains('/') ? path[..path.LastIndexOf('/')] : "";
                if (Lines(index, folder.Length == 0 ? "README.md" : $"{folder}/README.md", 1, 40, now) is { } projectReadme)
                {
                    yield return projectReadme;
                }

                break;

            case "dependency" when item is not null:
                var users = index.LinksTo(local);
                yield return Summary(index, local, item.Name,
                    $"{item.Name} ({item.Detail}) is used by " + (users.Count == 0 ? "no project the outline found" : string.Join(", ",
                        users.Take(MaxListed).Select(u => (index.Item(u.From)?.Name ?? u.From) + (u.Detail is null ? "" : $" at {u.Detail}")))) + ".", now);
                foreach (var use in users.Take(2))
                {
                    if (Lines(index, use.Path, use.Line - 2, use.Line + 2, now) is { } declared)
                    {
                        yield return declared;
                    }
                }

                foreach (var hit in index.Search(item.Name, 3).Where(h => !users.Any(u => u.Path == h.Path)))
                {
                    yield return Chunk(index, hit.Path, hit.StartLine, hit.EndLine, hit.Text, now);
                }

                break;

            case "type" when item?.Path is { } path:
                if (Lines(index, path, item.Line ?? 1, (item.Line ?? 1) + 40, now) is { } definition)
                {
                    yield return definition;
                }

                foreach (var hit in index.Search(item.Name, 3, notIn: path))
                {
                    yield return Chunk(index, hit.Path, hit.StartLine, hit.EndLine, hit.Text, now);
                }

                break;

            case "folder":
                string folderPath = local[7..];
                if (!index.HasFolder(folderPath))
                {
                    break;
                }

                var listing = index.Listing(folderPath, MaxListed);
                yield return Summary(index, local, folderPath,
                    $"{folderPath} holds: " + string.Join(", ", listing.Select(e => e.Path[(e.Path.LastIndexOf('/') + 1)..] + (e.IsFolder ? "/" : ""))) + ".", now);
                if (Lines(index, $"{folderPath}/README.md", 1, 60, now) is { } folderReadme)
                {
                    yield return folderReadme;
                }

                break;

            case "doc" when item?.Path is { } path:
                int start = item.Line ?? 1;
                string[] lines = index.Lines(path, start, start + 80)?.Text.Split('\n') ?? [];
                int end = Array.FindIndex(lines, 1, l => l.StartsWith("## ", StringComparison.Ordinal));
                if (Lines(index, path, start, start + (end < 0 ? lines.Length : end) - 1, now) is { } section)
                {
                    yield return section;
                }

                break;

            case "file":
                if (Lines(index, local[5..], 1, 60, now) is { } file)
                {
                    yield return file;
                }

                break;
            default:
                break;
        }
    }

    public Task<IReadOnlyList<SourceItem>> ChildrenAsync(string? parentKey, CancellationToken ct)
    {
        if (parentKey is null)
        {
            return Task.FromResult<IReadOnlyList<SourceItem>>([.. library.Ready.Select(i => RepositoryItem(i))]);
        }

        if (Split(parentKey) is not var (repository, local) || library.IndexOf(repository) is not { } index)
        {
            return Task.FromResult<IReadOnlyList<SourceItem>>([]);
        }

        if (local.StartsWith("folder:", StringComparison.Ordinal) || (local.Length > 0 && index.Item(local)?.Kind == RepositoryItemKind.Folder))
        {
            string folder = local[7..];
            return Task.FromResult<IReadOnlyList<SourceItem>>([.. index.Listing(folder).Select(e => e.IsFolder
                ? View(index, new OutlineItem($"folder:{e.Path}", RepositoryItemKind.Folder, e.Path[(e.Path.LastIndexOf('/') + 1)..], local, e.Path, e.Path, null))
                : View(index, new OutlineItem($"file:{e.Path}", RepositoryItemKind.File, e.Path[(e.Path.LastIndexOf('/') + 1)..], local, CodeLanguage.Of(e.Path), e.Path, 1)))]);
        }
        return Task.FromResult<IReadOnlyList<SourceItem>>([.. index.Children(local).Select(i => View(index, i))]);
    }

    public Task<SourceItem?> ItemAsync(string key, CancellationToken ct)
    {
        if (Split(key) is not var (repository, local) || library.IndexOf(repository) is not { } index)
        {
            return Task.FromResult<SourceItem?>(null);
        }

        return Task.FromResult(Find(index, local) is { } item ? (local.Length == 0 ? RepositoryItem(index) : View(index, item)) : null);
    }

    /// <summary>
    /// The items that names match, in the repository given or, without one, in every repository ready now, for tying a
    /// journey's topics to the code. A name matches an item named the same, or else one whose run-together words it
    /// spells out (see <see cref="RepositoryIndex.Named"/>).
    /// </summary>
    public Task<IReadOnlyDictionary<string, SourceItem>> MatchAsync(string? scopeKey, IEnumerable<string> names, CancellationToken ct) =>
        Task.FromResult(Match(scopeKey, names));

    private IReadOnlyDictionary<string, SourceItem> Match(string? scopeKey, IEnumerable<string> names)
    {
        var found = new Dictionary<string, SourceItem>(StringComparer.OrdinalIgnoreCase);
        IEnumerable<RepositoryIndex> indexes = scopeKey is null ? library.Ready
            : Split(scopeKey) is var (repository, _) && library.IndexOf(repository) is { } one ? [one]
            : [];
        var asked = names.ToList();
        foreach (var index in indexes)
        {
            foreach (var (name, item) in index.Named(asked).OrderBy(m => m.Item.Kind == RepositoryItemKind.Type ? 1 : 0))
            {
                found.TryAdd(name, View(index, item));
            }
        }

        return found;
    }

    /// <summary>
    /// The items next to one that the model may suggest as topics: a project's dependencies, a dependency's projects, and
    /// otherwise the repository's projects and dependencies.
    /// </summary>
    public Task<IReadOnlyList<SourceItem>> NeighboursAsync(string key, CancellationToken ct) => Task.FromResult(Neighbours(key));

    private IReadOnlyList<SourceItem> Neighbours(string key)
    {
        if (Split(key) is not var (repository, local) || library.IndexOf(repository) is not { } index)
        {
            return [];
        }

        var near = local.Split(':')[0] switch
        {
            "project" => index.LinksFrom(local).Select(l => index.Item(l.To)),
            "dependency" => index.LinksTo(local).Select(l => index.Item(l.From)),
            _ => [],
        };
        return [.. near.OfType<OutlineItem>()
            .Concat(index.Children(OutlineBuilder.Projects, 20))
            .Concat(index.Children(OutlineBuilder.Dependencies, 40).Where(d => !RepositoryIndexer.IsAside(d.Path)))
            .DistinctBy(i => i.Key).Take(40).Select(i => View(index, i))];
    }

    private static OutlineItem? Find(RepositoryIndex index, string local)
    {
        if (local.Length == 0)
        {
            return new OutlineItem("", RepositoryItemKind.Repository, index.Repository.Repo, "", null, null, null);
        }

        if (local.StartsWith("file:", StringComparison.Ordinal))
        {
            return index.HasFile(local[5..]) ? new OutlineItem(local, RepositoryItemKind.File, local[(local.LastIndexOf('/') + 1)..].Replace("file:", ""), "", CodeLanguage.Of(local), local[5..], 1) : null;
        }

        if (local.StartsWith("folder:", StringComparison.Ordinal) && index.Item(local) is null)
        {
            return index.HasFolder(local[7..]) ? new OutlineItem(local, RepositoryItemKind.Folder, local[(local.LastIndexOf('/') + 1)..].Replace("folder:", ""), "", local[7..], local[7..], null) : null;
        }

        return index.Item(local);
    }

    private static SourceItem RepositoryItem(RepositoryIndex index) => new(
        index.Repository.ToString(), index.Repository.Repo, "repository", index.Label, true,
        index.Repository.IsLocal ? null : $"https://{Host}/{index.Repository}/tree/{index.Commit}", null, null);

    private static SourceItem View(RepositoryIndex index, OutlineItem item)
    {
        string key = KeyOf(index.Repository, item.Key);
        string? link = item.Path is null ? null : LinkOf(new Passage(0, "", null, "",
            item.Kind == RepositoryItemKind.Folder ? index.Commit : item.Line is { } line ? $"{index.Commit}:{line}-{line}" : index.Commit, DateTime.UnixEpoch)
        {
            SourceId = Id,
            ItemKey = KeyOf(index.Repository, item.Kind == RepositoryItemKind.Folder ? $"folder:{item.Path}" : $"file:{item.Path}"),
        });
        bool hasChildren = item.Kind is RepositoryItemKind.Group or RepositoryItemKind.Folder;
        return new SourceItem(key, item.Name, item.Kind.ToString().ToLowerInvariant(), item.Detail, hasChildren, link, item.Path, item.Line);
    }
}
