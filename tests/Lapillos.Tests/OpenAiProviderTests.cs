using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Lapillos.Tests;

/// <summary>What really goes to OpenAI, and how its answers are read, with its HTTP connection recorded.</summary>
public class OpenAiProviderTests
{
    private const string Key = "settings-key-1234";
    private const string Model = "gpt-6.2-sol";
    private const string Schema = """{ "type": "object", "additionalProperties": false, "required": ["name"], "properties": { "name": { "type": "string" } } }""";

    private static Recorder Text(params string[] chunks) => new(Recorder.Sse(
    [
        ("response.created", Response("in_progress", "[]")),
        .. chunks.Select((c, i) => ((string?)"response.output_text.delta", JsonSerializer.Serialize(new
        {
            type = "response.output_text.delta", sequence_number = i + 1, item_id = "msg_1", output_index = 0,
            content_index = 0, delta = c,
        }))),
        ("response.completed", Response("completed", Output(string.Concat(chunks)))),
    ]));

    private static Recorder Answer(string text) => new(Recorder.Json(
        JsonNode.Parse(Response("completed", Output(text)))!["response"]!.ToJsonString()));

    /// <summary>
    /// What OpenAiLanguageModel, the class OpenAI used before the shared one, sent for the same calls, recorded before it
    /// was removed. The shared class has to send the same: a strict schema, low reasoning and nothing stored.
    /// </summary>
    private const string SentBeforeForText =
        """{"input":[{"content":[{"text":"input","type":"input_text"}],"role":"user","type":"message"}],"instructions":"rules","max_output_tokens":8000,"model":"gpt-6.2-sol","reasoning":{"effort":"low"},"store":false,"stream":true}""";

    private const string SentBeforeForJson =
        """{"input":[{"content":[{"text":"input","type":"input_text"}],"role":"user","type":"message"}],"instructions":"rules","max_output_tokens":8000,"model":"gpt-6.2-sol","reasoning":{"effort":"low"},"store":false,"text":{"format":{"name":"result","schema":{"additionalProperties":false,"properties":{"name":{"type":"string"}},"required":["name"],"type":"object"},"strict":true,"type":"json_schema"}}}""";

    [Fact]
    public async Task The_shared_class_sends_what_the_old_one_did()
    {
        var (text, json) = (Text("A green ", "pigment."), Answer("""{"name":"Leaf"}"""));

        Assert.Equal("A green pigment.", await Recorder.TextOf(New(text)));
        Assert.Equal("""{"name":"Leaf"}""", await New(json).GetJsonAsync("rules", "input", Schema, CancellationToken.None));

        foreach (var (recorder, sentBefore) in new[] { (text, SentBeforeForText), (json, SentBeforeForJson) })
        {
            var request = Assert.Single(recorder.Requests);
            Assert.Equal("POST", request.Method);
            Assert.Equal("https://api.openai.com/v1/responses", request.Uri);
            Assert.Equal($"Bearer {Key}", request.Headers["authorization"]);
            Assert.Equal(sentBefore, Sorted(request.Body));
        }
    }

    [Fact]
    public async Task An_input_in_parts_goes_as_one_message_with_a_key_for_requests_that_start_the_same_way()
    {
        var (first, again, other) = (Text("Basalt."), Text("Basalt."), Text("Basalt."));

        await New(first).StreamTextAsync("rules", ["Concept: Lava", "\n\nReader: Hi", "\n\nThe reader says: More"], CancellationToken.None).ToListAsync();
        await New(again).StreamTextAsync("rules", ["Concept: Lava", "\n\nReader: Hi", "\n\nYou: Hello", "\n\nThe reader says: Why?"], CancellationToken.None).ToListAsync();
        await New(other).StreamTextAsync("rules", ["Concept: Ash", "\n\nThe reader says: More"], CancellationToken.None).ToListAsync();

        var body = Assert.Single(first.Requests).Body!;
        Assert.False(body["store"]!.GetValue<bool>());
        var content = Assert.Single(body["input"]!.AsArray())!["content"]!.AsArray();
        Assert.Equal(["Concept: Lava", "\n\nReader: Hi", "\n\nThe reader says: More"], content.Select(c => c!["text"]!.GetValue<string>()));
        string key = body["prompt_cache_key"]!.GetValue<string>();
        Assert.Equal(32, key.Length);
        Assert.DoesNotContain("Lava", key);
        Assert.Equal(key, Assert.Single(again.Requests).Body!["prompt_cache_key"]!.GetValue<string>());
        Assert.NotEqual(key, Assert.Single(other.Requests).Body!["prompt_cache_key"]!.GetValue<string>());
    }

