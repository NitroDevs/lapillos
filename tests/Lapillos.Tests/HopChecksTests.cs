using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lapillos.Tests;

public class HopChecksTests
{
    [Fact]
    public void Repair_groups_adjacent_failures_and_preserves_unchecked_and_supported_neighbors()
    {
        static Hop Failed(string name) => new(name, "leads to", "", true, new(null, null, null, false));
        Hop[] original = [Failed("A"), Failed("B"), new("C", "links", "", false), Failed("D"),
            new("E", "ends", "", true, new("wiki", "Title", "Supporting quote", false))];
        var passages = new Dictionary<int, string[]> { [0] = ["A"], [1] = ["B"], [3] = ["D"] };
        var stretches = HopRepair.Failed(original, passages);
        Assert.Equal([new HopRepair.Stretch(0, 1), new HopRepair.Stretch(3, 3)], stretches);
        const string json = """
            {"stretches":[{"hops":[{"name":"B","label":"forms","why":""}]},
                          {"hops":[{"name":"D","label":"shapes","why":""}]}]}
            """;
        var repair = HopRepair.Read(json, original, stretches, (4, 5))!;
        Assert.Equal([0, 2], repair.Changed.Order());
        Assert.Same(original[2], repair.Hops[1]);
        Assert.Same(original[4], repair.Hops[3]);
        Assert.Null(repair.Hops[0].Evidence);
        Assert.Null(repair.Hops[0].WikipediaLinked);
        Assert.Null(HopRepair.Read(json.Replace("B", "X"), original, stretches, (4, 5)));
        Assert.Null(HopRepair.Read(json, original, stretches, (5, 6)));
        Assert.Null(HopRepair.Read(json, original, stretches, (2, 3)));
        Assert.Null(HopRepair.Read("{}", original, stretches, (4, 5)));
        Assert.Empty(HopRepair.Failed(Hops, passages));
    }

    [Fact]
    public async Task Cancellation_while_checking_the_repair_budget_keeps_the_original()
    {
        var replacement = await HopRepair.TryAsync(
            () => Task.FromCanceled<bool>(new CancellationToken(true)),
            () => throw new InvalidOperationException("Repair should not start"));
        Assert.Null(replacement);
    }

    [Fact]
    public async Task Repair_only_sees_public_excerpts_even_when_the_assessment_used_both()
    {
        var sources = new SourceRegistry([new WikipediaSource(new ScriptedWikipedia()), new ZoteroSource(new ScriptedZotero())]);
        var checks = new HopChecks(sources, new SourceAccess(new ConfigurationBuilder().Build()), NullLogger<HopChecks>.Instance);
        var model = new ConceptGeneratorTests.FakeModel { Json = """{"checks":[{"hop":1,"passage":0,"quote":""}]}""" };
        Dictionary<int, string[]> passages = [];
        var result = await checks.AssessAsync(new(SourceGrant.Everything, [.. sources.All]), "Lava", Hops,
            model, _ => { }, () => Task.FromResult(true), CancellationToken.None, passages);
        Assert.True(result[0].Evidence?.Personal);
        Assert.Contains("A scripted abstract about Basalt", model.JsonInput);
        var stretches = HopRepair.Failed(result, passages);
        Assert.Single(stretches);
        string input = HopRepair.Input("Lava", result, stretches, passages, (2, 4));
        Assert.Contains("A scripted passage that introduces Basalt", input);
        Assert.DoesNotContain("scripted abstract", input);
    }

    private static readonly Hop[] Hops = [new("Basalt", "becomes", ""), new("Glass", "leads to", "")];

