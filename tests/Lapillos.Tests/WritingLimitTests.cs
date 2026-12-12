using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Lapillos.Tests;

public class WritingLimitTests
{
    [Fact]
    public async Task Asking_for_more_writing_than_the_hour_allows_is_refused_before_anything_is_written()
    {
        await using var app = await RunningApp.StartAsync("--WritingLimit:PerHour", "2");
        var (id, root) = await StartAsync(app, "Lava");

        var explored = await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null);
        Assert.Equal(HttpStatusCode.OK, explored.StatusCode);
        Assert.Contains("\"type\":\"done\"", await explored.Content.ReadAsStringAsync());
        // A request for a Concept that isn't there still counts.
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.PostAsync($"/api/journeys/{id}/concepts/c999/explore", null)).StatusCode);

        var refused = await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/tellMeMore", null);

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.InRange(refused.Headers.RetryAfter?.Delta ?? TimeSpan.Zero, TimeSpan.FromSeconds(1), TimeSpan.FromHours(1));
        Assert.Equal(1, await SectionsAsync(app, id, root));
    }

    [Theory]
    [InlineData("explore")]
    [InlineData("tellMeMore")]
    [InlineData("moreTopics")]
    public async Task Every_request_that_writes_counts(string ask)
    {
        await using var app = await RunningApp.StartAsync("--WritingLimit:PerHour", "1");
        var (id, _) = await StartAsync(app, "Lava");
        await app.Client.PostAsync($"/api/journeys/{id}/concepts/c999/explore", null);

        var refused = await app.Client.PostAsync($"/api/journeys/{id}/concepts/c999/{ask}", null);

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
    }

    [Fact]
    public async Task Requests_that_write_nothing_are_not_limited()
    {
        await using var app = await RunningApp.StartAsync("--WritingLimit:PerHour", "1");
        var (id, _) = await StartAsync(app, "Lava");
        await app.Client.PostAsync($"/api/journeys/{id}/concepts/c999/explore", null);

        for (var i = 0; i < 3; i++)
        {
            await StartAsync(app, $"Ash {i}");
            Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync($"/api/journeys/{id}")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync("/api/journeys")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync("/api/search?q=lava")).StatusCode);
        }
    }

    [Fact]
    public void A_request_turned_away_for_others_in_progress_costs_nothing_of_the_hour()
    {
        using var limiter = new WritingLimit { PerHour = 2, AtOnce = 1 }.CreateLimiter();

        using (var first = limiter.AttemptAcquire())
        {
            Assert.True(first.IsAcquired);
            using var meanwhile = limiter.AttemptAcquire();
            Assert.False(meanwhile.IsAcquired);
        }
        using (var second = limiter.AttemptAcquire())
            Assert.True(second.IsAcquired);
        using var third = limiter.AttemptAcquire();

        Assert.False(third.IsAcquired);
    }

    [Fact]
    public void Several_requests_may_be_answered_at_once_up_to_the_limit()
    {
        using var limiter = new WritingLimit { PerHour = 60, AtOnce = 4 }.CreateLimiter();

        var leases = Enumerable.Range(0, 5).Select(_ => limiter.AttemptAcquire()).ToList();

        Assert.Equal([true, true, true, true, false], leases.Select(l => l.IsAcquired));
        leases.ForEach(l => l.Dispose());
    }

    [Theory]
    [InlineData("PerHour")]
    [InlineData("AtOnce")]
    public async Task A_limit_below_one_stops_the_server_starting(string setting)
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => RunningApp.StartAsync($"--WritingLimit:{setting}", "0"));
    }

    private static async Task<(string Id, string Root)> StartAsync(RunningApp app, string concept)
    {
        var response = await app.Client.PostAsJsonAsync("/api/journeys", new { concept });
        response.EnsureSuccessStatusCode();
        var journey = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (journey.GetProperty("id").GetString()!, journey.GetProperty("rootId").GetString()!);
    }

    private static async Task<int> SectionsAsync(RunningApp app, string id, string concept) =>
        (await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/concepts/{concept}/sections")).GetArrayLength();
}
