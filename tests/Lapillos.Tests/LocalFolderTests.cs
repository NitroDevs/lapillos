using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lapillos.Tests;

/// <summary>Local folders and git clones as code repositories, from temporary folders made here.</summary>
public sealed class LocalFolderTests : IDisposable
{
    private static readonly RepositoryName Example = RepositoryName.Local("example");
    private const string Head = "0123456789abcdef0123456789abcdef01234567";
    private readonly string temp = Path.Combine(Path.GetTempPath(), $"lapillos-local-{Guid.NewGuid()}");
    private readonly string repo;
    private readonly string indexes;

    public LocalFolderTests()
    {
        repo = Path.Combine(temp, "example");
        indexes = Path.Combine(temp, "indexes");
        Directory.CreateDirectory(repo);
        Directory.CreateDirectory(indexes);
        foreach (var (path, text) in ScriptedGitHub.Files)
        {
            Write(path, text);
        }
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        DeleteFolder(temp);
    }

    /// <summary>Deletes a folder that may hold a git clone. On Windows git makes its object files read-only, and a
    /// read-only file can't be deleted there, so the flag comes off first. Links aren't followed.</summary>
    private static void DeleteFolder(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        var everything = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 };
        foreach (var file in new DirectoryInfo(path).EnumerateFiles("*", everything))
        {
            if (file.Attributes.HasFlag(FileAttributes.ReadOnly))
            {
                file.Attributes &= ~FileAttributes.ReadOnly;
            }
        }

