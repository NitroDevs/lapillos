using ConceptExplorer.Domain;

namespace ConceptExplorer.Storage;

public record AppSettings(ProviderType Provider, string ApiKey);

public interface ISettingsRepository
{
    Task<AppSettings> GetAsync(CancellationToken ct = default);
    Task SaveAsync(AppSettings settings, CancellationToken ct = default);
}
