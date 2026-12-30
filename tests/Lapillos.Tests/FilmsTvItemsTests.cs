using System.Net;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;

using static Lapillos.Tests.FilmsTvSourceTests;

namespace Lapillos.Tests;

/// <summary>
/// Starting a journey from a film, show, person or the like found by search, and tying topics to what is near it (ADR
/// 0038), against Wikidata answered by hand. Nothing here goes online.
/// </summary>
public class FilmsTvItemsTests
{
    private const string WikidataHost = "www.wikidata.org";
    private const string QueryHost = "query-next.wikidata.org";

    /// <summary>Two films named Dune, their book, and a sand dune, with who directed each film.</summary>
    private static OpenData Dunes() => new()
    {
        Search =
        [
            ("Q25391", "Dune", "hill of sand"), ("Q190192", "Dune", "1965 novel by Frank Herbert"), ("Q60834962", "Dune", "film by Denis Villeneuve"),
            ("Q114819", "Dune", "1984 film by David Lynch"),
        ],
        Ties =
        [
            ("Q60834962", "Q60834962", "Dune", 90, WikidataTieKind.Itself), ("Q114819", "Q114819", "Dune", 60, WikidataTieKind.Itself),
            ("Q2071", "Q114819", "Dune", 60, WikidataTieKind.MadeBy), ("Q2071", "Q223299", "Blue Velvet", 55, WikidataTieKind.MadeBy),
            ("Q2071", "Q1", "Lucky", 20, WikidataTieKind.Of),
        ],
        Items =
        {
            ["Q60834962"] = OpenData.Item("Dune", 10, "Dune (2021 film)", "film by Denis Villeneuve", ("P31", "Q11424"), ("P345", "tt1160419"), ("P577", "2021"), ("P57", "Q2")),
            ["Q114819"] = OpenData.Item("Dune", 12, "Dune (1984 film)", "1984 film by David Lynch", ("P31", "Q11424"), ("P345", "tt0087182"), ("P577", "1984"),
                ("P57", "Q2071"), ("P58", "Q2071"), ("P144", "Q190192"), ("P136", "Q471839"), ("P161", "Q16297"), ("P161", "Q155775")),
            ["Q2071"] = OpenData.Item("David Lynch", 14, "David Lynch", "American film director", ("P31", "Q5"), ("P106", "Q2526255")),
            ["Q223299"] = OpenData.Item("Blue Velvet", 16, "Blue Velvet (film)", null, ("P31", "Q11424"), ("P345", "tt0090756"), ("P577", "1986"), ("P57", "Q2071")),
        },
        Names =
        {
            ["Q11424"] = "film", ["Q2071"] = "David Lynch", ["Q190192"] = "Dune", ["Q471839"] = "science fiction film", ["Q16297"] = "Kyle MacLachlan",
            ["Q155775"] = "Francesca Annis", ["Q2526255"] = "film director", ["Q201658"] = "film genre", ["Q5398426"] = "television series",
        },
    };

    // Searching.

    [Fact]
    public async Task A_search_gives_the_films_of_a_name_apart_by_year_and_leaves_out_what_has_none_tied_to_it()
    {
        var web = Dunes();

        var found = await Source(web).SearchAsync("Dune", CancellationToken.None);

        // The first film's description has no year, so its item is read for one.
        Assert.Equal(
            [
                new SourceItem("wikidata:Q60834962", "Dune", "film or show", "2021 film", false, "https://www.wikidata.org/wiki/Q60834962", null, null),
                new SourceItem("wikidata:Q114819", "Dune", "film or show", "1984 film by David Lynch", false, "https://www.wikidata.org/wiki/Q114819", null, null),
            ],
            found);
        Assert.Contains("limit=20&", web.Asked[0].Query);
        Assert.Contains("ids=Q60834962&", web.Asked[2].Query);
    }

    [Theory]
    [InlineData("Dune")]
    // Each letter is nine characters in an address, and this is the longest a search may be.
    [InlineData(null)]
    public async Task A_name_that_twenty_items_share_is_asked_about_in_addresses_the_real_services_take(string? words)
    {
        words ??= new string('映', 200);
        // The longest ids there are, so that nothing asked about them could be longer.
        string[] ids = [.. Enumerable.Range(0, 20).Select(i => $"Q{999_999_999_900 + i}")];
        var web = new OpenData
        {
            Search = [.. ids.Select(id => (id, words, (string?)null))],
            Ties = [.. ids.Select(id => (id, id, words, 5, WikidataTieKind.Itself))],
        };

        // The stand-in refuses an address that is too long, as the real query service does.
        var found = await Source(web).SearchAsync(words, CancellationToken.None);

        Assert.Equal(6, found.Count);
        Assert.All(ids, id => Assert.Contains($"wd:{id} ", Assert.Single(web.Queries)));
        Assert.All(web.Asked, u => Assert.InRange(u.AbsoluteUri.Length, 1, OpenData.LongestAddress));
    }

    [Fact]
    public async Task Fifty_items_at_once_are_asked_for_in_an_address_the_real_service_takes()
    {
        var web = new OpenData();
        using var wikidata = new WikidataClient(Contact, web);
        string[] ids = [.. Enumerable.Range(0, WikidataClient.MaxAtATime).Select(i => $"Q{999_999_999_900 + i}")];

        await wikidata.ItemsAsync(ids, CancellationToken.None);
        await wikidata.NamesAsync(ids, CancellationToken.None);

        Assert.Equal(2, web.Asked.Count);
    }

