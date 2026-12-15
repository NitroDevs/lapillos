using System.Globalization;

namespace Lapillos;

/// <summary>
/// How much each reply in a Chat sends to the model, in characters: the Chat so far, and the passages its Sources give.
/// <c>Chat:History</c> and <c>Chat:Passages</c> set them for every provider, and <c>{Provider}:Chat:History</c> and
/// <c>{Provider}:Chat:Passages</c>, such as <c>Anthropic:Chat:Passages</c>, for the provider that writes the reply, and
/// come first. Each can only be lowered, from <see cref="Most"/> to <see cref="Least"/>, for a provider whose limit on
/// input a minute is low.
/// </summary>
public sealed class ChatLimits
{
    /// <summary>The most either may be, and what each is unless set.</summary>
    public const int Most = 24_000;

    /// <summary>The least either may be.</summary>
    public const int Least = 2_000;

    private readonly (int History, int Passages) all;
    private readonly Dictionary<string, (int History, int Passages)> byProvider;

    /// <summary>The defaults, for tests.</summary>
    public ChatLimits()
        : this((Most, Most), [with(StringComparer.OrdinalIgnoreCase)])
    {
    }

    private ChatLimits((int History, int Passages) all, Dictionary<string, (int History, int Passages)> byProvider) =>
        (this.all, this.byProvider) = (all, byProvider);

    /// <summary>The limits for the provider writing the reply, or for every provider when it isn't known.</summary>
    public (int History, int Passages) For(string? provider) =>
        provider is not null && byProvider.TryGetValue(provider, out var limits) ? limits : all;

    /// <exception cref="SettingsException">A limit isn't a whole number from <see cref="Least"/> to <see cref="Most"/>.</exception>
    public static ChatLimits Read(IConfiguration config)
    {
        var problems = new List<string>();
        int history = Limit(config, "Chat:History", Most, problems);
        int passages = Limit(config, "Chat:Passages", Most, problems);
        var byProvider = new Dictionary<string, (int History, int Passages)>(StringComparer.OrdinalIgnoreCase);
        foreach (string provider in LanguageModels.Providers.Append(LanguageModels.Scripted))
        {
            byProvider[provider] = (
                Limit(config, $"{provider}:Chat:History", history, problems),
                Limit(config, $"{provider}:Chat:Passages", passages, problems));
        }

        return problems.Count > 0 ? throw new SettingsException(problems) : new ChatLimits((history, passages), byProvider);
    }

    private static int Limit(IConfiguration config, string key, int unset, List<string> problems)
    {
        if (config[key] is not { } value || value.Trim().Length == 0)
        {
            return unset;
        }

        if (int.TryParse(value, NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out int limit) && limit is >= Least and <= Most)
        {
            return limit;
        }

        problems.Add(string.Create(
            CultureInfo.InvariantCulture,
            $"{key} is \"{value}\". Set it to a number of characters from {Least:N0} to {Most:N0}, or leave it out for {Most:N0}."));
        return unset;
    }
}
