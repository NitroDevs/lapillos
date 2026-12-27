using System.Net;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Lapillos.Tests;

public sealed class ClientAddressesTests
{
    private const string Secret = "kq3Vd8sLw0ZxTn5RbYc7HjM2pFgA9eUo";

    private const string Proxy = "172.16.0.2";

    private readonly LogRecorder logs = new();

    [Theory]
    [InlineData("127.0.0.1", "203.0.113.9", "203.0.113.9")]
    [InlineData("::1", "203.0.113.9", "203.0.113.9")]
    [InlineData("192.168.1.20", "203.0.113.9", "192.168.1.20")]
    [InlineData("::ffff:192.168.1.20", null, "192.168.1.20")]
    [InlineData("127.0.0.1", "not an address", "127.0.0.1")]
    public void Without_a_secret_the_visitors_address_is_believed_only_from_this_computer(string remote, string? visitor, string expected) =>
        Assert.Equal(expected, Addresses(null).Of(Request(remote, visitor, Secret)));

    [Theory]
    [InlineData(Secret, "203.0.113.9")]
    [InlineData(null, Proxy)]
    [InlineData("", Proxy)]
    [InlineData("kq3Vd8sLw0ZxTn5RbYc7HjM2pFgA9eUO", Proxy)]
    [InlineData(Secret + "," + Secret, Proxy)]
    public void With_one_it_is_believed_only_beside_the_same_secret(string? sent, string expected) =>
        Assert.Equal(expected, Addresses(Secret).Of(Request(Proxy, "203.0.113.9", sent)));

    [Fact]
    public void A_visitor_is_one_client_whichever_of_their_networks_addresses_they_use()
    {
        var addresses = Addresses(Secret);

        string first = addresses.Of(Request(Proxy, "2001:db8:1:2::1", Secret));

        Assert.Equal(first, addresses.Of(Request(Proxy, "2001:db8:1:2:ffff::9", Secret)));
        Assert.NotEqual(first, addresses.Of(Request(Proxy, "2001:db8:1:3::1", Secret)));
        Assert.Equal("203.0.113.9", addresses.Of(Request(Proxy, "::ffff:203.0.113.9", Secret)));
    }

    [Fact]
    public void Whether_the_rule_works_is_said_once_and_never_with_the_secret()
    {
        var addresses = Addresses(Secret);
        for (int i = 0; i < 3; i++)
        {
            addresses.Of(Request(Proxy, "203.0.113.9", Secret));
            addresses.Of(Request(Proxy, "203.0.113.9", "a wrong one"));
        }

        Assert.Single(logs.Messages, m => m.Contains("told apart", StringComparison.Ordinal));
        Assert.Single(logs.Messages, m => m.Contains(ClientAddresses.SecretHeader, StringComparison.Ordinal));
        Assert.DoesNotContain(logs.Messages, m => m.Contains(Secret, StringComparison.Ordinal) || m.Contains("a wrong one", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("too-short")]
    [InlineData("thirty-two characters with spaces in")]
    public async Task The_server_wont_start_with_a_secret_that_is_easy_to_guess_or_cant_be_sent(string secret)
    {
        var refused = await Assert.ThrowsAsync<SettingsException>(() => RunningApp.StartAsync("--CloudflareProxy:Secret", secret));

        Assert.Contains("CloudflareProxy:Secret", refused.Message);
        Assert.DoesNotContain(secret, refused.Message);
    }

    [Fact]
    public async Task The_server_starts_with_a_good_one_or_an_empty_one()
    {
        foreach (string secret in new[] { Secret, "" })
        {
            await using var app = await RunningApp.StartAsync("--CloudflareProxy:Secret", secret);

            Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync("/health")).StatusCode);
        }
    }

    private ClientAddresses Addresses(string? secret)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection([new("CloudflareProxy:Secret", secret)]).Build();
        var factory = LoggerFactory.Create(l => l.AddProvider(logs));
        return new(config, factory.CreateLogger<ClientAddresses>());
    }

    private static HttpContext Request(string remote, string? visitor, string? secret)
    {
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = IPAddress.Parse(remote);
        if (visitor is not null)
        {
            http.Request.Headers["CF-Connecting-IP"] = visitor;
        }

        if (secret is not null)
        {
            http.Request.Headers[ClientAddresses.SecretHeader] = secret;
        }

        return http;
    }
}