    [Theory]
    [InlineData("Temperature was −100 degrees", true)]
    [InlineData("Temperature was 100 degrees", false)]
    public async Task Displayed_quotes_preserve_the_sign_in_the_Passage(string quote, bool accepted)
    {
        var wikipedia = new ConceptGeneratorTests.FakeWikipedia(
            [new(1, "Basalt", null, "Temperature was −100 degrees.", null, DateTime.UtcNow) { SourceId = WikipediaSource.Id }]);
        var sources = new SourceRegistry([new WikipediaSource(wikipedia)]);
        var checks = new HopChecks(sources, new SourceAccess(new ConfigurationBuilder().Build()), NullLogger<HopChecks>.Instance);
        var model = new ConceptGeneratorTests.FakeModel
        {
            Json = System.Text.Json.JsonSerializer.Serialize(new { checks = new[] { new { hop = 1, passage = 1, quote } } }),
        };
        var result = await checks.AssessAsync(new(SourceGrant.Everything, [.. sources.All]), "Lava", Hops,
            model, _ => { }, () => Task.FromResult(true), CancellationToken.None);
        Assert.Equal(accepted ? quote : null, result[0].Evidence?.Quote);
    }

    [Fact]
    public void A_personal_quote_without_an_item_key_requires_access_to_personal_items()
    {
        var quote = new HopEvidence("git", "Code", "from a local folder", true);
        Assert.Null(quote.ForAgent(null));
        Assert.Null(quote.ForAgent(new SourceGrant(false, new HashSet<string>())));
        Assert.Same(quote, quote.ForAgent(new SourceGrant(false, new HashSet<string> { "git" })));
        Assert.Same(quote, quote.ForAgent(SourceGrant.Everything));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"checks":[{"hop":1,"passage":1,"quote":"Entirely invented quote"}]}""")]
    [InlineData("""{"checks":[{"hop":1,"passage":5,"quote":"A scripted passage"}]}""")]
    [InlineData("""{"checks":[{"hop":1,"passage":1,"quote":"A scripted passage that introduces Glass"}]}""")]
    [InlineData("""{"checks":[{"hop":1,"passage":0,"quote":""},{"hop":1,"passage":0,"quote":""}]}""")]
    public async Task Malformed_or_wrongly_attributed_answers_leave_the_Hop_unchecked(string answer)
    {
        var sources = new SourceRegistry([new WikipediaSource(new ScriptedWikipedia())]);
        var checks = new HopChecks(sources, new SourceAccess(new ConfigurationBuilder().Build()), NullLogger<HopChecks>.Instance);
        var model = new ConceptGeneratorTests.FakeModel { Json = answer };
        var result = await checks.AssessAsync(new(SourceGrant.Everything, [.. sources.All]), "Lava", Hops,
            model, _ => { }, () => Task.FromResult(true), CancellationToken.None);
        Assert.All(result, hop => Assert.Null(hop.Evidence));
        Assert.Contains("Lava becomes Basalt", model.JsonInput);
    }

    [Fact]
    public async Task The_first_Passage_from_each_Source_precedes_any_second_and_only_the_chosen_one_is_kept()
    {
        var sources = new SourceRegistry([new WikipediaSource(new ScriptedWikipedia()), new ZoteroSource(new ScriptedZotero())]);
        var checks = new HopChecks(sources, new SourceAccess(new ConfigurationBuilder().Build()), NullLogger<HopChecks>.Instance);
        var model = new ConceptGeneratorTests.FakeModel
        {
            Json = """
                {"checks":[{"hop":1,"passage":2,"quote":"A scripted abstract about Basalt"},
                           {"hop":2,"passage":1,"quote":"A scripted passage that introduces Glass"}]}
                """,
        };
        var result = await checks.AssessAsync(new(SourceGrant.Everything, [.. sources.All]), "Lava", Hops,
            model, _ => { }, () => Task.FromResult(true), CancellationToken.None);
        Assert.True(result[0].Evidence?.Personal);
        Assert.Null(result[0].Evidence?.Visible(false));
        Assert.False(result[1].Evidence?.Personal);
        Assert.NotNull(result[1].Evidence?.Visible(false));
    }
}
