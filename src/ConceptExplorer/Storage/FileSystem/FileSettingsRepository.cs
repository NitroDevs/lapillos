using System.Text.Json;
using ConceptExplorer.Domain;

namespace ConceptExplorer.Storage.FileSystem;

public class FileSettingsRepository(IConfiguration config) : ISettingsRepository
{
    private readonly string _path = Path.Combine(config["DataRoot"] ?? "data", "settings.json");

    public async Task<AppSettings> GetAsync(CancellationToken ct = default)
    {
        if (!File.Exists(_path))
            return new AppSettings(ProviderType.Claude, string.Empty);
        var json = await File.ReadAllTextAsync(_path, ct);
        return JsonSerializer.Deserialize<AppSettings>(json)
            ?? new AppSettings(ProviderType.Claude, string.Empty);
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken ct = default)
    {
        var dir = Path.GetDirectoryName(_path)!;
        Directory.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(_path, json, ct);
    }
}
