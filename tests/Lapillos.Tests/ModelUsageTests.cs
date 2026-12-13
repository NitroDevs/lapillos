using System.Text.Json;
using System.Text.Json.Nodes;

namespace Lapillos.Tests;

/// <summary>
/// What each provider says a call used, read from saved answers the way it reports them, for text streamed and for
/// JSON. Each counts the model's thinking as output, as each provider charges for it.
/// </summary>
public class ModelUsageTests
{
    [Fact]
    public async Task Gemini_counts_thinking_as_output_though_it_reports_it_apart()
    {
        var gemini = Gemini.Create(new ProviderSettings("Gemini", "gemini-3.8-flash", "key"), new Recorder(
            Recorder.Json("""{"candidates":[{"content":{"role":"model","parts":[{"text":"{}"}]},"finishReason":"STOP"}],"usageMetadata":{"promptTokenCount":100,"candidatesTokenCount":50,"thoughtsTokenCount":30,"cachedContentTokenCount":10,"totalTokenCount":180}}"""),
            Recorder.Sse(
                (null, """{"candidates":[{"content":{"role":"model","parts":[{"text":"A "}]}}],"usageMetadata":{"promptTokenCount":100,"candidatesTokenCount":1,"thoughtsTokenCount":30,"totalTokenCount":131}}"""),
                (null, """{"candidates":[{"content":{"role":"model","parts":[{"text":"leaf."}]},"finishReason":"STOP"}],"usageMetadata":{"promptTokenCount":100,"candidatesTokenCount":50,"thoughtsTokenCount":30,"totalTokenCount":180}}"""))));

        var used = await UseAsync(gemini);

        Assert.Equal(
            [
                new ModelUsage("Gemini", "gemini-3.8-flash", 100, 80, CachedInputTokens: 10, ReasoningTokens: 30),
                new ModelUsage("Gemini", "gemini-3.8-flash", 100, 80, ReasoningTokens: 30),
            ],
            used);
    }

    [Fact]
    public async Task OpenAI_counts_thinking_within_output()
    {
        const string usage =
            """{"input_tokens":100,"input_tokens_details":{"cached_tokens":10},"output_tokens":80,"output_tokens_details":{"reasoning_tokens":30},"total_tokens":180}""";
        var openAi = OpenAiProvider.Create(new ProviderSettings("OpenAI", "gpt-6.2-sol", "key"), new Recorder(
            Recorder.Json(JsonNode.Parse(OpenAiResponse("response.completed", "completed", usage))!["response"]!.ToJsonString()),
            Recorder.Sse(
                ("response.created", OpenAiResponse("response.created", "in_progress", "null")),
                ("response.output_text.delta", """{"type":"response.output_text.delta","sequence_number":1,"item_id":"msg_1","output_index":0,"content_index":0,"delta":"A leaf."}"""),
                ("response.completed", OpenAiResponse("response.completed", "completed", usage)))));

        var used = await UseAsync(openAi);

        var expected = new ModelUsage("OpenAI", "gpt-6.2-sol", 100, 80, CachedInputTokens: 10, ReasoningTokens: 30);
        Assert.Equal([expected, expected], used);
    }

