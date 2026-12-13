using System.Net;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using static Lapillos.Tests.ModelChoiceTests;

namespace Lapillos.Tests;

public class ModelEndpointTests
{
    private static readonly LanguageModelException OutOfQuota = new(
        "Fake says this account is out of credit or quota.", problem: ModelProblem.OutOfQuota, provider: "Fake");

    [Fact]
    public async Task The_list_shows_each_provider_its_model_and_state_but_never_a_key()
    {
        var recorder = new Recorder(Recorder.Json(new { id = "gpt-6.2-sol", @object = "model", created = 1, owned_by = "openai" }));
        await using var app = await RunningApp.StartAsync(
            s => s.AddSingleton<IReadOnlyList<IProviderModel>>(
            [
                new ScriptedLanguageModel(),
                OpenAiProvider.Create(new ProviderSettings("OpenAI", "gpt-6.2-sol", "secret-openai-key"), recorder),
            ]),
            "--OpenAI:ApiKey", "secret-openai-key");

        var models = await ReadyAsync(app);

        Assert.Equal("Scripted", models.GetProperty("current").GetString());
        Assert.Equal(
            [("Scripted", "scripted", "Ready", true), ("OpenAI", "gpt-6.2-sol", "Ready", false)],
            models.GetProperty("models").EnumerateArray().Select(m => (
                m.GetProperty("provider").GetString(), m.GetProperty("model").GetString(),
                m.GetProperty("state").GetString(), m.GetProperty("current").GetBoolean())));
        Assert.DoesNotContain("secret-openai-key", models.GetRawText());
        Assert.Equal("GET", Assert.Single(recorder.Requests).Method);
    }

    [Fact]
    public async Task Switching_changes_who_writes_for_everyone()
    {
        await using var app = await RunningApp.StartAsync("--Scripted:Spare", "true");
        await ReadyAsync(app);

        var switched = await app.Client.PutAsJsonAsync("/api/models/current", new { provider = "scripted spare" });

        Assert.Equal(HttpStatusCode.OK, switched.StatusCode);
        Assert.Equal("Scripted spare", (await switched.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("current").GetString());
        var (id, root) = await StartAsync(app, "Lava");
        await (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null)).Content.ReadAsStringAsync();
        string export = await app.Client.GetStringAsync($"/api/journeys/{id}/export");
        Assert.Contains("\"scripted spare\"", export);
    }

    [Fact]
    public async Task A_provider_that_isnt_ready_or_doesnt_exist_cant_be_switched_to()
    {
        var spare = new FakeProvider("Spare") { WritingFails = OutOfQuota };
        await using var app = await RunningApp.StartAsync(
            s => s.AddSingleton<IReadOnlyList<IProviderModel>>([spare, new ScriptedLanguageModel()]));
        await ReadyAsync(app);
        await app.Client.PutAsJsonAsync("/api/models/current", new { provider = "Scripted" });
        await app.Client.PutAsJsonAsync("/api/models/current", new { provider = "Spare" });
        // Writing with Spare finds it out of quota.
        var (id, root) = await StartAsync(app, "Lava");
        await (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null)).Content.ReadAsStringAsync();

        var back = await app.Client.PutAsJsonAsync("/api/models/current", new { provider = "Scripted" });
        var refused = await app.Client.PutAsJsonAsync("/api/models/current", new { provider = "Spare" });
        var unknown = await app.Client.PutAsJsonAsync("/api/models/current", new { provider = "Mistral" });

