using System.Text.Encodings.Web;
using System.Text.Json;

namespace Lapillos.Tests;

/// <summary>
/// The journey JSON Schema (ADR 0017) that get_schema gives is also committed as <c>docs/journey.schema.json</c>, for
/// editors and agents that read it from the repository. It has to stay the same as the app's.
/// </summary>
public sealed class JourneySchemaTests
{
    /// <summary>Set to 1 to write the app's schema over the committed one, after changing the journey file.</summary>
    private const string WriteIt = "LAPILLOS_WRITE_SCHEMA";

    [Fact]
    public void The_committed_schema_is_the_apps()
    {
        string path = Path.Combine(Root(), "docs", "journey.schema.json");
        string apps = JourneyImport.Schema().ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }).ReplaceLineEndings("\n") + "\n";
        if (Environment.GetEnvironmentVariable(WriteIt) == "1")
        {
            File.WriteAllText(path, apps);
        }

        Assert.True(File.Exists(path), $"{path} is missing. Run the tests with {WriteIt}=1 to write it.");
        Assert.True(File.ReadAllText(path).ReplaceLineEndings("\n") == apps,
            $"docs/journey.schema.json differs from the app's schema. Run the tests with {WriteIt}=1 to write it again.");
    }

    [Fact]
    public void The_schema_names_itself_and_requires_what_an_import_requires()
    {
        var schema = JourneyImport.Schema();

        Assert.Equal("https://json-schema.org/draft/2020-12/schema", schema["$schema"]!.GetValue<string>());
        Assert.Equal(JourneyImport.SchemaUrl, schema["$id"]!.GetValue<string>());
        Assert.Contains("concepts", schema["required"]!.AsArray().Select(r => r!.GetValue<string>()));
    }

    /// <summary>The repository's root, where Directory.Packages.props is.</summary>
    private static string Root()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Directory.Packages.props")))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException("The repository's root, with Directory.Packages.props, wasn't found.");
    }
}
