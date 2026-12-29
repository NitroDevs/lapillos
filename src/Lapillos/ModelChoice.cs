using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Lapillos;

/// <summary>Where a provider stands, as the reader is shown it.</summary>
public enum ModelState
{
    /// <summary>Its key is being checked.</summary>
    Checking,

    /// <summary>Its key was accepted, and it can be switched to.</summary>
    Ready,

    /// <summary>It refused the key, or doesn't offer the model: the settings need changing, and the server restarting.</summary>
    NotAccepted,

    /// <summary>The account is out of credit or quota. Retry asks it for a few words to see whether that has changed.</summary>
    OutOfQuota,

    /// <summary>It couldn't be reached, or had a problem of its own, when last checked.</summary>
    Unavailable,
}

/// <param name="Problem">What went wrong, written for the reader, when it isn't ready.</param>
public record ModelStatus(string Provider, string Model, ModelState State, string? Problem, DateTime? CheckedAt);

/// <summary>Where the choice is kept between runs: a small file next to the database.</summary>
public record ModelChoiceFile(string Path);

/// <summary>
/// The providers that have a key in the settings, and the one that writes now. The reader can switch to another while
/// the app runs, but only to one whose key has been checked. Nothing switches by itself: when the one writing runs out
/// of quota, the reader is told, and chooses.
/// </summary>
public class ModelChoice : ILanguageModel
{
    /// <summary>A check older than this is made again before switching.</summary>
    public static readonly TimeSpan CheckKeptFor = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan CheckTimeLimit = TimeSpan.FromSeconds(30);

    private readonly object _lock = new();
    private readonly Dictionary<string, ModelStatus> _status;
    private readonly string _setting;
    private readonly ModelChoiceFile? _file;
    private readonly TimeProvider _time;
    private readonly ILogger? _log;

    /// <param name="providers">Every provider with a key. The first is the one the <c>LanguageModel</c> setting names.</param>
    /// <param name="file">Where the reader's choice is kept, so that it lasts after a restart.</param>
    public ModelChoice(
        IReadOnlyList<IProviderModel> providers, ModelChoiceFile? file = null, TimeProvider? time = null, ILogger? log = null)
    {
        Providers = providers;
        _file = file;
        _time = time ?? TimeProvider.System;
        _log = log;
        _setting = providers[0].Provider;
        _status = providers.ToDictionary(
            p => p.Provider, p => new ModelStatus(p.Provider, p.Name, ModelState.Checking, null, null), StringComparer.OrdinalIgnoreCase);
        Current = Saved() ?? providers[0];
    }

    public IReadOnlyList<IProviderModel> Providers { get; }

    /// <summary>The provider that writes now.</summary>
    public IProviderModel Current
    {
        get
        {
            lock (_lock)
            {
                return field;
            }
        }

        private set;
    }

    public string Name => Current.Name;

    public IReadOnlyList<ModelStatus> Statuses
    {
        get
        {
            lock (_lock)
            {
                return [.. Providers.Select(p => _status[p.Provider])];
            }
        }
    }

    public IProviderModel? Find(string provider) =>
        Providers.FirstOrDefault(p => string.Equals(p.Provider, provider, StringComparison.OrdinalIgnoreCase));

    public ModelStatus StatusOf(IProviderModel provider)
    {
        lock (_lock)
        {
            return _status[provider.Provider];
        }
    }

    public ILanguageModel ForRequest(Action<ModelUsage>? used = null)
    {
        var current = Current;
        return new Watched(this, current, current.ForRequest(used));
    }

    public IAsyncEnumerable<string> StreamTextAsync(string instructions, string input, CancellationToken ct) =>
        ForRequest().StreamTextAsync(instructions, input, ct);

    public IAsyncEnumerable<string> StreamTextAsync(string instructions, IReadOnlyList<string> parts, CancellationToken ct) =>
        ForRequest().StreamTextAsync(instructions, parts, ct);

