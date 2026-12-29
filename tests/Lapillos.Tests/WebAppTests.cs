using System.Net;

namespace Lapillos.Tests;

/// <summary>The server serving a built web app, as it does once deployed.</summary>
public sealed class WebAppTests : IAsyncLifetime
{
    private const string Index = "<!doctype html><title>Lapillos</title>";
    private const string Script = "console.log('lapillos');";

    private readonly string webRoot = Path.Combine(Path.GetTempPath(), $"lapillos-web-{Guid.NewGuid()}");
    private RunningApp app = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(Path.Combine(webRoot, "assets"));
        await File.WriteAllTextAsync(Path.Combine(webRoot, "index.html"), Index);
        await File.WriteAllTextAsync(Path.Combine(webRoot, "assets", "index-Ab12Cd34.js"), Script);
        await File.WriteAllTextAsync(Path.Combine(webRoot, "favicon.svg"), "<svg/>");
        app = await RunningApp.StartAsync("--webroot", webRoot);
    }

    public async Task DisposeAsync()
    {
        await app.DisposeAsync();
        Directory.Delete(webRoot, recursive: true);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/journeys")]
    [InlineData("/journeys/0b6e0c8e-7a39-4c43-8f0e-0e5d1f4b9b51?concept=c3")]
    public async Task Pages_of_the_web_app_are_its_index_page_and_never_kept(string address)
    {
        var response = await app.Client.GetAsync(address);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Index, await response.Content.ReadAsStringAsync());
        Assert.True(response.Headers.CacheControl?.NoCache);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/journeys/0b6e0c8e-7a39-4c43-8f0e-0e5d1f4b9b51")]
    [InlineData("/assets/index-Ab12Cd34.js")]
    [InlineData("/api/journeys")]
    [InlineData("/api/nothing-here")]
    public async Task Every_answer_says_what_the_page_may_load(string address)
    {
        var response = await app.Client.GetAsync(address);

        Assert.Equal(ContentSecurityPolicy.Policy, Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
    }

    [Fact]
    public async Task A_refusal_says_it_too()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/journeys");
        request.Headers.Add("Sec-Fetch-Site", "cross-site");

        var response = await app.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(ContentSecurityPolicy.Policy, Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
    }

    [Fact]
    public void Pages_load_scripts_and_requests_from_the_app_and_images_sound_and_film_from_wikimedia_only()
    {
        var policy = ContentSecurityPolicy.Policy.Split(';', StringSplitOptions.TrimEntries)
            .ToDictionary(d => d.Split(' ')[0], d => d.Split(' ')[1..]);

        Assert.Equal(["'none'"], policy["default-src"]);
        Assert.Equal(["'self'"], policy["script-src"]);
        Assert.Equal(["'self'"], policy["connect-src"]);
        Assert.Equal(["'self'", "blob:", "https://upload.wikimedia.org", "https://thumb.wikimedia.org"], policy["img-src"]);
        Assert.Equal(["https://upload.wikimedia.org", "https://thumb.wikimedia.org"], policy["media-src"]);
        Assert.Equal(["'none'"], policy["frame-ancestors"]);
        Assert.False(policy.ContainsKey("frame-src"));
        Assert.DoesNotContain(policy.Values.SelectMany(v => v), v => v.Contains("unsafe") || v is "data:" or "*" or "https:");
    }

    [Fact]
    public async Task Named_assets_are_served_and_kept_for_good()
    {
        var response = await app.Client.GetAsync("/assets/index-Ab12Cd34.js");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Script, await response.Content.ReadAsStringAsync());
        Assert.Equal("public, max-age=31536000, immutable", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Other_files_are_served_but_checked_each_time()
    {
        var response = await app.Client.GetAsync("/favicon.svg");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoCache);
    }

    [Fact]
    public async Task The_manifest_says_what_it_is_so_that_a_phone_can_install_the_app()
    {
        await File.WriteAllTextAsync(Path.Combine(webRoot, "manifest.webmanifest"), "{}");

        var response = await app.Client.GetAsync("/manifest.webmanifest");

        Assert.Equal("application/manifest+json", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoCache);
    }

    [Theory]
    [InlineData("/assets/missing.js")]
    [InlineData("/missing.png")]
    [InlineData("/api/nothing")]
    [InlineData("/api/journeys/not-an-id")]
    [InlineData("/api/data.json")]
    public async Task Missing_files_and_unknown_api_addresses_are_not_found_rather_than_the_index_page(string address)
    {
        var response = await app.Client.GetAsync(address);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.NotEqual(Index, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_api_still_answers()
    {
        var response = await app.Client.GetAsync("/api/journeys");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
    }
}

/// <summary>The server in development, where Vite's dev server serves the web app.</summary>
public class WebAppInDevelopmentTests
{
    [Fact]
    public async Task Without_a_built_web_app_only_the_api_answers()
    {
        var empty = Directory.CreateTempSubdirectory("lapillos-web-");
        try
        {
            await using var app = await RunningApp.StartAsync("--webroot", empty.FullName);

            Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync("/")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync("/api/journeys")).StatusCode);
        }
        finally
        {
            empty.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Requests_for_a_host_not_allowed_are_refused()
    {
        await using var app = await RunningApp.StartAsync("--AllowedHosts", "lapillos.example");

        Assert.Equal(HttpStatusCode.BadRequest, (await app.Client.GetAsync("/api/journeys")).StatusCode);
    }
}