        Assert.Equal(HttpStatusCode.OK, back.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var view = await refused.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Scripted", view.GetProperty("current").GetString());
        Assert.Equal("OutOfQuota", view.GetProperty("models")[0].GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task Running_out_of_quota_is_told_with_its_own_code_then_Retry_finds_it_back()
    {
        await using var app = await RunningApp.StartAsync();
        await ReadyAsync(app);
        var (id, root) = await StartAsync(app, "Lava out of quota");

        string answer = await (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null)).Content.ReadAsStringAsync();

        var failed = JsonDocument.Parse(answer.Trim().Split('\n')[^1]).RootElement;
        Assert.Equal("error", failed.GetProperty("type").GetString());
        Assert.Equal("outOfQuota", failed.GetProperty("code").GetString());
        Assert.Equal("Scripted", failed.GetProperty("provider").GetString());
        Assert.Equal("Scripted says this account is out of credit or quota.", failed.GetProperty("message").GetString());
        Assert.Equal("OutOfQuota", (await ModelsAsync(app)).GetProperty("models")[0].GetProperty("state").GetString());

        var retried = await app.Client.PostAsync("/api/models/scripted/test", null);

        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
        Assert.Equal("Ready", (await retried.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("models")[0].GetProperty("state").GetString());
    }

    [Fact]
    public async Task Retry_for_an_account_out_of_quota_counts_against_the_writing_limit_and_a_free_one_doesnt()
    {
        var spare = new FakeProvider("Spare") { WritingFails = OutOfQuota };
        await using var app = await RunningApp.StartAsync(
            s => s.AddSingleton<IReadOnlyList<IProviderModel>>([spare, new ScriptedLanguageModel()]), "--WritingLimit:PerHour", "1");
        await ReadyAsync(app);
        var (id, root) = await StartAsync(app, "Lava");
        await (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null)).Content.ReadAsStringAsync();
        Assert.Equal("OutOfQuota", (await ModelsAsync(app)).GetProperty("models")[0].GetProperty("state").GetString());

        // The hour's one paid request has gone on Spare's explore, so its paid Retry is refused before anything is sent.
        var refused = await app.Client.PostAsync("/api/models/spare/test", null);
        var free = await app.Client.PostAsync("/api/models/scripted/test", null);

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal(0, spare.CreditChecks);
        Assert.Equal(HttpStatusCode.OK, free.StatusCode);
    }

    [Fact]
    public async Task Retry_can_only_be_pressed_every_few_seconds()
    {
        await using var app = await RunningApp.StartAsync();
        await ReadyAsync(app);

        var first = await app.Client.PostAsync("/api/models/Scripted/test", null);
        var second = await app.Client.PostAsync("/api/models/Scripted/test", null);
        var unknown = await app.Client.PostAsync("/api/models/Mistral/test", null);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(10), second.Headers.RetryAfter?.Delta);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Theory]
    [InlineData("PUT", "/api/models/current")]
    [InlineData("POST", "/api/models/Scripted/test")]
    public async Task Another_site_cant_switch_or_retry(string method, string path)
    {
        await using var app = await RunningApp.StartAsync("--Scripted:Spare", "true");
        var request = new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = JsonContent.Create(new { provider = "Scripted spare" }),
        };
        request.Headers.TryAddWithoutValidation("Sec-Fetch-Site", "cross-site");

        var response = await app.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("Scripted", (await ModelsAsync(app)).GetProperty("current").GetString());
    }

    private static Task<JsonElement> ModelsAsync(RunningApp app) => app.Client.GetFromJsonAsync<JsonElement>("/api/models");

    /// <summary>The list, once the checks made at the start have finished.</summary>
    private static async Task<JsonElement> ReadyAsync(RunningApp app)
    {
        for (int i = 0; i <= 100; i++)
        {
            var models = await ModelsAsync(app);
            if (models.GetProperty("models").EnumerateArray().All(m => m.GetProperty("state").GetString() != "Checking"))
            {
                return models;
            }

            await Task.Delay(20);
        }

        return await ModelsAsync(app);
    }

    private static async Task<(string Id, string Root)> StartAsync(RunningApp app, string concept)
    {
        var response = await app.Client.PostAsJsonAsync("/api/journeys", new { concept });
        response.EnsureSuccessStatusCode();
        var journey = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (journey.GetProperty("id").GetString()!, journey.GetProperty("rootId").GetString()!);
    }
}