    public Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, CancellationToken ct) =>
        ForRequest().GetJsonAsync(instructions, input, jsonSchema, ct);

    public Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, Thinking thinking, CancellationToken ct) =>
        ForRequest().GetJsonAsync(instructions, input, jsonSchema, thinking, ct);

    public Task<string> GetJsonAsync(string instructions, string input, Picture picture, string jsonSchema, CancellationToken ct) =>
        ForRequest().GetJsonAsync(instructions, input, picture, jsonSchema, ct);

    public Task<string> GetJsonAsync(string instructions, string input, Picture picture, string jsonSchema, Thinking thinking, CancellationToken ct) =>
        ForRequest().GetJsonAsync(instructions, input, picture, jsonSchema, thinking, ct);

    /// <summary>Checks every provider's key, which costs nothing. Run when the server starts.</summary>
    public Task CheckAllAsync(CancellationToken ct) => Task.WhenAll(Providers.Select(p => CheckAsync(p, credit: false, null, ct)));

    /// <summary>
    /// Checks the key again. For a provider that ran out of quota, also asks it for a few words, which costs a small
    /// fraction of a cent, since only that shows the quota is back.
    /// </summary>
    /// <param name="used">Told what the few words used, when they are asked for.</param>
    public Task<ModelStatus> RetryAsync(IProviderModel provider, CancellationToken ct, Action<ModelUsage>? used = null) =>
        CheckAsync(provider, credit: StatusOf(provider).State == ModelState.OutOfQuota, used, ct);

    /// <summary>
    /// Makes <paramref name="provider"/> the one that writes, for every reader, if its key has been accepted. A check
    /// that is missing or old is made again first. One out of quota, or whose key isn't accepted, is refused: Retry
    /// checks it again.
    /// </summary>
    /// <returns>True when it now writes.</returns>
    public async Task<bool> SwitchAsync(IProviderModel provider, CancellationToken ct)
    {
        var status = StatusOf(provider);
        if (status.State is ModelState.OutOfQuota or ModelState.NotAccepted)
        {
            return false;
        }

        if (status.State != ModelState.Ready || status.CheckedAt is not { } at || _time.GetUtcNow().UtcDateTime - at > CheckKeptFor)
        {
            status = await CheckAsync(provider, credit: false, null, ct);
        }

        if (status.State != ModelState.Ready)
        {
            return false;
        }

        lock (_lock)
        {
            Current = provider;
        }

        Save(provider);
        return true;
    }

    private async Task<ModelStatus> CheckAsync(
        IProviderModel provider, bool credit, Action<ModelUsage>? used, CancellationToken ct)
    {
        Set(provider, ModelState.Checking, null);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(CheckTimeLimit);
        try
        {
            await provider.CheckKeyAsync(limit.Token);
            if (credit)
            {
                await provider.CheckCreditAsync(used, limit.Token);
            }

            return Set(provider, ModelState.Ready, null);
        }
        catch (LanguageModelException e)
        {
            return Set(provider, StateFor(e.Problem), e.Message);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Set(provider, ModelState.Unavailable, $"{provider.Provider} took too long to answer.");
        }
        catch (OperationCanceledException)
        {
            // The reader left. What was known before still stands, as far as anyone knows.
            return Set(provider, ModelState.Unavailable, $"The check of {provider.Provider} was stopped before it finished.");
        }
        catch (Exception e)
        {
            _log?.LogError(e, "Checking {Provider} failed", provider.Provider);
            return Set(provider, ModelState.Unavailable, $"Couldn't check {provider.Provider}.");
        }
    }

    private static ModelState StateFor(ModelProblem problem) => problem switch
    {
        ModelProblem.NotAccepted => ModelState.NotAccepted,
        ModelProblem.OutOfQuota => ModelState.OutOfQuota,
        _ => ModelState.Unavailable,
    };

    private ModelStatus Set(IProviderModel provider, ModelState state, string? problem)
    {
        var status = new ModelStatus(
            provider.Provider, provider.Name, state, problem,
            state == ModelState.Checking ? StatusOf(provider).CheckedAt : _time.GetUtcNow().UtcDateTime);
        lock (_lock)
        {
            _status[provider.Provider] = status;
        }

        return status;
    }

    /// <summary>What writing found out: an account out of quota, or a key no longer accepted.</summary>
    private void Heard(IProviderModel provider, LanguageModelException e)
    {
        if (e.Problem is ModelProblem.OutOfQuota or ModelProblem.NotAccepted)
        {
            Set(provider, StateFor(e.Problem), e.Message);
        }
    }

    private sealed record SavedChoice(string Setting, string Chosen);

    /// <summary>The reader's last choice, while the setting it was made under hasn't changed.</summary>
    private IProviderModel? Saved()
    {
        if (_file is null || !File.Exists(_file.Path))
        {
            return null;
        }

        try
        {
            var saved = JsonSerializer.Deserialize<SavedChoice>(File.ReadAllText(_file.Path), JsonSerializerOptions.Web);
            return saved is not null && string.Equals(saved.Setting, _setting, StringComparison.OrdinalIgnoreCase)
                ? Find(saved.Chosen)
                : null;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            _log?.LogWarning(e, "The saved choice of model couldn't be read, so {Provider} writes", _setting);
            return null;
        }
    }

    private void Save(IProviderModel chosen)
    {
        if (_file is null)
        {
            return;
        }

        try
        {
            File.WriteAllText(_file.Path, JsonSerializer.Serialize(new SavedChoice(_setting, chosen.Provider), JsonSerializerOptions.Web));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log?.LogWarning(e, "The choice of {Provider} couldn't be saved, so it lasts until the server restarts", chosen.Provider);
        }
    }

    /// <summary>One request's model, which tells the choice what writing found out about its provider.</summary>
    /// <param name="writer">The provider's model for this request.</param>
    private sealed class Watched(ModelChoice choice, IProviderModel provider, ILanguageModel writer) : IProviderModel
    {
        public string Name => writer.Name;

        /// <summary>So that what it writes records its provider.</summary>
        public string Provider => provider.Provider;

        /// <summary>The same provider, whoever writes now, telling another what its calls used.</summary>
        public ILanguageModel ForRequest(Action<ModelUsage>? used = null) => new Watched(choice, provider, provider.ForRequest(used));

        public Task CheckKeyAsync(CancellationToken ct) => provider.CheckKeyAsync(ct);

        public Task CheckCreditAsync(Action<ModelUsage>? used, CancellationToken ct) => provider.CheckCreditAsync(used, ct);

        public IAsyncEnumerable<string> StreamTextAsync(string instructions, string input, CancellationToken ct) =>
            Heard(writer.StreamTextAsync(instructions, input, ct), ct);

        public IAsyncEnumerable<string> StreamTextAsync(string instructions, IReadOnlyList<string> parts, CancellationToken ct) =>
            Heard(writer.StreamTextAsync(instructions, parts, ct), ct);

        public Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, CancellationToken ct) =>
            Heard(() => writer.GetJsonAsync(instructions, input, jsonSchema, ct));

        public Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, Thinking thinking, CancellationToken ct) =>
            Heard(() => writer.GetJsonAsync(instructions, input, jsonSchema, thinking, ct));

        public Task<string> GetJsonAsync(string instructions, string input, Picture picture, string jsonSchema, CancellationToken ct) =>
            Heard(() => writer.GetJsonAsync(instructions, input, picture, jsonSchema, ct));

        public Task<string> GetJsonAsync(string instructions, string input, Picture picture, string jsonSchema, Thinking thinking, CancellationToken ct) =>
            Heard(() => writer.GetJsonAsync(instructions, input, picture, jsonSchema, thinking, ct));

        private async IAsyncEnumerable<string> Heard(IAsyncEnumerable<string> text, [EnumeratorCancellation] CancellationToken ct)
        {
            await using var chunks = text.GetAsyncEnumerator(ct);
            while (true)
            {
                try
                {
                    if (!await chunks.MoveNextAsync())
                    {
                        yield break;
                    }
                }
                catch (LanguageModelException e)
                {
                    choice.Heard(provider, e);
                    throw;
                }
                yield return chunks.Current;
            }
        }

        private async Task<string> Heard(Func<Task<string>> call)
        {
            try
            {
                return await call();
            }
            catch (LanguageModelException e)
            {
                choice.Heard(provider, e);
                throw;
            }
        }
    }
}

/// <summary>Checks every provider's key when the server starts, without holding up the start.</summary>
public class ModelChecks(ModelChoice choice) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => choice.CheckAllAsync(stoppingToken);
}
