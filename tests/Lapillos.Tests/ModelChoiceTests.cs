using System.Runtime.CompilerServices;

namespace Lapillos.Tests;

public class ModelChoiceTests
{
    private static readonly LanguageModelException OutOfQuota = new(
        "Fake says this account is out of credit or quota.", problem: ModelProblem.OutOfQuota, provider: "Fake");

    private static readonly LanguageModelException NotAccepted = new(
        "Fake rejected the API key.", problem: ModelProblem.NotAccepted, provider: "Fake");

    private static readonly LanguageModelException Busy = new(
        "Fake is busy.", problem: ModelProblem.Unavailable, provider: "Fake");

    [Fact]
    public async Task The_setting_writes_first_and_every_key_is_checked_at_no_cost()
    {
        var (gemini, openAi) = (new FakeProvider("Gemini"), new FakeProvider("OpenAI") { KeyFails = NotAccepted });
        var choice = new ModelChoice([gemini, openAi]);

        Assert.Equal("Gemini", choice.Current.Provider);
        Assert.All(choice.Statuses, s => Assert.Equal(ModelState.Checking, s.State));

        await choice.CheckAllAsync(CancellationToken.None);

        Assert.Equal(
            [("Gemini", ModelState.Ready, null), ("OpenAI", ModelState.NotAccepted, "Fake rejected the API key.")],
            choice.Statuses.Select(s => (s.Provider, s.State, s.Problem)));
        Assert.Equal([1, 1], new[] { gemini.KeyChecks, openAi.KeyChecks });
        Assert.Equal([0, 0], new[] { gemini.CreditChecks, openAi.CreditChecks });
    }

    [Fact]
    public async Task Switching_to_a_provider_just_checked_needs_no_new_check()
    {
        var (gemini, openAi) = (new FakeProvider("Gemini"), new FakeProvider("OpenAI"));
        var choice = new ModelChoice([gemini, openAi]);
        await choice.CheckAllAsync(CancellationToken.None);

        Assert.True(await choice.SwitchAsync(openAi, CancellationToken.None));

        Assert.Same(openAi, choice.Current);
        Assert.Equal("OpenAI's model", choice.Name);
        Assert.Equal(1, openAi.KeyChecks);
        Assert.Equal("OpenAI wrote this.", await Text(choice));
    }

    [Fact]
    public async Task A_provider_not_yet_checked_or_checked_long_ago_is_checked_before_switching()
    {
        var time = new Clock();
        var (gemini, openAi) = (new FakeProvider("Gemini"), new FakeProvider("OpenAI"));
        var choice = new ModelChoice([gemini, openAi], time: time);

        Assert.True(await choice.SwitchAsync(openAi, CancellationToken.None));
        Assert.Equal(1, openAi.KeyChecks);

        time.Now += ModelChoice.CheckKeptFor + TimeSpan.FromSeconds(1);
        Assert.True(await choice.SwitchAsync(gemini, CancellationToken.None));
        Assert.True(await choice.SwitchAsync(openAi, CancellationToken.None));

        Assert.Equal(2, openAi.KeyChecks);
        Assert.Equal(1, gemini.KeyChecks);
    }

    [Fact]
    public async Task A_key_that_isnt_accepted_or_an_account_out_of_quota_cant_be_switched_to()
    {
        var gemini = new FakeProvider("Gemini");
        var openAi = new FakeProvider("OpenAI") { KeyFails = NotAccepted };
        var anthropic = new FakeProvider("Anthropic") { WritingFails = OutOfQuota };
        var choice = new ModelChoice([anthropic, gemini, openAi]);
        await choice.CheckAllAsync(CancellationToken.None);
        await Assert.ThrowsAsync<LanguageModelException>(() => Text(choice));

        Assert.False(await choice.SwitchAsync(openAi, CancellationToken.None));
        Assert.True(await choice.SwitchAsync(gemini, CancellationToken.None));
        Assert.False(await choice.SwitchAsync(anthropic, CancellationToken.None));

        Assert.Same(gemini, choice.Current);
        // Refused as they stand, without asking again: Retry does that.
        Assert.Equal(1, openAi.KeyChecks);
        Assert.Equal(1, anthropic.KeyChecks);
    }

