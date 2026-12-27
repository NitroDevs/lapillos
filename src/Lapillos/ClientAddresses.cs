using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace Lapillos;

/// <summary>
/// Who is asking, for the limits per client. The visitor's address is what Cloudflare passes on in <c>CF-Connecting-IP</c>,
/// which anyone could send, so it is believed only from Cloudflare: through its tunnel, which runs on this computer, or
/// with the secret in <c>CloudflareProxy:Secret</c>, which a rule in Cloudflare adds to each request.
/// </summary>
public sealed class ClientAddresses(IConfiguration config, ILogger<ClientAddresses> log)
{
    /// <summary>The header that the rule in Cloudflare puts the secret in.</summary>
    public const string SecretHeader = "X-Lapillos-Proxy-Secret";

    private const string Setting = "CloudflareProxy:Secret";

    private const int ShortestSecret = 32;

    private readonly byte[]? secret = config[Setting] is { Length: > 0 } text ? Encoding.UTF8.GetBytes(text) : null;

    private int saidMatched;

    private int saidMissing;

    private int saidNoVisitor;

    /// <summary>What stops the server using the secret. It never says the secret itself.</summary>
    public static IEnumerable<string> Problems(IConfiguration config)
    {
        if (config[Setting] is { Length: > 0 } text && (text.Length < ShortestSecret || text.Any(c => c is <= ' ' or > '~')))
        {
            yield return $"{Setting} must be at least {ShortestSecret} letters, digits or signs, with no spaces. Make a long random one, " +
                $"and set the same in the Cloudflare rule that adds the {SecretHeader} header.";
        }
    }

    /// <summary>
    /// The client's address: the visitor's when it can be believed, otherwise the connection's own. An IPv6 one is its
    /// network, the first 64 bits, as one visitor has all the addresses in it to choose from.
    /// </summary>
    public string Of(HttpContext http)
    {
        var remote = http.Connection.RemoteIpAddress;
        var visitor = IPAddress.TryParse(http.Request.Headers["CF-Connecting-IP"].ToString().Trim(), out var given) ? given : null;
        bool believed = remote is not null && IPAddress.IsLoopback(remote);
        if (!believed && secret is not null)
        {
            believed = CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(http.Request.Headers[SecretHeader].ToString()), secret);
            Say(believed, visitor is not null);
        }

        return believed && visitor is not null ? NetworkOf(visitor) : remote is null ? "unknown" : NetworkOf(remote);
    }

    /// <summary>Says each once, so that whoever sets it up can see in the log whether the rule works.</summary>
    private void Say(bool matches, bool hasVisitor)
    {
        if (!matches && Interlocked.Exchange(ref saidMissing, 1) == 0)
        {
            log.LogWarning(
                "A request came without the right {Header} header, so it shares its limits with others like it. Either it didn't come "
                + "through Cloudflare, or the rule there doesn't add the secret in {Setting}", SecretHeader, Setting);
        }
        else if (matches && hasVisitor && Interlocked.Exchange(ref saidMatched, 1) == 0)
        {
            log.LogInformation("Cloudflare's secret came with a request, so visitors are told apart for the limits per client");
        }
        else if (matches && !hasVisitor && Interlocked.Exchange(ref saidNoVisitor, 1) == 0)
        {
            log.LogWarning(
                "A request came with Cloudflare's secret but no visitor's address in CF-Connecting-IP, so it shares its limits with others like it");
        }
    }

    private static string NetworkOf(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            return address.MapToIPv4().ToString();
        }

        if (address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6 || IPAddress.IsLoopback(address))
        {
            return address.ToString();
        }

        byte[] bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return $"{new IPAddress(bytes)}/64";
    }
}
