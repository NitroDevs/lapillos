using System.Globalization;
using System.Net;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lapillos.Tests;

/// <summary>
/// Writing stops for the day once what it has cost reaches an amount, for the whole app or for each Person, and starts
/// again at midnight, UTC or the time zone set. With neither amount set, nothing stops.
/// </summary>
public sealed class DailyCapTests : IAsyncDisposable
{
    private const string App = "--WritingLimit:DollarsPerDay";
    private const string PerPerson = "--WritingLimit:PerPerson:DollarsPerDay";
    private const string Zone = "--WritingLimit:TimeZone";

    /// <summary>A dollar for a million tokens in, two for a million out, for the scripted model.</summary>
    private static readonly string[] Priced = ["--Scripted:Prices:Input", "1", "--Scripted:Prices:Output", "2"];

    private readonly LogRecorder logs = new();
    private readonly Clock clock = new() { Now = new(2026, 12, 25, 18, 0, 0, TimeSpan.Zero) };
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
    public async Task With_no_cap_set_nothing_stops_however_much_is_spent()
    {
        var app = await StartAsync(Priced);
        var (id, root) = await StartJourneyAsync(app.Client);
        await SpendAsync(app, People.Owner, 1_000m);

        await ExploreAsync(app.Client, id, root);

        var mine = await GetJsonAsync(app.Client, "/api/me/costs");
        Assert.Equal(JsonValueKind.Null, mine.GetProperty("dailyCap").ValueKind);
        Assert.True(mine.GetProperty("today").GetProperty("cost").GetDecimal() > 1_000m);
        Assert.Equal(JsonValueKind.Null, (await GetJsonAsync(app.Client, "/api/admin/costs")).GetProperty("dailyCap").ValueKind);
    }

    [Fact]
    public async Task Once_the_days_costs_reach_the_apps_cap_writing_is_refused_until_midnight_UTC()
    {
        var app = await StartAsync([App, "5", "--WritingLimit:PerHour", "1", .. Priced]);
        var (id, root) = await StartJourneyAsync(app.Client);
        await SpendAsync(app, People.Owner, 4.99m);
        Assert.False((await GetJsonAsync(app.Client, "/api/admin/costs")).GetProperty("dailyCap").GetProperty("reached").GetBoolean());
        await SpendAsync(app, People.Owner, 0.01m);

        var refused = await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null);

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal(TimeSpan.FromHours(6), refused.Headers.RetryAfter?.Delta);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("appDailyCap", problem.GetProperty("code").GetString());
        Assert.Contains("midnight UTC", problem.GetProperty("message").GetString());
        var all = await GetJsonAsync(app.Client, "/api/admin/costs");
        Assert.Equal(5m, all.GetProperty("today").GetProperty("cost").GetDecimal());
        Assert.Equal("UTC", all.GetProperty("timeZone").GetString());
        var cap = all.GetProperty("dailyCap");
        Assert.Equal((5m, true), (cap.GetProperty("amount").GetDecimal(), cap.GetProperty("reached").GetBoolean()));
        Assert.Equal(JsonValueKind.Null, cap.GetProperty("perPerson").ValueKind);
        Assert.Equal(new DateTime(2026, 12, 26, 0, 0, 0, DateTimeKind.Utc), cap.GetProperty("resetsAt").GetDateTime());

