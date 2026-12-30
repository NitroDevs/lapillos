using System.Net;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lapillos.Tests;

/// <summary>The reader's Plex library as a Source, against a made-up Plex server. Nothing here goes online.</summary>
public class PlexTests
{
    private const string Server = ScriptedPlex.ServerId;

    private static IConfiguration Config(params (string Key, string Value)[] settings) =>
        new ConfigurationBuilder().AddInMemoryCollection(settings.Select(s => KeyValuePair.Create(s.Key, (string?)s.Value))).Build();

    private static PlexSettings Settings(params string[] libraries) =>
        new(new Uri("http://192.168.1.20:32400/"), "secret-token", null, libraries, Scripted: false);

    private static async Task<(PlexSource Source, PlexLibrary Library)> ReadAsync(IPlex? plex = null, PlexSettings? settings = null)
    {
        plex ??= new ScriptedPlex();
        var library = new PlexLibrary(settings ?? Settings("Films", "Music"), plex, NullLogger<PlexLibrary>.Instance);
        await library.ReadAsync(CancellationToken.None);
        return (new PlexSource(library, plex, NullLogger<PlexSource>.Instance), library);
    }

    // Settings.

    [Fact]
    public void It_is_off_until_the_address_and_token_are_set_and_refuses_half_of_them()
    {
        Assert.Null(PlexSettings.From(Config()));
        Assert.Throws<SettingsException>(() => PlexSettings.From(Config(("Sources:Plex:Url", "http://192.168.1.20:32400"))));
        Assert.Throws<SettingsException>(() => PlexSettings.From(Config(("Sources:Plex:Token", "abc"))));
        Assert.Throws<SettingsException>(() => PlexSettings.From(Config(("Sources:Plex:Url", "ftp://plex.local"), ("Sources:Plex:Token", "abc"))));
        Assert.Throws<SettingsException>(() => PlexSettings.From(Config(("Sources:Plex:Url", "http://me:pw@plex.local:32400"), ("Sources:Plex:Token", "abc"))));
        Assert.Throws<SettingsException>(() => PlexSettings.From(Config(("Sources:Plex:Url", "http://plex.local:32400/?X-Plex-Token=abc"), ("Sources:Plex:Token", "abc"))));
        Assert.Throws<SettingsException>(() => PlexSettings.From(Config(
            ("Sources:Plex:Url", "http://plex.local:32400"), ("Sources:Plex:Token", "abc"), ("Sources:Plex:ServerId", "not-hex!"))));
    }

    [Fact]
    public void Its_settings_end_the_address_in_a_slash_read_the_libraries_and_never_show_the_token()
    {
        var settings = PlexSettings.From(Config(
            ("Sources:Plex:Url", "https://example.com/plex"), ("Sources:Plex:Token", "secret-token"),
            ("Sources:Plex:ServerId", "ABCDEF0123456789ABCD"), ("Sources:Plex:Libraries", "Films, Music")))!;

        Assert.Equal("https://example.com/plex/", settings.Url.ToString());
        Assert.Equal("abcdef0123456789abcd", settings.ServerId);
        Assert.Equal(["Films", "Music"], settings.Libraries);
        Assert.DoesNotContain("secret-token", settings.ToString());
    }

    // The client.

