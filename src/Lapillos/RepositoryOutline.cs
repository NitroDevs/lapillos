using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Lapillos;

/// <summary>What an item in a repository's outline is.</summary>
public enum RepositoryItemKind
{
    /// <summary>The repository itself.</summary>
    Repository,
    /// <summary>Projects, Dependencies, Public API or Features: what the outline is made of.</summary>
    Group,
    /// <summary>A project or package, such as a .csproj or a package.json.</summary>
    Project,
    /// <summary>A package a project depends on, such as one from NuGet or npm.</summary>
    Dependency,
    /// <summary>A public type, function or constant, by a light scan per language.</summary>
    Type,
    /// <summary>A folder near the top, which usually holds one feature or project.</summary>
    Folder,
    /// <summary>A section of the README.</summary>
    Document,
    /// <summary>One file.</summary>
    File,
}

/// <summary>One item in a repository's outline. Its key is the repository's own, without the repository's name.</summary>
/// <param name="Parent">The key of the item it is listed under. Empty for the groups, which are listed under the repository.</param>
/// <param name="Detail">A few words on it, such as a project's framework or a dependency's version.</param>
/// <param name="Line">Where it starts in <paramref name="Path"/>, from 1.</param>
public record OutlineItem(string Key, RepositoryItemKind Kind, string Name, string Parent, string? Detail, string? Path, int? Line);

/// <summary>A project's use of a dependency or of another project: where it says so, and at what version.</summary>
public record OutlineLink(string From, string To, string? Detail, string Path, int Line);

/// <summary>
/// Reads a repository's structure from its files, without AI: projects and packages, their dependencies, public types,
/// and its features, as the top folders and the README's sections. Every file is read as text only, and nothing in it is
/// run or followed: an XML file's DTD is refused, and no path it names leaves the repository.
/// </summary>
public sealed partial class OutlineBuilder
{
    public const string Projects = "group:projects";
    public const string Dependencies = "group:dependencies";
    public const string Api = "group:api";
    public const string Features = "group:features";

    /// <summary>The groups in the order they are shown.</summary>
    public static readonly string[] Groups = [Projects, Dependencies, Api, Features];

    /// <summary>The most items of one kind kept, so that a huge repository's outline stays browsable.</summary>
    public const int MaxOfKind = 5_000;
    private const int MaxName = 120;

