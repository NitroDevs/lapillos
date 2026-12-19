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

    [Fact]
    public void An_answer_is_cut_where_it_reaches_the_far_Concept_before_its_Hops_are_counted()
    {
        var journey = KnowledgeJourney.Start("Lava", People.Owner, Now);
        var pumice = journey.AddByAgent(journey.Root, "Pumice", "w", Now, "Ada", People.Owner);
        string json = """
            { "hops": [ { "name": "Volcanic glass", "label": "cools into", "why": "" }, { "name": "Pumice", "label": "foams into", "why": "" },
              { "name": "Abrasives", "label": "is ground into", "why": "" } ], "noBridge": "" }
            """;

        var planned = BridgePlans.ReadBetween(json, journey.Root, pumice, (2, 2));

        Assert.Equal(["Volcanic glass", "Pumice"], planned.Hops.Select(h => h.Name));
    }

    [Fact]
    public void A_reach_keeps_its_most_for_a_Bridge_between_two_Concepts_and_raises_only_its_least()
    {
        Assert.Equal((2, 2), BridgePlans.RangeBetween((1, 2)));
        Assert.Equal((2, 4), BridgePlans.RangeBetween((2, 4)));
        // A single Hop at most stays so, and is refused rather than widened.
        Assert.Equal((2, 1), BridgePlans.RangeBetween((1, 1)));
    }

    [Fact]
    public void A_stone_is_never_given_text_from_where_it_ends_that_the_map_in_memory_holds()
    {
        var journey = KnowledgeJourney.Start("Tom Hanks", People.Owner, Now);
        journey.AddSection(journey.Root, "Tom Hanks is an actor.", "scripted", Now);
        var griffith = journey.AddByAgent(journey.Root, "The Andy Griffith Show", "w", Now, "Ada", People.Owner);
        journey.AddSection(griffith, "A sitcom set in Mayberry.", "scripted", Now);
        journey.AddSection(griffith, "My notes on my aunt's favourite episode.", "scripted", Now, visibility: Visibility.Personal);
        var bridge = new Bridge(BridgeReach.Middling, Now) { From = journey.Root, To = griffith, PersonId = People.Owner };
        var (stones, _) = journey.AddBridgeBetween(bridge, [new("Splash", "starred in", "w"), new("The Andy Griffith Show", "led to", "w")], Now);

        var told = journey.RequestFor(stones[0], RequestKind.Explore).Bridge!;

        // The map in memory may hold Sections without their Passages, so the text is read from the database when the
        // stone is written, leaving out what is personal by its Section, its Passage or its Source.
        Assert.Null(told.NextText);
        Assert.Null(told.BeforeText);
    }
}
