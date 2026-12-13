using System.Security.Claims;

namespace Lapillos;

/// <summary>
/// Who is reading, by the name that goes on the Concepts they make. The one place the server asks, so that a sign-in
/// or tenancy added later can answer instead.
/// </summary>
public interface IReaderIdentity
{
    /// <summary>The reader's name, or null when nothing names them.</summary>
    string? NameOf(HttpContext http);
}

/// <summary>
/// The email address the reader signed in with, when a sign-in such as Cloudflare Access has put one on the request.
/// Otherwise the name set in <c>Reader:Name</c>, or nobody.
/// </summary>
public sealed class SignInOrSettingsReader(IConfiguration config) : IReaderIdentity
{
    private readonly string? configured = Readers.Tidy(config["Reader:Name"]);

    public string? NameOf(HttpContext http) =>
        Readers.Tidy(http.User.FindFirst(ClaimTypes.Email)?.Value) ?? configured;
}

public static class Readers
{
    /// <summary>The longest name kept. A longer one in a shared journey is cut to this.</summary>
    public const int MaxName = 100;

    /// <summary>On one line, or null when empty.</summary>
    public static string? Tidy(string? name)
    {
        var clean = string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return clean.Length == 0 ? null : clean;
    }

    /// <summary>What stops the server using <c>Reader:Name</c>.</summary>
    public static IEnumerable<string> Problems(IConfiguration config)
    {
        if (Tidy(config["Reader:Name"]) is { Length: > MaxName })
            yield return $"Reader:Name is longer than {MaxName} characters.";
    }

    public static IServiceCollection AddReaders(this IServiceCollection services) =>
        services.AddSingleton<IReaderIdentity, SignInOrSettingsReader>();

    /// <summary>The signed-in person, as the server knows them once a sign-in has been checked.</summary>
    public static ClaimsPrincipal SignedIn(string email, string how) =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.Email, email)], how));
}