    [Fact]
    public async Task Text_cut_short_is_an_error()
    {
        var recorder = new Recorder(Recorder.Sse(
            ("response.created", Response("in_progress", "[]")),
            ("response.output_text.delta", """{"type":"response.output_text.delta","sequence_number":1,"item_id":"msg_1","output_index":0,"content_index":0,"delta":"A green"}"""),
            ("response.incomplete", Response("incomplete", Output("A green"), "response.incomplete", """{"reason":"max_output_tokens"}"""))));

        var e = await Assert.ThrowsAsync<LanguageModelException>(() => Recorder.TextOf(New(recorder)));

        Assert.Equal("OpenAI stopped before the text was finished.", e.Message);
    }

    [Fact]
    public async Task A_failure_while_writing_is_an_error()
    {
        var recorder = new Recorder(Recorder.Sse(
            ("response.created", Response("in_progress", "[]")),
            ("response.failed", Response("failed", "[]", "response.failed", null, """{"code":"server_error","message":"The server had an error."}"""))));

        var e = await Assert.ThrowsAsync<LanguageModelException>(() => Recorder.TextOf(New(recorder)));

        Assert.Equal("OpenAI stopped with an error: The server had an error.", e.Message);
        Assert.Equal(ModelProblem.Unavailable, e.Problem);
    }

    [Fact]
    public async Task An_answer_that_failed_is_an_error()
    {
        var recorder = new Recorder(Recorder.Json(
            JsonNode.Parse(Response("failed", "[]", error: """{"code":"server_error","message":"The server had an error."}"""))!["response"]!
                .ToJsonString()));

        var e = await Assert.ThrowsAsync<LanguageModelException>(
            () => New(recorder).GetJsonAsync("rules", "input", Schema, CancellationToken.None));

        Assert.Equal("OpenAI stopped with an error: The server had an error.", e.Message);
    }

    [Fact]
    public async Task An_error_in_the_stream_is_an_error()
    {
        var recorder = new Recorder(Recorder.Sse(
            ("response.created", Response("in_progress", "[]")),
            ("error", """{"type":"error","sequence_number":1,"code":"server_error","message":"Boom","param":null}""")));

        var e = await Assert.ThrowsAsync<LanguageModelException>(() => Recorder.TextOf(New(recorder)));

        Assert.Equal("OpenAI stopped with an error: Boom", e.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "invalid_api_key", ModelProblem.NotAccepted,
        "OpenAI rejected the API key. Check the OpenAI key in the settings.")]
    [InlineData(HttpStatusCode.NotFound, "model_not_found", ModelProblem.NotAccepted,
        "OpenAI doesn't offer the configured model, gpt-6.2-sol, to this API key.")]
    [InlineData(HttpStatusCode.TooManyRequests, "insufficient_quota", ModelProblem.OutOfQuota,
        "OpenAI says this account is out of credit or quota.")]
    [InlineData(HttpStatusCode.TooManyRequests, "rate_limit_exceeded", ModelProblem.Unavailable,
        "OpenAI is refusing requests: too many at once. Try again in a moment.")]
    [InlineData(HttpStatusCode.InternalServerError, "server_error", ModelProblem.Unavailable,
        "OpenAI had a problem of its own (500). Try again in a moment.")]
    [InlineData(HttpStatusCode.BadRequest, "invalid_request_error", ModelProblem.Other, "OpenAI returned an error (400).")]
    public async Task OpenAIs_errors_are_told_to_the_reader_without_the_key(
        HttpStatusCode status, string code, ModelProblem problem, string expected)
    {
        var error = Recorder.Json(new { error = new { message = $"Incorrect API key provided: {Key}.", type = code, code } }, status);

        var text = await Assert.ThrowsAsync<LanguageModelException>(() => Recorder.TextOf(New(new Recorder(error))));
        var json = await Assert.ThrowsAsync<LanguageModelException>(
            () => New(new Recorder(error)).GetJsonAsync("rules", "input", Schema, CancellationToken.None));
        var check = await Assert.ThrowsAsync<LanguageModelException>(
            () => New(new Recorder(error)).CheckKeyAsync(CancellationToken.None));

        Assert.All([text, json, check], e =>
        {
            Assert.Equal(expected, e.Message);
            Assert.Equal(problem, e.Problem);
            Assert.Equal("OpenAI", e.Provider);
            Assert.DoesNotContain(Key, e.Message);
        });
    }

