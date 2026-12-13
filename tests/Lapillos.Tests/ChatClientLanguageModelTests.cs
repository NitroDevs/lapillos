using System.Runtime.CompilerServices;
using System.Text.Json;

using Microsoft.Extensions.AI;

namespace Lapillos.Tests;

public class ChatClientLanguageModelTests
{
    private const string Schema = """{ "type": "object", "properties": { "name": { "type": "string" } } }""";

    [Fact]
    public async Task Text_streams_without_the_models_thinking()
    {
        var client = new FakeChatClient
        {
            Updates =
            [
                new(ChatRole.Assistant, [new TextReasoningContent("Let me think.")]),
                new(ChatRole.Assistant, "A green "),
                new(ChatRole.Assistant, "pigment.") { FinishReason = ChatFinishReason.Stop },
            ],
        };

        var chunks = await Text(Model(client));

        Assert.Equal(["A green ", "pigment."], chunks);
        Assert.Equal("input", Assert.Single(client.Messages!).Text);
        Assert.Equal(ChatRole.User, client.Messages!.Single().Role);
        Assert.Equal("rules", client.Options!.Instructions);
        Assert.Equal(8000, client.Options.MaxOutputTokens);
        Assert.Equal(ReasoningEffort.Low, client.Options.Reasoning?.Effort);
        Assert.Null(client.Options.ResponseFormat);
    }

    [Fact]
    public async Task Json_asks_for_the_schema()
    {
        var client = new FakeChatClient { Answer = new(new ChatMessage(ChatRole.Assistant, """{ "name": "Leaf" }""")) };

        string json = await Model(client).GetJsonAsync("rules", "input", Schema, CancellationToken.None);

        Assert.Equal("""{ "name": "Leaf" }""", json);
        var format = Assert.IsType<ChatResponseFormatJson>(client.Options!.ResponseFormat);
        Assert.True(JsonElement.DeepEquals(JsonElement.Parse(Schema), format.Schema!.Value));
        Assert.Equal("rules", client.Options.Instructions);
        Assert.Equal(8000, client.Options.MaxOutputTokens);
        Assert.Equal(ReasoningEffort.Low, client.Options.Reasoning?.Effort);
    }

    public static TheoryData<string> CutShort => ["length", "content_filter"];

    [Theory]
    [MemberData(nameof(CutShort))]
    public async Task Text_cut_short_is_an_error(string reason)
    {
        var client = new FakeChatClient
        {
            Updates = [new(ChatRole.Assistant, "A green") { FinishReason = new ChatFinishReason(reason) }],
        };

        var e = await Assert.ThrowsAsync<LanguageModelException>(() => Text(Model(client)));

        Assert.Equal("Fakely stopped before the text was finished.", e.Message);
    }

    [Theory]
    [MemberData(nameof(CutShort))]
    public async Task Json_cut_short_is_an_error(string reason)
    {
        var client = new FakeChatClient
        {
            Answer = new(new ChatMessage(ChatRole.Assistant, """{ "na""")) { FinishReason = new ChatFinishReason(reason) },
        };

        var e = await Assert.ThrowsAsync<LanguageModelException>(
            () => Model(client).GetJsonAsync("rules", "input", Schema, CancellationToken.None));

        Assert.Equal("Fakely stopped before the text was finished.", e.Message);
    }

    [Fact]
    public async Task The_providers_errors_reach_the_reader_as_it_describes_them()
    {
        var client = new FakeChatClient { Failure = new KeyRejectedException() };

        var text = await Assert.ThrowsAsync<LanguageModelException>(() => Text(Model(client)));
        var json = await Assert.ThrowsAsync<LanguageModelException>(
            () => Model(client).GetJsonAsync("rules", "input", Schema, CancellationToken.None));
        var check = await Assert.ThrowsAsync<LanguageModelException>(
            () => Model(client, checkKey: _ => throw new KeyRejectedException()).CheckKeyAsync(CancellationToken.None));

        Assert.All([text, json, check], e => Assert.Equal("Fakely rejected the key.", e.Message));
    }

    [Fact]
    public async Task A_network_failure_says_the_provider_couldnt_be_reached()
    {
        var client = new FakeChatClient { Failure = new HttpRequestException("No route to host") };

        var e = await Assert.ThrowsAsync<LanguageModelException>(() => Text(Model(client)));

        Assert.Equal("Couldn't reach Fakely. Check the internet connection.", e.Message);
    }

    [Fact]
    public async Task A_timeout_says_the_provider_was_too_slow()
    {
        var client = new FakeChatClient { Failure = new TaskCanceledException("The request timed out.") };

        var e = await Assert.ThrowsAsync<LanguageModelException>(
            () => Model(client).GetJsonAsync("rules", "input", Schema, CancellationToken.None));

        Assert.Equal("Fakely took too long to answer.", e.Message);
    }

    [Fact]
    public async Task Leaving_stays_a_cancellation()
    {
        using var leave = new CancellationTokenSource();
        await leave.CancelAsync();
        var client = new FakeChatClient { Failure = new TaskCanceledException() };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Model(client).GetJsonAsync("rules", "input", Schema, leave.Token));
    }

    [Fact]
    public async Task Anything_else_is_left_as_it_is()
    {
        var client = new FakeChatClient { Failure = new InvalidOperationException("A bug.") };

        await Assert.ThrowsAsync<InvalidOperationException>(() => Text(Model(client)));
    }

    [Fact]
    public async Task A_key_that_works_passes_the_check()
    {
        bool checkedKey = false;

        await Model(new FakeChatClient(), checkKey: _ =>
        {
            checkedKey = true;
            return Task.CompletedTask;
        }).CheckKeyAsync(CancellationToken.None);

        Assert.True(checkedKey);
    }

    public sealed class KeyRejectedException : Exception;

    private static ChatClientLanguageModel Model(IChatClient client, Func<CancellationToken, Task>? checkKey = null) => new(
        "Fakely", "fake-1", client, e => e is KeyRejectedException ? new Described("Fakely rejected the key.", ModelProblem.NotAccepted) : null,
        checkKey ?? (_ => Task.CompletedTask));

    private static async Task<List<string>> Text(ILanguageModel model)
    {
        var chunks = new List<string>();
        await foreach (string chunk in model.StreamTextAsync("rules", "input", CancellationToken.None))
        {
            chunks.Add(chunk);
        }

        return chunks;
    }

    private sealed class FakeChatClient : IChatClient
    {
        public ChatResponseUpdate[] Updates { get; init; } = [];
        public ChatResponse Answer { get; init; } = new(new ChatMessage(ChatRole.Assistant, "{}"));
        public Exception? Failure { get; init; }
        public List<ChatMessage>? Messages { get; private set; }
        public ChatOptions? Options { get; private set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            (Messages, Options) = ([.. messages], options);
            return Failure is null ? Task.FromResult(Answer) : Task.FromException<ChatResponse>(Failure);
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            (Messages, Options) = ([.. messages], options);
            await Task.Yield();
            if (Failure is not null)
            {
                throw Failure;
            }

            foreach (var update in Updates)
            {
                yield return update;
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