    [Fact]
    public async Task A_provider_that_was_unavailable_is_checked_again_and_switched_to_if_it_answers()
    {
        var (gemini, openAi) = (new FakeProvider("Gemini"), new FakeProvider("OpenAI") { KeyFails = Busy });
        var choice = new ModelChoice([gemini, openAi]);
        await choice.CheckAllAsync(CancellationToken.None);
        Assert.Equal(ModelState.Unavailable, choice.StatusOf(openAi).State);

        Assert.False(await choice.SwitchAsync(openAi, CancellationToken.None));
        openAi.KeyFails = null;
        Assert.True(await choice.SwitchAsync(openAi, CancellationToken.None));

        Assert.Equal(3, openAi.KeyChecks);
    }

    [Fact]
    public async Task Running_out_of_quota_while_writing_is_told_and_nothing_switches_by_itself()
    {
        var (gemini, openAi) = (new FakeProvider("Gemini") { WritingFails = OutOfQuota }, new FakeProvider("OpenAI"));
        var choice = new ModelChoice([gemini, openAi]);
        await choice.CheckAllAsync(CancellationToken.None);

        var text = await Assert.ThrowsAsync<LanguageModelException>(() => Text(choice));
        var json = await Assert.ThrowsAsync<LanguageModelException>(
            () => choice.GetJsonAsync("rules", "input", "{}", CancellationToken.None));

        Assert.All([text, json], e => Assert.Same(OutOfQuota, e));
        Assert.Same(gemini, choice.Current);
        Assert.Equal(ModelState.OutOfQuota, choice.StatusOf(gemini).State);
        Assert.Equal(OutOfQuota.Message, choice.StatusOf(gemini).Problem);
        Assert.Equal(0, openAi.Writes);
    }

    [Fact]
    public async Task What_one_request_goes_on_to_ask_apart_is_told_apart_and_stays_with_its_provider()
    {
        var spare = new FakeProvider("OpenAI");
        var choice = new ModelChoice([new ScriptedLanguageModel(), spare]);
        await choice.CheckAllAsync(CancellationToken.None);
        List<ModelUsage> writing = [], after = [];
        var request = choice.ForRequest(writing.Add);
        Assert.True(await choice.SwitchAsync(spare, CancellationToken.None));

        var apart = request.ForRequest(after.Add);
        await apart.GetJsonAsync("rules", "input", "{}", CancellationToken.None);

        Assert.Empty(writing);
        Assert.Equal("Scripted", Assert.Single(after).Provider);
        Assert.Equal("Scripted", Assert.IsAssignableFrom<IProviderModel>(apart).Provider);
    }

    [Fact]
    public async Task A_provider_busy_while_writing_stays_ready()
    {
        var gemini = new FakeProvider("Gemini") { WritingFails = Busy };
        var choice = new ModelChoice([gemini]);
        await choice.CheckAllAsync(CancellationToken.None);

        await Assert.ThrowsAsync<LanguageModelException>(() => Text(choice));

        Assert.Equal(ModelState.Ready, choice.StatusOf(gemini).State);
    }

    [Fact]
    public async Task Retry_asks_for_a_few_words_only_when_out_of_quota()
    {
        var (gemini, openAi) = (new FakeProvider("Gemini") { WritingFails = OutOfQuota }, new FakeProvider("OpenAI"));
        var choice = new ModelChoice([gemini, openAi]);
        await choice.CheckAllAsync(CancellationToken.None);
        await Assert.ThrowsAsync<LanguageModelException>(() => Text(choice));

        await choice.RetryAsync(openAi, CancellationToken.None);
        Assert.Equal(0, openAi.CreditChecks);

        gemini.CreditFails = OutOfQuota;
        Assert.Equal(ModelState.OutOfQuota, (await choice.RetryAsync(gemini, CancellationToken.None)).State);
        gemini.CreditFails = null;
        Assert.Equal(ModelState.Ready, (await choice.RetryAsync(gemini, CancellationToken.None)).State);

        Assert.Equal(2, gemini.CreditChecks);
        // Ready again, so its next Retry is free.
        await choice.RetryAsync(gemini, CancellationToken.None);
        Assert.Equal(2, gemini.CreditChecks);
    }