    [Fact]
    public async Task The_client_sends_the_token_only_in_a_header_and_reads_only_what_an_item_is()
    {
        var plex = new FakePlex
        {
            ["/library/sections/1/all"] = """
                {"MediaContainer":{"totalSize":1,"Metadata":[{"ratingKey":"101","type":"movie","title":"Chinatown","year":1974,
                "summary":"A detective.","viewCount":12,"lastViewedAt":1700000000,"userRating":9,"viewOffset":1000,
                "Genre":[{"tag":"Crime"}],"Director":[{"tag":"Roman Polanski"}],"Role":[{"tag":"Jack Nicholson"}]}]}}
                """,
        };
        using var client = new PlexClient(Settings(), plex);

        var (items, total) = await client.SectionItemsAsync("1", 0, 200, CancellationToken.None);

        var item = Assert.Single(items);
        Assert.Equal(1, total);
        Assert.Equal(("101", "movie", "Chinatown", 1974, "1"), (item.RatingKey, item.Type, item.Title, item.Year, item.SectionKey));
        Assert.Equal(["Crime"], item.Genres);
        Assert.Equal(["Roman Polanski"], item.Directors);
        Assert.Equal(["Jack Nicholson"], item.Cast);
        var asked = Assert.Single(plex.Asked);
        Assert.Equal("http://192.168.1.20:32400/library/sections/1/all?X-Plex-Container-Start=0&X-Plex-Container-Size=200", asked.ToString());
        Assert.Equal(["secret-token"], plex.Tokens);
        Assert.DoesNotContain("token", asked.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_client_follows_no_redirect_and_refuses_an_answer_too_large()
    {
        var plex = new FakePlex { Redirect = true };
        using var client = new PlexClient(Settings(), plex);
        await Assert.ThrowsAsync<HttpRequestException>(() => client.IdentityAsync(CancellationToken.None));
        Assert.Single(plex.Asked);

        var large = new FakePlex { ["/identity"] = new string(' ', PlexClient.MaxAnswer + 1) };
        using var second = new PlexClient(Settings(), large);
        await Assert.ThrowsAsync<HttpRequestException>(() => second.IdentityAsync(CancellationToken.None));
    }

    [Fact]
    public async Task The_client_reads_the_items_in_searchs_hubs_and_passes_over_hubs_of_tags()
    {
        var plex = new FakePlex
        {
            ["/hubs/search"] = """
                {"MediaContainer":{"Hub":[
                  {"type":"movie","Metadata":[{"ratingKey":"101","type":"movie","title":"Chinatown","librarySectionID":1}]},
                  {"type":"genre","Directory":[{"key":"/library/sections/1/genre/5","tag":"Film-Noir"}]},
                  {"type":"album","Metadata":[{"ratingKey":"x9","type":"album","title":"Not a key"}]}]}}
                """,
            ["/identity"] = """{"MediaContainer":{"machineIdentifier":"ABCDEF0123456789abcdef0123456789abcdef01"}}""",
        };
        using var client = new PlexClient(Settings(), plex);

        var found = await client.SearchAsync("noir film", 10, CancellationToken.None);

        Assert.Equal(("101", "1"), (Assert.Single(found).RatingKey, found[0].SectionKey));
        Assert.Equal("abcdef0123456789abcdef0123456789abcdef01", await client.IdentityAsync(CancellationToken.None));
        Assert.Contains(plex.Asked, a => a.Query.Contains("query=noir%20film", StringComparison.Ordinal));
    }

    // The library and the Source.

    [Fact]
    public async Task It_reads_only_the_libraries_named_and_cites_films_by_genre_with_links_to_plex_web()
    {
        var (source, library) = await ReadAsync();

        Assert.Equal(["Films", "Music"], library.Sections.Select(s => s.Title));
        Assert.Equal(PlexStatus.Ready, library.View().Status);
        var found = await source.FindAsync(new SourceQuery("Film noir", null, null, 12_000), CancellationToken.None);

        Assert.Null(found.Failure);
        Assert.Equal(["Chinatown", "The Maltese Falcon"], found.Passages.Select(p => p.Title));
        var first = found.Passages[0];
        Assert.Equal((1, "Film", "1974, Roman Polanski", "101", Presentation.Record), (first.Number, first.Heading, first.Byline, first.Locator, first.Presentation));
        Assert.Contains("Genres: Crime, Drama, Film-Noir", first.Text);
        Assert.Contains("Directed by: Roman Polanski", first.Text);
        Assert.Equal(
            $"https://app.plex.tv/desktop#!/server/{Server}/details?key=%2Flibrary%2Fmetadata%2F101", SourceCatalog.LinkOf(first));
        Assert.True(SourceCatalog.IsPersonal(PlexSource.Id, first.ItemKey));
        Assert.DoesNotContain(found.Passages, p => p.Title == "Birthday party");
    }

    [Fact]
    public async Task A_concept_tied_to_an_artist_is_written_from_the_artist_and_their_albums_first()
    {
        var (source, _) = await ReadAsync();

        var found = await source.FindAsync(
            new SourceQuery("Simon & Garfunkel", null, null, 12_000, AnchorKey: "item/201", ScopeKey: "item/201"), CancellationToken.None);

        var passage = Assert.Single(found.Passages);
        Assert.Equal(("Simon & Garfunkel", "Artist"), (passage.Title, passage.Heading));
        Assert.Contains("Albums: Bookends (1968)", passage.Text);
        Assert.Contains("Similar artists: The Mamas & the Papas", passage.Text);
    }

    [Fact]
    public async Task It_browses_libraries_items_and_an_artists_albums_ties_topics_and_finds_neighbours()
    {
        var (source, _) = await ReadAsync();

        var libraries = await source.ChildrenAsync(null, CancellationToken.None);
        Assert.Equal([("section/1", "Films"), ("section/2", "Music")], libraries.Select(l => (l.Key, l.Name)));
        var films = await source.ChildrenAsync("section/1", CancellationToken.None);
        Assert.Equal(["Chinatown", "The Maltese Falcon", "Paddington"], films.Select(f => f.Name));
        Assert.Equal($"https://app.plex.tv/desktop#!/server/{Server}/details?key=%2Flibrary%2Fmetadata%2F101", films[0].Link);
        var albums = await source.ChildrenAsync("item/201", CancellationToken.None);
        Assert.Equal(("item/211", "Bookends", "album"), (Assert.Single(albums).Key, albums[0].Name, albums[0].Kind));

        // An item in a library the settings leave out is never shown, though Plex has it.
        Assert.Null(await source.ItemAsync("item/301", CancellationToken.None));
        Assert.Empty(await source.ChildrenAsync("section/3", CancellationToken.None));

        var matched = await source.MatchAsync("item/201", ["The Mamas and the Papas", "Bob Dylan"], CancellationToken.None);
        Assert.Equal("item/202", Assert.Single(matched).Value.Key);
        Assert.Equal(["The Mamas & the Papas"], (await source.NeighboursAsync("item/201", CancellationToken.None)).Select(n => n.Name));
        Assert.Equal(["The Maltese Falcon"], (await source.NeighboursAsync("item/101", CancellationToken.None)).Select(n => n.Name));
    }

    [Fact]
    public void A_link_is_built_only_from_a_key_in_the_right_shape_and_kept_only_for_this_servers_plex()
    {
        Assert.Null(PlexSource.LinkOf("not-a-server/101"));
        Assert.Null(PlexSource.LinkOf($"{Server}/10a"));
        Assert.Null(PlexSource.LinkOf($"{Server}/101?X-Plex-Token=abc"));
        Assert.True(PlexSource.IsItemKey("item/101"));
        Assert.False(PlexSource.IsItemKey("item/../101"));
    }

    [Fact]
    public async Task An_imported_passage_keeps_its_link_only_from_this_servers_plex()
    {
        var (source, _) = await ReadAsync();

        Assert.True(source.MayLinkTo($"{Server}/101"));
        Assert.False(source.MayLinkTo("0123456789abcdef0123/101"));
        Assert.False(source.MayLinkTo(null));
    }

    [Fact]
    public async Task When_plex_cant_be_reached_links_name_the_server_id_set_and_a_concept_is_written_without_it()
    {
        var settings = Settings() with { ServerId = "0123456789abcdef0123" };
        var (source, library) = await ReadAsync(new FailingPlex(), settings);

        Assert.Equal(("0123456789abcdef0123", PlexStatus.Failed), (library.Server, library.View().Status));
        Assert.NotNull(library.View().Problem);
        var found = await source.FindAsync(new SourceQuery("Film noir", null, null, 12_000), CancellationToken.None);
        Assert.Equal(SourceUse.Unreachable, found.Failure);
    }

    [Fact]
    public async Task The_server_offers_plex_lists_its_libraries_and_starts_a_journey_from_an_item_whose_text_an_export_can_keep_back()
    {
        await using var app = await RunningApp.StartAsync("--Sources:Plex:Scripted", "true");

        var sources = await app.Client.GetFromJsonAsync<JsonElement>("/api/sources");
        var plex = sources.GetProperty("sources").EnumerateArray().Single(s => s.GetProperty("id").GetString() == "plex");
        Assert.Equal(["Complements", "Explorable"], plex.GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
        Assert.Equal("Personal", plex.GetProperty("data").GetProperty("kind").GetString());

        var view = await WaitReadyAsync(app);
        Assert.Equal(Server, view.GetProperty("server").GetString());
        Assert.DoesNotContain("token", view.GetRawText(), StringComparison.OrdinalIgnoreCase);
        var items = await app.Client.GetFromJsonAsync<JsonElement>("/api/sources/plex/items?parent=section/2");
        Assert.Contains(items.EnumerateArray(), i => i.GetProperty("name").GetString() == "Simon & Garfunkel");

        var journey = await (await app.Client.PostAsJsonAsync("/api/journeys",
                new { sources = Array.Empty<string>(), anchor = new { sourceId = "plex", itemKey = "item/101" } }))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(["plex"], journey.GetProperty("sources").EnumerateArray().Select(s => s.GetString()));
        var (id, root) = (journey.GetProperty("id").GetString(), journey.GetProperty("rootId").GetString());
        Assert.Equal("Chinatown", journey.GetProperty("concepts")[0].GetProperty("name").GetString());

        string stream = await (await app.Client.PostAsync($"/api/journeys/{id}/concepts/{root}/explore", null)).Content.ReadAsStringAsync();
        Assert.Contains("\"sourceId\":\"plex\"", stream);
        var sections = await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/concepts/{root}/sections");
        Assert.Contains(sections[0].GetProperty("passages").EnumerateArray(), p =>
            p.GetProperty("sourceId").GetString() == "plex" && p.GetProperty("presentation").GetString() == "Record"
            && p.GetProperty("link").GetString() == $"https://app.plex.tv/desktop#!/server/{Server}/details?key=%2Flibrary%2Fmetadata%2F101");

        var export = await app.Client.GetFromJsonAsync<JsonElement>($"/api/journeys/{id}/export?personalText=false");
        var keptBack = export.GetProperty("concepts").EnumerateArray()
            .SelectMany(c => c.GetProperty("sections").EnumerateArray()).SelectMany(s => s.GetProperty("passages").EnumerateArray())
            .Where(p => p.GetProperty("source").GetString() == "plex").ToList();
        Assert.NotEmpty(keptBack);
        Assert.All(keptBack, p => Assert.Equal(("", true), (p.GetProperty("text").GetString(), p.GetProperty("textKeptBack").GetBoolean())));
        var imported = await (await app.Client.PostAsync("/api/journeys/import", new StringContent(export.GetRawText(), Encoding.UTF8, "application/json")))
            .Content.ReadFromJsonAsync<JsonElement>();
        var importedSections = await app.Client.GetFromJsonAsync<JsonElement>(
            $"/api/journeys/{imported.GetProperty("id").GetString()}/concepts/{imported.GetProperty("rootId").GetString()}/sections");
        Assert.Contains(importedSections[0].GetProperty("passages").EnumerateArray(), p =>
            p.GetProperty("sourceId").GetString() == "plex" && p.GetProperty("link").GetString()!.StartsWith("https://app.plex.tv/", StringComparison.Ordinal));
    }

    private static async Task<JsonElement> WaitReadyAsync(RunningApp app)
    {
        for (int i = 0; i < 100; i++)
        {
            var view = await app.Client.GetFromJsonAsync<JsonElement>("/api/sources/plex/libraries");
            if (view.GetProperty("status").GetString() == "Ready")
            {
                return view;
            }

            await Task.Delay(100);
        }
        throw new TimeoutException("The scripted Plex library wasn't read.");
    }

    /// <summary>A Plex server answered by hand, by the start of each path, that records what it was asked and with which token.</summary>
    private sealed class FakePlex : HttpMessageHandler, IEnumerable<KeyValuePair<string, string>>
    {
        private readonly Dictionary<string, string> answers = [];

#pragma warning disable S1144 // Used by the object initializers.
        public string this[string path]
        {
            set => answers[path] = value;
        }
#pragma warning restore S1144

        public bool Redirect { get; init; }
        public List<Uri> Asked { get; } = [];
        public List<string> Tokens { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add(request.RequestUri!);
            Tokens.Add(string.Join(",", request.Headers.GetValues("X-Plex-Token")));
            if (Redirect)
            {
                var moved = new HttpResponseMessage(HttpStatusCode.Found);
                moved.Headers.Location = new Uri("http://elsewhere.example/identity");
                return Task.FromResult(moved);
            }

            string path = request.RequestUri!.AbsolutePath;
            return Task.FromResult(answers.Where(a => path.StartsWith(a.Key, StringComparison.Ordinal)).MaxBy(a => a.Key.Length) is { Value: not null } answer
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer.Value, Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => answers.GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class FailingPlex : IPlex
    {
        private static HttpRequestException Down() => new("No route to the Plex server.");

        public Task<string> IdentityAsync(CancellationToken ct) => throw Down();
        public Task<IReadOnlyList<PlexSection>> SectionsAsync(CancellationToken ct) => throw Down();
        public Task<(IReadOnlyList<PlexItem> Items, int Total)> SectionItemsAsync(string sectionKey, int start, int size, CancellationToken ct) => throw Down();
        public Task<IReadOnlyList<PlexItem>> SearchAsync(string query, int limit, CancellationToken ct) => throw Down();
        public Task<PlexItem?> ItemAsync(string ratingKey, CancellationToken ct) => throw Down();
        public Task<IReadOnlyList<PlexItem>> ChildrenAsync(string ratingKey, CancellationToken ct) => throw Down();
    }
}
