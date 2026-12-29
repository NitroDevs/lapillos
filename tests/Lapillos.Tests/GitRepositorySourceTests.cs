using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lapillos.Tests;

/// <summary>Public GitHub repositories as a Source, from archives made here. Nothing here goes online.</summary>
public sealed class GitRepositorySourceTests : IDisposable
{
    private static readonly RepositoryName Example = new("example", "search");
    private readonly string folder = Path.Combine(Path.GetTempPath(), $"lapillos-git-{Guid.NewGuid()}");

    public GitRepositorySourceTests() => Directory.CreateDirectory(folder);

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    private async Task<RepositoryIndex> IndexAsync(byte[] archive, IReadOnlyList<string>? skip = null)
    {
        string file = Path.Combine(folder, $"{Guid.NewGuid()}.sqlite");
        await RepositoryIndexer.BuildAsync(new MemoryStream(archive), file, Example, ScriptedGitHub.Commit, skip, CancellationToken.None);
        return new RepositoryIndex(file);
    }

    private Task<RepositoryIndex> ScriptedAsync() => IndexAsync(ScriptedGitHub.Archive("example-search-5c41b7e", ScriptedGitHub.Files));

    [Fact]
    public async Task It_outlines_projects_dependencies_public_types_and_features_without_ai()
    {
        var index = await ScriptedAsync();

        Assert.Equal(6, index.Files);
        Assert.Equal(["Projects", "Dependencies", "Public API", "Features"], index.Children("").Select(g => g.Name));
        Assert.Equal(["Example", "example-web"], index.Children(OutlineBuilder.Projects).Select(p => p.Name).Order(StringComparer.OrdinalIgnoreCase));
        var lucene = Assert.Single(index.Children(OutlineBuilder.Dependencies), d => d.Name == "Lucene.Net");
        Assert.Equal("NuGet 4.8.0-beta00017", lucene.Detail);
        Assert.Equal("src/Example/Example.csproj", Assert.Single(index.LinksTo(lucene.Key)).Path);
        Assert.Contains(index.Children(OutlineBuilder.Dependencies), d => d is { Name: "vite", Detail: "npm 8.0.0 (development)" });

        var service = index.Item("type:Example.SearchService")!;
        Assert.Equal(("SearchService", "class in Example", "src/Example/SearchService.cs", 7), (service.Name, service.Detail, service.Path, service.Line));
        Assert.Contains(index.Children(OutlineBuilder.Api), t => t.Name == "App" && t.Detail == "function in web/src/App.tsx");

        var features = index.Children(OutlineBuilder.Features).Select(f => (f.Kind, f.Name)).ToList();
        Assert.Contains((RepositoryItemKind.Folder, "src"), features);
        Assert.Contains((RepositoryItemKind.Document, "Searching"), features);
        Assert.Equal("doc:README.md#searching", index.Children(OutlineBuilder.Features).Single(f => f.Name == "Searching").Key);
    }

    [Fact]
    public async Task It_searches_code_by_words_and_by_the_words_inside_names()
    {
        var index = await ScriptedAsync();

        var hit = index.Search("options pattern", 3)[0];
        Assert.Contains(hit.Path, new[] { "src/Example/SearchOptions.cs", "README.md" });
        Assert.Contains("src/Example/SearchService.cs", index.Search("search service", 3).Select(h => h.Path));
        Assert.Equal("csharp", index.Search("FSDirectory", 1)[0].Language);
        Assert.Empty(index.Search("the and of", 3));
        Assert.Empty(index.Search("lucene", 3, within: "web"));
        Assert.All(index.Search("search", 6, notIn: "src/Example/SearchService.cs"), h => Assert.NotEqual("src/Example/SearchService.cs", h.Path));
    }

    [Theory]
    [InlineData("top/src/a.cs", "src/a.cs")]
    [InlineData("top/a b/ü.md", "a b/ü.md")]
    [InlineData("top/../etc/passwd", null)]
    [InlineData("top/src/../../x", null)]
    [InlineData("top//etc/passwd", null)]
    [InlineData("top/./a", null)]
    [InlineData("top/a\\b", null)]
    [InlineData("noslash", null)]
    [InlineData("top/", null)]
    public void An_entrys_path_is_read_only_when_it_stays_inside_the_repository(string name, string? path) =>
        Assert.Equal(path, RepositoryIndexer.PathOf(name));