    [Fact]
    public async Task People_genres_and_studios_with_films_tied_to_them_are_found_by_their_own_names_six_at_most()
    {
        var web = new OpenData
        {
            Search =
            [
                ("Q182950", "Ghibli", "Japanese animation studio"), ("Q3", "Ghibli", "wind"),
                .. Enumerable.Range(10, 8).Select(i => ($"Q{i}", $"Ghibli {i}", (string?)"1990 film")),
            ],
            Labels = { ["Q182950"] = "Studio Ghibli" },
            Ties =
            [
                ("Q182950", "Q155653", "Spirited Away", 100, WikidataTieKind.Of),
                .. Enumerable.Range(10, 8).Select(i => ($"Q{i}", $"Q{i}", $"Ghibli {i}", 5, WikidataTieKind.Itself)),
            ],
        };

        var found = await Source(web).SearchAsync("Ghibli", CancellationToken.None);

        Assert.Equal(("Studio Ghibli", "topic", "Japanese animation studio"), (found[0].Name, found[0].Kind, found[0].Detail));
        Assert.Equal(6, found.Count);
        Assert.DoesNotContain(found, f => f.Key == "wikidata:Q3");
        // Nothing more was read, as every description has what tells it apart.
        Assert.Equal(2, web.Asked.Count);
    }

    [Fact]
    public async Task Words_in_brackets_put_the_one_meant_first()
    {
        var found = await Source(Dunes()).SearchAsync("Dune (1984 film)", CancellationToken.None);

        Assert.Equal(["wikidata:Q114819", "wikidata:Q60834962"], found.Select(f => f.Key));
    }

    [Fact]
    public async Task Readers_search_so_often_a_minute_all_together_and_are_told_how_long_to_wait()
    {
        var clock = new Clock();
        var source = Source(Dunes(), clock);
        for (int i = 0; i < FilmsTvSource.SearchesAMinute; i++)
        {
            await source.SearchAsync("Dune", CancellationToken.None);
        }

        clock.Now += TimeSpan.FromSeconds(15);
        var busy = await Assert.ThrowsAsync<ServiceBusyException>(() => source.SearchAsync("Dune", CancellationToken.None));

        Assert.Equal(TimeSpan.FromSeconds(45), busy.RetryAfter);
        clock.Now += busy.RetryAfter;
        Assert.NotEmpty(await source.SearchAsync("Dune", CancellationToken.None));
    }

    [Fact]
    public async Task Told_to_slow_down_a_search_says_how_long_the_service_asked_for()
    {
        var clock = new Clock();
        var web = Dunes();
        web.SlowDown = new(TimeSpan.FromSeconds(60));
        var source = Source(web, clock);

        Assert.Equal(TimeSpan.FromSeconds(60), (await Assert.ThrowsAsync<ServiceBusyException>(() => source.SearchAsync("Dune", CancellationToken.None))).RetryAfter);
        clock.Now += TimeSpan.FromSeconds(20);
        Assert.Equal(TimeSpan.FromSeconds(40), (await Assert.ThrowsAsync<ServiceBusyException>(() => source.SearchAsync("Dune", CancellationToken.None))).RetryAfter);
        Assert.Single(web.Asked);
    }

    [Theory]
    [InlineData(WikidataHost, true)]
    [InlineData(WikidataHost, false)]
    [InlineData(QueryHost, true)]
    [InlineData(QueryHost, false)]
    public async Task A_search_that_cant_be_answered_or_not_in_time_fails_rather_than_finds_nothing(string host, bool hangs)
    {
        var web = Dunes();
        (hangs ? web.Hangs : web.Down).Add(host);

        await Assert.ThrowsAsync<HttpRequestException>(() => Source(web, deadline: 300).SearchAsync("Dune", CancellationToken.None));
    }

    // Writing from the item.

