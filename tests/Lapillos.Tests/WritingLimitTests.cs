using System.Net;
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
    [InlineData("explore", null)]
    [InlineData("tellMeMore", null)]
    [InlineData("moreTopics", null)]
    [InlineData("question", """{ "question": "Why is it hot?" }""")]
    [InlineData("ownTopic", """{ "section": 1 }""")]
    [InlineData("highlight", """{ "highlight": "molten rock", "section": 1, "start": 0 }""")]
    [InlineData("refresh", null)]
    public async Task Every_request_that_writes_counts(string ask, string? body)
    {
        await using var app = await RunningApp.StartAsync("--WritingLimit:PerHour", "1");
        var (id, _) = await StartAsync(app, "Lava");
        await app.Client.PostAsync($"/api/journeys/{id}/concepts/c999/explore", null);

        var refused = await app.Client.PostAsync($"/api/journeys/{id}/concepts/c999/{ask}", Json(body));

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
    }

    [Fact]
    public async Task Asking_again_for_an_answers_topic_is_not_counted_since_nothing_is_written()
    {
        await using var app = await RunningApp.StartAsync("--WritingLimit:PerHour", "4");
        var (id, root) = await StartAsync(app, "Lava");
        await AskAsync(app, id, root, "explore");
        await AskAsync(app, id, root, "question", """{ "question": "Why is it hot?" }""");
        string? first = await AskAsync(app, id, root, "ownTopic", """{ "section": 1 }""");
        Assert.NotNull(first);

        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(first, await AskAsync(app, id, root, "ownTopic", """{ "section": 1 }"""));
        }

        // Three paid requests so far, so one more is allowed, and no more.
        await AskAsync(app, id, root, "tellMeMore");
        var refused = await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/moreTopics", null);
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
    }

    [Fact]
    public async Task Highlighting_words_again_is_not_counted_since_nothing_is_written()
    {
        await using var app = await RunningApp.StartAsync("--WritingLimit:PerHour", "3");
        var (id, root) = await StartAsync(app, "Lava");
        await AskAsync(app, id, root, "explore");
        string? first = await AskAsync(app, id, root, "highlight", Highlight("molten rock", 0));
        Assert.NotNull(first);

        // The same words, anywhere in the Concept, and however they are spaced or capitalised.
        Assert.Equal(first, await AskAsync(app, id, root, "highlight", Highlight("molten rock", 0)));
        Assert.Equal(first, await AskAsync(app, id, root, "highlight", Highlight("  Molten   rock ", 7)));

        // Two paid requests so far, so one more is allowed, and no more.
        await AskAsync(app, id, root, "highlight", Highlight("cooling", 20));
        var refused = await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/highlight", Json(Highlight("crust", 30)));
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
    }

    private static string Highlight(string words, int start) =>
        JsonSerializer.Serialize(new { highlight = words, section = 0, start });

    [Fact]
    public async Task Requests_that_write_nothing_are_not_limited()
    {
        await using var app = await RunningApp.StartAsync("--WritingLimit:PerHour", "1");
        var (id, _) = await StartAsync(app, "Lava");
        await app.Client.PostAsync($"/api/journeys/{id}/concepts/c999/explore", null);

        for (int i = 0; i < 3; i++)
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
        {
            Assert.True(second.IsAcquired);
        }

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

    [Fact]
    public void Writing_several_Sections_takes_that_many_of_the_hour_and_one_place_among_those_in_progress()
    {
        using var limiter = new WritingLimit { PerHour = 5, AtOnce = 2 }.CreateLimiter();

        using (var refresh = limiter.AttemptAcquire(3))
        {
            Assert.True(refresh.IsAcquired);
            using var meanwhile = limiter.AttemptAcquire();
            Assert.True(meanwhile.IsAcquired);
        }
        using var tooMuch = limiter.AttemptAcquire(2);
        Assert.False(tooMuch.IsAcquired);
        Assert.True(tooMuch.TryGetMetadata(System.Threading.RateLimiting.MetadataName.RetryAfter, out _));
        // Refused for the hour, so it holds no place among those in progress.
        using var last = limiter.AttemptAcquire();
        Assert.True(last.IsAcquired);
    }

    [Fact]
    public void More_Sections_than_the_hour_ever_allows_are_refused_with_no_time_to_try_again()
    {
        using var limiter = new WritingLimit { PerHour = 2, AtOnce = 1 }.CreateLimiter();

        using var refused = limiter.AttemptAcquire(3);

        Assert.False(refused.IsAcquired);
        Assert.False(refused.TryGetMetadata(System.Threading.RateLimiting.MetadataName.RetryAfter, out _));
        using var next = limiter.AttemptAcquire(2);
        Assert.True(next.IsAcquired);
    }

    [Fact]
    public async Task Writing_a_Concept_afresh_counts_once_for_each_of_its_Sections()
    {
        await using var app = await RunningApp.StartAsync("--WritingLimit:PerHour", "5");
        var (id, root) = await StartAsync(app, "Lava");
        await AskAsync(app, id, root, "explore");
        await AskAsync(app, id, root, "tellMeMore");

        // Two Sections, so two of the hour's five, after the two that wrote them.
        await AskAsync(app, id, root, "refresh");

        var refused = await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/refresh", null);
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        await AskAsync(app, id, root, "tellMeMore");
    }

    [Theory]
    [InlineData("PerHour")]
    [InlineData("AtOnce")]
    public async Task A_limit_below_one_stops_the_server_starting(string setting) => await Assert.ThrowsAsync<InvalidOperationException>(() => RunningApp.StartAsync($"--WritingLimit:{setting}", "0"));

    private static async Task<(string Id, string Root)> StartAsync(RunningApp app, string concept)
    {
        var response = await app.Client.PostAsJsonAsync("/api/journeys", new { concept });
        response.EnsureSuccessStatusCode();
        var journey = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (journey.GetProperty("id").GetString()!, journey.GetProperty("rootId").GetString()!);
    }

    private static StringContent? Json(string? body) =>
        body is null ? null : new StringContent(body, System.Text.Encoding.UTF8, "application/json");

    /// <summary>Asks, and reads the whole answer, so that the Concept is free again.</summary>
    /// <returns>The Concept the answer connected, if any.</returns>
    private static async Task<string?> AskAsync(RunningApp app, string id, string concept, string ask, string? body = null)
    {
        var response = await app.Client.PostAsync($"/api/journeys/{id}/concepts/{concept}/{ask}", Json(body));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var events = (await response.Content.ReadAsStringAsync())
            .Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonDocument.Parse(l).RootElement).ToList();
        Assert.Equal("done", events[^1].GetProperty("type").GetString());
        return events.Where(e => e.GetProperty("type").GetString() == "connected")
            .Select(e => e.GetProperty("concepts")[0].GetProperty("id").GetString()).LastOrDefault();
    }

    private static async Task<int> SectionsAsync(RunningApp app, string id, string concept) =>
        (await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/concepts/{concept}/sections")).GetArrayLength();
}
