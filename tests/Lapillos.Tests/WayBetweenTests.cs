namespace Lapillos.Tests;

/// <summary>The way the map joins two Concepts now, which a Bridge between them must not go along, and its Hops' names.</summary>
public sealed class WayBetweenTests
{
    private static readonly DateTime Now = new(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Where_the_trees_way_is_as_short_as_one_by_a_Cross_link_the_trees_way_wins()
    {
        // Lava, then Obsidian, Pumice and Tephra down one branch, and a Cross-link from Lava to Tephra: from Obsidian to
        // Tephra, by Lava's Cross-link or down the branch, is two steps either way.
        var journey = KnowledgeJourney.Start("Lava", People.Owner, Now);
        var obsidian = journey.AddByAgent(journey.Root, "Obsidian", "w", Now, "Ada", People.Owner);
        var pumice = journey.AddByAgent(obsidian, "Pumice", "w", Now, "Ada", People.Owner);
        var tephra = journey.AddByAgent(pumice, "Tephra", "w", Now, "Ada", People.Owner);
        Assert.NotNull(journey.LinkByAgent(journey.Root, "falls as", tephra, Now));

        var way = journey.WayBetween(obsidian, tephra);

        Assert.Equal(["Obsidian", "Pumice", "Tephra"], way.Select(s => s.Before.Name).Append(way[^1].Next.Name));
    }

    [Fact]
    public void A_shorter_way_by_a_Cross_link_wins_and_a_Concept_left_out_is_gone_around()
    {
        var journey = KnowledgeJourney.Start("Lava", People.Owner, Now);
        var obsidian = journey.AddByAgent(journey.Root, "Obsidian", "w", Now, "Ada", People.Owner);
        var pumice = journey.AddByAgent(obsidian, "Pumice", "w", Now, "Ada", People.Owner);
        var tephra = journey.AddByAgent(pumice, "Tephra", "w", Now, "Ada", People.Owner);
        Assert.NotNull(journey.LinkByAgent(obsidian, "shatters into", tephra, Now));

        Assert.Equal((obsidian, tephra), Assert.Single(journey.WayBetween(obsidian, tephra)) is var (b, _, n) ? (b, n) : default);
        // Leaving out the Concepts of a Bridge being replaced, as planning and checking both do, goes another way.
        Assert.Empty(journey.WayBetween(journey.Root, tephra, new HashSet<int> { obsidian.Id }));
    }

    [Fact]
    public void A_Hop_before_the_last_with_a_blank_name_is_refused()
    {
        var journey = KnowledgeJourney.Start("Lava", People.Owner, Now);
        var pumice = journey.AddByAgent(journey.Root, "Pumice", "w", Now, "Ada", People.Owner);
        string json = """{ "hops": [ { "name": "   ", "label": "cools into", "why": "" }, { "name": "Pumice", "label": "becomes", "why": "" } ], "noBridge": "" }""";

        Assert.Throws<LanguageModelException>(() => BridgePlans.ReadBetween(json, journey.Root, pumice, (2, 4)));
    }
}