    [Fact]
    public async Task Anthropic_counts_input_read_from_its_cache_and_streamed_output_once()
    {
        var anthropic = AnthropicProvider.Create(new ProviderSettings("Anthropic", "claude-sonnet-5-5", "key"), new Recorder(
            Recorder.Json(JsonSerializer.Serialize(new
            {
                id = "msg_1",
                type = "message",
                role = "assistant",
                model = "claude-sonnet-5-5",
                content = new[] { new { type = "text", text = "{}" } },
                stop_reason = "end_turn",
                stop_sequence = (string?)null,
                usage = new { input_tokens = 100, output_tokens = 80, cache_read_input_tokens = 10, cache_creation_input_tokens = 0 },
            })),
            Recorder.Sse(
                Event(new
                {
                    type = "message_start",
                    message = new
                    {
                        id = "msg_1",
                        type = "message",
                        role = "assistant",
                        model = "claude-sonnet-5-5",
                        content = Array.Empty<object>(),
                        stop_reason = (string?)null,
                        stop_sequence = (string?)null,
                        usage = new { input_tokens = 100, output_tokens = 1, cache_read_input_tokens = 10 },
                    },
                }),
                Event(new { type = "content_block_start", index = 0, content_block = new { type = "text", text = "" } }),
                Event(new { type = "content_block_delta", index = 0, delta = new { type = "text_delta", text = "A leaf." } }),
                Event(new { type = "content_block_stop", index = 0 }),
                // Anthropic's count of output so far, not what is new since the start.
                Event(new
                {
                    type = "message_delta",
                    delta = new { stop_reason = "end_turn", stop_sequence = (string?)null },
                    usage = new { output_tokens = 80 },
                }),
                Event(new { type = "message_stop" }))));

        var used = await UseAsync(anthropic);

        var expected = new ModelUsage("Anthropic", "claude-sonnet-5-5", 110, 80, CachedInputTokens: 10);
        Assert.Equal([expected, expected], used);
    }

    [Fact]
    public async Task Asking_for_a_few_words_reports_what_they_used()
    {
        var recorder = new Recorder(Recorder.Json(JsonNode.Parse(OpenAiResponse(
            "response.completed", "completed", """{"input_tokens":20,"output_tokens":3,"total_tokens":23}"""))!["response"]!.ToJsonString()));
        List<ModelUsage> used = [];

        await OpenAiProvider.Create(new ProviderSettings("OpenAI", "gpt-6.2-sol", "key"), recorder).CheckCreditAsync(used.Add, CancellationToken.None);

        Assert.Equal([new ModelUsage("OpenAI", "gpt-6.2-sol", 20, 3)], used);
    }

    [Fact]
    public async Task Nothing_is_told_without_asking_for_a_request_that_tells()
    {
        var gemini = Gemini.Create(new ProviderSettings("Gemini", "gemini-3.8-flash", "key"), new Recorder(Recorder.Json(
            """{"candidates":[{"content":{"role":"model","parts":[{"text":"{}"}]},"finishReason":"STOP"}],"usageMetadata":{"promptTokenCount":100,"candidatesTokenCount":50}}""")));

        Assert.Same(gemini, gemini.ForRequest());
        Assert.Equal("{}", await gemini.GetJsonAsync("rules", "input", "{}", CancellationToken.None));
    }

    [Fact]
    public async Task The_scripted_model_counts_a_token_for_every_four_characters()
    {
        List<ModelUsage> used = [];
        var model = new ScriptedLanguageModel().ForRequest(used.Add);

        string text = await Recorder.TextOf(model);
        string json = await model.GetJsonAsync("rules", "Concept: Basalt", "{}", CancellationToken.None);

        Assert.Equal(
            [
                new ModelUsage("Scripted", "scripted", (("rules" + "input").Length / 4) + 1, (text.Length + 3) / 4),
                new ModelUsage("Scripted", "scripted", ("rules" + "Concept: Basalt").Length / 4, (json.Length + 3) / 4),
            ],
            used);
    }

    /// <summary>Asks for JSON, then streams text, and gives what each call used.</summary>
    private static async Task<List<ModelUsage>> UseAsync(ILanguageModel model)
    {
        List<ModelUsage> used = [];
        var request = model.ForRequest(used.Add);
        Assert.Equal("{}", await request.GetJsonAsync("rules", "input", "{}", CancellationToken.None));
        Assert.NotEmpty(await Recorder.TextOf(request));
        return used;
    }

    private static (string?, string) Event(object data) =>
        (JsonSerializer.SerializeToElement(data).GetProperty("type").GetString(), JsonSerializer.Serialize(data));

    private static string OpenAiResponse(string type, string status, string usage) => $$$"""
        {"type":"{{{type}}}","sequence_number":0,"response":{"id":"resp_1","object":"response","created_at":1765000000,"status":"{{{status}}}","model":"gpt-6.2-sol","output":[{"type":"message","id":"msg_1","status":"completed","role":"assistant","content":[{"type":"output_text","text":"{}","annotations":[]}]}],"usage":{{{usage}}}}}
        """;
}
