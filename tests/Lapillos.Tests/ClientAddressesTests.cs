using System.Net;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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
    [InlineData(null)]
    [InlineData("not an address")]
    public void Visitors_are_not_said_to_be_told_apart_without_their_address(string? visitor)
    {
        var addresses = Addresses(Secret);

        Assert.Equal(Proxy, addresses.Of(Request(Proxy, visitor, Secret)));

        Assert.Contains("no visitor's address", Assert.Single(logs.Messages), StringComparison.Ordinal);
        // It is said once a request does have one.
        addresses.Of(Request(Proxy, "203.0.113.9", Secret));
        Assert.Contains(logs.Messages, m => m.Contains("told apart", StringComparison.Ordinal));
    }

    /// <summary>As behind Fly: every connection is the proxy's, and only the headers tell visitors apart.</summary>
    [Theory]
    [InlineData("public link", 3)]
    [InlineData("email", 10)]
    [InlineData("passkey", Passkeys.SignInsPerMinute)]
    public async Task Behind_a_proxy_each_visitor_has_limits_of_their_own_only_with_the_secret(string limit, int most)
    {
        await using var app = await RunningApp.StartAsync(
            s => s.AddSingleton<IStartupFilter, FromProxy>(),
            "--SignIn:Mode", "Links", "--SignIn:PublicUrl", "http://localhost", "--PublicLinks:PerMinute", "3",
            "--Email:Smtp:Host", "localhost", "--Email:Smtp:Port", "1025", "--Email:Smtp:Tls", "None",
            "--Email:Smtp:From", "Lapillos <lapillos@example.com>", "--CloudflareProxy:Secret", Secret);
        int asked = 0;
        async Task<HttpStatusCode> AskAsync(string visitor, string? secret)
        {
            var request = limit switch
            {
                "public link" => new HttpRequestMessage(HttpMethod.Get, "/api/public/unknown"),
                // Another address each time, so that only the limit per client is reached.
                "email" => new HttpRequestMessage(HttpMethod.Post, "/api/sign-in/email")
                {
                    Content = JsonContent.Create(new { email = $"someone{asked++}@example.com" }),
                },
                _ => new HttpRequestMessage(HttpMethod.Post, "/api/sign-in/passkey/options") { Content = JsonContent.Create(new { }) },
            };
            request.Headers.Add("CF-Connecting-IP", visitor);
            if (secret is not null)
            {
                request.Headers.Add(ClientAddresses.SecretHeader, secret);
            }

            return (await app.Client.SendAsync(request)).StatusCode;
        }

        for (int i = 0; i < most; i++)
        {
            Assert.NotEqual(HttpStatusCode.TooManyRequests, await AskAsync("203.0.113.1", Secret));
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await AskAsync("203.0.113.1", Secret));
        Assert.NotEqual(HttpStatusCode.TooManyRequests, await AskAsync("203.0.113.2", Secret));

        // Without the right secret, a visitor can't have a limit of their own by naming another address.
        for (int i = 0; i < most; i++)
        {
            Assert.NotEqual(HttpStatusCode.TooManyRequests, await AskAsync($"198.51.100.{i + 1}", i % 2 == 0 ? null : "a wrong one"));
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await AskAsync("198.51.100.200", null));
    }

    [Theory]
    [InlineData("too-short")]
    [InlineData("                                        ")]
    [InlineData(" " + Secret)]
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

    private sealed class FromProxy : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((http, rest) =>
            {
                http.Connection.RemoteIpAddress = IPAddress.Parse(Proxy);
                return rest(http);
            });
            next(app);
        };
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
