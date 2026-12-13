using System.Net;
using System.Text.Json;
using System.Threading.RateLimiting;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lapillos.Tests;

/// <summary>
/// Each Person's own writing limit beneath the app's, and what each Person's requests have cost: their own, and their
/// share for an admin.
/// </summary>
public sealed class PersonCostsTests : IAsyncDisposable
{
    /// <summary>A dollar for a million tokens in, two for a million out, for the scripted model.</summary>
    private static readonly string[] Priced = ["--Scripted:Prices:Input", "1", "--Scripted:Prices:Output", "2"];

    private readonly LogRecorder logs = new();
    private readonly List<RunningApp> apps = [];
    private readonly List<HttpClient> clients = [];

    public async ValueTask DisposeAsync()
    {
        foreach (var client in clients)
        {
            client.Dispose();
        }

        foreach (var app in apps)
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public void Each_Person_may_write_a_few_journeys_an_hour_beneath_the_apps_limit_by_default()
    {
        var limit = new WritingLimit();

        Assert.Equal((300, 6, 120, 3), (limit.PerHour, limit.AtOnce, limit.PerPerson.PerHour, limit.PerPerson.AtOnce));
    }

    [Fact]
    public void A_Persons_own_limit_is_checked_first_and_leaves_others_theirs()
    {
        using var limiter = new WritingLimiter(new WritingLimit { PerHour = 10, AtOnce = 5, PerPerson = new() { PerHour = 2, AtOnce = 5 } });
        var (ada, bea) = (Guid.NewGuid(), Guid.NewGuid());

        Take(limiter, ada);
        Take(limiter, ada);
        var (refused, why) = limiter.Take(ada, 1);
        using var held = refused;

        Assert.False(refused.IsAcquired);
        Assert.Equal(WritingLimitCodes.PersonLimit, why);
        Assert.True(refused.TryGetMetadata(MetadataName.RetryAfter, out _));
        Take(limiter, bea);
    }

    [Fact]
    public void The_apps_limit_applies_to_everyone_together()
    {
        using var limiter = new WritingLimiter(new WritingLimit { PerHour = 3, AtOnce = 5, PerPerson = new() { PerHour = 2, AtOnce = 5 } });
        var (ada, bea) = (Guid.NewGuid(), Guid.NewGuid());
        Take(limiter, ada);
        Take(limiter, ada);
        Take(limiter, bea);

        var (refused, why) = limiter.Take(bea, 1);
        using var held = refused;

        Assert.False(refused.IsAcquired);
        Assert.Equal(WritingLimitCodes.AppLimit, why);
    }

    [Fact]
    public void A_request_one_limit_turns_away_costs_nothing_of_the_other()
    {
        using var limiter = new WritingLimiter(new WritingLimit { PerHour = 2, AtOnce = 5, PerPerson = new() { PerHour = 2, AtOnce = 5 } });
        var (ada, bea) = (Guid.NewGuid(), Guid.NewGuid());
        Take(limiter, ada);
        Take(limiter, bea);

        // The app's hour is spent, so Ada is turned away by it, and keeps their own allowance for later.
        var (refused, why) = limiter.Take(ada, 1);
        refused.Dispose();
        Assert.Equal(WritingLimitCodes.AppLimit, why);

        // Asking for more than their own hour allows is refused by their limit, and takes nothing of the app's.
        using var lone = new WritingLimiter(new WritingLimit { PerHour = 3, AtOnce = 5, PerPerson = new() { PerHour = 1, AtOnce = 5 } });
        Take(lone, ada);
        var (tooMuch, mine) = lone.Take(ada, 1);
        tooMuch.Dispose();
        Assert.Equal(WritingLimitCodes.PersonLimit, mine);
        Take(lone, bea);
        Take(lone, null);
    }

    [Fact]
    public void A_Person_may_have_only_so_many_requests_in_progress()
    {
        using var limiter = new WritingLimiter(new WritingLimit { PerHour = 60, AtOnce = 6, PerPerson = new() { PerHour = 60, AtOnce = 2 } });
        var ada = Guid.NewGuid();

        var first = limiter.Take(ada, 1).Lease;
        var second = limiter.Take(ada, 1).Lease;
        var (third, why) = limiter.Take(ada, 1);

        Assert.True(first.IsAcquired && second.IsAcquired);
        Assert.False(third.IsAcquired);
        Assert.Equal(WritingLimitCodes.PersonLimit, why);
        first.Dispose();
        using var fourth = limiter.Take(ada, 1).Lease;
        Assert.True(fourth.IsAcquired);
        second.Dispose();
        third.Dispose();
    }

    [Fact]
    public async Task A_reader_over_their_own_limit_is_told_so_and_others_can_still_write()
    {
        var app = await StartWithAdminAsync("--WritingLimit:PerPerson:PerHour", "1");
        var bea = await AddReaderAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartJourneyAsync(bea, "Lava");
        await ExploreAsync(bea, id, root);

        var refused = await bea.PostAsync($"/api/journeys/{id}/concepts/{root}/tellMeMore", null);
        var (adaId, adaRoot) = await StartJourneyAsync(app.Client, "Ash");

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal("personLimit", await CodeAsync(refused));
        Assert.NotNull(refused.Headers.RetryAfter);
        await ExploreAsync(app.Client, adaId, adaRoot);
    }

    [Fact]
    public async Task The_apps_limit_says_so_when_it_is_the_one_reached()
    {
        var app = await StartWithAdminAsync("--WritingLimit:PerHour", "1");
        var bea = await AddReaderAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartJourneyAsync(bea, "Lava");
        await ExploreAsync(bea, id, root);
        var (adaId, adaRoot) = await StartJourneyAsync(app.Client, "Ash");

        var refused = await app.Client.PostAsync($"/api/journeys/{adaId}/concepts/{adaRoot}/explore", null);

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal("appLimit", await CodeAsync(refused));
    }

    [Fact]
    public async Task With_no_sign_in_only_the_apps_limit_applies()
    {
        var app = await StartAsync("--WritingLimit:PerPerson:PerHour", "1", "--WritingLimit:PerHour", "2");
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        await ExploreAsync(app.Client, id, root, "tellMeMore");

        var refused = await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/moreTopics", null);

        Assert.Equal("appLimit", await CodeAsync(refused));
    }

    [Fact]
    public async Task Each_Person_sees_what_their_own_requests_cost_and_an_admin_sees_everyones_share()
    {
        var app = await StartWithAdminAsync(Priced);
        var bea = await AddReaderAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartJourneyAsync(bea, "Lava");
        await ExploreAsync(bea, id, root);

        var beas = await GetJsonAsync(bea, "/api/me/costs");
        var adas = await GetJsonAsync(app.Client, "/api/me/costs");
        var all = await GetJsonAsync(app.Client, "/api/admin/costs");
        var people = await GetJsonAsync(app.Client, "/api/admin/people");

        Assert.True(beas.GetProperty("total").GetProperty("calls").GetInt32() > 0);
        Assert.True(beas.GetProperty("total").GetProperty("cost").GetDecimal() > 0);
        Assert.Equal(beas.GetProperty("total").GetRawText(), beas.GetProperty("thisMonth").GetRawText());
        Assert.Equal(0, adas.GetProperty("total").GetProperty("calls").GetInt32());
        Assert.Equal(all.GetProperty("total").GetRawText(), beas.GetProperty("total").GetRawText());
        var share = Assert.Single(all.GetProperty("people").EnumerateArray());
        Assert.Equal(("Bea", false), (share.GetProperty("name").GetString(), share.GetProperty("removed").GetBoolean()));
        Assert.Equal(beas.GetProperty("total").GetRawText(), share.GetProperty("total").GetRawText());
        Assert.Equal(beas.GetProperty("thisMonth").GetRawText(), share.GetProperty("thisMonth").GetRawText());
        Assert.Equal(
            [0, beas.GetProperty("thisMonth").GetProperty("calls").GetInt32()],
            people.EnumerateArray().Select(p => p.GetProperty("costThisMonth").GetProperty("calls").GetInt32()));
    }

    [Fact]
    public async Task What_a_removed_Person_asked_for_stays_in_the_apps_costs_as_theirs()
    {
        var app = await StartWithAdminAsync(Priced);
        var bea = await AddReaderAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartJourneyAsync(bea, "Lava");
        await ExploreAsync(bea, id, root);
        var beaId = (await GetJsonAsync(bea, "/api/me")).GetProperty("id").GetGuid();

        (await app.Client.DeleteAsync($"/api/admin/people/{beaId}")).EnsureSuccessStatusCode();
        var share = Assert.Single((await GetJsonAsync(app.Client, "/api/admin/costs")).GetProperty("people").EnumerateArray());

        Assert.Equal((beaId, true), (share.GetProperty("id").GetGuid(), share.GetProperty("removed").GetBoolean()));
        Assert.True(share.GetProperty("total").GetProperty("calls").GetInt32() > 0);
    }

    [Fact]
    public async Task Only_an_admin_sees_the_apps_costs()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddReaderAsync(app, "Bea", "bea@example.com");

        var refused = await bea.GetAsync("/api/admin/costs");

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("adminOnly", await CodeAsync(refused));
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync("/api/costs")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await bea.GetAsync("/api/me/costs")).StatusCode);
    }

    [Theory]
    [InlineData("PerPerson:PerHour")]
    [InlineData("PerPerson:AtOnce")]
    public async Task A_Persons_limit_below_one_stops_the_server_starting(string setting) =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => RunningApp.StartAsync($"--WritingLimit:{setting}", "0"));

    private static void Take(WritingLimiter limiter, Guid? person)
    {
        var (lease, why) = limiter.Take(person, 1);
        Assert.True(lease.IsAcquired, $"Refused by {why}");
        lease.Dispose();
    }

    private async Task<RunningApp> StartAsync(params string[] settings)
    {
        var app = await RunningApp.StartAsync(s => s.AddSingleton<ILoggerProvider>(logs), settings);
        apps.Add(app);
        return app;
    }

    /// <summary>A server in Links mode whose own client is Ada, the first admin, signed in through the setup link.</summary>
    private async Task<RunningApp> StartWithAdminAsync(params string[] more)
    {
        var app = await StartAsync(["--SignIn:Mode", "Links", "--SignIn:PublicUrl", "http://127.0.0.1", .. more]);
        string token = logs.Newest("SetupLink")!.Split('#')[1];
        await GetJsonAsync(app.Client, "/api/invites/accept", new { token, name = "Ada", email = "ada@example.com" });
        return app;
    }

    private async Task<HttpClient> AddReaderAsync(RunningApp app, string name, string email)
    {
        var made = await GetJsonAsync(app.Client, "/api/admin/invites", new { role = "reader" });
        var client = new HttpClient { BaseAddress = app.Client.BaseAddress };
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        clients.Add(client);
        await GetJsonAsync(client, "/api/invites/accept", new { token = made.GetProperty("link").GetString()!.Split('#')[1], name, email });
        return client;
    }

    private static async Task<(string Id, string Root)> StartJourneyAsync(HttpClient client, string concept)
    {
        var journey = await GetJsonAsync(client, "/api/journeys", new { concept });
        return (journey.GetProperty("id").GetString()!, journey.GetProperty("rootId").GetString()!);
    }

    /// <summary>Asks, and reads the whole answer, so that the Concept is free again.</summary>
    private static async Task ExploreAsync(HttpClient client, string id, string concept, string ask = "explore")
    {
        var response = await client.PostAsync($"/api/journeys/{id}/concepts/{concept}/{ask}", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("\"type\":\"done\"", await response.Content.ReadAsStringAsync());
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string address, object? body = null)
    {
        var response = body is null ? await client.GetAsync(address) : await client.PostAsJsonAsync(address, body);
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();
}