    /// <summary>Folders whose subfolders are each a feature or project of their own.</summary>
    private static readonly HashSet<string> Containers =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "src", "source", "sources", "lib", "libs", "packages", "apps", "app", "modules", "services", "examples", "samples",
        "tools", "components", "plugins", "projects",
    ];

    private readonly Dictionary<string, OutlineItem> _items = [];
    private readonly List<OutlineLink> _links = [];
    private readonly Dictionary<string, (string Version, string Path, int Line)> centralVersions = [with(StringComparer.OrdinalIgnoreCase)];
    private readonly HashSet<string> _folders = [with(StringComparer.Ordinal)];
    private readonly Dictionary<RepositoryItemKind, int> counts = [];

    public IEnumerable<OutlineItem> Items => _items.Values;
    public IReadOnlyList<OutlineLink> Links => _links;

    /// <summary>Notes what one file says about the repository's structure.</summary>
    public void Read(string path, string text)
    {
        int slash = path.LastIndexOf('/');
        string folder = slash < 0 ? "" : path[..slash];
        string name = path[(slash + 1)..];
        NoteFolders(folder);
        try
        {
            switch (name.ToLowerInvariant())
            {
                case var n when n.EndsWith(".csproj") || n.EndsWith(".fsproj") || n.EndsWith(".vbproj"):
                    ReadMsBuildProject(path, folder, name, text);
                    break;
                case "directory.packages.props":
                    ReadCentralVersions(path, text);
                    break;
                case "package.json":
                    ReadPackageJson(path, text);
                    break;
                case "pyproject.toml":
                    ReadPyproject(path, text);
                    break;
                case "go.mod":
                    ReadGoMod(path, text);
                    break;
                case "cargo.toml":
                    ReadCargo(path, text);
                    break;
                case "pom.xml":
                    ReadPom(path, text);
                    break;
                case "readme.md" when folder.Length == 0:
                    ReadReadme(path, text);
                    break;
                default:
                    break;
            }
        }
        catch (Exception e) when (e is XmlException or JsonException or InvalidOperationException)
        {
            // A project file that can't be read adds nothing to the outline. Its text is still searched.
        }
        if (!IsTestPath(path))
        {
            ReadTypes(path, text);
        }
    }

    /// <summary>Fills in what needs every file read: central package versions, folders and the groups.</summary>
    public void Finish()
    {
        foreach (var (link, i) in _links.Select((l, i) => (l, i)).ToList())
        {
            if (link.Detail is null && centralVersions.TryGetValue(NameOfDependency(link.To), out var central))
            {
                _links[i] = link with { Detail = central.Version };
            }
        }

        foreach (var dependency in _items.Values.Where(i => i.Kind == RepositoryItemKind.Dependency).ToList())
        {
            var versions = _links.Where(l => l.To == dependency.Key && l.Detail is not null).Select(l => l.Detail!).Distinct().ToList();
            string? ecosystem = dependency.Detail;
            _items[dependency.Key] = dependency with
            {
                Detail = versions.Count == 0 ? ecosystem : $"{ecosystem} {string.Join(", ", versions.Take(3))}",
            };
        }

        foreach (string? folder in _folders.Order(StringComparer.Ordinal))
        {
            string[] parts = folder.Split('/');
            bool feature = parts.Length == 1 || (parts.Length == 2 && Containers.Contains(parts[0]));
            if (!feature || parts.Any(p => p.StartsWith('.')))
            {
                continue;
            }

            Add(new($"folder:{folder}", RepositoryItemKind.Folder, parts[^1], parts.Length == 1 ? Features : $"folder:{parts[0]}",
                folder, folder, null));
        }

        Add(new(Projects, RepositoryItemKind.Group, "Projects", "", Count(RepositoryItemKind.Project, "project", "projects"), null, null), force: true);
        Add(new(Dependencies, RepositoryItemKind.Group, "Dependencies", "", Count(RepositoryItemKind.Dependency, "package", "packages"), null, null), force: true);
        Add(new(Api, RepositoryItemKind.Group, "Public API", "", Count(RepositoryItemKind.Type, "public type", "public types"), null, null), force: true);
        Add(new(Features, RepositoryItemKind.Group, "Features", "",
            Count(RepositoryItemKind.Folder, "folder", "folders", RepositoryItemKind.Document), null, null), force: true);
    }

    private string Count(RepositoryItemKind kind, string one, string many, RepositoryItemKind? also = null)
    {
        int n = _items.Values.Count(i => i.Kind == kind || i.Kind == also);
        return $"{n} {(n == 1 ? one : many)}";
    }

    private void NoteFolders(string folder)
    {
        if (folder.Length == 0)
        {
            return;
        }

        string[] parts = folder.Split('/');
        _folders.Add(parts[0]);
        if (parts.Length > 1)
        {
            _folders.Add($"{parts[0]}/{parts[1]}");
        }
    }

    /// <summary>Tests use the public API rather than make it, so their types would only crowd the list.</summary>
    public static bool IsTestPath(string path) =>
        path.Split('/').SkipLast(1).Any(p => TestFolder().IsMatch(p)) || TestFile().IsMatch(path);

    private void Add(OutlineItem item, bool force = false)
    {
        if (_items.ContainsKey(item.Key))
        {
            return;
        }

        counts.TryGetValue(item.Kind, out int count);
        if (!force && count >= MaxOfKind)
        {
            return;
        }

        if (item.Name.Length > MaxName)
        {
            item = item with { Name = item.Name[..MaxName] };
        }

        _items[item.Key] = item;
        counts[item.Kind] = count + 1;
    }

    private void Project(string path, string name, string detail) =>
        Add(new($"project:{path}", RepositoryItemKind.Project, OneLine(name) ?? path, Projects, detail, path, 1));

    private void Depends(string projectPath, string ecosystem, string name, string? version, string path, int line)
    {
        name = OneLine(name) ?? "";
        if (name.Length is 0 or > MaxName)
        {
            return;
        }

        string key = $"dependency:{ecosystem.ToLowerInvariant()}:{name.ToLowerInvariant()}";
        Add(new(key, RepositoryItemKind.Dependency, name, Dependencies, ecosystem, null, null));
        if (_items.ContainsKey(key))
        {
            _links.Add(new($"project:{projectPath}", key, OneLine(version), path, line));
        }
    }

    private static string NameOfDependency(string key) => key.Split(':', 3) is [_, _, var name] ? name : key;

    private static XDocument Xml(string text)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 4_000_000,
            IgnoreComments = true,
        };
        using var reader = XmlReader.Create(new StringReader(text), settings);
        return XDocument.Load(reader, LoadOptions.SetLineInfo);
    }

    private static int LineOf(XObject node) => node is IXmlLineInfo info && info.HasLineInfo() ? info.LineNumber : 1;

    private static IEnumerable<XElement> Named(XContainer x, string name) => x.Descendants().Where(e => e.Name.LocalName == name);

    private static string? Value(XContainer x, string name) => Named(x, name).Select(e => e.Value.Trim()).FirstOrDefault(v => v.Length > 0);

    private void ReadMsBuildProject(string path, string folder, string file, string text)
    {
        var xml = Xml(text);
        string language = file.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase) ? "F#"
            : file.EndsWith(".vbproj", StringComparison.OrdinalIgnoreCase) ? "Visual Basic" : "C#";
        string? framework = Value(xml, "TargetFramework") ?? Value(xml, "TargetFrameworks");
        string name = Value(xml, "PackageId") ?? Value(xml, "AssemblyName") ?? Path.GetFileNameWithoutExtension(file);
        if (name.Contains("$("))
        {
            name = Path.GetFileNameWithoutExtension(file);
        }

        Project(path, name, framework is null ? $"{language} project" : $"{language} project, {OneLine(framework)}");

        foreach (var reference in Named(xml, "PackageReference"))
        {
            string? package = (string?)reference.Attribute("Include") ?? (string?)reference.Attribute("Update");
            if (package is null)
            {
                continue;
            }

            string? version = (string?)reference.Attribute("Version") ?? reference.Elements().FirstOrDefault(e => e.Name.LocalName == "Version")?.Value;
            Depends(path, "NuGet", package, version, path, LineOf(reference));
        }
        foreach (var reference in Named(xml, "ProjectReference"))
        {
            if ((string?)reference.Attribute("Include") is not { } include)
            {
                continue;
            }

            if (Resolve(folder, include.Replace('\\', '/')) is { } target)
            {
                _links.Add(new($"project:{path}", $"project:{target}", "project", path, LineOf(reference)));
            }
        }
    }

    private void ReadCentralVersions(string path, string text)
    {
        foreach (var version in Named(Xml(text), "PackageVersion"))
        {
            if ((string?)version.Attribute("Include") is { } package && (string?)version.Attribute("Version") is { } number)
            {
                centralVersions.TryAdd(package, (number, path, LineOf(version)));
            }
        }
    }

    private void ReadPom(string path, string text)
    {
        var xml = Xml(text);
        var root = xml.Root;
        if (root is null)
        {
            return;
        }

        string name = root.Elements().FirstOrDefault(e => e.Name.LocalName == "artifactId")?.Value.Trim() ?? path;
        Project(path, name, "Maven project");
        foreach (var dependency in Named(xml, "dependency"))
        {
            string? group = dependency.Elements().FirstOrDefault(e => e.Name.LocalName == "groupId")?.Value.Trim();
            string? artifact = dependency.Elements().FirstOrDefault(e => e.Name.LocalName == "artifactId")?.Value.Trim();
            string? version = dependency.Elements().FirstOrDefault(e => e.Name.LocalName == "version")?.Value.Trim();
            if (artifact is null)
            {
                continue;
            }

            Depends(path, "Maven", group is null ? artifact : $"{group}:{artifact}", version, path, LineOf(dependency));
        }
    }

    private void ReadPackageJson(string path, string text)
    {
        using var json = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 32, AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        if (json.RootElement.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var root = json.RootElement;
        string? name = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
        Project(path, name ?? path, "npm package");
        string[] lines = text.Split('\n');
        foreach (var (list, label) in new[] { ("dependencies", null), ("devDependencies", "development"), ("peerDependencies", "peer") })
        {
            if (!root.TryGetProperty(list, out var dependencies) || dependencies.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            foreach (var dependency in dependencies.EnumerateObject().Take(500))
            {
                string? version = dependency.Value.ValueKind == JsonValueKind.String ? dependency.Value.GetString() : null;
                Depends(path, "npm", dependency.Name, label is null ? version : $"{version} ({label})", path,
                    LineContaining(lines, $"\"{dependency.Name}\""));
            }
        }
    }

    private void ReadPyproject(string path, string text)
    {
        string[] lines = text.Split('\n');
        string? section = null;
        string? name = null;
        bool inList = false;
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.StartsWith('[') && !inList)
            {
                section = line.Trim('[', ']').Trim();
                continue;
            }
            if (section == "project" && name is null && TomlString().Match(line) is { Success: true } m && m.Groups[1].Value == "name")
            {
                name = m.Groups[2].Value;
            }

            if (section == "project" && line.StartsWith("dependencies") && line.Contains('['))
            {
                inList = !line.Contains(']');
                foreach (Match spec in Quoted().Matches(line[line.IndexOf('[')..]))
                {
                    PythonDependency(path, spec.Groups[1].Value, i + 1);
                }

                continue;
            }
            if (inList)
            {
                foreach (Match spec in Quoted().Matches(line))
                {
                    PythonDependency(path, spec.Groups[1].Value, i + 1);
                }

                if (line.Contains(']'))
                {
                    inList = false;
                }

                continue;
            }
            if (section is "tool.poetry.dependencies" && TomlKey().Match(line) is { Success: true } key && key.Groups[1].Value != "python")
            {
                Depends(path, "PyPI", key.Groups[1].Value, null, path, i + 1);
            }
        }
        Project(path, name ?? path, "Python project");
    }

    private void PythonDependency(string path, string spec, int line)
    {
        var name = PythonName().Match(spec);
        if (name.Success)
        {
            Depends(path, "PyPI", name.Value, spec.Length > name.Length ? spec[name.Length..].Trim() : null, path, line);
        }
    }

    private void ReadGoMod(string path, string text)
    {
        string[] lines = text.Split('\n');
        string? module = lines.Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("module "))?[7..].Trim();
        Project(path, module ?? path, "Go module");
        bool block = false;
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.StartsWith("require ("))
            {
                block = true;
                continue;
            }
            if (block && line.StartsWith(')'))
            {
                block = false;
                continue;
            }
            string? spec = block ? line : line.StartsWith("require ") ? line[8..].Trim() : null;
            if (spec?.Split(' ', StringSplitOptions.RemoveEmptyEntries) is [var name, var version, ..] && !name.StartsWith("//"))
            {
                Depends(path, "Go", name, version, path, i + 1);
            }
        }
    }

    private void ReadCargo(string path, string text)
    {
        string[] lines = text.Split('\n');
        string? section = null;
        string? name = null;
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.StartsWith('['))
            {
                section = line.Trim('[', ']').Trim();
                continue;
            }
            if (section == "package" && name is null && TomlString().Match(line) is { Success: true } m && m.Groups[1].Value == "name")
            {
                name = m.Groups[2].Value;
            }

            if (section is "dependencies" or "dev-dependencies" or "build-dependencies" && TomlKey().Match(line) is { Success: true } key)
            {
                string? version = TomlString().Match(line) is { Success: true } v && v.Groups[1].Value == key.Groups[1].Value ? v.Groups[2].Value : null;
                Depends(path, "crates.io", key.Groups[1].Value, version, path, i + 1);
            }
        }
        Project(path, name ?? path, "Rust crate");
    }

    private void ReadReadme(string path, string text)
    {
        string[] lines = text.Split('\n');
        bool fenced = false;
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].TrimEnd();
            if (line.TrimStart().StartsWith("```"))
            {
                fenced = !fenced;
            }

            if (fenced || !line.StartsWith("## "))
            {
                continue;
            }

            string? heading = OneLine(MarkdownLink().Replace(line[3..], "$1").Trim('#', ' '));
            if (heading is { Length: > 0 })
            {
                Add(new($"doc:{path}#{Slug(heading)}", RepositoryItemKind.Document, heading, Features, "A section of the README", path, i + 1));
            }
        }
    }

    private void ReadTypes(string path, string text)
    {
        string? language = CodeLanguage.Of(path);
        if (language is null)
        {
            return;
        }

        string[] lines = text.Split('\n');
        string? ns = null;
        for (int i = 0; i < lines.Length && i < 20_000; i++)
        {
            string line = lines[i];
            switch (language)
            {
                case "csharp":
                    if (CSharpNamespace().Match(line) is { Success: true } n)
                    {
                        ns = n.Groups[1].Value;
                    }
                    else if (CSharpType().Match(line) is { Success: true } t)
                    {
                        string kind = t.Groups[1].Value.Split(' ')[0];
                        string full = ns is null ? t.Groups[2].Value : $"{ns}.{t.Groups[2].Value}";
                        Add(new($"type:{full}", RepositoryItemKind.Type, t.Groups[2].Value, Api,
                            ns is null ? kind : $"{kind} in {ns}", path, i + 1));
                    }
                    break;
                case "typescript" or "tsx" or "javascript":
                    if (TypeScriptExport().Match(line) is { Success: true } e)
                    {
                        TypeAt(path, e.Groups[2].Value, e.Groups[1].Value, i + 1);
                    }

                    break;
                case "python":
                    if (PythonTop().Match(line) is { Success: true } p && !p.Groups[2].Value.StartsWith('_'))
                    {
                        TypeAt(path, p.Groups[2].Value, p.Groups[1].Value == "def" ? "function" : "class", i + 1);
                    }

                    break;
                case "go":
                    if (GoExport().Match(line) is { Success: true } g)
                    {
                        TypeAt(path, g.Groups[2].Value, g.Groups[1].Value == "func" ? "function" : "type", i + 1);
                    }

                    break;
                case "java":
                    if (JavaType().Match(line) is { Success: true } j)
                    {
                        TypeAt(path, j.Groups[2].Value, j.Groups[1].Value, i + 1);
                    }

                    break;
                case "rust":
                    if (RustPublic().Match(line) is { Success: true } r)
                    {
                        TypeAt(path, r.Groups[2].Value, r.Groups[1].Value, i + 1);
                    }

                    break;
                default:
                    break;
            }
        }
    }

    private void TypeAt(string path, string name, string kind, int line) =>
        Add(new($"type:{path}#{name}", RepositoryItemKind.Type, name, Api, $"{kind} in {path}", path, line));

    /// <summary>A path a project names, from its folder, kept only when it stays inside the repository.</summary>
    public static string? Resolve(string folder, string relative)
    {
        if (relative.StartsWith('/') || relative.Contains(':'))
        {
            return null;
        }

        var parts = new List<string>(folder.Length == 0 ? [] : folder.Split('/'));
        foreach (string part in relative.Split('/'))
        {
            if (part is "" or ".")
            {
                continue;
            }

            if (part == "..")
            {
                if (parts.Count == 0)
                {
                    return null;
                }

                parts.RemoveAt(parts.Count - 1);
            }
            else
            {
                parts.Add(part);
            }
        }
        return parts.Count == 0 ? null : string.Join('/', parts);
    }

    private static int LineContaining(string[] lines, string text)
    {
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].Contains(text, StringComparison.Ordinal))
            {
                return i + 1;
            }
        }

        return 1;
    }

    /// <summary>A heading's anchor, as GitHub makes it.</summary>
    public static string Slug(string heading) =>
        Regex.Replace(new string([.. heading.ToLowerInvariant().Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_')]), " ", "-");

    private static string? OneLine(string? text) =>
        text is null ? null : string.Join(' ', new string([.. text.Where(c => !char.IsControl(c))]).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) is { Length: > 0 } line ? line : null;

    [GeneratedRegex(@"^(?:\.?test|\.?tests|__tests__|e2e|spec|specs|testing|.*\.tests?|.*\.specs?|.*tests)$", RegexOptions.IgnoreCase)]
    private static partial Regex TestFolder();

    [GeneratedRegex(@"(\.test|\.spec|_test|Tests?)\.[a-z]+$")]
    private static partial Regex TestFile();

    [GeneratedRegex(@"^\s*namespace\s+([A-Za-z_][\w.]*)")]
    private static partial Regex CSharpNamespace();

    [GeneratedRegex(@"^\s*(?:\[[^\]]*\]\s*)*public\s+(?:(?:static|sealed|abstract|partial|readonly|ref|unsafe|new|required)\s+)*(class|interface|struct|enum|record struct|record class|record)\s+([A-Za-z_][A-Za-z0-9_]*)")]
    private static partial Regex CSharpType();

    [GeneratedRegex(@"^export\s+(?:default\s+)?(?:declare\s+)?(?:abstract\s+)?(class|interface|type|function|const|enum|async function)\s+([A-Za-z_$][\w$]*)")]
    private static partial Regex TypeScriptExport();

    [GeneratedRegex(@"^(class|def|async def)\s+([A-Za-z_]\w*)")]
    private static partial Regex PythonTop();

    [GeneratedRegex(@"^(type|func)\s+([A-Z]\w*)")]
    private static partial Regex GoExport();

    [GeneratedRegex(@"^\s*public\s+(?:(?:abstract|final|static|sealed)\s+)*(class|interface|enum|record)\s+([A-Za-z_]\w*)")]
    private static partial Regex JavaType();

    [GeneratedRegex(@"^\s*pub\s+(struct|enum|trait|fn|type)\s+([A-Za-z_]\w*)")]
    private static partial Regex RustPublic();

    [GeneratedRegex(@"^([A-Za-z0-9_.-]+)\s*=\s*""([^""]*)""")]
    private static partial Regex TomlString();

    [GeneratedRegex(@"^([A-Za-z0-9_.-]+)\s*=")]
    private static partial Regex TomlKey();

    [GeneratedRegex(@"""([^""]+)""")]
    private static partial Regex Quoted();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]*")]
    private static partial Regex PythonName();

    [GeneratedRegex(@"\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex MarkdownLink();
}

/// <summary>The language of a source file, by its name, for highlighting and the outline's scan.</summary>
public static class CodeLanguage
{
    private static readonly Dictionary<string, string> ByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".cs"] = "csharp",
        [".fs"] = "fsharp",
        [".vb"] = "vb",
        [".ts"] = "typescript",
        [".tsx"] = "tsx",
        [".mts"] = "typescript",
        [".js"] = "javascript",
        [".jsx"] = "javascript",
        [".mjs"] = "javascript",
        [".cjs"] = "javascript",
        [".py"] = "python",
        [".go"] = "go",
        [".rs"] = "rust",
        [".java"] = "java",
        [".kt"] = "kotlin",
        [".rb"] = "ruby",
        [".php"] = "php",
        [".swift"] = "swift",
        [".c"] = "c",
        [".h"] = "c",
        [".cpp"] = "cpp",
        [".hpp"] = "cpp",
        [".css"] = "css",
        [".scss"] = "scss",
        [".html"] = "html",
        [".cshtml"] = "razor",
        [".razor"] = "razor",
        [".json"] = "json",
        [".xml"] = "xml",
        [".csproj"] = "xml",
        [".props"] = "xml",
        [".targets"] = "xml",
        [".yml"] = "yaml",
        [".yaml"] = "yaml",
        [".toml"] = "toml",
        [".md"] = "markdown",
        [".sql"] = "sql",
        [".sh"] = "shell",
        [".ps1"] = "powershell",
        [".dockerfile"] = "dockerfile",
    };

    /// <summary>A short name such as <c>csharp</c>, or nothing when the file's kind isn't known.</summary>
    public static string? Of(string path)
    {
        string name = path[(path.LastIndexOf('/') + 1)..];
        if (name.Equals("Dockerfile", StringComparison.OrdinalIgnoreCase))
        {
            return "dockerfile";
        }

        return ByExtension.TryGetValue(Path.GetExtension(name), out string? language) ? language : null;
    }
}