    [Theory]
    [InlineData(".env")]
    [InlineData("config/.env.production")]
    [InlineData("deploy/id_rsa")]
    [InlineData("certs/site.pfx")]
    [InlineData("src/secrets.json")]
    [InlineData(".npmrc")]
    [InlineData("web/node_modules/react/index.js")]
    [InlineData("src/App/bin/Debug/App.dll")]
    [InlineData("src/App/obj/project.assets.json")]
    [InlineData(".git/config")]
    [InlineData("package-lock.json")]
    [InlineData("wwwroot/lib/jquery/jquery.js")]
    [InlineData("site/app.min.js")]
    [InlineData("logo.png")]
    public void Secrets_build_output_dependencies_and_binaries_are_left_out(string path) =>
        Assert.True(RepositoryIndexer.IsSkipped(path));

    [Theory]
    [InlineData(".env.example")]
    [InlineData("src/Environment.cs")]
    [InlineData("docs/build-and-deploy.md")]
    [InlineData("package.json")]
    public void Files_that_only_look_like_those_are_kept(string path) => Assert.False(RepositoryIndexer.IsSkipped(path));

    [Fact]
    public void More_paths_can_be_left_out_by_setting()
    {
        Assert.True(RepositoryIndexer.IsSkipped("docs/archive/old.md", ["docs/archive"]));
        Assert.True(RepositoryIndexer.IsSkipped("src/Models/Page.generated.cs", ["*.generated.cs"]));
        Assert.False(RepositoryIndexer.IsSkipped("docs/current.md", ["docs/archive"]));
    }