    [Fact]
    public async Task Checking_the_key_asks_for_the_model_and_writes_nothing()
    {
        var recorder = new Recorder(Recorder.Json(new { id = Model, @object = "model", created = 1, owned_by = "openai" }));

        await New(recorder).CheckKeyAsync(CancellationToken.None);

        var request = Assert.Single(recorder.Requests);
        Assert.Equal("GET", request.Method);
        Assert.Equal($"https://api.openai.com/v1/models/{Model}", request.Uri);
        Assert.Equal($"Bearer {Key}", request.Headers["authorization"]);
    }

    [Fact]
    public async Task Checking_credit_asks_for_a_few_words_and_keeps_nothing()
    {
        var recorder = Answer("OK");

        await New(recorder).CheckCreditAsync(null, CancellationToken.None);

        var body = Assert.Single(recorder.Requests).Body!;
        Assert.Equal(64, body["max_output_tokens"]!.GetValue<int>());
        Assert.False(body["store"]!.GetValue<bool>());
        Assert.Null(body["stream"]);
    }

    [Fact]
    public async Task The_key_and_address_come_from_settings_whatever_the_environment_says()
    {
        string[] names = ["OPENAI_API_KEY", "OPENAI_BASE_URL", "OPENAI_ORG_ID", "OPENAI_PROJECT_ID"];
        var before = names.ToDictionary(n => n, Environment.GetEnvironmentVariable);
        try
        {
            foreach (string name in names)
            {
                Environment.SetEnvironmentVariable(name, name == "OPENAI_BASE_URL" ? "https://elsewhere.example/v1" : "from-environment");
            }

            var recorder = Answer("{}");

            await New(recorder).GetJsonAsync("rules", "input", Schema, CancellationToken.None);

            var request = Assert.Single(recorder.Requests);
            Assert.Equal($"Bearer {Key}", request.Headers["authorization"]);
            Assert.StartsWith("https://api.openai.com/v1/", request.Uri);
            Assert.False(request.Headers.ContainsKey("openai-organization"));
            Assert.False(request.Headers.ContainsKey("openai-project"));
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
        OpenAiProvider.Create(new ProviderSettings("OpenAI", Model, Key), recorder);

    /// <summary>The JSON with every object's properties in order, so that only what is sent is compared.</summary>
    private static string Sorted(JsonNode? node) => node switch
    {
        JsonObject o => "{" + string.Join(",", o.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => JsonSerializer.Serialize(p.Key) + ":" + Sorted(p.Value))) + "}",
        JsonArray a => "[" + string.Join(",", a.Select(Sorted)) + "]",
        null => "null",
        _ => node.ToJsonString(),
    };

    private static string Output(string text) => JsonSerializer.Serialize(new[]
    {
        new
        {
            type = "message", id = "msg_1", status = "completed", role = "assistant",
            content = new[] { new { type = "output_text", text, annotations = Array.Empty<object>() } },
        },
    });

    private static string Response(
        string status, string output, string? type = null, string? incomplete = null, string? error = null) =>
        JsonSerializer.Serialize(new
        {
            type = type ?? (status == "completed" ? "response.completed" : "response.created"),
            sequence_number = 0,
            response = new
            {
                id = "resp_1",
                @object = "response",
                created_at = 1765000000,
                status,
                model = Model,
                output = JsonNode.Parse(output),
                incomplete_details = incomplete is null ? null : JsonNode.Parse(incomplete),
                error = error is null ? null : JsonNode.Parse(error),
            },
        });
}