    [Fact]
    public async Task A_request_already_being_written_finishes_with_the_model_it_started_with()
    {
        var (gemini, openAi) = (new FakeProvider("Gemini"), new FakeProvider("OpenAI"));
        var choice = new ModelChoice([gemini, openAi]);
        await choice.CheckAllAsync(CancellationToken.None);

        var request = choice.ForRequest();
        await choice.SwitchAsync(openAi, CancellationToken.None);

        Assert.Equal("Gemini's model", request.Name);
        Assert.Equal("Gemini wrote this.", await Text(request));
        Assert.Equal("OpenAI wrote this.", await Text(choice.ForRequest()));
    }

    [Fact]
    public async Task The_choice_lasts_after_a_restart_while_the_setting_is_unchanged()
    {
        var file = new ModelChoiceFile(Path.Combine(Path.GetTempPath(), $"lapillos-{Guid.NewGuid()}.model-choice.json"));
        try
        {
            var choice = new ModelChoice([new FakeProvider("Gemini"), new FakeProvider("OpenAI")], file);
            await choice.SwitchAsync(choice.Providers[1], CancellationToken.None);

            Assert.Equal("OpenAI", new ModelChoice([new FakeProvider("Gemini"), new FakeProvider("OpenAI")], file).Current.Provider);
            // A new setting, or a provider no longer given a key, starts from the setting.
            Assert.Equal("Anthropic", new ModelChoice([new FakeProvider("Anthropic"), new FakeProvider("OpenAI")], file).Current.Provider);
            Assert.Equal("Gemini", new ModelChoice([new FakeProvider("Gemini")], file).Current.Provider);

            await File.WriteAllTextAsync(file.Path, "not json");
            Assert.Equal("Gemini", new ModelChoice([new FakeProvider("Gemini"), new FakeProvider("OpenAI")], file).Current.Provider);
        }
        finally
        {
            File.Delete(file.Path);
        }
    }

    private static async Task<string> Text(ILanguageModel model)
    {
        string text = "";
        await foreach (string chunk in model.StreamTextAsync("rules", "input", CancellationToken.None))
        {
            text += chunk;
        }

        return text;
    }

    private class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>A provider whose checks and writing pass, or fail as told, and are counted.</summary>
    internal class FakeProvider(string provider) : IProviderModel
    {
        public LanguageModelException? KeyFails { get; set; }

        public LanguageModelException? CreditFails { get; set; }

        public LanguageModelException? WritingFails { get; set; }

        public int KeyChecks { get; private set; }

        public int CreditChecks { get; private set; }

        public int Writes { get; private set; }

        public string Provider => provider;

        public string Name => $"{provider}'s model";

        public Task CheckKeyAsync(CancellationToken ct)
        {
            KeyChecks++;
            return KeyFails is null ? Task.CompletedTask : Task.FromException(KeyFails);
        }

        public Task CheckCreditAsync(Action<ModelUsage>? used, CancellationToken ct)
        {
            CreditChecks++;
            return CreditFails is null ? Task.CompletedTask : Task.FromException(CreditFails);
        }

        public async IAsyncEnumerable<string> StreamTextAsync(
            string instructions, string input, [EnumeratorCancellation] CancellationToken ct)
        {
            Writes++;
            await Task.Yield();
            if (WritingFails is not null)
            {
                throw WritingFails;
            }

            yield return $"{provider} wrote ";
            yield return "this.";
        }

        public Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, CancellationToken ct)
        {
            Writes++;
            return WritingFails is null ? Task.FromResult("{}") : Task.FromException<string>(WritingFails);
        }
    }
}
