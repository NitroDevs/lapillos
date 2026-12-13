using System.Security.Claims;

namespace Lapillos;

public static class Readers
{
    /// <summary>The longest name kept. A longer one in a shared journey is cut to this.</summary>
    public const int MaxName = 100;

    /// <summary>On one line, or null when empty.</summary>
    public static string? Tidy(string? name)
    {
        string clean = string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return clean.Length == 0 ? null : clean;
    }

    /// <summary>What stops the server using <c>Reader:Name</c>, None mode's owner's name until they name themselves.</summary>
    public static IEnumerable<string> Problems(IConfiguration config)
    {
        if (Tidy(config["Reader:Name"]) is { Length: > MaxName })
        {
            yield return $"Reader:Name is longer than {MaxName} characters.";
        }
    }

    /// <summary>Whom Access let in, once its token has been checked, for the sign-in to find their Person.</summary>
    public static ClaimsPrincipal SignedIn(string email, string how) =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.Email, email)], how));
}