    [Fact]
    public async Task A_hostile_archive_gives_only_plain_files_inside_it()
    {
        using var gzipped = new MemoryStream();
#pragma warning disable S6966 // Written to memory: there is nothing to wait for.
        using (var gzip = new GZipStream(gzipped, CompressionLevel.Fastest, leaveOpen: true))
        using (var tar = new TarWriter(gzip, TarEntryFormat.Pax, leaveOpen: true))
        {
            void Write(string name, string text) => tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name)
            {
                DataStream = new MemoryStream(Encoding.UTF8.GetBytes(text)),
            });
            tar.WriteEntry(new PaxGlobalExtendedAttributesTarEntry(new Dictionary<string, string> { ["comment"] = "abc" }));
            Write("top/ok.md", "kept");
            Write("top/../escape.md", "escape");
            Write("/abs/path.md", "absolute");
            Write("top/.env", "SECRET=1");
            Write("top/data.bin2", "a\0b");
            Write("top/big.md", new string('x', RepositoryIndexer.MaxFileBytes + 1));
            tar.WriteEntry(new PaxTarEntry(TarEntryType.SymbolicLink, "top/link.md") { LinkName = "/etc/passwd" });
            tar.WriteEntry(new PaxTarEntry(TarEntryType.HardLink, "top/hard.md") { LinkName = "top/ok.md" });
#pragma warning restore S6966
        }

        var index = await IndexAsync(gzipped.ToArray());

        Assert.Equal(1, index.Files);
        Assert.True(index.HasFile("ok.md"));
        Assert.Equal([("ok.md", false)], index.Listing(""));
    }

    [Fact]
    public void A_project_file_with_a_dtd_or_a_reference_outside_the_repository_adds_nothing_unsafe()
    {
        var outline = new OutlineBuilder();
        outline.Read("a/A.csproj", """
            <?xml version="1.0"?>
            <!DOCTYPE p [ <!ENTITY e SYSTEM "file:///etc/passwd"> ]>
            <Project><ItemGroup><PackageReference Include="&e;" Version="1" /></ItemGroup></Project>
            """);
        outline.Read("b/B.csproj", """
            <Project>
              <ItemGroup>
                <ProjectReference Include="..\..\..\outside\X.csproj" />
                <ProjectReference Include="..\a\A.csproj" />
                <PackageReference Include="Serilog" />
              </ItemGroup>
            </Project>
            """);
        outline.Read("Directory.Packages.props", """<Project><ItemGroup><PackageVersion Include="Serilog" Version="4.2.0" /></ItemGroup></Project>""");
        outline.Finish();

        Assert.DoesNotContain(outline.Items, i => i.Key == "project:a/A.csproj");
        Assert.Equal(["dependency:nuget:serilog", "project:a/A.csproj"], outline.Links.Select(l => l.To).Order());
        Assert.Equal("NuGet 4.2.0", outline.Items.Single(i => i.Key == "dependency:nuget:serilog").Detail);
        Assert.Null(OutlineBuilder.Resolve("b", "../../x"));
    }

    [Fact]
    public void Each_passage_links_to_its_file_and_lines_at_its_commit_and_nowhere_else()
    {
        static Passage Of(string key, string locator) => new(1, "t", null, "x", locator, DateTime.UnixEpoch) { SourceId = "git", ItemKey = key };
        string commit = ScriptedGitHub.Commit;

        Assert.Equal($"https://github.com/example/search/blob/{commit}/src/A%20b.cs#L3-L9",
            SourceCatalog.LinkOf(Of("example/search:file:src/A b.cs", $"{commit}:3-9")));
        Assert.Equal($"https://github.com/example/search/tree/{commit}/src", SourceCatalog.LinkOf(Of("example/search:folder:src", commit)));
        Assert.Equal($"https://github.com/example/search/tree/{commit}", SourceCatalog.LinkOf(Of("example/search:dependency:npm:react", commit)));
        Assert.Equal($"https://github.com/example/search/tree/{commit}", SourceCatalog.LinkOf(Of("example/search:file:../../evil", commit)));
        Assert.Null(SourceCatalog.LinkOf(Of("evil.com/x:file:a", commit)));
        Assert.Null(SourceCatalog.LinkOf(Of("example/search:file:a", "main")));
        Assert.Null(SourceCatalog.LinkOf(Of("https://evil.example/a", commit)));
    }

    [Fact]
    public async Task As_a_complement_it_gives_code_passages_that_cite_their_lines()
    {
        var (source, _) = await LibraryAsync();

        var found = await source.FindAsync(new SourceQuery("Lucene", null, "search service", 12_000), CancellationToken.None);

        Assert.Null(found.Failure);
        Assert.InRange(found.Passages.Count, 1, GitRepositorySource.MaxPassages);
        var first = found.Passages[0];
        Assert.Equal((1, "git", Presentation.Code), (first.Number, first.SourceId, first.Presentation));
        Assert.StartsWith("example/search:file:", first.ItemKey);
        Assert.Equal($"example/search at {ScriptedGitHub.Commit[..7]}", first.Byline);
        Assert.StartsWith($"https://github.com/example/search/blob/{ScriptedGitHub.Commit}/", SourceCatalog.LinkOf(first));
        Assert.True(found.Passages.Sum(p => p.Text.Length) <= 12_000);
    }

    [Fact]
    public async Task A_concept_tied_to_an_item_is_written_from_that_item_and_where_it_is_used()
    {
        var (source, _) = await LibraryAsync();

        var dependency = await source.FindAsync(
            new SourceQuery("Lucene.Net", null, null, 12_000, AnchorKey: "example/search:dependency:nuget:lucene.net"), CancellationToken.None);
        Assert.Contains("used by Example at 4.8.0-beta00017", dependency.Passages[0].Text);
        Assert.Contains(dependency.Passages, p => p.Title == "src/Example/Example.csproj");
        Assert.Contains(dependency.Passages, p => p.Title == "src/Example/SearchService.cs");

        var type = await source.FindAsync(
            new SourceQuery("SearchOptions", null, null, 12_000, AnchorKey: "example/search:type:Example.SearchOptions"), CancellationToken.None);
        Assert.Equal("src/Example/SearchOptions.cs", type.Passages[0].Title);
        Assert.Contains(type.Passages, p => p.Title == "src/Example/SearchService.cs");

        var repository = await source.FindAsync(new SourceQuery("search", null, null, 12_000, AnchorKey: "example/search"), CancellationToken.None);
        Assert.StartsWith("example/search at commit 5c41b7e: 6 files read.", repository.Passages[0].Text);
    }

    [Fact]
    public async Task It_is_browsed_from_its_repositories_down_to_files()
    {
        var (source, _) = await LibraryAsync();

        var top = Assert.Single(await source.ChildrenAsync(null, CancellationToken.None));
        Assert.Equal(("example/search", "repository", true), (top.Key, top.Kind, top.HasChildren));
        var groups = await source.ChildrenAsync(top.Key, CancellationToken.None);
        Assert.Equal(["example/search:group:projects", "example/search:group:dependencies", "example/search:group:api", "example/search:group:features"],
            groups.Select(g => g.Key));
        var src = (await source.ChildrenAsync("example/search:group:features", CancellationToken.None)).Single(f => f.Name == "src");
        var inside = await source.ChildrenAsync(src.Key, CancellationToken.None);
        Assert.Equal(("Example", "folder"), (inside[0].Name, inside[0].Kind));
        var files = await source.ChildrenAsync(inside[0].Key, CancellationToken.None);
        Assert.Equal(["Example.csproj", "SearchOptions.cs", "SearchService.cs"], files.Select(f => f.Name));
        Assert.Equal($"https://github.com/example/search/blob/{ScriptedGitHub.Commit}/src/Example/SearchService.cs#L1-L1", files[2].Link);

        Assert.NotNull(await source.ItemAsync("example/search:file:README.md", CancellationToken.None));
        Assert.Null(await source.ItemAsync("example/search:file:missing.md", CancellationToken.None));
        Assert.Null(await source.ItemAsync("other/repo", CancellationToken.None));
        Assert.Equal("Lucene.Net", (await source.MatchAsync("example/search", ["lucene.net", "Dependency injection"], CancellationToken.None)).Single().Value.Name);
    }

    [Fact]
    public async Task Topics_match_code_names_whose_words_they_spell_out_in_the_repository_given_or_any_repository()
    {
        var (source, _) = await LibraryAsync();

        var matched = await source.MatchAsync(
            null, ["Search service", "search options", "Search services", "Lucene.Net", "Service", "Dependency injection"], CancellationToken.None);

        Assert.Equal("example/search:type:Example.SearchService", matched["Search service"].Key);
        Assert.Equal("example/search:type:Example.SearchService", matched["Search services"].Key);
        Assert.Equal("SearchOptions", matched["search options"].Name);
        Assert.Equal("Lucene.Net", matched["Lucene.Net"].Name);
        // One word is matched only by an item named the same, and a topic about something else by nothing.
        Assert.False(matched.ContainsKey("Service"));
        Assert.False(matched.ContainsKey("Dependency injection"));
        Assert.Equal(matched.Keys.Order(), (await source.MatchAsync("example/search", matched.Keys, CancellationToken.None)).Keys.Order());
        Assert.Empty(await source.MatchAsync("other/repo", ["Search service"], CancellationToken.None));

        var index = await IndexAsync(ScriptedGitHub.Archive("top",
            [("src/Strategy.cs", "namespace Example;\n\npublic interface ILuceneIndexingStrategy\n{\n}\n")]));
        Assert.Equal(("Lucene indexing strategies", "ILuceneIndexingStrategy"),
            index.Named(["Lucene indexing strategies"]).Select(m => (m.Asked, m.Item.Name)).Single());
    }

    [Fact]
    public async Task An_index_read_before_is_kept_while_github_cant_be_reached_and_not_read_again_for_the_same_commit()
    {
        var (_, library) = await LibraryAsync();
        string file = library.Ready.Single().File;
        var written = File.GetLastWriteTimeUtc(file);

        var failing = new RepositoryLibrary(Settings(), new FailingGitHub(), folder, NullLogger<RepositoryLibrary>.Instance);
        await failing.StartAsync(CancellationToken.None);
        await failing.UpdateAsync(failing.Repositories[0], CancellationToken.None);
        var view = failing.Views().Single();
        Assert.Equal((RepositoryStatus.Failed, "GitHub couldn't be reached.", ScriptedGitHub.Commit), (view.Status, view.Problem, view.Commit));
        Assert.Single(failing.Ready);
        await failing.StopAsync(CancellationToken.None);

        await library.UpdateAsync(library.Repositories[0], CancellationToken.None);
        Assert.Equal(written, File.GetLastWriteTimeUtc(file));
        Assert.Equal(RepositoryLibrary.Asked.Started, library.AskUpdate(Example, DateTime.UtcNow));
        Assert.Equal(RepositoryLibrary.Asked.Running, library.AskUpdate(Example, DateTime.UtcNow));
    }

    [Fact]
    public async Task Repositories_are_set_as_owner_and_name_with_an_optional_ref()
    {
        var settings = GitSettings.From(Configure(("Sources:Git:Repositories", "NitroDevs/lapillos, Kentico/xperience-by-kentico-lucene@main")))!;
        Assert.Equal(["NitroDevs/lapillos@HEAD", "Kentico/xperience-by-kentico-lucene@main"], settings.Repositories.Select(r => r.ToString()));
        Assert.Null(GitSettings.From(Configure()));
        Assert.Throws<SettingsException>(() => GitSettings.From(Configure(("Sources:Git:Repositories", "https://github.com/a/b"))));
        Assert.Throws<SettingsException>(() => GitSettings.From(Configure(("Sources:Git:Repositories", "a/b@../x"))));
        Assert.Throws<SettingsException>(() => GitSettings.From(Configure(("Sources:Git:Repositories", "a/b, A/B"))));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task The_client_asks_only_githubs_api_and_follows_the_archive_only_to_codeload()
    {
        string commit = ScriptedGitHub.Commit;
        var asked = new List<Uri>();
        var handler = new Handler(request =>
        {
            asked.Add(request.RequestUri!);
            return request.RequestUri!.AbsolutePath switch
            {
                "/repos/example/search/commits/release%2F1.0" or "/repos/example/search/commits/release/1.0" => Text(commit),
                "/repos/example/search/tarball/" + ScriptedGitHub.Commit => Redirect($"https://codeload.github.com/example/search/legacy.tar.gz/{commit}"),
                "/example/search/legacy.tar.gz/" + ScriptedGitHub.Commit => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(ScriptedGitHub.Archive("x", ScriptedGitHub.Files)),
                },
                "/repos/other/gone/commits/HEAD" => new HttpResponseMessage(HttpStatusCode.NotFound),
                "/repos/other/busy/commits/HEAD" => Limited(),
                "/repos/other/elsewhere/tarball/" + ScriptedGitHub.Commit => Redirect("https://evil.example/archive.tar.gz"),
                _ => new HttpResponseMessage(HttpStatusCode.InternalServerError),
            };
        });
        var client = new GitHubClient(handler);

        Assert.Equal(commit, await client.CommitOfAsync(Example, "release/1.0", CancellationToken.None));
        await using (var archive = await client.ArchiveAsync(Example, commit, CancellationToken.None))
        {
            Assert.True((await RepositoryIndexer.BuildAsync(archive, Path.Combine(folder, "x.sqlite"), Example, commit, null, CancellationToken.None)).Files > 0);
        }

        Assert.All(asked, u => Assert.Contains(u.Host, new[] { "api.github.com", "codeload.github.com" }));

        Assert.True((await Assert.ThrowsAsync<GitHubException>(() => client.CommitOfAsync(new("other", "gone"), "HEAD", CancellationToken.None))).NotFound);
        Assert.True((await Assert.ThrowsAsync<GitHubException>(() => client.CommitOfAsync(new("other", "busy"), "HEAD", CancellationToken.None))).Limited);
        await Assert.ThrowsAsync<GitHubException>(() => client.ArchiveAsync(new("other", "elsewhere"), commit, CancellationToken.None));
        await Assert.ThrowsAsync<GitHubException>(() => client.CommitOfAsync(Example, "../x", CancellationToken.None));
        Assert.DoesNotContain(asked, u => u.Host == "evil.example");
    }

    [Fact]
    public async Task Through_the_server_a_journey_starts_from_an_item_and_its_topics_are_tied_to_the_code()
    {
        await using var app = await RunningApp.StartAsync("--Sources:Git:Scripted", "true", "--Sources:Git:Folder", folder);

        var sources = await app.Client.GetFromJsonAsync<JsonElement>("/api/sources");
        var git = sources.GetProperty("sources").EnumerateArray().Single(s => s.GetProperty("id").GetString() == "git");
        Assert.Equal(["Complements", "Explorable"], git.GetProperty("roles").EnumerateArray().Select(r => r.GetString()));

        var repositories = await WaitReadyAsync(app);
        Assert.Equal(("example/search", ScriptedGitHub.Commit), (repositories[0].GetProperty("id").GetString(), repositories[0].GetProperty("commit").GetString()));
        var items = await app.Client.GetFromJsonAsync<JsonElement>("/api/sources/git/items");
        Assert.Equal("example/search", items[0].GetProperty("key").GetString());
        var dependencies = await app.Client.GetFromJsonAsync<JsonElement>("/api/sources/git/items?parent=example/search:group:dependencies");
        Assert.Contains(dependencies.EnumerateArray(), d => d.GetProperty("name").GetString() == "Lucene.Net");
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync("/api/sources/wikipedia/items")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync("/api/sources/git/item?key=example/search:file:nope")).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await app.Client.PostAsJsonAsync("/api/journeys",
            new { anchor = new { sourceId = "git", itemKey = "example/search:file:nope" } })).StatusCode);
        var journey = await (await app.Client.PostAsJsonAsync("/api/journeys",
                new { sources = new[] { "wikipedia" }, anchor = new { sourceId = "git", itemKey = "example/search:project:src/Example/Example.csproj" } }))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(["git", "wikipedia"], journey.GetProperty("sources").EnumerateArray().Select(s => s.GetString()));
        var (id, root) = (journey.GetProperty("id").GetString(), journey.GetProperty("rootId").GetString());
        var concept = journey.GetProperty("concepts").EnumerateArray().Single();
        Assert.Equal("Example", concept.GetProperty("name").GetString());
        Assert.Equal("example/search:project:src/Example/Example.csproj", concept.GetProperty("anchor").GetProperty("itemKey").GetString());

        string stream = await (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null)).Content.ReadAsStringAsync();
        Assert.Contains("\"sourceId\":\"git\"", stream);
        var sections = await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/concepts/{root}/sections");
        Assert.Contains(sections[0].GetProperty("passages").EnumerateArray(), p =>
            p.GetProperty("sourceId").GetString() == "git" && p.GetProperty("presentation").GetString() is "Code" or "Prose"
            && p.GetProperty("link").GetString()!.StartsWith("https://github.com/example/search/", StringComparison.Ordinal));

        string export = await app.Client.GetStringAsync($"/api/journeys/{id}/export");
        Assert.Contains("\"anchor\"", export);
        var imported = await (await app.Client.PostAsync("/api/journeys/import", new StringContent(export, Encoding.UTF8, "application/json")))
            .Content.ReadFromJsonAsync<JsonElement>();
        var again = await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{imported.GetProperty("id").GetString()}");
        Assert.Contains(again.GetProperty("concepts").EnumerateArray(), c =>
            c.GetProperty("anchor").ValueKind == JsonValueKind.Object
            && c.GetProperty("anchor").GetProperty("itemKey").GetString() == "example/search:project:src/Example/Example.csproj");
    }

    [Fact]
    public async Task A_journey_started_from_a_topic_is_tied_to_the_item_its_nearest_tied_topic_is_tied_to()
    {
        await using var app = await RunningApp.StartAsync("--Sources:Git:Scripted", "true", "--Sources:Git:Folder", folder);
        await WaitReadyAsync(app);
        const string Project = "example/search:project:src/Example/Example.csproj";
        var journey = await (await app.Client.PostAsJsonAsync("/api/journeys",
                new { sources = new[] { "wikipedia" }, anchor = new { sourceId = "git", itemKey = Project } }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var (id, root) = (journey.GetProperty("id").GetString(), journey.GetProperty("rootId").GetString());
        await (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null)).Content.ReadAsStringAsync();
        // A topic of the Start that is tied to nothing itself.
        string topic = (await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}")).GetProperty("concepts").EnumerateArray()
            .First(c => c.GetProperty("status").GetString() == "Unexplored" && c.GetProperty("anchor").ValueKind == JsonValueKind.Null)
            .GetProperty("id").GetString()!;
        string at = $"/api/journeys/{id}/concepts/{topic}/journey";

        var form = await app.Client.GetFromJsonAsync<JsonElement>(at);
        Assert.Equal(["git", "wikipedia"], form.GetProperty("sources").EnumerateArray().Select(s => s.GetString()));
        Assert.Equal(("git", Project, "Example"), (form.GetProperty("item").GetProperty("sourceId").GetString(),
            form.GetProperty("item").GetProperty("itemKey").GetString(), form.GetProperty("item").GetProperty("name").GetString()));

        // Its Source comes first, and the new Start is tied to the item.
        var tied = await StartedAsync(app, at, new[] { "wikipedia", "git" });
        Assert.Equal(["git", "wikipedia"], tied.GetProperty("sources").EnumerateArray().Select(s => s.GetString()));
        Assert.Equal(Project, tied.GetProperty("concepts").EnumerateArray().First().GetProperty("anchor").GetProperty("itemKey").GetString());
        // Without its Source, the item doesn't carry over.
        var untied = await StartedAsync(app, at, new[] { "wikipedia" });
        Assert.Equal(JsonValueKind.Null, untied.GetProperty("concepts").EnumerateArray().First().GetProperty("anchor").ValueKind);
    }

    private static async Task<JsonElement> StartedAsync(RunningApp app, string at, string[] sources)
    {
        var started = await (await app.Client.PostAsJsonAsync(at, new { name = "Search", sources })).Content.ReadFromJsonAsync<JsonElement>();
        return await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{started.GetProperty("link").GetProperty("journey").GetString()}");
    }

    private static async Task<JsonElement> WaitReadyAsync(RunningApp app)
    {
        for (int i = 0; i < 100; i++)
        {
            var views = await app.Client.GetFromJsonAsync<JsonElement>("/api/sources/git/repositories");
            if (views[0].GetProperty("status").GetString() == "Ready")
            {
                return views;
            }

            await Task.Delay(100);
        }
        throw new TimeoutException("The scripted repository wasn't read.");
    }

    private async Task<(GitRepositorySource Source, RepositoryLibrary Library)> LibraryAsync()
    {
        var library = new RepositoryLibrary(Settings(), new ScriptedGitHub(), folder, NullLogger<RepositoryLibrary>.Instance);
        await library.StartAsync(CancellationToken.None);
        await library.UpdateAsync(library.Repositories[0], CancellationToken.None);
        await library.StopAsync(CancellationToken.None);
        return (new GitRepositorySource(library), library);
    }

    private static GitSettings Settings() => new([new(Example, "main")], [], null, true);

    private static IConfiguration Configure(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))).Build();

    private static HttpResponseMessage Text(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text) };

    private static HttpResponseMessage Redirect(string to) => new(HttpStatusCode.Found) { Headers = { Location = new Uri(to) } };

    private static HttpResponseMessage Limited()
    {
        var response = new HttpResponseMessage(HttpStatusCode.Forbidden);
        response.Headers.Add("x-ratelimit-remaining", "0");
        return response;
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(answer(request));
    }

    private sealed class FailingGitHub : IGitHub
    {
        public Task<string> CommitOfAsync(RepositoryName repository, string gitRef, CancellationToken ct) =>
            throw new HttpRequestException("offline");

        public Task<Stream> ArchiveAsync(RepositoryName repository, string commit, CancellationToken ct) =>
            throw new HttpRequestException("offline");
    }
}
