using System.Text.Json;

namespace Lapillos;

/// <summary>What a part of a journey was marked, in files before version 48.</summary>
public enum FormerMark { Public, Personal }

/// <summary>
/// Before version 48, parts of a journey could be marked <c>personal</c>, which kept them off its public link. Now all of a
/// journey shows wherever the journey does, and nothing keeps a mark. An agent that learnt to give one may go on saying
/// <c>public</c>, which is what everything is, but one that says <c>personal</c> is refused rather than taken to mean
/// nothing: it believes that nobody else will read what it writes.
/// </summary>
internal static class FormerMarks
{
    /// <summary>The member that held the mark, in what agents give and in files before version 48.</summary>
    public const string Member = "visibility";

    private const string Personal = "personal";

    public static bool IsPersonal(string? mark) => string.Equals(mark, Personal, StringComparison.OrdinalIgnoreCase);

    /// <summary>Why a part an agent gives with a mark can't be taken, or nothing when it can.</summary>
    /// <param name="others">The members it was given with that it doesn't have.</param>
    public static string? Refusal(IDictionary<string, JsonElement>? others) =>
        (others ?? new Dictionary<string, JsonElement>()).Any(m => string.Equals(m.Key, Member, StringComparison.OrdinalIgnoreCase)
            && m.Value.ValueKind == JsonValueKind.String && IsPersonal(m.Value.GetString()))
            ? "Nothing in a journey is kept from those who can open it, so it can't be personal. If the journey is shared or has a public link, "
                + "ask its owner before you add this. Otherwise give it without visibility."
            : null;
}
