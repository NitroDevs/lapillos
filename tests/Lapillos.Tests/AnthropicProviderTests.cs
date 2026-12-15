using System.Net;
using System.Text.Json;

namespace Lapillos.Tests;

/// <summary>What really goes to Anthropic, and how its answers are read, with its HTTP connection recorded.</summary>
public class AnthropicProviderTests
{
    private const string Key = "settings-key-1234";
    private const string Model = "claude-sonnet-5-5";
    private const string Schema = """{ "type": "object", "additionalProperties": false, "required": ["name"], "properties": { "name": { "type": "string" } } }""";

    private static string Message(string text, string stopReason = "end_turn") => JsonSerializer.Serialize(new
    {
        id = "msg_1",
        type = "message",
        role = "assistant",
        model = Model,
        content = new[] { new { type = "text", text } },
        stop_reason = stopReason,
        stop_sequence = (string?)null,
        usage = new { input_tokens = 10, output_tokens = 5 },
    });

    private static (string?, string) Event(object data) =>
        (JsonSerializer.SerializeToElement(data).GetProperty("type").GetString(), JsonSerializer.Serialize(data));

    private static Recorder Text(string stopReason, params string[] chunks) => new(Recorder.Sse(
    [
        Event(new
        {
            type = "message_start",
            message = new
            {
                id = "msg_1", type = "message", role = "assistant", model = Model, content = Array.Empty<object>(),
                stop_reason = (string?)null, stop_sequence = (string?)null, usage = new { input_tokens = 10, output_tokens = 1 },
            },
        }),
        Event(new { type = "content_block_start", index = 0, content_block = new { type = "text", text = "" } }),
        .. chunks.Select(c => Event(new { type = "content_block_delta", index = 0, delta = new { type = "text_delta", text = c } })),
        Event(new { type = "content_block_stop", index = 0 }),
        Event(new
        {
            type = "message_delta", delta = new { stop_reason = stopReason, stop_sequence = (string?)null },
            usage = new { output_tokens = 5 },
        }),
        Event(new { type = "message_stop" }),
    ]));

    private static Recorder Answer(string text) => new(Recorder.Json(Message(text)));

    private static Func<HttpResponseMessage> Error(HttpStatusCode status, string type, string message) =>
        Recorder.Json(new { type = "error", error = new { type, message }, request_id = "req_1" }, status);

    [Fact]
    public async Task Writing_streams_the_text_with_low_effort_and_the_key_from_settings()
    {
        var recorder = Text("end_turn", "A green ", "pigment.");

        Assert.Equal("A green pigment.", await Recorder.TextOf(New(recorder)));

        var request = Assert.Single(recorder.Requests);
        Assert.Equal("POST", request.Method);
        Assert.Equal("https://api.anthropic.com/v1/messages", request.Uri);
        Assert.Equal($"Bearer {Key}", request.Headers["authorization"]);
        var body = request.Body!;
        Assert.Equal(Model, body["model"]!.GetValue<string>());
        Assert.Equal(8000, body["max_tokens"]!.GetValue<int>());
        Assert.True(body["stream"]!.GetValue<bool>());
        Assert.Equal("rules", Flat(body["system"]));
        Assert.Equal("user", body["messages"]![0]!["role"]!.GetValue<string>());
        Assert.Equal("input", Flat(body["messages"]![0]!["content"]));
        Assert.Equal("adaptive", body["thinking"]!["type"]!.GetValue<string>());
        Assert.Equal("low", body["output_config"]!["effort"]!.GetValue<string>());
    }

    [Fact]
    public async Task An_input_in_parts_marks_its_first_part_and_the_last_part_sent_again_to_be_kept()
    {
        var recorder = new Recorder(Recorder.Sse(
            Event(new
            {
                type = "message_start",
                message = new
                {
                    id = "msg_1",
                    type = "message",
                    role = "assistant",
                    model = Model,
                    content = Array.Empty<object>(),
                    stop_reason = (string?)null,
                    stop_sequence = (string?)null,
                    usage = new { input_tokens = 10, cache_read_input_tokens = 600, cache_creation_input_tokens = 300, output_tokens = 1 },
                },
            }),
            Event(new { type = "content_block_start", index = 0, content_block = new { type = "text", text = "" } }),
            Event(new { type = "content_block_delta", index = 0, delta = new { type = "text_delta", text = "Basalt." } }),
            Event(new { type = "content_block_stop", index = 0 }),
            Event(new { type = "message_delta", delta = new { stop_reason = "end_turn", stop_sequence = (string?)null }, usage = new { output_tokens = 5 } }),
            Event(new { type = "message_stop" })));
        var used = new List<ModelUsage>();
        var model = New(recorder).ForRequest(used.Add);

        string text = string.Concat(await model.StreamTextAsync("rules", ["Concept: Lava", "\n\nReader: Hi", "\n\nYou: Hello", "\n\nThe reader says: More"], CancellationToken.None).ToListAsync());

        Assert.Equal("Basalt.", text);
        var content = Assert.Single(recorder.Requests).Body!["messages"]![0]!["content"]!.AsArray();
        Assert.Equal(4, content.Count);
        Assert.Equal(
            [true, false, true, false],
            content.Select(c => c!["cache_control"]?["type"]?.GetValue<string>() == "ephemeral"));
        Assert.Equal("Concept: Lava\n\nReader: Hi\n\nYou: Hello\n\nThe reader says: More", Flat(content));
        // Read from what Anthropic kept, and written to it, are both input.
        var usage = Assert.Single(used);
        Assert.Equal((910, 600), (usage.InputTokens, usage.CachedInputTokens));
    }

