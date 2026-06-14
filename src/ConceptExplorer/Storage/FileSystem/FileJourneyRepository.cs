using System.Text.Json;
using ConceptExplorer.Domain;

namespace ConceptExplorer.Storage.FileSystem;

public class FileJourneyRepository(IConfiguration config) : IJourneyRepository
{
    private readonly string _root = Path.Combine(config["DataRoot"] ?? "data", "journeys");

    private string JourneyPath(Guid id) => Path.Combine(_root, id.ToString(), "journey.json");

    public async Task<IReadOnlyList<KnowledgeJourney>> GetAllAsync(CancellationToken ct = default)
    {
        if (!Directory.Exists(_root)) return [];
        var results = new List<KnowledgeJourney>();
        foreach (var dir in Directory.EnumerateDirectories(_root))
        {
            var file = Path.Combine(dir, "journey.json");
            if (!File.Exists(file)) continue;
            var json = await File.ReadAllTextAsync(file, ct);
            var journey = JsonSerializer.Deserialize<KnowledgeJourney>(json);
            if (journey is not null) results.Add(journey);
        }
        return results;
    }

    public async Task<KnowledgeJourney?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var file = JourneyPath(id);
        if (!File.Exists(file)) return null;
        var json = await File.ReadAllTextAsync(file, ct);
        return JsonSerializer.Deserialize<KnowledgeJourney>(json);
    }

    public async Task SaveAsync(KnowledgeJourney journey, CancellationToken ct = default)
    {
        var dir = Path.GetDirectoryName(JourneyPath(journey.Id))!;
        Directory.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(journey, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(JourneyPath(journey.Id), json, ct);
    }

    public Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var dir = Path.Combine(_root, id.ToString());
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        return Task.CompletedTask;
    }
}
