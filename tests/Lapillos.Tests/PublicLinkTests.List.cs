using System.Data.Common;
using System.Net;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Lapillos.Tests;

/// <summary>
/// The Public list: the owner puts a journey that has a public link on it, and anyone who visits sees it there, at an
/// address of its own, with nothing the public link keeps back.
/// </summary>
public sealed partial class PublicLinkTests
{
    private const string PublicList = "/api/public/journeys";

    [Fact]
    public async Task A_journey_with_a_public_link_is_listed_only_once_its_owner_says_so()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        await app.Client.PutAsJsonAsync($"/api/journeys/{id}/goal", new { goal = "How lava shapes islands" });
        var on = await PutJsonAsync(app.Client, $"/api/journeys/{id}/public");
        Assert.Equal(JsonValueKind.Null, on.GetProperty("listedAt").ValueKind);
        var anyone = Anyone(app);
        await AssertListedAsync(anyone);

        var listed = await PutJsonAsync(app.Client, $"/api/journeys/{id}/public/listed");

        string link = on.GetProperty("link").GetString()!;
        Assert.Equal(link, listed.GetProperty("link").GetString());
        var since = listed.GetProperty("listedAt").GetDateTime();
        Assert.Equal(since, (await PutJsonAsync(app.Client, $"/api/journeys/{id}/public/listed")).GetProperty("listedAt").GetDateTime());
        Assert.Equal(since, (await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("publicLink").GetProperty("listedAt").GetDateTime());

        var page = await GetJsonAsync(anyone, PublicList);
        Assert.Equal(1, page.GetProperty("total").GetInt32());
        var entry = Assert.Single(page.GetProperty("journeys").EnumerateArray());
        Assert.Equal(
            ["link", "name", "summary", "subject", "goal", "startedAt", "updatedAt", "topics", "connections", "crossLinks"],
            entry.EnumerateObject().Select(p => p.Name));
        var own = await GetJsonAsync(app.Client, $"/api/journeys/{id}");
        Assert.Equal(("Lava", "How lava shapes islands"), (entry.GetProperty("name").GetString(), entry.GetProperty("goal").GetString()));
        Assert.Equal(own.GetProperty("concepts").EnumerateArray().First().GetProperty("summary").GetString(), entry.GetProperty("summary").GetString());
        Assert.NotEmpty(entry.GetProperty("summary").GetString()!);
        Assert.Equal(own.GetProperty("updatedAt").GetDateTime(), entry.GetProperty("updatedAt").GetDateTime());
        Assert.InRange(entry.GetProperty("startedAt").GetDateTime(), DateTime.UtcNow.AddMinutes(-5), entry.GetProperty("updatedAt").GetDateTime());
        // Nor the owner, nor the link that is theirs to give out.
        Assert.DoesNotContain("Ada", page.GetRawText());
        Assert.DoesNotContain(Token(link), page.GetRawText());
    }

    [Fact]
    public async Task What_the_list_counts_is_what_the_public_map_shows()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        string[] suggested = [.. (await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("concepts").EnumerateArray()
            .Where(c => c.GetProperty("status").GetString() == "Unexplored").Select(c => c.GetProperty("id").GetString()!)];
        Assert.True(suggested.Length > 1);
        await PutJsonAsync(app.Client, $"/api/journeys/{id}/public");
        await PutJsonAsync(app.Client, $"/api/journeys/{id}/public/listed");
        var anyone = Anyone(app);

        // Topics suggested and not explored are on the owner's map alone.
        Assert.Equal((1, 0, 0), Counts(await EntryAsync(anyone)));
        await ExploreAsync(app.Client, id, suggested[0]);

        var entry = await EntryAsync(anyone);
        var map = await GetJsonAsync(anyone, $"/api/public/{Token(entry.GetProperty("link").GetString()!)}");
        Assert.Equal((2, 1, 0), Counts(entry));
        Assert.Equal((map.GetProperty("concepts").GetArrayLength(), map.GetProperty("crossLinks").GetArrayLength()),
            (entry.GetProperty("topics").GetInt32(), entry.GetProperty("crossLinks").GetInt32()));
    }