    [Theory]
    [InlineData("Q60834962", "2021")]
    [InlineData("Q114819", "1984, David Lynch")]
    public async Task A_concept_tied_to_a_film_is_written_from_that_one_alone(string id, string byline)
    {
        var web = Dunes();

        var found = await Source(web).FindAsync(Tied("Dune", id), CancellationToken.None);

        var passage = Assert.Single(found.Passages);
        Assert.Equal(("Dune", $"wikidata:{id}", byline), (passage.Title, passage.ItemKey, passage.Byline));
        Assert.DoesNotContain(web.Asked, u => u.Query.Contains("wbsearchentities", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_concept_tied_to_a_person_is_written_from_them_and_their_films()
    {
        var found = await Source(Dunes()).FindAsync(Tied("The director", "Q2071"), CancellationToken.None);

        Assert.Equal(["David Lynch", "Dune", "Blue Velvet"], found.Passages.Select(p => p.Title));
        Assert.Contains("Directed by: David Lynch", found.Passages[2].Text);
    }

    [Theory]
    [InlineData(true, SourceUse.TooSlow)]
    [InlineData(false, SourceUse.Unreachable)]
    public async Task When_the_item_cant_be_read_nothing_of_its_name_is_written_from_instead(bool hangs, SourceUse failure)
    {
        var web = Dunes();
        (hangs ? web.Hangs : web.Down).Add(WikidataHost);

        var found = await Source(web, deadline: 300).FindAsync(Tied("Dune", "Q114819"), CancellationToken.None);

        Assert.Equal((0, failure), (found.Passages.Count, found.Failure));
        Assert.DoesNotContain(web.Asked, u => u.Query.Contains("wbsearchentities", StringComparison.Ordinal) || u.Host == "api.tvmaze.com");
    }

    [Fact]
    public async Task An_item_wikidata_no_longer_has_gives_nothing_and_isnt_looked_for_by_name()
    {
        var web = Dunes();

        var found = await Source(web).FindAsync(Tied("Dune", "Q404"), CancellationToken.None);

        Assert.Equal((0, null), (found.Passages.Count, found.Failure));
        Assert.Single(web.Asked);
    }

    // The item itself.

    [Theory]
    [InlineData("Q114819", "Dune (1984 film)", "film or show")]
    [InlineData("Q7", "Small Film (1961 film)", "film")]
    [InlineData("Q8", "Small Show (2011 television series)", "television series")]
    [InlineData("Q9", "Ann Other (film director)", "person")]
    [InlineData("Q10", "Quiet cinema (film genre)", "film genre")]
    public async Task A_start_is_named_by_the_items_article_or_told_apart_by_what_it_is(string id, string name, string kind)
    {
        var web = Dunes();
        web.Items["Q7"] = OpenData.Item("Small Film", 2, null, ("P31", "Q11424"), ("P345", "tt0000007"), ("P577", "1962"), ("P577", "1961"));
        web.Items["Q8"] = OpenData.Item("Small Show", 2, null, ("P31", "Q5398426"), ("P345", "tt0000008"), ("P580", "2011"), ("P582", "2014"));
        web.Items["Q9"] = OpenData.Item("Ann Other", 2, null, ("P31", "Q5"), ("P106", "Q2526255"));
        web.Items["Q10"] = OpenData.Item("Quiet cinema", 2, null, ("P31", "Q201658"));

        var item = await Source(web).ItemAsync($"wikidata:{id}", CancellationToken.None);

        Assert.Equal((name, kind), (item!.Name, item.Kind));
    }

    [Fact]
    public async Task An_item_with_an_article_is_named_without_asking_what_kind_of_thing_it_is()
    {
        var web = Dunes();
        web.NamesDown = true;

        Assert.Equal("Dune (1984 film)", (await Source(web).ItemAsync("wikidata:Q114819", CancellationToken.None))!.Name);
        Assert.Single(web.Asked);
    }

    [Theory]
    [InlineData("wikidata:Q404")]
    [InlineData("tvmaze:show/82")]
    [InlineData("Q114819")]
    [InlineData("wikidata:Q1|Q2")]
    public async Task What_isnt_an_item_of_wikidata_is_none(string key) =>
        Assert.Null(await Source(Dunes()).ItemAsync(key, CancellationToken.None));

    [Fact]
    public async Task An_item_that_cant_be_read_in_time_is_a_failure_not_a_missing_one()
    {
        var web = Dunes();
        web.Hangs.Add(WikidataHost);

        await Assert.ThrowsAsync<HttpRequestException>(() => Source(web, deadline: 200).ItemAsync("wikidata:Q114819", CancellationToken.None));
    }

    // What is near it.

    [Fact]
    public async Task Near_a_film_are_who_made_it_what_it_is_and_other_works_by_its_director()
    {
        var near = await Source(Dunes()).NeighboursAsync("wikidata:Q114819", CancellationToken.None);

        Assert.Equal(
            [
                ("David Lynch", "director"), ("Dune", "what it is based on"), ("science fiction film", "genre"), ("Kyle MacLachlan", "cast"),
                ("Francesca Annis", "cast"), ("Blue Velvet", "film or show by the same maker"),
            ],
            near.Select(n => (n.Name, n.Kind)));
    }

    [Fact]
    public async Task Near_a_person_are_the_films_they_made_then_the_others()
    {
        var near = await Source(Dunes()).NeighboursAsync("wikidata:Q2071", CancellationToken.None);

        Assert.Equal(
            [("Dune", "film or show they made"), ("Blue Velvet", "film or show they made"), ("Lucky", "film or show tied to it")],
            near.Select(n => (n.Name, n.Kind)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Without_the_query_service_the_people_of_a_film_are_still_near_it(bool hangs)
    {
        var web = Dunes();
        (hangs ? web.Hangs : web.Down).Add(QueryHost);

        var near = await Source(web, deadline: 500).NeighboursAsync("wikidata:Q114819", CancellationToken.None);

        Assert.Equal(5, near.Count);
    }

    [Fact]
    public async Task Topics_match_what_is_near_by_name_without_asking_again_and_nothing_when_two_have_the_name()
    {
        var web = Dunes();
        var source = Source(web);
        await source.NeighboursAsync("wikidata:Q114819", CancellationToken.None);
        int asked = web.Asked.Count;

        var matched = await source.MatchAsync("wikidata:Q114819", ["david lynch", "The Blue Velvet", "Sandworm"], CancellationToken.None);

        Assert.Equal(
            [("david lynch", "wikidata:Q2071", "David Lynch"), ("The Blue Velvet", "wikidata:Q223299", "Blue Velvet (film)")],
            matched.Select(m => (m.Key, m.Value.Key, m.Value.Name)));
        // Once more, for the titles of the two.
        Assert.Equal(asked + 1, web.Asked.Count);
        Assert.Empty(await source.MatchAsync(null, ["David Lynch"], CancellationToken.None));

        // Their titles are something a tie does without.
        var untitled = Source(web, deadline: 400);
        await untitled.NeighboursAsync("wikidata:Q114819", CancellationToken.None);
        web.Hangs.Add(WikidataHost);
        Assert.Equal("Blue Velvet", Assert.Single(await untitled.MatchAsync("wikidata:Q114819", ["Blue Velvet"], CancellationToken.None)).Value.Name);
        web.Hangs.Clear();

        web.Names["Q155775"] = "Blue Velvet";
        var other = Source(web);
        Assert.Empty(await other.MatchAsync("wikidata:Q114819", ["Blue Velvet"], CancellationToken.None));
    }

    // Through the model.

    [Fact]
    public async Task The_model_is_shown_what_is_near_and_a_topic_it_names_is_tied_to_its_item()
    {
        var model = new ConceptGeneratorTests.FakeModel { Json = ConceptGeneratorTests.Connections(["David Lynch", "Sandworm"]) };
        var generator = new ConceptGenerator(model, new SourceRegistry([Source(Dunes())]));

        var events = await RunAsync(generator, Explore());

        Assert.Contains("David Lynch (director); Dune (what it is based on)", model.JsonInput);
        Assert.Contains("make some relatedTopics the people, films, shows, genres and movements these name", model.JsonInput);
        var topics = events.OfType<RelatedTopicsEvent>().Single().Topics;
        Assert.Equal([new ConceptAnchor(FilmsTvSource.Id, "wikidata:Q2071"), null], topics.Select(t => t.Anchor));
    }

    [Fact]
    public async Task What_the_map_has_already_is_neither_shown_as_near_nor_offered_under_another_name()
    {
        var model = new ConceptGeneratorTests.FakeModel { Json = ConceptGeneratorTests.Connections(["Dune", "Blue Velvet", "Sandworm"]) };
        var generator = new ConceptGenerator(model, new SourceRegistry([Source(Dunes())]));
        var lynch = new ConceptAnchor(FilmsTvSource.Id, "wikidata:Q2071");
        // David Lynch, reached from the Start "Dune (1984 film)".
        var request = Explore() with { Concept = "David Lynch", Anchor = lynch, Scope = lynch, OnMap = ["Dune (1984 film)"], Tied = [Explore().Anchor!, lynch] };

        var events = await RunAsync(generator, request);

        Assert.DoesNotContain("Dune (film", model.JsonInput);
        Assert.Equal(["Blue Velvet (film)", "Sandworm"], events.OfType<RelatedTopicsEvent>().Single().Topics.Select(t => t.Name));
    }

    [Fact]
    public async Task Films_of_one_name_reached_from_two_directors_are_two_topics()
    {
        var web = Dunes();
        web.Items["Q2"] = OpenData.Item("Denis Villeneuve", 18, "Denis Villeneuve", null, ("P31", "Q5"));
        web.Ties = [.. web.Ties, ("Q2", "Q60834962", "Dune", 90, WikidataTieKind.MadeBy)];
        var generator = new ConceptGenerator(
            new ConceptGeneratorTests.FakeModel { Json = ConceptGeneratorTests.Connections(["Dune"]) }, new SourceRegistry([Source(web)]));

        async Task<(string, string?)> FromAsync(string director)
        {
            var anchor = new ConceptAnchor(FilmsTvSource.Id, director);
            var topic = (await RunAsync(generator, Explore() with { Concept = "A director", Anchor = anchor, Scope = anchor }))
                .OfType<RelatedTopicsEvent>().Single().Topics.Single();
            return (topic.Name, topic.Anchor?.ItemKey);
        }

        Assert.Equal(("Dune (1984 film)", "wikidata:Q114819"), await FromAsync("wikidata:Q2071"));
        Assert.Equal(("Dune (2021 film)", "wikidata:Q60834962"), await FromAsync("wikidata:Q2"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Without_all_that_is_near_it_is_looked_for_again_sooner(bool whole)
    {
        var web = Dunes();
        if (!whole)
        {
            web.Down.Add(QueryHost);
        }

        var clock = new Clock();
        var source = Source(web, clock);
        await source.NeighboursAsync("wikidata:Q114819", CancellationToken.None);
        web.Down.Clear();
        clock.Now += TimeSpan.FromMinutes(3);

        Assert.Equal(6, (await source.NeighboursAsync("wikidata:Q114819", CancellationToken.None)).Count);
        Assert.Equal(whole ? 1 : 2, web.Asked.Count(u => u.Host == QueryHost));
    }

    [Theory]
    [InlineData(RequestKind.Explore, true)]
    [InlineData(RequestKind.Explore, false)]
    [InlineData(RequestKind.MoreTopics, true)]
    [InlineData(RequestKind.MoreTopics, false)]
    public async Task When_wikidata_is_slow_or_down_the_text_and_topics_come_without_ties(RequestKind kind, bool hangs)
    {
        var web = Dunes();
        (hangs ? web.Hangs : web.Down).Add(WikidataHost);
        var model = new ConceptGeneratorTests.FakeModel { Json = ConceptGeneratorTests.Connections(["David Lynch"]) };
        var generator = new ConceptGenerator(
            model, new SourceRegistry([Source(web)]), wait: TimeSpan.FromMilliseconds(100), tyingWait: TimeSpan.FromMilliseconds(100));

        var events = await RunAsync(generator, Explore() with { Kind = kind, Text = "Earlier." });

        Assert.Equal(kind == RequestKind.Explore, events.OfType<TextCompleteEvent>().SingleOrDefault()?.Sources is [{ Use: SourceUse.TooSlow or SourceUse.Unreachable }]);
        Assert.Null(Assert.Single(events.OfType<RelatedTopicsEvent>().Single().Topics).Anchor);
        Assert.DoesNotContain("Near this Concept", model.JsonInput);
    }

    [Fact]
    public async Task The_text_never_waits_for_what_is_near()
    {
        var web = Dunes();
        var source = new SlowNeighbours(Source(web));
        var generator = new ConceptGenerator(new ConceptGeneratorTests.FakeModel(), new SourceRegistry([source]), tyingWait: TimeSpan.FromSeconds(30));
        using var left = new CancellationTokenSource();

        await using var events = generator.StreamAsync(Explore(), left.Token).GetAsyncEnumerator(CancellationToken.None);
        while (await events.MoveNextAsync() && events.Current is not TextCompleteEvent)
        {
            // Only that the whole text comes, while what is near is still being looked up.
        }

        Assert.IsType<TextCompleteEvent>(events.Current);
        Assert.False(source.Answered);
        await left.CancelAsync();
        // The reader leaving ends the lookup too, well before its own wait.
        await events.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None);
    }

    [Fact]
    public void The_short_name_of_a_tied_film_leads_to_it_and_to_nothing_when_two_have_it()
    {
        var now = DateTime.UtcNow;
        var journey = KnowledgeJourney.Start("David Lynch", People.Owner, now);
        journey.AddSection(journey.Root, "He made Dune.", "m", now);
        journey.Connect(journey.Root, "s", [], [Film("Dune (1984 film)", "Q114819"), new RelatedTopic("Elephant (animal)", "w")], now);
        var film = journey.Concepts.Single(c => c.Name == "Dune (1984 film)");

        Assert.Same(film, journey.FindAnyOnMap("dune"));
        Assert.Same(film, journey.MakeTopic(journey.Root, journey.Root.Sections[0], "Dune", 8, new("Dune", "w"), now));
        // Words in brackets on a name nothing is tied to are the model's own.
        Assert.Null(journey.FindAnyOnMap("Elephant"));

        // In the film's own text, its short name may be the book.
        journey.AddSection(film, "From the novel Dune.", "m", now);
        Assert.NotSame(film, journey.MakeTopic(film, film.Sections[0], "Dune", 15, new("Dune", "w"), now));

        // Elsewhere on the map it leads to the film too, by a Cross-link, unless something nearer has the name.
        journey.Connect(film, "s", [], [new RelatedTopic("Frank Herbert", "w"), new RelatedTopic("Denis Villeneuve", "w")], now);
        var (author, other) = (journey.Concepts.Single(c => c.Name == "Frank Herbert"), journey.Concepts.Single(c => c.Name == "Denis Villeneuve"));
        journey.AddSection(author, "He wrote Dune.", "m", now);
        Assert.Same(film, journey.MakeTopic(author, author.Sections[0], "Dune", 9, new("Dune", "w"), now));
        journey.AddSection(other, "He made Dune.", "m", now);
        journey.Connect(other, "s", [], [Film("Dune (2021 film)", "Q60834962")], now);
        Assert.Equal("Dune (2021 film)", journey.MakeTopic(other, other.Sections[0], "Dune", 8, new("Dune", "w"), now).Name);
        journey.Connect(film, "s", [], [new RelatedTopic("Sand", "w")], now);
        var sand = journey.Concepts.Single(c => c.Name == "Sand");
        journey.AddSection(sand, "A dune.", "m", now);
        // Two films have the name by now, so it is a topic of its own.
        Assert.Equal("Dune", journey.MakeTopic(sand, sand.Sections[0], "Dune", 2, new("Dune", "w"), now).Name);

        var both = KnowledgeJourney.Start("Films of deserts", People.Owner, now);
        both.AddSection(both.Root, "Dune, twice.", "m", now);
        both.Connect(both.Root, "s", [], [Film("Dune (1984 film)", "Q114819"), Film("Dune (2021 film)", "Q60834962")], now);
        Assert.Null(both.FindAnyOnMap("Dune"));

        static RelatedTopic Film(string title, string id) => new(title, "w") { Anchor = new(FilmsTvSource.Id, $"wikidata:{id}") };
    }

    // Through the server.

    [Fact]
    public async Task A_reader_searches_starts_from_the_film_chosen_and_follows_a_topic_tied_to_its_director()
    {
        await using var app = await RunningApp.StartAsync("--Sources:FilmsTv:Scripted", "true");
        var films = (await app.Client.GetFromJsonAsync<JsonElement>("/api/sources")).GetProperty("sources").EnumerateArray()
            .Single(s => s.GetProperty("id").GetString() == "films-tv");
        Assert.Equal(["Complements", "Searchable"], films.GetProperty("roles").EnumerateArray().Select(r => r.GetString()));

        var found = await app.Client.GetFromJsonAsync<JsonElement>("/api/sources/films-tv/search?q=harbor%20lights");
        Assert.Equal(
            [("Harbor Lights", "2011 television series"), ("Harbor Lights", "1961 film")],
            found.EnumerateArray().Select(f => (f.GetProperty("name").GetString(), f.GetProperty("detail").GetString())));

        foreach (var (item, name, year) in new[] { (found[0], "Harbor Lights (2011 television series)", "2011 to 2014"), (found[1], "Harbor Lights (1961 film)", "1961") })
        {
            var (id, root, journey) = await StartAsync(app, item.GetProperty("key").GetString());
            Assert.Equal(name, journey.GetProperty("concepts")[0].GetProperty("name").GetString());
            Assert.Equal(["films-tv"], journey.GetProperty("sources").EnumerateArray().Select(s => s.GetString()));
            Assert.Contains("{\"sourceId\":\"films-tv\",\"use\":\"Cited\"}", await ExploreAsync(app, id, root));
            var passage = (await PassagesAsync(app, id, root))[0];
            Assert.Equal(PageOf(item.GetProperty("key").GetString()!), passage.GetProperty("link").GetString());
            Assert.StartsWith(year, passage.GetProperty("byline").GetString());
        }

        var (film, start, _) = await StartAsync(app, found[1].GetProperty("key").GetString());
        await ExploreAsync(app, film, start);
        var director = await ConceptAsync(app, film, "Tomas Reyes");
        Assert.Equal("wikidata:Q900000000006", director.GetProperty("anchor").GetProperty("itemKey").GetString());
        // A topic that is nothing near the film is tied to nothing.
        Assert.Equal(JsonValueKind.Null, (await ConceptAsync(app, film, "Obsidian")).GetProperty("anchor").ValueKind);
        await ExploreAsync(app, film, director.GetProperty("id").GetString()!);
        Assert.Equal(
            PageOf("wikidata:Q900000000006"), (await PassagesAsync(app, film, director.GetProperty("id").GetString()!))[0].GetProperty("link").GetString());

        // The tie travels in a file, and only a key this Source gives is taken from one.
        string file = await app.Client.GetStringAsync($"/api/journeys/{film}/export?personalText=false");
        Assert.Equal(HttpStatusCode.OK, (await ImportAsync(app, file)).StatusCode);
        foreach (string key in new[] { "tvmaze:show/82", "wikidata:P57", "Q900000000006" })
        {
            var refused = await ImportAsync(app, TiedTo(file, "films-tv", key));
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("is tied to something", await refused.Content.ReadAsStringAsync());
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await ImportAsync(app, TiedTo(file, "wikipedia", "Harbor Lights"))).StatusCode);
        // A Source from a newer build may have items this one can't know.
        Assert.Equal(HttpStatusCode.OK, (await ImportAsync(app, TiedTo(file, "from-the-future", "any key"))).StatusCode);
    }

    [Fact]
    public async Task A_film_a_journey_is_tied_to_can_be_dated_from_its_Record_and_a_file_carries_both()
    {
        await using var app = await RunningApp.StartAsync("--Sources:FilmsTv:Scripted=true");
        var (id, root, _) = await StartAsync(app, "wikidata:Q900000000010");
        await ExploreAsync(app, id, root);

        var file = System.Text.Json.Nodes.JsonNode.Parse(await app.Client.GetStringAsync($"/api/journeys/{id}/export"))!;
        var start = file["concepts"]![0]!;
        start["events"] = JsonSerializer.SerializeToNode(new[]
        {
            new { name = "The film comes out", date = "1961", writtenAt = "2026-12-30T00:00:00Z", visibility = "public", quote = "Year: 1961" },
        });
        file["eras"] = JsonSerializer.SerializeToNode(new[]
        {
            new { name = "The sixties", date = "1960/1969", writtenAt = "2026-12-30T00:00:00Z", conceptId = (string?)start["id"] },
        });
        var made = await ImportAsync(app, file.ToJsonString());
        string? copy = (await made.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();

        var timeline = await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{copy}/timeline");
        // The quote is found in the film's own Record from Wikidata, which the Concept cites.
        Assert.Equal("Harbor Lights", timeline.GetProperty("events")[0].GetProperty("citation").GetProperty("title").GetString());
        var again = System.Text.Json.Nodes.JsonNode.Parse(await app.Client.GetStringAsync($"/api/journeys/{copy}/export"))!;
        Assert.Equal(start["anchor"]!.ToJsonString(), again["concepts"]![0]!["anchor"]!.ToJsonString());
        Assert.Equal("The film comes out", (string?)again["concepts"]![0]!["events"]![0]!["name"]);
        Assert.Equal((string?)again["concepts"]![0]!["id"], (string?)again["eras"]![0]!["conceptId"]);
    }

    [Fact]
    public async Task A_journey_from_a_tied_topic_is_tied_and_named_as_its_item_and_one_from_a_topic_below_is_neither()
    {
        await using var app = await RunningApp.StartAsync("--Sources:FilmsTv:Scripted", "true");
        var (id, start, _) = await StartAsync(app, "wikidata:Q900000000010");
        await ExploreAsync(app, id, start);
        string below = (await ConceptAsync(app, id, "Obsidian")).GetProperty("id").GetString()!;

        var own = await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/concepts/{start}/journey");
        Assert.Equal(
            ("Harbor Lights (1961 film)", "wikidata:Q900000000010"),
            (own.GetProperty("name").GetString(), own.GetProperty("item").GetProperty("itemKey").GetString()));
        var form = await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/concepts/{below}/journey");
        Assert.Equal(("Obsidian", JsonValueKind.Null), (form.GetProperty("name").GetString(), form.GetProperty("item").ValueKind));

        var started = await StartOfAsync(app, await app.Client.PostAsJsonAsync($"/api/journeys/{id}/concepts/{below}/journey", new { }));
        Assert.Equal(JsonValueKind.Null, started.GetProperty("anchor").ValueKind);
    }

    [Fact]
    public async Task A_tie_is_kept_when_the_item_cant_be_read_now_and_isnt_given_to_what_a_chat_leads_to()
    {
        var wikidata = new SometimesDown();
        await using var app = await RunningApp.StartAsync(
            services => services.Replace(ServiceDescriptor.Singleton<IWikidata>(wikidata)), "--Sources:FilmsTv:Scripted", "true");
        var (id, start, _) = await StartAsync(app, "wikidata:Q900000000010");
        await ExploreAsync(app, id, start);
        string at = $"/api/journeys/{id}/concepts/{start}";

        string said = await (await app.Client.PostAsJsonAsync($"{at}/chat", new { message = "Who made it?" })).Content.ReadAsStringAsync();
        string? entry = said.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonSerializer.Deserialize<JsonElement>(l))
            .Single(e => e.GetProperty("type").GetString() == "replied").GetProperty("reply").GetProperty("id").GetString();
        var led = await StartOfAsync(app, await app.Client.PostAsJsonAsync($"{at}/chat/journey", new { words = "Vangelis", entry }));
        Assert.Equal(("Vangelis", JsonValueKind.Null), (led.GetProperty("name").GetString(), led.GetProperty("anchor").ValueKind));
        var book = await StartOfAsync(app, await app.Client.PostAsJsonAsync($"{at}/chat/journey", new { words = "Harbor Lights (novel)", entry }));
        Assert.Equal(JsonValueKind.Null, book.GetProperty("anchor").ValueKind);
        // The film itself, by its short name, is tied and gets its title, and leads there again.
        var film = await app.Client.PostAsJsonAsync($"{at}/chat/journey", new { words = "Harbor Lights", entry });
        var itself = await StartOfAsync(app, film);
        Assert.Equal(
            ("Harbor Lights (1961 film)", "wikidata:Q900000000010"),
            (itself.GetProperty("name").GetString(), itself.GetProperty("anchor").GetProperty("itemKey").GetString()));
        var twice = await (await app.Client.PostAsJsonAsync($"{at}/chat/journey", new { words = "harbor lights", entry })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(twice.GetProperty("started").GetBoolean());

        wikidata.Down = true;
        var form = await app.Client.GetFromJsonAsync<JsonElement>($"{at}/journey");
        Assert.Equal("wikidata:Q900000000010", form.GetProperty("item").GetProperty("itemKey").GetString());
        var again = await StartOfAsync(app, await app.Client.PostAsJsonAsync($"{at}/journey", new { }));
        Assert.Equal(
            ("Harbor Lights (1961 film)", "wikidata:Q900000000010"),
            (again.GetProperty("name").GetString(), again.GetProperty("anchor").GetProperty("itemKey").GetString()));
    }

    /// <summary>The Start of the journey that starting one from another answered with.</summary>
    private static async Task<JsonElement> StartOfAsync(RunningApp app, HttpResponseMessage answer)
    {
        var link = (await answer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("link");
        return (await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{link.GetProperty("journey").GetString()}")).GetProperty("concepts")[0];
    }

    /// <summary>The scripted data, which can go out of reach.</summary>
    private sealed class SometimesDown : IWikidata
    {
        public bool Down { get; set; }

        private ScriptedWikidata Wikidata => Down ? throw new HttpRequestException("Down.") : new();

        public Task<IReadOnlyList<WikidataMatch>> SearchAsync(string name, CancellationToken ct, int most = WikidataClient.Candidates) =>
            Wikidata.SearchAsync(name, ct, most);

        public Task<IReadOnlyList<WikidataTie>> TiesAsync(IReadOnlyList<string> ids, CancellationToken ct) => Wikidata.TiesAsync(ids, ct);

        public Task<IReadOnlyDictionary<string, WikidataItem>> ItemsAsync(IReadOnlyList<string> ids, CancellationToken ct) => Wikidata.ItemsAsync(ids, ct);

        public Task<IReadOnlyDictionary<string, string>> NamesAsync(IReadOnlyList<string> ids, CancellationToken ct) => Wikidata.NamesAsync(ids, ct);
    }

    [Fact]
    public async Task A_search_says_what_is_wrong_with_it_and_only_a_searchable_source_has_one()
    {
        await using var app = await RunningApp.StartAsync("--Sources:FilmsTv:Scripted", "true", "--Sources:Plex:Scripted", "true");

        foreach (string query in new[] { "", "?q=", "?q=%20", $"?q={new string('x', 201)}", "?q=a%0Ab" })
        {
            var refused = await app.Client.GetAsync($"/api/sources/films-tv/search{query}");
            Assert.Equal((HttpStatusCode.BadRequest, "searchInvalid"), (refused.StatusCode, await CodeAsync(refused)));
        }

        Assert.Equal("[]", await app.Client.GetStringAsync("/api/sources/films-tv/search?q=nothing%20of%20that%20name"));
        foreach (string id in new[] { "wikipedia", "plex", "zotero", "nowhere" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync($"/api/sources/{id}/search?q=x")).StatusCode);
        }

        // It has no list to browse, so nothing offers one.
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync("/api/sources/films-tv/items")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync("/api/sources/films-tv/item?key=wikidata:Q900000000003")).StatusCode);

        // Two searches were made above. What was wrong with a search doesn't count.
        for (int i = 1; i < FilmsTvSource.SearchesAMinute; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await app.Client.GetAsync("/api/sources/films-tv/search?q=film")).StatusCode);
        }

        var busy = await app.Client.GetAsync("/api/sources/films-tv/search?q=film");
        Assert.Equal((HttpStatusCode.TooManyRequests, "sourceBusy"), (busy.StatusCode, await CodeAsync(busy)));
        Assert.InRange(busy.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 60);
    }

    [Fact]
    public async Task When_wikidata_is_down_searching_and_starting_say_so_and_no_journey_is_made()
    {
        var web = new OpenData();
        web.Down.Add(WikidataHost);
        await using var app = await RunningApp.StartAsync(
            services => services.Replace(ServiceDescriptor.Singleton<IWikidata>(new WikidataClient(Contact, web))), "--Sources:FilmsTv:Scripted", "true");

        var search = await app.Client.GetAsync("/api/sources/films-tv/search?q=Dune");
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "sourceUnavailable"), (search.StatusCode, await CodeAsync(search)));
        var start = await app.Client.PostAsJsonAsync("/api/journeys", new { anchor = new { sourceId = "films-tv", itemKey = "wikidata:Q114819" } });
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "sourceUnavailable"), (start.StatusCode, await CodeAsync(start)));

        web.Down.Clear();
        var gone = await app.Client.PostAsJsonAsync("/api/journeys", new { anchor = new { sourceId = "films-tv", itemKey = "wikidata:Q114819" } });
        Assert.Equal(HttpStatusCode.BadRequest, gone.StatusCode);
        using var db = app.Services.CreateScope();
        Assert.Empty(db.ServiceProvider.GetRequiredService<LapillosDb>().Journeys);
    }

    private static SourceQuery Tied(string concept, string id) =>
        new(concept, null, null, 12_000, AnchorKey: $"wikidata:{id}", ScopeKey: $"wikidata:{id}");

    private static ConceptRequest Explore()
    {
        var anchor = new ConceptAnchor(FilmsTvSource.Id, "wikidata:Q114819");
        return new(RequestKind.Explore, "Dune (1984 film)", [], [], [], "", Sources: [FilmsTvSource.Id], Anchor: anchor, Scope: anchor);
    }

    private static async Task<List<ConceptEvent>> RunAsync(ConceptGenerator generator, ConceptRequest request)
    {
        var events = new List<ConceptEvent>();
        await foreach (var e in generator.StreamAsync(request, CancellationToken.None))
        {
            events.Add(e);
        }

        return events;
    }

    private static FilmsTvSource Source(OpenData web, TimeProvider? clock = null, int deadline = 4_700) => new(
        new WikidataClient(Contact, web, clock), new TvmazeClient(Contact, web, clock), NullLogger<FilmsTvSource>.Instance,
        TimeSpan.FromMilliseconds(deadline), clock);

    private static async Task<(string Id, string Root, JsonElement Journey)> StartAsync(RunningApp app, string? key)
    {
        var answer = await app.Client.PostAsJsonAsync("/api/journeys", new { sources = Array.Empty<string>(), anchor = new { sourceId = "films-tv", itemKey = key } });
        var journey = await answer.Content.ReadFromJsonAsync<JsonElement>();
        return (journey.GetProperty("id").GetString()!, journey.GetProperty("rootId").GetString()!, journey);
    }

    /// <summary>Where a Passage read from an item of the scripted data leads.</summary>
    private static string PageOf(string key) => $"https://www.wikidata.org/w/index.php?title={key["wikidata:".Length..]}&oldid=1";

    private static async Task<string> ExploreAsync(RunningApp app, string journey, string concept) =>
        await (await app.Client.PostAsync($"/api/journeys/{journey}/concepts/{concept}/explore", null)).Content.ReadAsStringAsync();

    private static async Task<JsonElement> PassagesAsync(RunningApp app, string journey, string concept) =>
        (await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{journey}/concepts/{concept}/sections"))[0].GetProperty("passages");

    private static async Task<JsonElement> ConceptAsync(RunningApp app, string journey, string name) =>
        (await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{journey}")).GetProperty("concepts").EnumerateArray()
            .Single(c => c.GetProperty("name").GetString() == name);

    private static async Task<string?> CodeAsync(HttpResponseMessage answer) =>
        (await answer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();

    private static Task<HttpResponseMessage> ImportAsync(RunningApp app, string file) =>
        app.Client.PostAsync("/api/journeys/import", new StringContent(file, Encoding.UTF8, "application/json"));

    /// <summary>A journey file with its Start tied to something else.</summary>
    private static string TiedTo(string file, string source, string key)
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse(file)!;
        json["concepts"]![0]!["anchor"] = new System.Text.Json.Nodes.JsonObject { ["sourceId"] = source, ["itemKey"] = key };
        return json.ToJsonString();
    }

    /// <summary>Films and TV, but what is near an item is never found.</summary>
    private sealed class SlowNeighbours(FilmsTvSource films) : IExplorableSource
    {
        public bool Answered { get; private set; }
        public SourceManifest Manifest => FilmsTvSource.Manifest;
        public Task<SourceFinding> FindAsync(SourceQuery query, CancellationToken ct) => films.FindAsync(query, ct);
        public Task<IReadOnlyList<SourceItem>> ChildrenAsync(string? parentKey, CancellationToken ct) => films.ChildrenAsync(parentKey, ct);
        public Task<SourceItem?> ItemAsync(string key, CancellationToken ct) => films.ItemAsync(key, ct);
        public Task<IReadOnlyDictionary<string, SourceItem>> MatchAsync(string? scopeKey, IEnumerable<string> names, CancellationToken ct) => films.MatchAsync(scopeKey, names, ct);

        public async Task<IReadOnlyList<SourceItem>> NeighboursAsync(string key, CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct);
            Answered = true;
            return [];
        }
    }
}
