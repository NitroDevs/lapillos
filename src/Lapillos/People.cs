using System.Security.Cryptography;
using System.Text;

namespace Lapillos;

/// <summary>What a Person may do: an admin looks after the app as well as reading.</summary>
public enum PersonRole
{
    Reader,
    Admin,
}

/// <summary>How a Session began.</summary>
public enum HowSignedIn
{
    Setup,
    Invite,
    EmailLink,
    CopiedLink,
    Passkey,
}

/// <summary>
/// Someone who can use the app: the owner, made with the database, and whoever an Invite brought in. Journeys and
/// everything else refer to a Person by <see cref="Id"/>, never by email address.
/// </summary>
public class Person
{
    public Guid Id { get; set; }

    /// <summary>Shown on the Concepts they make. At most <see cref="Readers.MaxName"/> characters, on one line.</summary>
    public string Name { get; set; } = "";

    /// <summary>Unique, whatever its case. Where sign-in links go, and what Access's email is matched with.</summary>
    public string? Email { get; set; }

    /// <summary>True once a link sent to the address has been used, or Access has named it.</summary>
    public bool EmailConfirmed { get; set; }

    public PersonRole Role { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>The admin whose Invite made them. Empty for the owner and for whoever used the setup link.</summary>
    public Guid? InvitedById { get; set; }

    /// <summary>Set when an admin removes them. A removed Person can't sign in and has no Sessions.</summary>
    public DateTime? RemovedAt { get; set; }

    /// <summary>
    /// The Sources, by id and in their order, a new journey of theirs starts with unless it names its own: what the start
    /// page ticks for them. Empty until they first choose. Ids of Sources the server no longer has, or they may no longer
    /// use, are kept but skipped, so that a Source switched off and on again comes back.
    /// </summary>
    public List<string>? DefaultSources { get; set; }

    /// <summary>
    /// Whether each Inline Diagram the app draws, in text they write from now on, is kept as a Diagram Asset as it is written
    /// (ADR 0024, issue 58). Off until they turn it on. Only their own writing, and their agents', follows it.
    /// </summary>
    public bool AutomaticDiagramExtraction { get; set; }
}

/// <summary>
/// A one-time link that makes a Person with a role, or, as the setup link, gives the owner a name and an email. Only the
/// SHA-256 of its token is kept.
/// </summary>
public class Invite
{
    public Guid Id { get; set; }
    public string TokenHash { get; set; } = "";
    public PersonRole Role { get; set; }

    /// <summary>Empty, or the address it was sent to, which only that address can then accept in Access mode.</summary>
    public string? Email { get; set; }

    /// <summary>The admin's own label, such as "Mum".</summary>
    public string? Note { get; set; }

    /// <summary>Empty for the setup link.</summary>
    public Guid? CreatedById { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
    public Guid? UsedById { get; set; }
    public DateTime? RevokedAt { get; set; }

    public bool IsSetup => CreatedById is null;
}

/// <summary>How a sign-in link was given.</summary>
public enum SignInLinkKind
{
    /// <summary>Emailed to the Person when they asked for it.</summary>
    Emailed,
    /// <summary>Copied by an admin, to send however they like.</summary>
    Copied,
}

/// <summary>
/// A one-time link that signs an existing Person in, in Links mode: emailed on request, or copied by an admin. Only the
/// SHA-256 of its token is kept.
/// </summary>
public class SignInLink
{
    public Guid Id { get; set; }
    public string TokenHash { get; set; } = "";
    public Guid PersonId { get; set; }
    public SignInLinkKind Kind { get; set; }

    /// <summary>The admin who copied it, or empty when it was emailed.</summary>
    public Guid? CreatedById { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
}

/// <summary>A signed-in device in Links mode: the cookie's value is the token, and only its SHA-256 is kept.</summary>
public class Session
{
    public Guid Id { get; set; }
    public Guid PersonId { get; set; }
    public string TokenHash { get; set; } = "";

    /// <summary>A short label made from the browser's <c>User-Agent</c>, such as "Safari on iPhone".</summary>
    public string Device { get; set; } = "";

    public DateTime CreatedAt { get; set; }

    /// <summary>Written at most once an hour.</summary>
    public DateTime LastSeenAt { get; set; }

    public DateTime ExpiresAt { get; set; }
    public HowSignedIn HowSignedIn { get; set; }
}

public static class People
{
    /// <summary>
    /// The owner, made with the database: the one Person of None mode, and the first admin, named and given an email by
    /// the setup link, in the other modes.
    /// </summary>
    public static readonly Guid Owner = new("019b1a00-0000-7000-8000-000000000001");

    /// <summary>When the owner row in a new database's layout says it was made, until the database sets the real time.</summary>
    public static readonly DateTime OwnerMadeAt = new(2026, 12, 13, 0, 0, 0, DateTimeKind.Utc);

    public const int MaxNote = 100;
    public const int MaxEmail = 254;
    public const int MaxDevice = 100;

    /// <summary>How long a sign-in link an admin copies works.</summary>
    public static readonly TimeSpan CopiedLinkLasts = TimeSpan.FromHours(24);

    /// <summary>The most days an invite can last.</summary>
    public const int MaxInviteDays = 30;

    /// <summary>An email address on its own, as people write one, or null when it isn't one.</summary>
    public static string? Email(string? text)
    {
        string email = text?.Trim() ?? "";
        return email.Length is > 0 and <= MaxEmail && System.Net.Mail.MailAddress.TryCreate(email, out var address)
            && address.Address == email && address.DisplayName.Length == 0
            ? email
            : null;
    }

    /// <summary>A short name for the browser and system a <c>User-Agent</c> names, such as "Firefox on Windows".</summary>
    public static string Device(string? userAgent)
    {
        string ua = userAgent ?? "";
        string browser =
            ua.Contains("Edg/") ? "Edge" :
            ua.Contains("Firefox/") || ua.Contains("FxiOS/") ? "Firefox" :
            ua.Contains("OPR/") ? "Opera" :
            ua.Contains("Chrome/") || ua.Contains("CriOS/") ? "Chrome" :
            ua.Contains("Safari/") ? "Safari" :
            "A browser";
        string? system =
            ua.Contains("iPhone") ? "iPhone" :
            ua.Contains("iPad") ? "iPad" :
            ua.Contains("Android") ? "Android" :
            ua.Contains("Windows") ? "Windows" :
            ua.Contains("Mac OS X") || ua.Contains("Macintosh") ? "Mac" :
            ua.Contains("CrOS") ? "ChromeOS" :
            ua.Contains("Linux") ? "Linux" :
            null;
        return system is null ? browser : $"{browser} on {system}";
    }
}

/// <summary>
/// The secrets in links and cookies: 32 random bytes, written in base64url without padding. Only their SHA-256 is kept,
/// and looked up by: a hash of a random token needs no salt or slow hashing.
/// </summary>
public static class Tokens
{
    /// <summary>How long each token is: 32 bytes, in base64url without padding.</summary>
    public const int Length = 43;

    public static string New() => Base64Url(RandomNumberGenerator.GetBytes(32));

    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>Whether text could be a token at all, so that anything else is turned away before a lookup.</summary>
    public static bool LooksLikeOne(string? text) =>
        text is { Length: Length } && text.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