    [Fact]
    public async Task Asking_for_json_sends_the_schema()
    {
        var recorder = Answer("""{"name":"Leaf"}""");

        Assert.Equal("""{"name":"Leaf"}""", await New(recorder).GetJsonAsync("rules", "input", Schema, CancellationToken.None));

        var body = Assert.Single(recorder.Requests).Body!;
        Assert.Null(body["stream"]);
        var format = body["output_config"]!["format"]!;
        Assert.Equal("json_schema", format["type"]!.GetValue<string>());
        Assert.Equal(["name"], format["schema"]!["required"]!.AsArray().Select(n => n!.GetValue<string>()));
        Assert.Equal("low", body["output_config"]!["effort"]!.GetValue<string>());
    }

    [Fact]
    public async Task Text_cut_short_is_an_error()
    {
        var e = await Assert.ThrowsAsync<LanguageModelException>(() => Recorder.TextOf(New(Text("max_tokens", "A green"))));

        Assert.Equal("Anthropic stopped before the text was finished.", e.Message);
    }

    [Fact]
    public async Task An_error_in_the_stream_is_an_error()
    {
        var recorder = new Recorder(Recorder.Sse(
            Event(new
            {
                type = "message_start",
                message = new
                {
                    id = "msg_1",
                    type = "message",
                    role = "assistant",
                    model = Model,
                    content = Array.Empty<object>(),
                    stop_reason = (string?)null,
                    stop_sequence = (string?)null,
                    usage = new { input_tokens = 10, output_tokens = 1 },
                },
            }),
            Event(new { type = "error", error = new { type = "overloaded_error", message = "Overloaded" } })));

        var e = await Assert.ThrowsAsync<LanguageModelException>(() => Recorder.TextOf(New(recorder)));

        Assert.Equal("Anthropic is busy with other requests. Try again in a moment.", e.Message);
        Assert.Equal(ModelProblem.Unavailable, e.Problem);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "authentication_error", "invalid x-api-key", ModelProblem.NotAccepted,
        "Anthropic rejected the API key. Check the Anthropic key in the settings.")]
    [InlineData(HttpStatusCode.Forbidden, "permission_error", "Your API key does not have permission.", ModelProblem.NotAccepted,
        "Anthropic rejected the API key, or it isn't allowed to use this model. Check the Anthropic key in the settings.")]
    [InlineData(HttpStatusCode.NotFound, "not_found_error", "model: claude-sonnet-5-5", ModelProblem.NotAccepted,
        "Anthropic doesn't offer the configured model, claude-sonnet-5-5, to this API key.")]
    [InlineData(HttpStatusCode.BadRequest, "invalid_request_error",
        "Your credit balance is too low to access the Anthropic API. Please go to Plans & Billing to upgrade or purchase credits.",
        ModelProblem.OutOfQuota, "Anthropic says this account is out of credit or has reached its spending limit.")]
    [InlineData(HttpStatusCode.BadRequest, "invalid_request_error",
        "You have reached your specified API usage limits. You will regain access on 2027-01-01 at 00:00 UTC.",
        ModelProblem.OutOfQuota, "Anthropic says this account is out of credit or has reached its spending limit.")]
    [InlineData(HttpStatusCode.PaymentRequired, "billing_error", "Billing problem.", ModelProblem.OutOfQuota,
        "Anthropic says this account is out of credit or has reached its spending limit.")]
    [InlineData(HttpStatusCode.TooManyRequests, "rate_limit_error",
        "This request would exceed the rate limit for your organization of 50 requests per minute.", ModelProblem.Unavailable,
        "Anthropic is refusing requests: too many at once. Try again in a moment.")]
    [InlineData((HttpStatusCode)529, "overloaded_error", "Overloaded", ModelProblem.Unavailable,
        "Anthropic is busy with other requests. Try again in a moment.")]
    [InlineData(HttpStatusCode.InternalServerError, "api_error", "Internal server error", ModelProblem.Unavailable,
        "Anthropic had a problem of its own (500). Try again in a moment.")]
    [InlineData(HttpStatusCode.BadRequest, "invalid_request_error", "max_tokens: too large", ModelProblem.Other,
        "Anthropic returned an error (400 invalid_request_error).")]
    public async Task Anthropics_errors_are_told_to_the_reader_without_the_key(
        HttpStatusCode status, string type, string message, ModelProblem problem, string expected)
    {
        var text = await Assert.ThrowsAsync<LanguageModelException>(
            () => Recorder.TextOf(New(new Recorder(Error(status, type, message)))));
        var json = await Assert.ThrowsAsync<LanguageModelException>(
            () => New(new Recorder(Error(status, type, message))).GetJsonAsync("rules", "input", Schema, CancellationToken.None));

        Assert.All([text, json], e =>
        {
            Assert.Equal(expected, e.Message);
            Assert.Equal(problem, e.Problem);
            Assert.Equal("Anthropic", e.Provider);
            Assert.DoesNotContain(Key, e.Message);
        });
    }

    [Fact]
    public async Task Checking_the_key_asks_for_the_model_and_writes_nothing()
    {
        var recorder = new Recorder(Recorder.Json(new
        {
            type = "model",
            id = Model,
            display_name = "Claude Sonnet 5.5",
            created_at = "2026-11-01T00:00:00Z",
        }));

        await New(recorder).CheckKeyAsync(CancellationToken.None);

        var request = Assert.Single(recorder.Requests);
        Assert.Equal("GET", request.Method);
        Assert.Equal($"https://api.anthropic.com/v1/models/{Model}", request.Uri);
        Assert.Equal($"Bearer {Key}", request.Headers["authorization"]);
    }

    [Fact]
    public async Task A_key_that_isnt_accepted_fails_the_check()
    {
        var recorder = new Recorder(Error(HttpStatusCode.Unauthorized, "authentication_error", "invalid x-api-key"));

        var e = await Assert.ThrowsAsync<LanguageModelException>(() => New(recorder).CheckKeyAsync(CancellationToken.None));

        Assert.Equal("Anthropic rejected the API key. Check the Anthropic key in the settings.", e.Message);
        Assert.Equal(ModelProblem.NotAccepted, e.Problem);
    }

    [Fact]
    public async Task Checking_credit_asks_for_a_few_words()
    {
        var recorder = Answer("OK");

        await New(recorder).CheckCreditAsync(null, CancellationToken.None);

        var body = Assert.Single(recorder.Requests).Body!;
        Assert.Equal(64, body["max_tokens"]!.GetValue<int>());
        Assert.Null(body["stream"]);
    }

    [Fact]
    public async Task The_key_and_address_come_from_settings_whatever_the_environment_says()
    {
        string[] names = ["ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN", "ANTHROPIC_BASE_URL", "ANTHROPIC_CUSTOM_HEADERS"];
        var before = names.ToDictionary(n => n, Environment.GetEnvironmentVariable);
        try
        {
            foreach (string name in names)
            {
                Environment.SetEnvironmentVariable(name, name switch
                {
                    "ANTHROPIC_BASE_URL" => "https://elsewhere.example",
                    "ANTHROPIC_CUSTOM_HEADERS" => "x-from-environment: yes",
                    _ => "from-environment",
                });
            }

            var recorder = Answer("{}");

            await New(recorder).GetJsonAsync("rules", "input", Schema, CancellationToken.None);

            var request = Assert.Single(recorder.Requests);
            Assert.Equal($"Bearer {Key}", request.Headers["authorization"]);
            Assert.StartsWith("https://api.anthropic.com/", request.Uri);
            Assert.False(request.Headers.ContainsKey("x-from-environment"));
            Assert.DoesNotContain(request.Headers, h => h.Value.Contains("from-environment"));
        }
        finally
        {
            foreach (var (name, value) in before)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }
    }

    private static ChatClientLanguageModel New(Recorder recorder) =>
        AnthropicProvider.Create(new ProviderSettings("Anthropic", Model, Key), recorder);

    /// <summary>Text given as a string or as text blocks.</summary>
    private static string Flat(System.Text.Json.Nodes.JsonNode? node) => node switch
    {
        System.Text.Json.Nodes.JsonArray a => string.Concat(a.Select(b => b!["text"]!.GetValue<string>())),
        _ => node!.GetValue<string>(),
    };
}
