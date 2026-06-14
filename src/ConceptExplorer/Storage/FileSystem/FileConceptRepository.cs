using System.Text.Json;
using ConceptExplorer.Domain;

namespace ConceptExplorer.Storage.FileSystem;

public class FileConceptRepository(IConfiguration config) : IConceptRepository
{
    private readonly string _journeysRoot = Path.Combine(config["DataRoot"] ?? "data", "journeys");

    private string ConceptDir(Guid conceptId, Guid journeyId) =>
        Path.Combine(_journeysRoot, journeyId.ToString(), "concepts", conceptId.ToString());

    private string ConceptPath(Guid conceptId, Guid journeyId) =>
        Path.Combine(ConceptDir(conceptId, journeyId), "concept.json");

    public async Task<IReadOnlyList<Concept>> GetByJourneyAsync(Guid journeyId, CancellationToken ct = default)
    {
        var conceptsDir = Path.Combine(_journeysRoot, journeyId.ToString(), "concepts");
        if (!Directory.Exists(conceptsDir)) return [];
        var results = new List<Concept>();
        foreach (var dir in Directory.EnumerateDirectories(conceptsDir))
        {
            var file = Path.Combine(dir, "concept.json");
            if (!File.Exists(file)) continue;
            var json = await File.ReadAllTextAsync(file, ct);
            var concept = JsonSerializer.Deserialize<Concept>(json);
            if (concept is not null) results.Add(concept);
        }
        return results;
    }

    public async Task<Concept?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        // Search across all journeys — concept IDs are globally unique
        foreach (var journeyDir in Directory.EnumerateDirectories(_journeysRoot))
        {
            var file = Path.Combine(journeyDir, "concepts", id.ToString(), "concept.json");
            if (!File.Exists(file)) continue;
            var json = await File.ReadAllTextAsync(file, ct);
            return JsonSerializer.Deserialize<Concept>(json);
        }
        return null;
    }

    public async Task<string?> GetContentAsync(Guid conceptId, CancellationToken ct = default)
    {
        foreach (var journeyDir in Directory.EnumerateDirectories(_journeysRoot))
        {
            var file = Path.Combine(journeyDir, "concepts", conceptId.ToString(), "content.txt");
            if (File.Exists(file)) return await File.ReadAllTextAsync(file, ct);
        }
        return null;
    }

    public async Task SaveAsync(Concept concept, CancellationToken ct = default)
    {
        var dir = ConceptDir(concept.Id, concept.JourneyId);
        Directory.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(concept, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(Path.Combine(dir, "concept.json"), json, ct);
    }

    public async Task SaveContentAsync(Guid conceptId, string content, CancellationToken ct = default)
    {
        foreach (var journeyDir in Directory.EnumerateDirectories(_journeysRoot))
        {
            var dir = Path.Combine(journeyDir, "concepts", conceptId.ToString());
            if (Directory.Exists(dir))
            {
                await File.WriteAllTextAsync(Path.Combine(dir, "content.txt"), content, ct);
                return;
            }
        }
    }

    public async Task<IReadOnlyList<Asset>> GetAssetsAsync(Guid conceptId, CancellationToken ct = default)
    {
        foreach (var journeyDir in Directory.EnumerateDirectories(_journeysRoot))
        {
            var file = Path.Combine(journeyDir, "concepts", conceptId.ToString(), "assets.json");
            if (!File.Exists(file)) continue;
            var json = await File.ReadAllTextAsync(file, ct);
            return JsonSerializer.Deserialize<List<Asset>>(json) ?? [];
        }
        return [];
    }

    public async Task SaveAssetsAsync(Guid conceptId, IReadOnlyList<Asset> assets, CancellationToken ct = default)
    {
        foreach (var journeyDir in Directory.EnumerateDirectories(_journeysRoot))
        {
            var dir = Path.Combine(journeyDir, "concepts", conceptId.ToString());
            if (Directory.Exists(dir))
            {
                var json = JsonSerializer.Serialize(assets, new JsonSerializerOptions { WriteIndented = true });
                await File.WriteAllTextAsync(Path.Combine(dir, "assets.json"), json, ct);
                return;
            }
        }
    }

    public Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        foreach (var journeyDir in Directory.EnumerateDirectories(_journeysRoot))
        {
            var dir = Path.Combine(journeyDir, "concepts", id.ToString());
            if (Directory.Exists(dir)) { Directory.Delete(dir, recursive: true); return Task.CompletedTask; }
        }
        return Task.CompletedTask;
    }

    public Task DeleteByJourneyAsync(Guid journeyId, CancellationToken ct = default)
    {
        var conceptsDir = Path.Combine(_journeysRoot, journeyId.ToString(), "concepts");
        if (Directory.Exists(conceptsDir)) Directory.Delete(conceptsDir, recursive: true);
        return Task.CompletedTask;
    }
}