        // The last moment of the day is still today, and the next is a new one, with nothing spent. What was refused took
        // nothing of the hour's one request either.
        clock.Now = new(2026, 12, 25, 23, 59, 59, 999, TimeSpan.Zero);
        Assert.Equal(TimeSpan.FromSeconds(1),
            (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null)).Headers.RetryAfter?.Delta);
        clock.Now = new(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);
        await ExploreAsync(app.Client, id, root);
        all = await GetJsonAsync(app.Client, "/api/admin/costs");
        Assert.True(all.GetProperty("today").GetProperty("cost").GetDecimal() < 1m);
        Assert.True(all.GetProperty("thisMonth").GetProperty("cost").GetDecimal() > 5m);
    }

    [Fact]
    public async Task What_is_being_written_when_the_cap_is_reached_is_finished_and_the_next_request_is_refused()
    {
        var app = await StartAsync([App, "0.000001", .. Priced]);
        var (id, root) = await StartJourneyAsync(app.Client);

        await ExploreAsync(app.Client, id, root);
        var refused = await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/tellMeMore", null);

        Assert.Equal("appDailyCap", await CodeAsync(refused));
        // Nor does the next step of a journey's plan go past it.
        Assert.Equal("appDailyCap", await CodeAsync(await app.Client.PostAsJsonAsync($"/api/journeys/{id}/plan/next", new { retry = false })));
        Assert.Equal(1, (await GetJsonAsync(app.Client, $"/api/journeys/{id}/concepts/{root}/sections")).GetArrayLength());
    }

    [Fact]
    public async Task A_Person_who_reaches_their_own_cap_is_told_so_and_others_can_still_write()
    {
        var app = await StartWithAdminAsync([PerPerson, "2", App, "10", .. Priced]);
        var bea = await AddReaderAsync(app, "Bea", "bea@example.com");
        var beaId = (await GetJsonAsync(bea, "/api/me")).GetProperty("id").GetGuid();
        var (id, root) = await StartJourneyAsync(bea);
        await SpendAsync(app, beaId, 2m);

        var refused = await bea.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null);

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal("personDailyCap", await CodeAsync(refused));
        var beas = (await GetJsonAsync(bea, "/api/me/costs")).GetProperty("dailyCap");
        Assert.Equal((2m, "personDailyCap"), (beas.GetProperty("amount").GetDecimal(), beas.GetProperty("reached").GetString()));
        // The app's cap is the admin's to see.
        Assert.Equal(["amount", "reached", "resetsAt"], beas.EnumerateObject().Select(p => p.Name).Order());
        var (adaId, adaRoot) = await StartJourneyAsync(app.Client);
        await ExploreAsync(app.Client, adaId, adaRoot);
        Assert.Equal(JsonValueKind.Null, (await GetJsonAsync(app.Client, "/api/me/costs")).GetProperty("dailyCap").GetProperty("reached").ValueKind);
        var all = await GetJsonAsync(app.Client, "/api/admin/costs");
        Assert.Equal(
            (10m, 2m, false),
            (all.GetProperty("dailyCap").GetProperty("amount").GetDecimal(), all.GetProperty("dailyCap").GetProperty("perPerson").GetDecimal(),
                all.GetProperty("dailyCap").GetProperty("reached").GetBoolean()));
        Assert.Equal(2m, all.GetProperty("people").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "Bea")
            .GetProperty("today").GetProperty("cost").GetDecimal());
    }

    [Fact]
    public async Task What_one_Person_spends_can_reach_the_apps_cap_for_everyone_admins_included()
    {
        var app = await StartWithAdminAsync([App, "3", .. Priced]);
        var bea = await AddReaderAsync(app, "Bea", "bea@example.com");
        await SpendAsync(app, (await GetJsonAsync(bea, "/api/me")).GetProperty("id").GetGuid(), 3m);
        var (id, root) = await StartJourneyAsync(app.Client);

        var refused = await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null);

        Assert.Equal("appDailyCap", await CodeAsync(refused));
        var adas = (await GetJsonAsync(app.Client, "/api/me/costs")).GetProperty("dailyCap");
        Assert.Equal("appDailyCap", adas.GetProperty("reached").GetString());
        Assert.Equal(JsonValueKind.Null, adas.GetProperty("amount").ValueKind);
    }

    [Fact]
    public async Task With_no_sign_in_a_Persons_cap_holds_for_the_one_owner()
    {
        var app = await StartAsync([PerPerson, "1", .. Priced]);
        var (id, root) = await StartJourneyAsync(app.Client);
        await SpendAsync(app, People.Owner, 1m);

        Assert.Equal("personDailyCap", await CodeAsync(await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null)));
    }

    [Fact]
    public async Task Every_request_that_asks_the_model_is_stopped_and_nothing_is_asked()
    {
        var app = await StartAsync([App, "1", .. Priced]);
        var (id, root) = await StartJourneyAsync(app.Client);
        await ExploreAsync(app.Client, id, root);
        await SpendAsync(app, People.Owner, 1m);
        int before = await CallsAsync(app);
        string concept = $"/api/journeys/{id}/concepts/{root}";
        (string Path, object? Body)[] asks =
        [
            ($"{concept}/explore", null), ($"{concept}/tellMeMore", null), ($"{concept}/moreTopics", null),
            ($"{concept}/question", new { question = "Why is it hot?" }), ($"{concept}/ownTopic", new { section = 0 }),
            ($"{concept}/highlight", new { highlight = "Nothing in this text", section = 0, start = 0 }), ($"{concept}/refresh", null),
            ($"{concept}/tieTogether", null),
            ($"{concept}/chat", new { message = "Hello" }), ($"{concept}/chat/topic", new { entry = "m1", words = "ash" }),
            ($"{concept}/chat/journey", new { entry = "m1", words = "ash" }), ($"{concept}/journey", new { }),
            ($"/api/journeys/{id}/loose-topics/{Guid.NewGuid()}/bridge", new { }),
            ($"/api/journeys/{id}/loose-topics/{Guid.NewGuid()}/bridge/more", new { }),
            ($"/api/journeys/{id}/bridges", new { }), ($"/api/journeys/{id}/bridges/more", new { }),
            ("/api/journeys", new { picture = new { mediaType = "image/png", data = "AAAA" } }),
        ];

        foreach (var (path, body) in asks)
        {
            var refused = await app.Client.PostAsJsonAsync(path, body);
            Assert.True(refused.StatusCode == HttpStatusCode.TooManyRequests, $"{path} answered {(int)refused.StatusCode}");
            Assert.Equal("appDailyCap", await CodeAsync(refused));
        }

        Assert.Equal(before, await CallsAsync(app));
    }

    [Fact]
    public async Task What_asks_nothing_of_the_model_goes_on()
    {
        var app = await StartAsync([App, "1", "--Sources:Pages:Scripted", "true", .. Priced]);
        var (id, root) = await StartJourneyAsync(app.Client);
        await ExploreAsync(app.Client, id, root);
        await ExploreAsync(app.Client, id, root, "ownTopic", new { section = 0 });
        await SpendAsync(app, People.Owner, 1m);

        // The Section has a topic already, so asking for it again asks nothing.
        await ExploreAsync(app.Client, id, root, "ownTopic", new { section = 0 });
        await StartJourneyAsync(app.Client, "Ash");
        await GetJsonAsync(app.Client, $"/api/journeys/{id}/loose-topics", new { name = "Magma chamber" });
        // Reading a page to add counts against the writing limit, and costs nothing.
        var page = await app.Client.PostAsJsonAsync($"/api/journeys/{id}/concepts/{root}/pages", new { url = "https://www.example.com/article" });
        Assert.Equal(HttpStatusCode.Created, page.StatusCode);
        byte[] file = await app.Client.GetByteArrayAsync($"/api/journeys/{id}/export");
        Assert.True((await app.Client.PostAsync("/api/journeys/import", new ByteArrayContent(file))).IsSuccessStatusCode);
    }

    [Fact]
    public async Task A_Question_answered_from_a_PDF_counts_towards_the_cap_and_is_refused_once_it_is_reached()
    {
        var app = await StartAsync([App, "1", .. Priced]);
        var (id, root) = await StartJourneyAsync(app.Client);
        await ExploreAsync(app.Client, id, root);
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Pdfs.Pages(
            [.. Enumerable.Range(1, 24).Select(n => $"Note {n} says the basalt columns took 412 years to cool.")]));
        file.Headers.ContentType = new("application/pdf");
        form.Add(file, "file", "file.pdf");
        form.Add(new StringContent("Larkspur survey"), "title");
        var supplied = await app.Client.PostAsync($"/api/journeys/{id}/assets", form);
        Assert.Equal(HttpStatusCode.Created, supplied.StatusCode);
        string? pdf = (await supplied.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
        var question = new { question = "How long did the basalt take to cool?", documents = new[] { pdf } };
        // One millionth of a dollar short of the cap, so that answering the Question reaches it.
        decimal spent = await TodayAsync(app);
        await SpendAsync(app, People.Owner, 1m - spent - 0.000001m);

        await ExploreAsync(app.Client, id, root, "question", question);
        Assert.True(await TodayAsync(app) > 1m);
        int calls = await CallsAsync(app);
        var refused = await app.Client.PostAsJsonAsync($"/api/journeys/{id}/concepts/{root}/question", question);

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal("appDailyCap", await CodeAsync(refused));
        Assert.Equal(calls, await CallsAsync(app));
        // Reading what a PDF holds asks nothing of the model.
        Assert.True((await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/{pdf}/text")).GetProperty("citable").GetBoolean());
    }

    [Theory]
    [InlineData(App, "appDailyCap")]
    [InlineData(PerPerson, "personDailyCap")]
    public async Task Write_the_bridge_is_refused_before_its_first_stone_once_the_cap_is_reached(string setting, string code)
    {
        var app = await StartAsync([setting, "1", .. Priced]);
        var (id, root) = await StartJourneyAsync(app.Client);
        await ExploreAsync(app.Client, id, root);
        string? looseId = (await GetJsonAsync(app.Client, $"/api/journeys/{id}/loose-topics", new { name = "Magma chamber" })).GetProperty("id").GetString();
        var bridged = await app.Client.PostAsJsonAsync($"/api/journeys/{id}/loose-topics/{looseId}/bridge", new { reach = "middling" });
        Assert.Contains("\"type\":\"bridged\"", await bridged.Content.ReadAsStringAsync());
        var before = await GetJsonAsync(app.Client, $"/api/journeys/{id}");
        string? bridgeId = Assert.Single(before.GetProperty("bridges").EnumerateArray()).GetProperty("id").GetString();
        await SpendAsync(app, People.Owner, 1m);
        int calls = await CallsAsync(app);

        var refused = await app.Client.PostAsync($"/api/journeys/{id}/bridges/{bridgeId}/write", null);

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal(code, await CodeAsync(refused));
        Assert.Equal(calls, await CallsAsync(app));
        Assert.Equal(before.GetProperty("concepts").GetRawText(), (await GetJsonAsync(app.Client, $"/api/journeys/{id}")).GetProperty("concepts").GetRawText());
    }

    [Theory]
    [InlineData(App, "appDailyCap")]
    [InlineData(PerPerson, "personDailyCap")]
    public async Task With_a_time_zone_the_day_ends_at_its_midnight_and_today_is_the_same_day(string setting, string code)
    {
        // 11:59 PM on the 25th in New York, which in UTC is the 26th already.
        clock.Now = new(2026, 12, 26, 4, 59, 0, TimeSpan.Zero);
        var app = await StartAsync([setting, "5", Zone, "America/New_York", .. Priced]);
        var (id, root) = await StartJourneyAsync(app.Client);
        clock.Now = new(2026, 12, 25, 23, 0, 0, TimeSpan.Zero);
        await SpendAsync(app, People.Owner, 5m);
        clock.Now = new(2026, 12, 26, 4, 59, 0, TimeSpan.Zero);

        var refused = await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null);

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal(TimeSpan.FromMinutes(1), refused.Headers.RetryAfter?.Delta);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(code, problem.GetProperty("code").GetString());
        Assert.Contains("after midnight, America/New York time.", problem.GetProperty("message").GetString());
        await AssertTodayAsync(app, 5m, "America/New_York", new(2026, 12, 26, 5, 0, 0, DateTimeKind.Utc));

        clock.Now = new(2026, 12, 26, 5, 0, 0, TimeSpan.Zero);

        await AssertTodayAsync(app, 0m, "America/New_York", new(2026, 12, 27, 5, 0, 0, DateTimeKind.Utc));
        await ExploreAsync(app.Client, id, root);
    }

    [Fact]
    public async Task With_a_time_zone_and_no_cap_today_is_still_the_time_zones_day()
    {
        clock.Now = new(2026, 12, 25, 23, 0, 0, TimeSpan.Zero);
        var app = await StartAsync([Zone, "America/New_York", .. Priced]);
        await SpendAsync(app, People.Owner, 2m);
        clock.Now = new(2026, 12, 26, 4, 59, 0, TimeSpan.Zero);

        foreach (string address in new[] { "/api/me/costs", "/api/admin/costs" })
        {
            var costs = await GetJsonAsync(app.Client, address);
            Assert.Equal(2m, costs.GetProperty("today").GetProperty("cost").GetDecimal());
            Assert.Equal("America/New_York", costs.GetProperty("timeZone").GetString());
            Assert.Equal(JsonValueKind.Null, costs.GetProperty("dailyCap").ValueKind);
        }
    }

    [Theory]
    // In winter and in summer.
    [InlineData("America/New_York", "2026-12-26T04:59:59", "2026-12-25T05:00", "2026-12-26T05:00")]
    [InlineData("America/New_York", "2027-07-01T12:00:00", "2027-07-01T04:00", "2027-07-02T04:00")]
    // The clocks go forward at 2 AM, so the day has 23 hours, and back at 2 AM, so it has 25.
    [InlineData("America/New_York", "2027-03-14T12:00:00", "2027-03-14T05:00", "2027-03-15T04:00")]
    [InlineData("America/New_York", "2027-11-07T05:30:00", "2027-11-07T04:00", "2027-11-08T05:00")]
    // East of UTC, where the day has started while UTC's hasn't, and by a part of an hour.
    [InlineData("Asia/Kolkata", "2026-12-25T18:30:00", "2026-12-25T18:30", "2026-12-26T18:30")]
    // Beirut's clocks go forward at midnight, so the day starts at 1 AM.
    [InlineData("Asia/Beirut", "2025-03-30T12:00:00", "2025-03-29T22:00", "2025-03-30T21:00")]
    [InlineData("Asia/Beirut", "2025-03-29T21:59:59", "2025-03-28T22:00", "2025-03-29T22:00")]
    // Havana's go back at 1 AM to midnight, so there are two midnights, and the day starts at the first.
    [InlineData("America/Havana", "2025-11-02T04:30:00", "2025-11-02T04:00", "2025-11-03T05:00")]
    [InlineData("America/Havana", "2025-11-02T05:30:00", "2025-11-02T04:00", "2025-11-03T05:00")]
    [InlineData("UTC", "2026-12-25T00:00:00", "2026-12-25T00:00", "2026-12-26T00:00")]
    public void A_day_runs_from_midnight_to_midnight_where_the_clocks_change_too(string zone, string now, string start, string end)
    {
        static DateTime Utc(string at) => DateTime.Parse(at, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

        var day = DailyCap.DayOf(Utc(now), TimeZoneInfo.FindSystemTimeZoneById(zone));

        Assert.Equal((Utc(start), Utc(end)), day);
        Assert.Equal((DateTimeKind.Utc, DateTimeKind.Utc), (day.Start.Kind, day.End.Kind));
    }

    [Theory]
    [InlineData("America/Akron")]
    [InlineData("-05:00")]
    [InlineData("Eastern Standard Time")]
    public async Task A_time_zone_that_isnt_one_stops_the_server_starting(string name)
    {
        var refusal = await Assert.ThrowsAsync<SettingsException>(() => StartAsync(Zone, name));

        Assert.Contains($"WritingLimit:TimeZone is \"{name}\"", refusal.Message);
        Assert.Contains("America/New_York", refusal.Message);
    }

    [Theory]
    [InlineData(App, "0")]
    [InlineData(App, "-1")]
    [InlineData(PerPerson, "$5")]
    [InlineData(PerPerson, "1,50")]
    public async Task An_amount_that_cant_be_used_stops_the_server_starting(string setting, string amount)
    {
        var problem = await Assert.ThrowsAsync<SettingsException>(() => RunningApp.StartAsync([setting, amount, .. Priced]));

        Assert.Contains($"{setting[2..]} is \"{amount}\"", problem.Message);
    }

    [Fact]
    public async Task An_amount_left_empty_is_no_cap() => Assert.Equal(
        JsonValueKind.Null, (await GetJsonAsync((await StartAsync(App, "", PerPerson, " ")).Client, "/api/me/costs")).GetProperty("dailyCap").ValueKind);

    [Fact]
    public async Task A_cap_with_a_model_that_has_no_price_stops_the_server_starting()
    {
        var problem = await Assert.ThrowsAsync<SettingsException>(() => RunningApp.StartAsync(App, "5"));

        Assert.Contains("Set Prices:scripted:Input", problem.Message);
        Assert.Contains("Scripted:Prices:Input", problem.Message);
    }

    [Fact]
    public async Task A_cap_needs_a_price_for_every_model_that_can_be_switched_to_or_searched_with()
    {
        var spare = await Assert.ThrowsAsync<SettingsException>(() => RunningApp.StartAsync([App, "5", "--Scripted:Spare", "true", .. Priced]));
        Assert.Contains("Scripted spare's model", spare.Message);

        string[] websites =
        [
            App, "5", "--Sources:Websites:Enabled", "true", "--OpenAI:ApiKey", "not-a-key", "--Sources:Websites:Model", "gpt-unpriced", .. Priced,
        ];
        var search = await Assert.ThrowsAsync<SettingsException>(() => RunningApp.StartAsync(websites));
        Assert.Contains("OpenAI's model gpt-unpriced has no price", search.Message);
    }

    [Fact]
    public void A_price_that_only_starts_later_is_no_price_yet_and_one_of_nothing_is_a_price()
    {
        var prices = ModelPrices.Read(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Prices:later:Changes:2027-01-01:Input"] = "1",
            ["Prices:later:Changes:2027-01-01:Output"] = "2",
            ["Prices:free:Input"] = "0",
            ["Prices:free:Output"] = "0",
        }).Build());
        (string, string)[] models = [("Gemini", "later"), ("Gemini", "free")];
        var cap = new DailyCapSettings(5m, null);

        Assert.Single(cap.UnpricedProblems(models, prices, new(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc)));
        Assert.Empty(cap.UnpricedProblems(models, prices, new(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc)));
        Assert.Empty(new DailyCapSettings(null, null).UnpricedProblems(models, prices, default));
    }

    [Theory]
    [InlineData(App)]
    [InlineData(PerPerson)]
    public async Task The_next_paid_call_counts_unrecorded_spending_in_the_same_request(string setting)
    {
        var app = await StartAsync([setting, "1", .. Priced]);
        await SpendAsync(app, People.Owner, 0.6m);
        var cap = app.Services.GetRequiredService<DailyCap>();
        Assert.Null(await cap.ReachedAsync(People.Owner, pending: 0.39m));
        Assert.NotNull(await cap.ReachedAsync(People.Owner, pending: 0.4m));
        Assert.Equal(0.6m, await TodayAsync(app));
    }

    [Fact]
    public async Task The_fee_for_web_searches_counts_towards_the_cap()
    {
        var app = await StartAsync([App, "0.02", "--WebSearchPrices:Scripted", "10", .. Priced]);
        var spending = app.Services.GetRequiredService<Spending>();

        await spending.RecordAsync([new ModelUsage("Scripted", "scripted", 0, 0, WebSearches: 1)], People.Owner);
        Assert.Equal(0.01m, await TodayAsync(app));
        Assert.Equal(JsonValueKind.Null, await ReachedAsync(app));

        await spending.RecordAsync([new ModelUsage("Scripted", "scripted", 0, 0, WebSearches: 1)], People.Owner);
        Assert.Equal(0.02m, await TodayAsync(app));
        Assert.Equal(JsonValueKind.String, await ReachedAsync(app));

        static async Task<JsonValueKind> ReachedAsync(RunningApp app) =>
            (await GetJsonAsync(app.Client, "/api/me/costs")).GetProperty("dailyCap").GetProperty("reached").ValueKind;
    }

    /// <summary>Records a call that cost this much, for a Person.</summary>
    private static Task SpendAsync(RunningApp app, Guid person, decimal dollars) =>
        app.Services.GetRequiredService<Spending>().RecordAsync(
            [new ModelUsage("Scripted", "scripted", (long)(dollars * 1_000_000m), 0)], person);

    private static async Task<decimal> TodayAsync(RunningApp app) =>
        (await GetJsonAsync(app.Client, "/api/admin/costs")).GetProperty("today").GetProperty("cost").GetDecimal();

    /// <summary>What today has cost, whose midnight ends it, and when that is, the same for the Person and the whole app.</summary>
    private static async Task AssertTodayAsync(RunningApp app, decimal cost, string zone, DateTime resetsAt)
    {
        foreach (string address in new[] { "/api/me/costs", "/api/admin/costs" })
        {
            var costs = await GetJsonAsync(app.Client, address);
            Assert.Equal(cost, costs.GetProperty("today").GetProperty("cost").GetDecimal());
            Assert.Equal(zone, costs.GetProperty("timeZone").GetString());
            Assert.Equal(resetsAt, costs.GetProperty("dailyCap").GetProperty("resetsAt").GetDateTime());
        }
    }

    private static async Task<int> CallsAsync(RunningApp app)
    {
        using var scope = app.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<LapillosDb>().ModelCalls.CountAsync();
    }

    private async Task<RunningApp> StartAsync(params string[] settings)
    {
        var app = await RunningApp.StartAsync(
            s => s.AddSingleton<ILoggerProvider>(logs).AddSingleton<TimeProvider>(clock), settings);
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

    private static async Task<(string Id, string Root)> StartJourneyAsync(HttpClient client, string concept = "Lava")
    {
        var journey = await GetJsonAsync(client, "/api/journeys", new { concept });
        return (journey.GetProperty("id").GetString()!, journey.GetProperty("rootId").GetString()!);
    }

    /// <summary>Asks, and reads the whole answer, so that the Concept is free again.</summary>
    private static async Task ExploreAsync(HttpClient client, string id, string concept, string ask = "explore", object? body = null)
    {
        var response = await client.PostAsJsonAsync($"/api/journeys/{id}/concepts/{concept}/{ask}", body);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        Assert.Contains("\"type\":\"done\"", text);
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string address, object? body = null)
    {
        var response = body is null ? await client.GetAsync(address) : await client.PostAsJsonAsync(address, body);
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();

    /// <summary>A clock that moves only when a test moves it.</summary>
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