        Directory.Delete(path, recursive: true);
    }

    private void Write(string path, string text)
    {
        string full = Path.Combine(repo, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private async Task<RepositoryIndex> IndexAsync(IReadOnlyList<string>? skip = null)
    {
        var scan = LocalFolder.Scan(repo, skip, CancellationToken.None);
        string file = Path.Combine(indexes, $"{Guid.NewGuid()}.sqlite");
        await RepositoryIndexer.BuildAsync(scan, file, Example, CancellationToken.None);
        return new RepositoryIndex(file);
    }

    private static List<string> Paths(FolderScan scan) => [.. scan.Files.Select(f => f.Path)];

    [Fact]
    public async Task A_plain_folder_is_outlined_and_searched_as_a_repository_is()
    {
        var index = await IndexAsync();

        Assert.Equal(6, index.Files);
        Assert.Equal(["Projects", "Dependencies", "Public API", "Features"], index.Children("").Select(g => g.Name));
        Assert.Single(index.Children(OutlineBuilder.Dependencies), d => d is { Name: "Lucene.Net", Detail: "NuGet 4.8.0-beta00017" });
        Assert.Contains("src/Example/SearchService.cs", index.Search("search service", 3).Select(h => h.Path));
        Assert.Equal((Example, false, null, null), (index.Repository, index.HasCommit, index.Head, index.Branch));
        Assert.Equal(index.Fingerprint![..40], index.Commit);
        Assert.Equal("example, a local folder", index.Label);
    }

    [Fact]
    public void It_leaves_out_what_a_repository_leaves_out_and_what_gitignore_files_name()
    {
        Write("node_modules/react/index.js", "module.exports = 1;");
        Write(".env", "OPENAI_KEY=secret");
        Write("src/Example/obj/project.assets.json", "{}");
        Write("build.log", "built");
        Write("keep.log", "kept");
        Write("generated/Big.cs", "class Big {}");
        Write("web/src/generated/Api.ts", "export {}");
        Write("docs/notes.tmp", "draft");
        Write("docs/archive/old.md", "# Old");
        Write("empty.txt", "");
        Write(".gitignore", "# Logs\n*.log\n!keep.log\n/generated/\ndocs/*.tmp\n");
        Write("web/.gitignore", "src/generated\n");

        var paths = Paths(LocalFolder.Scan(repo, ["docs/archive"], CancellationToken.None));

        Assert.Contains("keep.log", paths);
        Assert.Contains(".gitignore", paths);
        Assert.Contains("web/src/App.tsx", paths);
        foreach (string? gone in new[]
                 {
                     "node_modules/react/index.js", ".env", "src/Example/obj/project.assets.json", "build.log", "generated/Big.cs",
                     "web/src/generated/Api.ts", "docs/notes.tmp", "docs/archive/old.md", "empty.txt",
                 })
        {
            Assert.DoesNotContain(gone, paths);
        }
    }

    [Theory]
    [InlineData("*.log", "a/b.log", false, true)]
    [InlineData("/build", "build", true, true)]
    [InlineData("/build", "src/build", true, false)]
    [InlineData("build/", "src/build", true, true)]
    [InlineData("build/", "src/build", false, false)]
    [InlineData("docs/*.md", "docs/a.md", false, true)]
    [InlineData("docs/*.md", "docs/x/a.md", false, false)]
    [InlineData("docs/*.md", "x/docs/a.md", false, false)]
    [InlineData("**/temp", "a/b/temp", true, true)]
    [InlineData("a/**/z", "a/z", false, true)]
    [InlineData("a/**/z", "a/b/c/z", false, true)]
    [InlineData("a/**", "a/b/c", false, true)]
    [InlineData("a/**", "a", true, false)]
    [InlineData("file?.txt", "file1.txt", false, true)]
    [InlineData("file?.txt", "file10.txt", false, false)]
    [InlineData("[Dd]ebug", "src/Debug", true, true)]
    [InlineData("[!a]x", "bx", false, true)]
    [InlineData("[!a]x", "ax", false, false)]
    [InlineData("\\#notes", "#notes", false, true)]
    [InlineData("# a comment", "# a comment", false, false)]
    [InlineData("trailing   ", "trailing", false, true)]
    public void Gitignore_patterns_match_as_git_reads_them(string pattern, string path, bool isFolder, bool ignored)
    {
        var rules = new IgnoreRules("");
        rules.Add(pattern);
        Assert.Equal(ignored, IgnoreRules.Ignored([rules], path, isFolder));
    }

    [Fact]
    public void A_deeper_gitignore_and_a_later_pattern_win()
    {
        var top = new IgnoreRules("");
        top.Add("*.cs\n!keep.cs");
        var deeper = new IgnoreRules("src");
        deeper.Add("!*.cs\nold.cs");

        Assert.True(IgnoreRules.Ignored([top, deeper], "a.cs", false));
        Assert.False(IgnoreRules.Ignored([top, deeper], "keep.cs", false));
        Assert.False(IgnoreRules.Ignored([top, deeper], "src/a.cs", false));
        Assert.True(IgnoreRules.Ignored([top, deeper], "src/old.cs", false));
        Assert.True(IgnoreRules.Ignored([top, deeper], "srcx/a.cs", false));
    }

    [FactWhenLinksCanBeMade]
    public void Links_to_folders_and_to_files_outside_are_not_followed_and_special_files_are_left_out()
    {
        string outside = Path.Combine(temp, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "secret.md"), "# Not in the repository");
        File.CreateSymbolicLink(Path.Combine(repo, "outside.md"), Path.Combine(outside, "secret.md"));
        File.CreateSymbolicLink(Path.Combine(repo, "relative.md"), "../outside/secret.md");
        Directory.CreateSymbolicLink(Path.Combine(repo, "everything"), outside);
        Directory.CreateSymbolicLink(Path.Combine(repo, "loop"), repo);
        File.CreateSymbolicLink(Path.Combine(repo, "INTRO.md"), "README.md");
        if (!OperatingSystem.IsWindows())
        {
            Process.Start("mkfifo", Path.Combine(repo, "pipe.md")).WaitForExit();
        }

        var scan = LocalFolder.Scan(repo, null, CancellationToken.None);

        var paths = Paths(scan);
        Assert.DoesNotContain("outside.md", paths);
        Assert.DoesNotContain("relative.md", paths);
        Assert.DoesNotContain(paths, p => p.StartsWith("everything/", StringComparison.Ordinal) || p.StartsWith("loop/", StringComparison.Ordinal));
        Assert.DoesNotContain("pipe.md", paths);
        var intro = Assert.Single(scan.Files, f => f.Path == "INTRO.md");
        Assert.Equal(LocalFolder.RealPath(Path.Combine(repo, "README.md")), intro.FullPath);
        Assert.Contains("# Scripted example", Encoding.UTF8.GetString(LocalFolder.Read(intro)!));
    }

    [Fact]
    public void The_fingerprint_changes_only_when_a_file_does()
    {
        var first = LocalFolder.Scan(repo, null, CancellationToken.None);
        Assert.Equal(first.Fingerprint, LocalFolder.Scan(repo, null, CancellationToken.None).Fingerprint);

        Write("src/Example/SearchOptions.cs", "namespace Example; public sealed class SearchOptions { }");
        var edited = LocalFolder.Scan(repo, null, CancellationToken.None);
        Assert.NotEqual(first.Fingerprint, edited.Fingerprint);

        Write("node_modules/x.js", "ignored");
        Assert.Equal(edited.Fingerprint, LocalFolder.Scan(repo, null, CancellationToken.None).Fingerprint);
        Write("NEW.md", "# New");
        Assert.NotEqual(edited.Fingerprint, LocalFolder.Scan(repo, null, CancellationToken.None).Fingerprint);
    }

    [Fact]
    public void A_clone_is_read_at_its_checked_out_commit_from_loose_or_packed_refs_without_running_git()
    {
        string git = Path.Combine(repo, ".git");
        Directory.CreateDirectory(Path.Combine(git, "refs", "heads", "feature"));
        File.WriteAllText(Path.Combine(git, "HEAD"), "ref: refs/heads/feature/search\n");
        File.WriteAllText(Path.Combine(git, "refs", "heads", "feature", "search"), Head + "\n");
        File.WriteAllText(Path.Combine(git, "config"), "[core]\n");

        var loose = LocalFolder.Scan(repo, null, CancellationToken.None);
        Assert.Equal((Head, "feature/search", Head), (loose.Head, loose.Branch, loose.Version));
        Assert.DoesNotContain(Paths(loose), p => p.StartsWith(".git/", StringComparison.Ordinal));

        File.Delete(Path.Combine(git, "refs", "heads", "feature", "search"));
        string other = new('b', 40);
        File.WriteAllText(Path.Combine(git, "packed-refs"), $"# pack-refs with: peeled fully-peeled sorted\n{other} refs/heads/feature/search\n");
        var packed = LocalFolder.Scan(repo, null, CancellationToken.None);
        Assert.Equal((other, "feature/search"), (packed.Head, packed.Branch));
        Assert.NotEqual(loose.Fingerprint, packed.Fingerprint);

        File.WriteAllText(Path.Combine(git, "HEAD"), Head);
        Assert.Equal((Head, null), (LocalFolder.Scan(repo, null, CancellationToken.None).Head, LocalFolder.Scan(repo, null, CancellationToken.None).Branch));

        File.WriteAllText(Path.Combine(git, "HEAD"), "ref: refs/../../../etc/passwd\n");
        Assert.Null(LocalFolder.Scan(repo, null, CancellationToken.None).Head);
    }

    [Fact]
    public void A_git_file_that_points_outside_the_folder_is_not_followed()
    {
        string elsewhere = Path.Combine(temp, "elsewhere.git");
        Directory.CreateDirectory(elsewhere);
        File.WriteAllText(Path.Combine(elsewhere, "HEAD"), Head);
        File.WriteAllText(Path.Combine(repo, ".git"), $"gitdir: {elsewhere}\n");

        Assert.Null(LocalFolder.Scan(repo, null, CancellationToken.None).Head);
    }

    [Fact]
    public async Task A_real_clone_gives_the_commit_git_gives_and_its_edits_not_yet_committed()
    {
        if (!GitIsThere())
        {
            return;
        }

        Git("init", "--quiet", "--initial-branch=main");
        Git("-c", "user.name=Test", "-c", "user.email=test@example.com", "add", ".");
        Git("-c", "user.name=Test", "-c", "user.email=test@example.com", "commit", "--quiet", "-m", "First");
        string commit = Git("rev-parse", "HEAD").Trim();
        Write("src/Example/SearchOptions.cs", "namespace Example; public sealed class UncommittedOptions { }");

        var index = await IndexAsync();

        Assert.Equal((commit, "main", true), (index.Commit, index.Branch, index.HasCommit));
        Assert.Equal($"example, a local folder, at {commit[..7]}", index.Label);
        Assert.Contains(index.Search("UncommittedOptions", 1), h => h.Path == "src/Example/SearchOptions.cs");

        Git("pack-refs", "--all");
        Assert.Equal(commit, LocalFolder.Scan(repo, null, CancellationToken.None).Head);
    }

    [Fact]
    public async Task The_library_reads_a_folder_again_only_when_its_files_changed_and_never_writes_there()
    {
        var before = Snapshot();
        var library = new RepositoryLibrary(new([new(Example, "", repo)], [], null, false), new ScriptedGitHub(), indexes,
            NullLogger<RepositoryLibrary>.Instance);
        var spec = library.Repositories[0];
        await library.UpdateAsync(spec, CancellationToken.None);
        var first = library.IndexOf(Example)!;

        await library.UpdateAsync(spec, CancellationToken.None);
        Assert.Same(first, library.IndexOf(Example));
        Assert.Equal(before, Snapshot());

        Write("README.md", "# Edited");
        await library.UpdateAsync(spec, CancellationToken.None);
        var second = library.IndexOf(Example)!;
        Assert.NotEqual(first.Fingerprint, second.Fingerprint);
        Assert.Single(Directory.GetFiles(indexes, "*.sqlite"));

        var view = Assert.Single(library.Views());
        Assert.Equal(("~/example", "example", RepositoryStatus.Ready, null, null, true, repo, ""),
            (view.Id, view.Name, view.Status, view.Commit, view.Link, view.Local, view.Path, view.Ref));

        Directory.Delete(repo, recursive: true);
        await library.UpdateAsync(spec, CancellationToken.None);
        view = Assert.Single(library.Views());
        Assert.Equal((RepositoryStatus.Failed, "The folder isn't there, or the server can't open it."), (view.Status, view.Problem));
        Assert.Same(second, library.IndexOf(Example));
    }

    [Fact]
    public async Task A_local_passage_has_no_link_and_its_text_is_the_readers_own()
    {
        var library = new RepositoryLibrary(new([new(Example, "", repo)], [], null, false), new ScriptedGitHub(), indexes,
            NullLogger<RepositoryLibrary>.Instance);
        await library.UpdateAsync(library.Repositories[0], CancellationToken.None);
        var source = new GitRepositorySource(library);

        var found = await source.FindAsync(new SourceQuery("Search service", null, null, 12_000), CancellationToken.None);

        var passage = found.Passages[0];
        Assert.StartsWith("~/example:file:", passage.ItemKey);
        Assert.Equal("example, a local folder", passage.Byline);
        Assert.Null(SourceCatalog.LinkOf(passage));
        Assert.True(GitRepositorySource.IsPassage(passage.ItemKey, passage.Locator));
        Assert.True(JourneyExport.PassagePart.From(passage, keepText: false).TextKeptBack);
        Assert.False(JourneyExport.PassagePart.From(new Passage(1, "README.md", null, "# Example", ScriptedGitHub.Commit, DateTime.UtcNow)
        {
            SourceId = GitRepositorySource.Id,
            ItemKey = "example/search:file:README.md",
        }, keepText: false).TextKeptBack);
        Assert.All(await source.ChildrenAsync(null, CancellationToken.None), i => Assert.Null(i.Link));
        Assert.All(await source.ChildrenAsync("~/example:folder:src", CancellationToken.None), i => Assert.Null(i.Link));
    }

    [Theory]
    [InlineData("[remote \"origin\"]\n\turl = https://github.com/Kentico/xperience-by-kentico-lucene.git\n", "Kentico/xperience-by-kentico-lucene")]
    [InlineData("[remote \"origin\"]\n\turl = git@github.com:Kentico/xperience-by-kentico-lucene.git\n", "Kentico/xperience-by-kentico-lucene")]
    [InlineData("[remote \"origin\"]\n\turl = ssh://git@github.com/NitroDevs/lapillos\n", "NitroDevs/lapillos")]
    [InlineData("[remote \"origin\"]\n\turl = https://ghp_secret@github.com/NitroDevs/lapillos.git\n", "NitroDevs/lapillos")]
    [InlineData("[remote \"upstream\"]\n\turl = https://github.com/a/b\n[remote \"origin\"]\n\turl = https://github.com/c/d\n", "c/d")]
    [InlineData("[remote \"fork\"]\n\turl = https://github.com/a/b\n", "a/b")]
    [InlineData("[remote \"origin\"]\n\turl = https://gitlab.com/a/b.git\n", null)]
    [InlineData("[remote \"origin\"]\n\turl = https://github.com.evil.example/a/b\n", null)]
    [InlineData("[remote \"origin\"]\n\turl = https://github.com/a/b/c\n", null)]
    [InlineData("[core]\n\tbare = false\n", null)]
    public void A_clones_GitHub_repository_is_read_from_its_remote_and_nothing_else_of_the_address_is_kept(string config, string? expected) =>
        Assert.Equal(expected, LocalFolder.GitHubRemote(config)?.ToString());

    [Fact]
    public void A_files_git_id_is_the_one_git_gives_its_content_with_or_without_CRLF()
    {
        // git hash-object on a file holding "hello\n".
        Assert.Equal("ce013625030ba8dba906f756967f9e9ca394464a", LocalFolder.BlobId("hello\n"u8));
        File.WriteAllText(Path.Combine(repo, "crlf.txt"), "hello\r\n");
        Assert.Equal("ce013625030ba8dba906f756967f9e9ca394464a", LocalFolder.BlobIdsOf(Path.Combine(repo, "crlf.txt"))?.WithLf);
    }

    [Fact]
    public async Task A_clone_whose_commit_GitHub_has_links_there_with_lines_only_for_files_unchanged_on_disk()
    {
        // A name of its own, since what is known about clones is kept for the whole server and other tests read folders too.
        var name = RepositoryName.Local($"clone-{Guid.NewGuid():N}");
        string git = Path.Combine(repo, ".git");
        Directory.CreateDirectory(git);
        await File.WriteAllTextAsync(Path.Combine(git, "HEAD"), Head);
        await File.WriteAllTextAsync(Path.Combine(git, "config"), "[remote \"origin\"]\n\turl = git@github.com:Kentico/xperience-by-kentico-lucene.git\n");
        var github = new TreeGitHub
        {
            Blobs = new Dictionary<string, string>
            {
                ["README.md"] = LocalFolder.BlobId(await File.ReadAllBytesAsync(Path.Combine(repo, "README.md"))),
                ["src/Example/SearchService.cs"] = new('e', 40),
            },
        };
        var library = new RepositoryLibrary(new([new(name, "", repo)], [], null, false), github, indexes,
            NullLogger<RepositoryLibrary>.Instance);

        await library.UpdateAsync(library.Repositories[0], CancellationToken.None);

        const string Root = "https://github.com/Kentico/xperience-by-kentico-lucene";
        Assert.Equal((new RepositoryName("Kentico", "xperience-by-kentico-lucene"), Head), (github.Asked, github.AskedFor));
        Assert.Equal($"{Root}/blob/{Head}/README.md#L1-L5", SourceCatalog.LinkOf(Code(name, "README.md", $"{Head}:1-5")));
        // Changed on disk since the commit: the file is there, but its lines may not be.
        Assert.Equal($"{Root}/blob/{Head}/src/Example/SearchService.cs", SourceCatalog.LinkOf(Code(name, "src/Example/SearchService.cs", $"{Head}:1-5")));
        // Not on GitHub at all, as a new file isn't.
        Assert.Null(SourceCatalog.LinkOf(Code(name, "src/Example/SearchOptions.cs", $"{Head}:1-5")));
        // Read at another commit than the one checked out now.
        Assert.Null(SourceCatalog.LinkOf(Code(name, "README.md", $"{new string('a', 40)}:1-5")));
        Assert.Equal($"{Root}/tree/{Head}", SourceCatalog.LinkOf(new Passage(1, "Root", null, "text", Head, DateTime.UtcNow)
        {
            SourceId = GitRepositorySource.Id,
            ItemKey = name.ToString(),
        }));

        // A commit GitHub hasn't, as one not pushed yet, links nowhere, and is asked about again at the next update.
        github.NotPushed = true;
        await library.UpdateAsync(library.Repositories[0], CancellationToken.None);
        Assert.Null(SourceCatalog.LinkOf(Code(name, "README.md", $"{Head}:1-5")));
        Assert.Equal(2, github.Times);

        static Passage Code(RepositoryName folder, string path, string locator) =>
            new(1, path, null, "text", locator, DateTime.UtcNow)
            {
                SourceId = GitRepositorySource.Id,
                ItemKey = GitRepositorySource.KeyOf(folder, $"file:{path}"),
            };
    }

    private sealed class TreeGitHub : IGitHub
    {
        public IReadOnlyDictionary<string, string> Blobs { get; init; } = new Dictionary<string, string>();
        public bool NotPushed { get; set; }
        public RepositoryName? Asked { get; private set; }
        public string? AskedFor { get; private set; }
        public int Times { get; private set; }

        public Task<string> CommitOfAsync(RepositoryName repository, string gitRef, CancellationToken ct) =>
            throw new GitHubException("Not asked for a folder.");

        public Task<Stream> ArchiveAsync(RepositoryName repository, string commit, CancellationToken ct) =>
            throw new GitHubException("Not asked for a folder.");

        public Task<GitHubTree?> TreeAsync(RepositoryName repository, string commit, CancellationToken ct)
        {
            (Asked, AskedFor) = (repository, commit);
            Times++;
            return NotPushed
                ? throw new GitHubException("No such commit.", notFound: true)
                : Task.FromResult<GitHubTree?>(new GitHubTree(Blobs, false));
        }
    }

    [Fact]
    public void Folders_are_named_by_their_own_names_or_by_the_names_given()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var settings = GitSettings.From(Configure(("Sources:Git:Folders", $"{repo}; lapillos=~/code/lapillos ,{temp}/My Project")))!;

        Assert.Equal(
            [(RepositoryName.Local("example"), repo), (RepositoryName.Local("lapillos"), Path.Combine(home, "code", "lapillos")),
                (RepositoryName.Local("My-Project"), Path.Combine(temp, "My Project"))],
            settings.Repositories.Select(r => (r.Name, r.Folder!)));
        Assert.Contains(GitSettings.From(Configure(("Sources:Git:Repositories", "a/b"), ("Sources:Git:Folders", repo)))!.Repositories,
            r => r.Name == new RepositoryName("a", "b"));

        Assert.Throws<SettingsException>(() => GitSettings.From(Configure(("Sources:Git:Folders", "code/lapillos"))));
        Assert.Throws<SettingsException>(() => GitSettings.From(Configure(("Sources:Git:Folders", $"{repo}, {temp}/other/example"))));
        Assert.Throws<SettingsException>(() => GitSettings.From(Configure(("Sources:Git:Folders", $"no/good={repo}"))));
        Assert.Throws<SettingsException>(() => GitSettings.From(Configure(("Sources:Git:Repositories", "~/example"))));
    }

    [Fact]
    public async Task Through_the_server_a_folder_is_browsed_and_a_journey_started_from_it_keeps_its_text_out_of_an_export_on_request()
    {
        await using var app = await RunningApp.StartAsync("--Sources:Git:Folders", $"example={repo}", "--Sources:Git:Folder", indexes);

        var view = await WaitReadyAsync(app);
        Assert.Equal(("~/example", true, JsonValueKind.Null, JsonValueKind.Null, repo),
            (view.GetProperty("id").GetString(), view.GetProperty("local").GetBoolean(), view.GetProperty("link").ValueKind,
                view.GetProperty("commit").ValueKind, view.GetProperty("path").GetString()));
        var items = await app.Client.GetFromJsonAsync<JsonElement>("/api/sources/git/items");
        Assert.Equal("~/example", items[0].GetProperty("key").GetString());
        var dependencies = await app.Client.GetFromJsonAsync<JsonElement>(
            $"/api/sources/git/items?parent={Uri.EscapeDataString("~/example:group:dependencies")}");
        Assert.Contains(dependencies.EnumerateArray(), d => d.GetProperty("name").GetString() == "Lucene.Net");
        Assert.Equal(HttpStatusCode.Accepted, (await app.Client.PostAsync("/api/sources/git/repositories/~/example/update", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.PostAsync("/api/sources/git/repositories/~/other/update", null)).StatusCode);
        await WaitReadyAsync(app);

        var journey = await (await app.Client.PostAsJsonAsync("/api/journeys",
                new { anchor = new { sourceId = "git", itemKey = "~/example:project:src/Example/Example.csproj" } }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var (id, root) = (journey.GetProperty("id").GetString(), journey.GetProperty("rootId").GetString());
        await (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null)).Content.ReadAsStringAsync();
        var sections = await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/concepts/{root}/sections");
        Assert.Contains(sections[0].GetProperty("passages").EnumerateArray(), p =>
            p.GetProperty("sourceId").GetString() == "git" && p.GetProperty("link").ValueKind == JsonValueKind.Null);

        var leftOut = await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/export?personalText=false");
        var passages = leftOut.GetProperty("concepts").EnumerateArray()
            .SelectMany(c => c.GetProperty("sections").EnumerateArray()).SelectMany(s => s.GetProperty("passages").EnumerateArray())
            .Where(p => p.GetProperty("source").GetString() == "git").ToList();
        Assert.NotEmpty(passages);
        Assert.All(passages, p => Assert.Equal(("", true), (p.GetProperty("text").GetString(), p.GetProperty("textKeptBack").GetBoolean())));
        var imported = await app.Client.PostAsync("/api/journeys/import", new StringContent(leftOut.GetRawText(), Encoding.UTF8, "application/json"));
        Assert.True(imported.IsSuccessStatusCode, await imported.Content.ReadAsStringAsync());
    }

    private static async Task<JsonElement> WaitReadyAsync(RunningApp app)
    {
        for (int i = 0; i < 100; i++)
        {
            var views = await app.Client.GetFromJsonAsync<JsonElement>("/api/sources/git/repositories");
            if (views[0].GetProperty("status").GetString() == "Ready")
            {
                return views[0];
            }

            await Task.Delay(100);
        }
        throw new TimeoutException("The folder wasn't read.");
    }

    /// <summary>Every file and folder in the repository, with when it was written, to see that reading changed nothing.</summary>
    private List<(string, long)> Snapshot() =>
        [.. Directory.EnumerateFileSystemEntries(repo, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
            .Order(StringComparer.Ordinal).Select(p => (p, File.GetLastWriteTimeUtc(p).Ticks))];

    private static bool GitIsThere()
    {
        try
        {
            using var git = Process.Start(new ProcessStartInfo("git", "--version") { RedirectStandardOutput = true })!;
            git.WaitForExit();
            return git.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Without git, the hand-made clones above still show how a clone is read.
            return false;
        }
    }

    private string Git(params string[] args)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = repo, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        using var git = Process.Start(start)!;
        string output = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        Assert.True(git.ExitCode == 0, git.StandardError.ReadToEnd());
        return output;
    }

    private static IConfiguration Configure(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))).Build();
}

/// <summary>A test that needs symbolic links, skipped where this user can't make them, as on Windows without Developer
/// Mode or admin rights.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class FactWhenLinksCanBeMadeAttribute : FactAttribute
{
    private static readonly Lazy<bool> CanMakeLinks = new(() =>
    {
        string folder = Directory.CreateTempSubdirectory("lapillos-link-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "target"), "");
            File.CreateSymbolicLink(Path.Combine(folder, "link"), "target");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    });

    public FactWhenLinksCanBeMadeAttribute()
    {
        if (!CanMakeLinks.Value)
        {
            Skip = "This user can't make symbolic links here: on Windows, turn on Developer Mode.";
        }
    }
}
