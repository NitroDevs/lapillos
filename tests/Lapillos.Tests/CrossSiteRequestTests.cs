using System.Net;
using System.Text.Json;

namespace Lapillos.Tests;

public class CrossSiteRequestTests
{
    [Theory]
    [InlineData("cross-site")]
    [InlineData("same-site")]
    public async Task A_journey_is_not_started_from_another_sites_page(string site)
    {
        await using var app = await RunningApp.StartAsync();

        var response = await app.Client.SendAsync(Start("Lava", ("Sec-Fetch-Site", site), ("Origin", "https://evil.example")));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, (await app.Client.GetFromJsonAsync<JsonElement>("/api/journeys")).GetProperty("total").GetInt32());
    }

    [Theory]
    [InlineData("same-origin")]
    [InlineData("none")]
    public async Task A_journey_is_started_from_the_apps_own_page_or_a_typed_address(string site)
    {
        await using var app = await RunningApp.StartAsync();

        var response = await app.Client.SendAsync(Start("Lava", ("Sec-Fetch-Site", site), ("Origin", Own(app))));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("https://evil.example")]
    [InlineData("http://127.0.0.1:1")]
    [InlineData("null")]
    [InlineData("not an address")]
    public async Task Without_sec_fetch_site_the_origin_must_be_this_server(string origin)
    {
        await using var app = await RunningApp.StartAsync();

        var response = await app.Client.SendAsync(Start("Lava", ("Origin", origin)));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Without_sec_fetch_site_this_servers_own_origin_is_let_in()
    {
        await using var app = await RunningApp.StartAsync();

        var response = await app.Client.SendAsync(Start("Lava", ("Origin", Own(app))));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_request_that_no_page_made_is_let_in()
    {
        await using var app = await RunningApp.StartAsync();

        var response = await app.Client.SendAsync(Start("Lava"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Another_site_can_neither_change_delete_nor_download_a_journey()
    {
        await using var app = await RunningApp.StartAsync();
        var (id, root) = await StartAsync(app);

        var lastRead = new HttpRequestMessage(HttpMethod.Put, $"/api/journeys/{id}/last-read")
        {
            Content = JsonContent.Create(new { conceptId = root }),
        };
        Assert.Equal(HttpStatusCode.Forbidden, (await app.Client.SendAsync(CrossSite(lastRead))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await app.Client.SendAsync(CrossSite(new(HttpMethod.Get, $"/api/journeys/{id}/export"))))
            .StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await app.Client.SendAsync(CrossSite(new(HttpMethod.Delete, $"/api/journeys/{id}"))))
            .StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync($"/api/journeys/{id}")).StatusCode);
    }

    [Theory]
    [InlineData("explore")]
    [InlineData("tellMeMore")]
    [InlineData("moreTopics")]
    [InlineData("question")]
    [InlineData("ownTopic")]
    [InlineData("highlight")]
    [InlineData("refresh")]
    [InlineData("tieTogether")]
    [InlineData("versions/1/restore")]
    public async Task Another_site_cant_ask_for_writing_and_its_tries_cost_nothing_of_the_limit(string ask)
    {
        await using var app = await RunningApp.StartAsync("--WritingLimit:PerHour", "1");
        var (id, root) = await StartAsync(app);

        for (int i = 0; i < 3; i++)
        {
            var refused = await app.Client.SendAsync(CrossSite(new(HttpMethod.Post, $"/api/journeys/{id}/concepts/{root}/{ask}")
            {
                Content = JsonContent.Create(new { question = "Why is it hot?", section = 1, highlight = "molten rock", start = 0 }),
            }));
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        var explored = await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null);
        Assert.Equal(HttpStatusCode.OK, explored.StatusCode);
        Assert.Contains("\"type\":\"done\"", await explored.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Pages_of_the_web_app_open_from_a_link_on_another_site()
    {
        string webRoot = Path.Combine(Path.GetTempPath(), $"lapillos-web-{Guid.NewGuid()}");
        Directory.CreateDirectory(webRoot);
        await File.WriteAllTextAsync(Path.Combine(webRoot, "index.html"), "<!doctype html><title>Lapillos</title>");
        try
        {
            await using var app = await RunningApp.StartAsync("--webroot", webRoot);

            var response = await app.Client.SendAsync(CrossSite(new(HttpMethod.Get, "/journeys")));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        finally
        {
            Directory.Delete(webRoot, recursive: true);
        }
    }

    private static string Own(RunningApp app) => app.Client.BaseAddress!.GetLeftPart(UriPartial.Authority);

    private static HttpRequestMessage Start(string concept, params (string Name, string Value)[] headers)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/journeys") { Content = JsonContent.Create(new { concept }) };
        foreach (var (name, value) in headers)
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        return request;
    }

    private static HttpRequestMessage CrossSite(HttpRequestMessage request)
    {
        request.Headers.TryAddWithoutValidation("Sec-Fetch-Site", "cross-site");
        return request;
    }

    private static async Task<(string Id, string Root)> StartAsync(RunningApp app)
    {
        var response = await app.Client.SendAsync(Start("Lava"));
        response.EnsureSuccessStatusCode();
        var journey = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (journey.GetProperty("id").GetString()!, journey.GetProperty("rootId").GetString()!);
    }
}
