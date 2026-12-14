using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Lapillos.Tests;

/// <summary>
/// What really goes to Gemini, and how its answers are read, with Gemini's HTTP connection replaced by one that records
/// each request and gives a saved answer. No key or network is needed.
/// </summary>
public class GeminiTests
{
    private const string Key = "settings-key-1234";

    private static readonly ConceptRequest Explore = new(
        RequestKind.Explore, "Chlorophyll", ["Photosynthesis"], ["Photosynthesis", "Stomata"], [], "");

    [Fact]
    public async Task Exploring_streams_the_text_then_asks_for_the_connections_schema()
    {
        var gemini = new RecordedGemini(
            Sse(
                """{"candidates":[{"content":{"role":"model","parts":[{"text":"Weighing it up.","thought":true}]}}]}""",
                """{"candidates":[{"content":{"role":"model","parts":[{"text":"A green "}]}}]}""",
                """{"candidates":[{"content":{"role":"model","parts":[{"text":"pigment."}]},"finishReason":"STOP"}]}"""),
            Json(Candidate("""{"summary":"Green.","subject":"LIVINGTHINGS","relatedTopics":[{"name":"Leaf","why":"w"}],"crossLinks":[{"other":"Stomata","subject":"Other","label":"bring air to"}]}""")));

        var events = new List<ConceptEvent>();
        await foreach (var e in new ConceptGenerator(gemini.Model, new ConceptGeneratorTests.FakeWikipedia())
                           .StreamAsync(Explore, CancellationToken.None))
        {
            events.Add(e);
        }

        Assert.Equal("A green pigment.", string.Concat(events.OfType<TextEvent>().Select(t => t.Chunk)));
        Assert.Equal(new SummaryEvent("Green.", Subject.LivingThings), events.OfType<SummaryEvent>().Single());
        Assert.Equal([new SuggestedCrossLink("Stomata", "bring air to", "Chlorophyll")], events.OfType<CrossLinksEvent>().Single().Links);

        var (text, json) = (gemini.Requests[0], gemini.Requests[1]);
        Assert.Equal(
            "https://generativelanguage.googleapis.com/v1/models/gemini-3.8-flash:streamGenerateContent?alt=sse",
            text.Uri);
        Assert.Equal("https://generativelanguage.googleapis.com/v1/models/gemini-3.8-flash:generateContent", json.Uri);
        Assert.All(gemini.Requests, r => Assert.Equal(Key, r.ApiKey));

        Assert.Contains("You write for Lapillos", text.Body["systemInstruction"]!["parts"]![0]!["text"]!.GetValue<string>());
        Assert.Contains("Concept: Chlorophyll", text.Body["contents"]![0]!["parts"]![0]!["text"]!.GetValue<string>());
        Assert.Equal("user", text.Body["contents"]![0]!["role"]!.GetValue<string>());
        Assert.Equal(
            """{"maxOutputTokens":8000,"thinkingConfig":{"thinkingLevel":"LOW"}}""",
            text.Body["generationConfig"]!.ToJsonString());

        var config = json.Body["generationConfig"]!;
        Assert.Contains("You help build a map", json.Body["systemInstruction"]!["parts"]![0]!["text"]!.GetValue<string>());
        Assert.Equal(8000, config["maxOutputTokens"]!.GetValue<int>());
        Assert.Equal("LOW", config["thinkingConfig"]!["thinkingLevel"]!.GetValue<string>());
        Assert.Equal("application/json", config["responseMimeType"]!.GetValue<string>());
        var schema = config["responseJsonSchema"]!;
        Assert.Equal(["summary", "subject", "otherNames", "relatedTopics", "crossLinks"], Strings(schema["required"]));
        Assert.False(schema["additionalProperties"]!.GetValue<bool>());
        Assert.Equal(Enum.GetNames<Subject>(), Strings(schema["properties"]!["subject"]!["enum"]));
        Assert.Equal(
            ["thisConcept", "other"],
            Strings(schema["properties"]!["crossLinks"]!["items"]!["properties"]!["subject"]!["enum"]));
    }

    [Fact]
    public async Task Text_that_hits_the_length_limit_is_an_error()
    {
        var gemini = new RecordedGemini(Sse(
            """{"candidates":[{"content":{"role":"model","parts":[{"text":"A green"}]},"finishReason":"MAX_TOKENS"}]}"""));

        var e = await Assert.ThrowsAsync<LanguageModelException>(async () =>
        {
            await foreach (string _ in gemini.Model.StreamTextAsync("rules", "input", CancellationToken.None))
            {
                // Read to the end, or to the failure.
            }
        });

        Assert.Equal("Gemini stopped before the text was finished.", e.Message);
    }