    [Fact]
    public async Task The_lists_address_shows_what_the_public_link_shows_and_ends_with_the_listing()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        string link = Token((await PutJsonAsync(app.Client, $"/api/journeys/{id}/public")).GetProperty("link").GetString()!);
        await PutJsonAsync(app.Client, $"/api/journeys/{id}/public/listed");
        var anyone = Anyone(app);
        string address = (await EntryAsync(anyone)).GetProperty("link").GetString()!;
        Assert.StartsWith("http://127.0.0.1/p/", address);
        string listed = Token(address);
        Assert.NotEqual(link, listed);
        foreach (string rest in new[] { "", $"/concepts/{root}/sections" })
        {
            Assert.Equal(await anyone.GetStringAsync($"/api/public/{link}{rest}"), await anyone.GetStringAsync($"/api/public/{listed}{rest}"));
        }

        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.DeleteAsync($"/api/journeys/{id}/public/listed")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.DeleteAsync($"/api/journeys/{id}/public/listed")).StatusCode);

        await AssertListedAsync(anyone);
        var gone = await anyone.GetAsync($"/api/public/{listed}");
        Assert.Equal((HttpStatusCode.NotFound, "linkUnknown"), (gone.StatusCode, await CodeAsync(gone)));
        Assert.Equal(HttpStatusCode.OK, (await anyone.GetAsync($"/api/public/{link}")).StatusCode);

        // Listed again, it has another address.
        await PutJsonAsync(app.Client, $"/api/journeys/{id}/public/listed");
        Assert.NotEqual(address, (await EntryAsync(anyone)).GetProperty("link").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await anyone.GetAsync($"/api/public/{listed}")).StatusCode);
    }

    [Fact]
    public async Task Turning_the_link_off_or_archiving_takes_a_journey_off_the_list_for_good()
    {
        var app = await StartWithAdminAsync();
        var (id, _) = await StartJourneyAsync(app.Client, "Lava");
        var anyone = Anyone(app);

        Assert.Equal((HttpStatusCode.Conflict, "publicLinkOff"), await ListAsync(app.Client, id));
        await PutJsonAsync(app.Client, $"/api/journeys/{id}/public");
        await PutJsonAsync(app.Client, $"/api/journeys/{id}/public/listed");
        string listed = Token((await EntryAsync(anyone)).GetProperty("link").GetString()!);
        await app.Client.DeleteAsync($"/api/journeys/{id}/public");
        await AssertListedAsync(anyone);
        Assert.Equal(HttpStatusCode.NotFound, (await anyone.GetAsync($"/api/public/{listed}")).StatusCode);

        // Turned on again, the link is off the list until its owner says so.
        string link = Token((await PutJsonAsync(app.Client, $"/api/journeys/{id}/public")).GetProperty("link").GetString()!);
        await AssertListedAsync(anyone);
        await PutJsonAsync(app.Client, $"/api/journeys/{id}/public/listed");
        await AssertListedAsync(anyone, "Lava");

        await app.Client.PutAsJsonAsync($"/api/journeys/{id}/archived", new { archived = true });
        await AssertListedAsync(anyone);
        Assert.Equal((HttpStatusCode.Conflict, "journeyArchived"), await ListAsync(app.Client, id));
        Assert.Equal(HttpStatusCode.OK, (await anyone.GetAsync($"/api/public/{link}")).StatusCode);
        await app.Client.PutAsJsonAsync($"/api/journeys/{id}/archived", new { archived = false });
        await AssertListedAsync(anyone);
    }

    [Fact]
    public async Task A_journey_deleted_or_whose_owner_is_removed_is_off_the_list()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var beaId = (await GetJsonAsync(bea, "/api/me")).GetProperty("id").GetGuid();
        var (beas, _) = await StartJourneyAsync(bea, "Ash");
        var (adas, _) = await StartJourneyAsync(app.Client, "Lava");
        foreach (var (client, id) in new[] { (bea, beas), (app.Client, adas) })
        {
            await PutJsonAsync(client, $"/api/journeys/{id}/public");
            await PutJsonAsync(client, $"/api/journeys/{id}/public/listed");
        }
        var anyone = Anyone(app);
        await AssertListedAsync(anyone, "Lava", "Ash");

        (await app.Client.DeleteAsync($"/api/admin/people/{beaId}")).EnsureSuccessStatusCode();
        await AssertListedAsync(anyone, "Lava");
        (await app.Client.DeleteAsync($"/api/journeys/{adas}")).EnsureSuccessStatusCode();
        await AssertListedAsync(anyone);
    }

    [Fact]
    public async Task Only_the_owner_lists_a_journey_or_takes_it_off()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com", "admin");
        var (id, _) = await StartJourneyAsync(app.Client, "Lava");
        await PutJsonAsync(app.Client, $"/api/journeys/{id}/public");
        string address = $"/api/journeys/{id}/public/listed";

        Assert.Equal(HttpStatusCode.NotFound, (await bea.PutAsync(address, null)).StatusCode);
        await ShareAsync(app.Client, id, "edit");
        await PutJsonAsync(app.Client, address);
        foreach (var refused in new[] { await bea.PutAsync(address, null), await bea.DeleteAsync(address) })
        {
            Assert.Equal((HttpStatusCode.Forbidden, "ownerOnly"), (refused.StatusCode, await CodeAsync(refused)));
        }
        var stranger = Anyone(app);
        stranger.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.DeleteAsync(address)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.PutAsync($"/api/journeys/{Guid.NewGuid()}/public/listed", null)).StatusCode);
        await AssertListedAsync(Anyone(app), "Lava");
    }

    [Fact]
    public async Task Everyone_who_may_read_a_journey_is_told_that_it_is_listed_wherever_they_see_it()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var beaId = (await GetJsonAsync(bea, "/api/me")).GetProperty("id").GetGuid();
        var (id, root) = await StartJourneyAsync(bea, "Lava");
        await StartJourneyAsync(bea, "Ash");
        await ShareAsync(bea, id, "edit");
        // Ada adds to it, so that it is in her own overview too.
        await ExploreAsync(app.Client, id, root);

        async Task AssertToldAsync(bool listed)
        {
            foreach (var (client, whose, mine) in new[] { (bea, "mine", "journeys"), (app.Client, "shared", "shared") })
            {
                bool[] told =
                [
                    (await GetJsonAsync(client, $"/api/journeys/{id}")).GetProperty("listed").GetBoolean(),
                    Named((await GetJsonAsync(client, $"/api/journeys?whose={whose}")).GetProperty("journeys")).GetProperty("listed").GetBoolean(),
                    (await GetJsonAsync(client, $"/api/journeys/{id}/overview")).GetProperty("setup").GetProperty("listed").GetBoolean(),
                    Named((await GetJsonAsync(client, "/api/me/overview")).GetProperty(mine)).GetProperty("listed").GetBoolean(),
                ];
                Assert.All(told, t => Assert.Equal(listed, t));
            }
        }

        static JsonElement Named(JsonElement journeys) => journeys.EnumerateArray().Single(j => j.GetProperty("name").GetString() == "Lava");

        await PutJsonAsync(bea, $"/api/journeys/{id}/public");
        await AssertToldAsync(false);
        string tag = (await app.Client.GetAsync($"/api/journeys/{id}")).Headers.ETag!.ToString();
        await PutJsonAsync(bea, $"/api/journeys/{id}/public/listed");
        await AssertToldAsync(true);
        // A canvas that asks again with its tag hears of it, and the owner's other journey isn't said to be listed.
        Assert.Equal(HttpStatusCode.OK, (await GetWithTagAsync(app.Client, $"/api/journeys/{id}", tag)).StatusCode);
        Assert.Equal(
            [("Ash", false), ("Lava", true)],
            (await GetJsonAsync(bea, "/api/journeys")).GetProperty("journeys").EnumerateArray()
                .Select(j => (j.GetProperty("name").GetString()!, j.GetProperty("listed").GetBoolean())).Order());
        // Someone else still isn't given the link, and a visitor isn't told that the link they have is to a listed journey.
        Assert.Equal(JsonValueKind.Null, (await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("publicLink").ValueKind);
        string link = (await GetJsonAsync(bea, $"/api/journeys/{id}")).GetProperty("publicLink").GetProperty("link").GetString()!;
        Assert.False((await GetJsonAsync(Anyone(app), $"/api/public/{Token(link)}")).TryGetProperty("listed", out _));

        await bea.DeleteAsync($"/api/journeys/{id}/public/listed");
        await AssertToldAsync(false);
        await PutJsonAsync(bea, $"/api/journeys/{id}/public/listed");

        // Its owner removed, it is off the list, and still shared.
        (await app.Client.DeleteAsync($"/api/admin/people/{beaId}")).EnsureSuccessStatusCode();
        await AssertListedAsync(Anyone(app));
        Assert.False((await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("listed").GetBoolean());
        Assert.False(Named((await GetJsonAsync(app.Client, "/api/journeys?whose=shared")).GetProperty("journeys")).GetProperty("listed").GetBoolean());
    }

    [Fact]
    public async Task The_list_comes_a_page_at_a_time_the_latest_changed_first()
    {
        var app = await StartWithAdminAsync();
        foreach (string name in new[] { "Lava", "Ash", "Basalt" })
        {
            var (id, _) = await StartJourneyAsync(app.Client, name);
            await PutJsonAsync(app.Client, $"/api/journeys/{id}/public");
            await PutJsonAsync(app.Client, $"/api/journeys/{id}/public/listed");
        }
        var anyone = Anyone(app);

        Assert.Equal(["Basalt", "Ash", "Lava"], Names(await GetJsonAsync(anyone, PublicList)));
        var second = await GetJsonAsync(anyone, $"{PublicList}?skip=1&take=1");
        Assert.Equal(3, second.GetProperty("total").GetInt32());
        Assert.Equal(["Ash"], Names(second));
        Assert.Empty(Names(await GetJsonAsync(anyone, $"{PublicList}?skip=3")));
        Assert.Equal(["Basalt"], Names(await GetJsonAsync(anyone, $"{PublicList}?skip=-5&take=0")));
    }

    [Fact]
    public async Task A_page_holds_at_most_24_whatever_is_asked_for()
    {
        var app = await StartWithAdminAsync();
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var owner = (await db.People.SingleAsync()).Id;
            var start = DateTime.UtcNow;
            for (int i = 1; i <= 25; i++)
            {
                var journey = KnowledgeJourney.Start($"Lava {i}", owner, start.AddMinutes(i));
                journey.TurnPublicLinkOn(Tokens.New(), start);
                journey.PutOnPublicList(Tokens.New(), start);
                db.Journeys.Add(journey);
            }
            await db.SaveChangesAsync();
        }
        var anyone = Anyone(app);

        foreach (string query in new[] { "", "?take=1000000" })
        {
            var page = await GetJsonAsync(anyone, PublicList + query);
            Assert.Equal(25, page.GetProperty("total").GetInt32());
            Assert.Equal(Enumerable.Range(2, 24).Reverse().Select(i => $"Lava {i}"), Names(page));
        }
        Assert.Equal(["Lava 1"], Names(await GetJsonAsync(anyone, $"{PublicList}?skip=24")));
    }

    [Fact]
    public async Task Visitors_who_come_at_once_all_get_the_whole_list_and_each_map_is_read_once()
    {
        const int Visitors = 12;
        var hook = new DatabaseHook();
        var app = await RunningApp.StartAsync(hook.In);
        apps.Add(app);
        foreach (string name in new[] { "Lava", "Ash", "Basalt" })
        {
            await ListedAsync(app.Client, name);
        }

        int maps = 0, looked = 0;
        var allLooked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        hook.After = async command =>
        {
            // Every visitor looks at the list before the first map is read, so all of them find its counts missing.
            if (IsListsTotal(command) && Interlocked.Increment(ref looked) == Visitors)
            {
                allLooked.SetResult();
            }

            if (IsMap(command))
            {
                Interlocked.Increment(ref maps);
                await allLooked.Task.WaitAsync(TimeSpan.FromSeconds(30));
            }
        };
        string[] answers = await Task.WhenAll(Enumerable.Range(0, Visitors).Select(_ => app.Client.GetStringAsync(PublicList)));

        string answer = Assert.Single(answers.Distinct());
        Assert.Equal(["Basalt", "Ash", "Lava"], Names(JsonDocument.Parse(answer).RootElement));
        Assert.Equal(3, maps);
        // Remembered, they aren't read again, but for one that changed.
        await app.Client.GetStringAsync(PublicList);
        Assert.Equal(3, maps);
        string id = (await GetJsonAsync(app.Client, "/api/journeys")).GetProperty("journeys")[0].GetProperty("id").GetString()!;
        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.PutAsJsonAsync($"/api/journeys/{id}/goal", new { goal = "How it cools" })).StatusCode);
        await app.Client.GetStringAsync(PublicList);
        Assert.Equal(4, maps);
    }

    [Fact]
    public async Task While_a_map_is_counted_only_those_who_need_a_count_wait()
    {
        var hook = new DatabaseHook();
        var app = await RunningApp.StartAsync(hook.In);
        apps.Add(app);
        await ListedAsync(app.Client, "Ash");
        await app.Client.GetStringAsync(PublicList);
        await ListedAsync(app.Client, "Lava");
        var counting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var goOn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        hook.After = async command =>
        {
            if (IsMap(command))
            {
                counting.TrySetResult();
                await goOn.Task.WaitAsync(TimeSpan.FromSeconds(30));
            }
        };

        var first = GetJsonAsync(app.Client, PublicList);
        await counting.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var second = GetJsonAsync(app.Client, PublicList);
        // Ash is counted already, and past the end there is nothing to count.
        Assert.Equal(["Ash"], Names(await GetJsonAsync(app.Client, $"{PublicList}?skip=1").WaitAsync(TimeSpan.FromSeconds(20))));
        Assert.Empty(Names(await GetJsonAsync(app.Client, $"{PublicList}?skip=2").WaitAsync(TimeSpan.FromSeconds(20))));
        Assert.False(first.IsCompleted || second.IsCompleted);

        goOn.SetResult();
        Assert.Equal(["Lava", "Ash"], Names(await first));
        Assert.Equal(["Lava", "Ash"], Names(await second));
    }

    /// <summary>Whether this reads a public map, by the one of its queries that asks for the Bridges.</summary>
    private static bool IsMap(DbCommand command) => command.CommandText.Contains("JOIN \"Bridges\"", StringComparison.Ordinal);

    /// <summary>Whether this counts how many are listed, which each look at the list does once.</summary>
    private static bool IsListsTotal(DbCommand command) =>
        command.CommandText.Contains("COUNT(*)", StringComparison.Ordinal) && command.CommandText.Contains("\"ListedToken\" IS NOT NULL", StringComparison.Ordinal);

    private static async Task ListedAsync(HttpClient client, string name)
    {
        var (id, _) = await StartJourneyAsync(client, name);
        await PutJsonAsync(client, $"/api/journeys/{id}/public");
        await PutJsonAsync(client, $"/api/journeys/{id}/public/listed");
    }

    [Fact]
    public async Task The_list_has_the_public_links_headers_and_shares_their_limit()
    {
        var app = await StartWithAdminAsync("--PublicLinks:PerMinute", "4");
        var (id, _) = await StartJourneyAsync(app.Client, "Lava");
        await PutJsonAsync(app.Client, $"/api/journeys/{id}/public");
        var anyone = Anyone(app);

        var nothing = await anyone.GetAsync(PublicList);
        Assert.Equal(HttpStatusCode.OK, nothing.StatusCode);
        Assert.True(nothing.Headers.CacheControl is { Private: true, NoCache: true, NoStore: false });
        Assert.Equal("no-referrer", nothing.Headers.GetValues("Referrer-Policy").Single());
        Assert.Equal("noindex", nothing.Headers.GetValues("X-Robots-Tag").Single());
        Assert.Equal(HttpStatusCode.NotModified, (await GetWithTagAsync(anyone, PublicList, nothing.Headers.ETag!.Tag)).StatusCode);

        await PutJsonAsync(app.Client, $"/api/journeys/{id}/public/listed");
        Assert.Equal(HttpStatusCode.OK, (await GetWithTagAsync(anyone, PublicList, nothing.Headers.ETag.Tag)).StatusCode);
        string listed = Token((await EntryAsync(anyone)).GetProperty("link").GetString()!);
        var refused = await anyone.GetAsync($"/api/public/{listed}");
        Assert.Equal((HttpStatusCode.TooManyRequests, "publicLimit"), (refused.StatusCode, await CodeAsync(refused)));
        Assert.Equal(HttpStatusCode.TooManyRequests, (await anyone.GetAsync(PublicList)).StatusCode);
    }

    [Fact]
    public async Task With_no_sign_in_the_lists_address_is_the_web_apps_own_path_and_an_import_isnt_listed()
    {
        var app = await RunningApp.StartAsync();
        apps.Add(app);
        var (id, _) = await StartJourneyAsync(app.Client, "Lava");
        await PutJsonAsync(app.Client, $"/api/journeys/{id}/public");
        await PutJsonAsync(app.Client, $"/api/journeys/{id}/public/listed");
        Assert.Matches("^/p/[A-Za-z0-9_-]{43}$", (await EntryAsync(app.Client)).GetProperty("link").GetString()!);

        string file = await app.Client.GetStringAsync($"/api/journeys/{id}/export");
        Assert.DoesNotContain("listed", file, StringComparison.OrdinalIgnoreCase);
        using var content = new StringContent(file, null, "application/json");
        var copy = await (await app.Client.PostAsync("/api/journeys/import", content)).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(JsonValueKind.Null, copy.GetProperty("publicLink").ValueKind);
        await AssertListedAsync(app.Client, "Lava");
    }

    private static (int Topics, int Connections, int CrossLinks) Counts(JsonElement entry) =>
        (entry.GetProperty("topics").GetInt32(), entry.GetProperty("connections").GetInt32(), entry.GetProperty("crossLinks").GetInt32());

    private static IEnumerable<string?> Names(JsonElement page) =>
        page.GetProperty("journeys").EnumerateArray().Select(j => j.GetProperty("name").GetString());

    private static async Task<JsonElement> EntryAsync(HttpClient client) =>
        Assert.Single((await GetJsonAsync(client, PublicList)).GetProperty("journeys").EnumerateArray());

    private static async Task AssertListedAsync(HttpClient client, params string[] names) =>
        Assert.Equal(names, Names(await GetJsonAsync(client, PublicList)));

    private static async Task<(HttpStatusCode, string?)> ListAsync(HttpClient client, string id)
    {
        var response = await client.PutAsync($"/api/journeys/{id}/public/listed", null);
        return (response.StatusCode, await CodeAsync(response));
    }
}
