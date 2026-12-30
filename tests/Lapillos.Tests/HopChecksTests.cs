using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lapillos.Tests;

public class HopChecksTests
{
    private static readonly Hop[] Hops = [new("Basalt", "becomes", ""), new("Glass", "leads to", "")];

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