    [Fact]
    public async Task The_key_and_the_gemini_api_come_from_settings_whatever_the_environment_says()
    {
        string[] names = ["GEMINI_API_KEY", "GOOGLE_API_KEY", "GOOGLE_GENAI_USE_VERTEXAI", "GOOGLE_GENAI_USE_ENTERPRISE",
            "GOOGLE_CLOUD_PROJECT", "GOOGLE_CLOUD_LOCATION"];
        var before = names.ToDictionary(n => n, Environment.GetEnvironmentVariable);
        try
        {
            foreach (string name in names)
            {
                Environment.SetEnvironmentVariable(name, name.StartsWith("GOOGLE_GENAI") ? "true" : "from-environment");
            }

            var gemini = new RecordedGemini(Json(Candidate("{}")));

            await gemini.Model.GetJsonAsync("rules", "input", "{}", CancellationToken.None);

            var request = Assert.Single(gemini.Requests);
            Assert.Equal(Key, request.ApiKey);
            Assert.StartsWith("https://generativelanguage.googleapis.com/", request.Uri);
        }
        finally
        {
            foreach (var (name, value) in before)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "INVALID_ARGUMENT", "API key not valid. Please pass a valid API key.",
        "Gemini rejected the API key. Check the Gemini key in the settings.")]
    [InlineData(HttpStatusCode.Forbidden, "PERMISSION_DENIED", "Method doesn't allow unregistered callers.",
        "Gemini rejected the API key, or it isn't allowed to use the Gemini API. Check the Gemini key in the settings.")]
    [InlineData(HttpStatusCode.NotFound, "NOT_FOUND", "models/gemini-3.8-flash is not found.",
        "Gemini doesn't offer the configured model, gemini-3.8-flash, to this API key.")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "UNAVAILABLE", "The model is overloaded.",
        "Gemini had a problem of its own (503). Try again in a moment.")]
    [InlineData(HttpStatusCode.BadRequest, "FAILED_PRECONDITION", "User location is not supported for the API use.",
        "Gemini returned an error (400 FAILED_PRECONDITION).")]
    public async Task Geminis_errors_are_told_to_the_reader_without_the_key(
        HttpStatusCode status, string code, string message, string expected)
    {
        var error = Error(status, code, message);

        var text = await Assert.ThrowsAsync<LanguageModelException>(async () =>
        {
            await foreach (string _ in new RecordedGemini(error).Model.StreamTextAsync("rules", "input", CancellationToken.None))
            {
                // Read to the end, or to the failure.
            }
        });
        var json = await Assert.ThrowsAsync<LanguageModelException>(
            () => new RecordedGemini(error).Model.GetJsonAsync("rules", "input", "{}", CancellationToken.None));

        Assert.All([text, json], e =>
        {
            Assert.Equal(expected, e.Message);
            Assert.DoesNotContain(Key, e.Message);
        });
    }

    [Theory]
    [InlineData(new[] { "GenerateRequestsPerMinutePerProjectPerModel-FreeTier" }, ModelProblem.Unavailable,
        "Gemini is refusing requests: too many at once. Try again in a moment.")]
    [InlineData(new[] { "GenerateRequestsPerDayPerProjectPerModel-FreeTier" }, ModelProblem.OutOfQuota,
        "Gemini says this key is out of quota or credit for now.")]
    [InlineData(new[] { "GenerateRequestsPerMinutePerProjectPerModel-FreeTier", "GenerateRequestsPerDayPerProjectPerModel-FreeTier" },
        ModelProblem.OutOfQuota, "Gemini says this key is out of quota or credit for now.")]
    [InlineData(new string[0], ModelProblem.OutOfQuota, "Gemini says this key is out of quota or credit for now.")]
    public async Task Too_many_requests_is_told_apart_from_running_out_of_quota(
        string[] quotaIds, ModelProblem problem, string expected)
    {
        Func<HttpResponseMessage> error = () => new(HttpStatusCode.TooManyRequests)
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                error = new
                {
                    code = 429,
                    message = "Resource has been exhausted (e.g. check quota).",
                    status = "RESOURCE_EXHAUSTED",
                    details = quotaIds.Length == 0
                        ? Array.Empty<object>()
                        : new object[]
                        {
                            new Dictionary<string, object>
                            {
                                ["@type"] = "type.googleapis.com/google.rpc.QuotaFailure",
                                ["violations"] = quotaIds.Select(id => new { quotaMetric = "m", quotaId = id }).ToArray(),
                            },
                            new Dictionary<string, object>
                            {
                                ["@type"] = "type.googleapis.com/google.rpc.RetryInfo", ["retryDelay"] = "17s",
                            },
                        },
                },
            }), Encoding.UTF8, "application/json"),
        };

        var text = await Assert.ThrowsAsync<LanguageModelException>(async () =>
        {
            await foreach (string _ in new RecordedGemini(error).Model.StreamTextAsync("rules", "input", CancellationToken.None))
            {
                // Read to the end, or to the failure.
            }
        });
        var json = await Assert.ThrowsAsync<LanguageModelException>(
            () => new RecordedGemini(error).Model.GetJsonAsync("rules", "input", "{}", CancellationToken.None));
        var check = await Assert.ThrowsAsync<LanguageModelException>(
            () => new RecordedGemini(error).Model.CheckKeyAsync(CancellationToken.None));

        Assert.All([text, json, check], e =>
        {
            Assert.Equal(expected, e.Message);
            Assert.Equal(problem, e.Problem);
            Assert.Equal("Gemini", e.Provider);
        });
    }

    [Fact]
    public async Task Checking_the_key_asks_for_the_model_and_writes_nothing()
    {
        var gemini = new RecordedGemini(Json("""{"name":"models/gemini-3.8-flash","displayName":"Gemini 3.8 Flash"}"""));

        await gemini.Model.CheckKeyAsync(CancellationToken.None);

        var request = Assert.Single(gemini.Requests);
        Assert.Equal("GET", request.Method);
        Assert.Equal("https://generativelanguage.googleapis.com/v1/models/gemini-3.8-flash", request.Uri);
        Assert.Equal(Key, request.ApiKey);
    }

    [Fact]
    public async Task A_key_that_isnt_accepted_fails_the_check()
    {
        var gemini = new RecordedGemini(Error(HttpStatusCode.BadRequest, "INVALID_ARGUMENT", "API key not valid."));

        var e = await Assert.ThrowsAsync<LanguageModelException>(() => gemini.Model.CheckKeyAsync(CancellationToken.None));

        Assert.Equal("Gemini rejected the API key. Check the Gemini key in the settings.", e.Message);
    }

    private static string[] Strings(JsonNode? array) => [.. array!.AsArray().Select(n => n!.GetValue<string>())];

    private static string Candidate(string text) => JsonSerializer.Serialize(new
    {
        candidates = new[] { new { content = new { role = "model", parts = new[] { new { text } } }, finishReason = "STOP" } },
    });

    private static Func<HttpResponseMessage> Json(string body) =>
        () => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static Func<HttpResponseMessage> Sse(params string[] events) => () => new(HttpStatusCode.OK)
    {
        Content = new StringContent(string.Concat(events.Select(e => $"data: {e}\r\n\r\n")), Encoding.UTF8, "text/event-stream"),
    };

    private static Func<HttpResponseMessage> Error(HttpStatusCode status, string code, string message) => () => new(status)
    {
        Content = new StringContent(
            JsonSerializer.Serialize(new { error = new { code = (int)status, message, status = code } }),
            Encoding.UTF8, "application/json"),
    };

    private record Request(string Method, string Uri, string? ApiKey, JsonNode Body);

    /// <summary>Gemini, with each request recorded and answered in turn from <paramref name="answers"/>.</summary>
    private class RecordedGemini(params Func<HttpResponseMessage>[] answers) : HttpMessageHandler
    {
        public List<Request> Requests { get; } = [];

        public ChatClientLanguageModel Model => field ??= Gemini.Create(
            new ProviderSettings("Gemini", "gemini-3.8-flash", Key), this);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string body = request.Content is null ? "{}" : await request.Content.ReadAsStringAsync(ct);
            Requests.Add(new(
                request.Method.Method,
                request.RequestUri!.ToString(),
                request.Headers.TryGetValues("x-goog-api-key", out var keys) ? keys.Single() : null,
                JsonNode.Parse(body)!));
            return answers[Math.Min(Requests.Count, answers.Length) - 1]();
        }
    }
}
