using System.Net;
using System.Text.Json;

namespace Lapillos.Tests;

public class SpendingTests
{
    /// <summary>A dollar for a million tokens in, two for a million out, for the scripted model.</summary>
    private static readonly string[] Priced = ["--Scripted:Prices:Input", "1", "--Scripted:Prices:Output", "2"];

    [Fact]
    public async Task A_journey_shows_what_each_Concept_cost()
    {
        await using var app = await RunningApp.StartAsync(Priced);
        var (id, root) = await StartAsync(app, "Lava");

        await ExploreAsync(app, id, root);
        var costs = await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/costs");

        var total = costs.GetProperty("total");
        var concept = Assert.Single(costs.GetProperty("concepts").EnumerateArray());
        Assert.Equal(root, concept.GetProperty("conceptId").GetString());
        Assert.True(total.GetProperty("calls").GetInt32() > 0);
        Assert.Equal(0, total.GetProperty("unpriced").GetInt32());
        Assert.True(total.GetProperty("inputTokens").GetInt64() > 0);
        Assert.True(total.GetProperty("outputTokens").GetInt64() > 0);
        Assert.Equal(
            ((total.GetProperty("inputTokens").GetInt64() * 1m) + (total.GetProperty("outputTokens").GetInt64() * 2m)) / 1_000_000m,
            total.GetProperty("cost").GetDecimal());
        Assert.Equal(total.GetRawText(), concept.GetProperty("cost").GetRawText());
        var model = Assert.Single(costs.GetProperty("models").EnumerateArray());
        Assert.Equal(("Scripted", "scripted"), (model.GetProperty("provider").GetString(), model.GetProperty("model").GetString()));
        var kind = Assert.Single(costs.GetProperty("kinds").EnumerateArray());
        Assert.Equal("explore", kind.GetProperty("kind").GetString());
        Assert.Equal(total.GetRawText(), kind.GetProperty("cost").GetRawText());
    }

    [Fact]
    public async Task Calls_to_a_model_with_no_price_are_counted_but_not_costed()
    {
        await using var app = await RunningApp.StartAsync();
        var (id, root) = await StartAsync(app, "Lava");

        await ExploreAsync(app, id, root);
        var total = (await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/costs")).GetProperty("total");

        Assert.Equal(0m, total.GetProperty("cost").GetDecimal());
        Assert.True(total.GetProperty("calls").GetInt32() > 0);
        Assert.Equal(total.GetProperty("calls").GetInt32(), total.GetProperty("unpriced").GetInt32());
    }

    [Fact]
    public async Task The_app_still_counts_what_a_deleted_journey_cost()
    {
        await using var app = await RunningApp.StartAsync(Priced);
        var (id, root) = await StartAsync(app, "Lava");
        await ExploreAsync(app, id, root);
        var spent = (await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/costs")).GetProperty("total");

        (await app.Client.DeleteAsync($"/api/journeys/{id}")).EnsureSuccessStatusCode();
        var all = await app.Client.GetFromJsonAsync<JsonElement>("/api/admin/costs");

        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync($"/api/journeys/{id}/costs")).StatusCode);
        Assert.Equal(spent.GetRawText(), all.GetProperty("total").GetRawText());
        Assert.Equal(spent.GetRawText(), all.GetProperty("thisMonth").GetRawText());
        Assert.Equal("Scripted", Assert.Single(all.GetProperty("models").EnumerateArray()).GetProperty("provider").GetString());
    }

    [Fact]
    public async Task A_journey_that_doesnt_exist_has_no_costs()
    {
        await using var app = await RunningApp.StartAsync();

        var response = await app.Client.GetAsync($"/api/journeys/{Guid.NewGuid()}/costs");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Nothing_spent_shows_as_nothing()
    {
        await using var app = await RunningApp.StartAsync(Priced);

        var all = await app.Client.GetFromJsonAsync<JsonElement>("/api/admin/costs");

        Assert.Equal(0, all.GetProperty("total").GetProperty("calls").GetInt32());
        Assert.Equal(0m, all.GetProperty("total").GetProperty("cost").GetDecimal());
        Assert.Empty(all.GetProperty("models").EnumerateArray());
    }

    [Fact]
    public async Task A_retry_that_checks_a_key_with_a_paid_call_is_counted()
    {
        await using var app = await RunningApp.StartAsync(Priced);
        var (id, root) = await StartAsync(app, "out of quota");
        await ExploreAsync(app, id, root);
        int before = (await app.Client.GetFromJsonAsync<JsonElement>("/api/admin/costs")).GetProperty("total").GetProperty("calls").GetInt32();

        (await app.Client.PostAsync("/api/models/Scripted/test", null)).EnsureSuccessStatusCode();
        int after = (await app.Client.GetFromJsonAsync<JsonElement>("/api/admin/costs")).GetProperty("total").GetProperty("calls").GetInt32();

        Assert.Equal(before + 1, after);
    }

    private static async Task ExploreAsync(RunningApp app, string id, string conceptId)
    {
        var response = await app.Client.PostAsync($"/api/journeys/{id}/concepts/{conceptId}/explore", null);
        await response.Content.ReadAsStringAsync();
    }

    private static async Task<(string Id, string Root)> StartAsync(RunningApp app, string concept)
    {
        var response = await app.Client.PostAsJsonAsync("/api/journeys", new { concept });
        response.EnsureSuccessStatusCode();
        var journey = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (journey.GetProperty("id").GetString()!, journey.GetProperty("rootId").GetString()!);
    }
}
