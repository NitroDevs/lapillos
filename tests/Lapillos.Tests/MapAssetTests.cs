using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Lapillos.Tests;

/// <summary>
/// Keeping a place, a point or an area as a Map Asset (ADR 0033, issue 203): read from a pasted Google Maps link or typed,
/// kept as what it is rather than as a link, opened by a link the server builds, held to the journey's access and
/// visibility, and carried whole by every export that may hold it, to another server too.
/// </summary>
public sealed class MapAssetTests : IAsyncDisposable
{
    private const string EtnaId = "ChIJaTe5DMzzFhMRR0XvLkQ0AAA";

    /// <summary>A place's page, as a browser's address bar has it.</summary>
    private const string EtnaPage =
        "https://www.google.com/maps/place/Mount+Etna/@37.7510042,14.9124349,12.4z/data=!3m1!4b1!4m6!3m5!1s0x1313f4d0c6c0b0a7:0x5f1e2d3c4b5a6978" +
        "!8m2!3d37.7510042!4d14.9934349!16zL20vMDE4?entry=ttu&g_ep=EgoyMDI2MTIyMC4wIKXMDSoASAFQAw%3D%3D";

    private readonly LogRecorder logs = new();
    private readonly List<RunningApp> apps = [];
    private readonly List<HttpClient> clients = [];

    public async ValueTask DisposeAsync()
    {
        foreach (var client in clients)
        {
            client.Dispose();
        }

        foreach (var app in apps)
        {
            await app.DisposeAsync();
        }
    }

    public static TheoryData<string, MapDefinition, string> Links => new()
    {
        // By Google's own rules for links.
        { "https://www.google.com/maps/search/?api=1&query=Mount+Etna%2C+Sicily", new("Mount Etna, Sicily"), "search/?api=1&query=Mount%20Etna%2C%20Sicily" },
        {
            $"https://www.google.com/maps/search/?api=1&query=Mount%20Etna&query_place_id={EtnaId}&utm_source=x",
            new("Mount Etna", GooglePlaceId: EtnaId), $"search/?api=1&query=Mount%20Etna&query_place_id={EtnaId}"
        },
        { "https://www.google.com/maps/search/?api=1&query=47.5951518%2C-122.3316393", new(null, 47.5951518, -122.3316393), "search/?api=1&query=47.5951518%2C-122.3316393" },
        {
            "https://www.google.com/maps/@?api=1&map_action=map&center=-33.712206%2C150.311941&zoom=12&basemap=terrain",
            new(null, -33.712206, 150.311941, 12), "@?api=1&map_action=map&center=-33.712206%2C150.311941&zoom=12"
        },
        // From the address bar: where the place is, not the middle of the view, and its zoom to the nearest whole one.
        { EtnaPage, new("Mount Etna", 37.7510042, 14.9934349, 12), "search/?api=1&query=Mount%20Etna" },
        { "https://www.google.com/maps/place/Mount+Etna/@37.7510042,14.9124349,12z", new("Mount Etna", 37.7510042, 14.9124349, 12), "search/?api=1&query=Mount%20Etna" },
        { "https://www.google.com/maps/place/Mount+Etna", new("Mount Etna"), "search/?api=1&query=Mount%20Etna" },
        {
            $"https://www.google.com/maps/place/Mount+Etna/data=!4m7!3m6!1s0x1313:0x5f1e!8m2!3d37.751!4d14.9934!16s%2Fg%2F11x!19s{EtnaId}?authuser=0&hl=en&rclk=1",
            new("Mount Etna", 37.751, 14.9934, GooglePlaceId: EtnaId), $"search/?api=1&query=Mount%20Etna&query_place_id={EtnaId}"
        },
        { "https://www.google.com/maps/search/castles+in+Wales/@52.3,-4.6,8z/data=!3m1!4b1", new("castles in Wales", 52.3, -4.6, 8), "search/?api=1&query=castles%20in%20Wales" },
        { "https://www.google.com/maps/@51.5,-0.1275,10.51z", new(null, 51.5, -0.1275, 11), "@?api=1&map_action=map&center=51.5%2C-0.1275&zoom=11" },
        // A satellite view gives its height in metres, which is no zoom.
        { "https://www.google.com/maps/@51.5,-0.1275,1234m/data=!3m1!1e3", new(null, 51.5, -0.1275), "search/?api=1&query=51.5%2C-0.1275" },
        { "https://www.google.com/maps/@37.7489768,14.9939287,3150a,35y,39.25t/data=!3m1!1e3?entry=ttu", new(null, 37.7489768, 14.9939287), "search/?api=1&query=37.7489768%2C14.9939287" },
        {
            "https://www.google.com/maps/place/Alaska/data=!4m7!3m6!1s0x5:0x3!8m2!3d64.2!4d-149.4!16s%2Fm%2F0!19sGhIJQWDl0CIeQUARxks3icF8U8A?hl=en",
            new("Alaska", 64.2, -149.4, GooglePlaceId: "GhIJQWDl0CIeQUARxks3icF8U8A"), "search/?api=1&query=Alaska&query_place_id=GhIJQWDl0CIeQUARxks3icF8U8A"
        },
        // A dropped pin, named by its coordinates.
        {
            "https://www.google.com/maps/place/37%C2%B045'03.6%22N+14%C2%B059'36.4%22E/@37.7510042,14.9908,17z/data=!3m1!4b1!4m4!3m3!8m2!3d37.7510042!4d14.9934349",
            new("37°45'03.6\"N 14°59'36.4\"E", 37.7510042, 14.9934349, 17), "search/?api=1&query=37%C2%B045%2703.6%22N%2014%C2%B059%2736.4%22E"
        },
        { "https://www.google.com/maps/search/37.75,+14.99/@37.7,14.9,17z", new("37.75, 14.99", 37.75, 14.99, 17), "search/?api=1&query=37.75%2C%2014.99" },
        // Older ones, and other countries' hosts.
        { "https://maps.google.com/?q=Mount+Etna&ll=37.75,14.99&z=9", new("Mount Etna", 37.75, 14.99, 9), "search/?api=1&query=Mount%20Etna" },
        { "https://maps.google.com/maps?q=loc:37.75,14.99", new(null, 37.75, 14.99), "search/?api=1&query=37.75%2C14.99" },
        // A place named by its id is that place, wherever the view is.
        {
            $"https://www.google.com/maps/place/?q=place_id:{EtnaId}&center=37.75,14.99&zoom=9",
            new(null, 37.75, 14.99, 9, EtnaId), $"search/?api=1&query=37.75%2C14.99&query_place_id={EtnaId}"
        },
        { "https://www.google.com/maps/@?api=1&map_action=map&center=%2B37.75%2C-14.99&zoom=9", new(null, 37.75, -14.99, 9), "@?api=1&map_action=map&center=37.75%2C-14.99&zoom=9" },
        { "https://www.google.co.uk/maps/place/Big+Ben", new("Big Ben"), "search/?api=1&query=Big%20Ben" },
        { "https://google.com.au/maps/place/Uluru", new("Uluru"), "search/?api=1&query=Uluru" },
        { "  https://www.google.de/maps/place/K%C3%B6lner+Dom/  ", new("Kölner Dom"), "search/?api=1&query=K%C3%B6lner%20Dom" },
        // An id that isn't one is dropped with the rest that isn't known.
        { "https://www.google.com/maps/search/?api=1&query=Etna&query_place_id=%22onload", new("Etna"), "search/?api=1&query=Etna" },
    };

    [Theory]
    [MemberData(nameof(Links))]
    public void A_link_is_read_as_what_it_shows_and_opened_by_one_built_from_that(string link, MapDefinition map, string opens)
    {
        var given = GivenMap.Of(null, link);

        Assert.Equal((map, ""), (given.Map, given.Message));
        Assert.Equal($"https://www.google.com/maps/{opens}", GoogleMaps.UrlOf(map));
        // The link the server builds is one it reads itself.
        Assert.Equal(map.GooglePlaceId, GivenMap.Of(null, GoogleMaps.UrlOf(map)).Map!.GooglePlaceId);
    }

    [Theory]
    [InlineData("https://maps.app.goo.gl/AbCdEf123", "mapLinkShortened")]
    [InlineData("https://goo.gl/maps/AbCdEf123", "mapLinkShortened")]
    [InlineData("https://www.google.com/maps/dir/Catania/Mount+Etna/@37.6,15,11z", "mapLinkNotSupported")]
    [InlineData("https://www.google.com/maps/dir/?api=1&origin=Catania&destination=Etna", "mapLinkNotSupported")]
    [InlineData("https://maps.google.com/maps?saddr=Catania&daddr=Etna", "mapLinkNotSupported")]
    [InlineData("https://www.google.com/maps/@?api=1&map_action=pano&viewpoint=48.857832,2.295226", "mapLinkNotSupported")]
    [InlineData("https://www.google.com/maps/@48.857832,2.295226,3a,75y,90t/data=!3m6!1e1", "mapLinkNotSupported")]
    [InlineData("https://www.google.com/maps/place/Eiffel+Tower/@48.857832,2.295226,3a,75y,90t/data=!3m8!1e2", "mapLinkNotSupported")]
    [InlineData("https://www.google.com/maps/d/viewer?mid=1AbC&ll=37.7%2C15&z=8", "mapLinkNotSupported")]
    [InlineData("https://www.google.com/maps/@37.6,15,11z/data=!4m6!1m2!10m1!1e1!11m2!2sAbC!3e3", "mapLinkNotSupported")]
    [InlineData("https://www.google.com/maps/placelists/list/AbC", "mapLinkNotSupported")]
    [InlineData("https://www.google.com/maps", "mapLinkInvalid")]
    [InlineData("https://maps.google.com/?cid=1234567890", "mapLinkInvalid")]
    [InlineData("https://www.google.com/maps/place/?q=place_id:ChIJaTe5DMzzFhMRR0XvLkQ0AAA", "mapLinkInvalid")]
    // Not Google Maps: another part of Google, another site, and ones made to look like it.
    [InlineData("https://www.google.com/search?q=Etna", "mapLinkInvalid")]
    [InlineData("https://www.openstreetmap.org/#map=12/37.7510/14.9934", "mapLinkInvalid")]
    [InlineData("https://www.google.com.example.com/maps/place/Etna", "mapLinkInvalid")]
    [InlineData("https://www.google-maps.com/maps/place/Etna", "mapLinkInvalid")]
    [InlineData("https://example.com/www.google.com/maps/place/Etna", "mapLinkInvalid")]
    [InlineData("https://www.google.com@example.com/maps/place/Etna", "mapLinkInvalid")]
    [InlineData("https://example.com@www.google.com/maps/place/Etna", "mapLinkInvalid")]
    [InlineData("https://www.g\u043E\u043Egle.com/maps/place/Etna", "mapLinkInvalid")]
    [InlineData("https://www.google.com:8443/maps/place/Etna", "mapLinkInvalid")]
    [InlineData("http://www.google.com/maps/place/Etna", "mapLinkInvalid")]
    [InlineData("javascript:alert(1)//www.google.com/maps/place/Etna", "mapLinkInvalid")]
    [InlineData("Mount Etna", "mapLinkInvalid")]
    // Read, but what it says isn't a map.
    [InlineData("https://www.google.com/maps/@95.1,14.9,12z", "mapInvalid")]
    [InlineData("https://www.google.com/maps/@?api=1&map_action=map&center=37.7,14.9&zoom=22", "mapInvalid")]
    [InlineData("https://www.google.com/maps/@?api=1&map_action=map&center=37.7,14.9&zoom=-1", "mapInvalid")]
    [InlineData("https://www.google.com/maps/@?api=1&map_action=map&center=37.7,14.9&zoom=21.4", "mapInvalid")]
    [InlineData("https://www.google.com/maps/@?api=1&map_action=map&center=37.7,14.9&zoom=99999999999", "mapInvalid")]
    [InlineData("https://www.google.com/maps/@?api=1&map_action=map&center=137.7,14.9&zoom=12", "mapInvalid")]
    [InlineData("https://maps.google.com/?q=Etna&ll=95.1,14.9&z=12", "mapInvalid")]
    [InlineData("https://www.google.com/maps/search/?api=1&query=https%3A%2F%2Fexample.com%2Fx", "mapInvalid")]
    public void A_link_that_gives_no_map_is_refused_whole_and_says_why(string link, string code)
    {
        var given = GivenMap.Of(null, link);

        Assert.Equal((null, code), (given.Map, given.Code));
        Assert.EndsWith(".", given.Message, StringComparison.Ordinal);
    }

    public static TheoryData<MapDefinition?> Unsound =>
    [
        null, new(), new(" "), new(GooglePlaceId: EtnaId), new(Zoom: 3), new("Etna", Zoom: 3),
        new(new string('a', MapDefinition.MaxPlace + 1)), new("see www.example.com"), new("Etna\u0007"),
        new("Etna", 37.75), new(Longitude: 14.99), new(null, 90.1, 0), new(null, -90.1, 0), new(null, 0, 180.1), new(null, 0, -180.1),
        new(null, double.NaN, 0), new(null, 0, double.PositiveInfinity), new(null, 0, 0, -1), new(null, 0, 0, 22),
        new("Etna", GooglePlaceId: "short"), new("Etna", GooglePlaceId: "ChIJ aTe5DMzz&x=1"), new("Etna", GooglePlaceId: new string('a', 256)),
    ];

    [Theory]
    [MemberData(nameof(Unsound))]
    public void A_map_with_nothing_to_show_or_out_of_range_is_refused(MapDefinition? map)
    {
        var given = GivenMap.Of(map, null);

        Assert.Equal((null, "mapInvalid"), (given.Map, given.Code));
    }

    [Fact]
    public void A_typed_map_is_kept_tidily()
    {
        Assert.Equal(new("Mount Etna, Sicily"), GivenMap.Of(new("  Mount   Etna,\nSicily ", GooglePlaceId: " "), "").Map);
        // To a centimetre, which is also as many places as a link gives, and never as a power of ten.
        Assert.Equal(new(null, 1.2345679, 0.00001), GivenMap.Of(new(null, 1.23456789, 0.00001), null).Map);
        Assert.Equal("https://www.google.com/maps/search/?api=1&query=0%2C0.00001", GoogleMaps.UrlOf(GivenMap.Of(new(null, -0.00000001, 0.00001), null).Map!));
        // Coordinates typed as a place are a point, and numbers no point could have are words to search for.
        Assert.Equal(new(null, 37.75, 14.99), GivenMap.Of(new("37.75, 14.99"), null).Map);
        Assert.Equal(new(null, 37.75, -14.99), GivenMap.Of(new("+37.75, -14.99"), null).Map);
        Assert.Equal(new(null, 37.75, 14.99, 9), GivenMap.Of(new("37.75, 14.99", Zoom: 9), null).Map);
        Assert.Equal(new("95, 200"), GivenMap.Of(new("95, 200"), null).Map);
        Assert.Equal(new(null, 1.2345679, 0), GivenMap.Of(new("1.23456789, 0.00000001"), null).Map);
        // A field left empty beside a link isn't another map.
        Assert.Equal("Mount Etna", GivenMap.Of(new("", GooglePlaceId: " "), EtnaPage).Map!.Place);
        // Google's id names a place, so a zoom beside it doesn't make it an area.
        Assert.EndsWith($"&query_place_id={EtnaId}", GoogleMaps.UrlOf(new(null, 37.75, 14.99, 9, EtnaId)), StringComparison.Ordinal);
        Assert.Equal((null, "mapInvalid"), (GivenMap.Of(new("Etna"), EtnaPage).Map, GivenMap.Of(new("Etna"), EtnaPage).Code));
        Assert.Equal("37.75, 14.99", new MapDefinition(null, 37.75, 14.99).DefaultTitle());
        // Cut to a title, never in the middle of a character.
        Assert.Equal(new string('a', 119), new MapDefinition(new string('a', 119) + "🌋 and more").DefaultTitle());
    }

    [Fact]
    public async Task A_map_is_read_first_then_kept_linked_with_two_Concepts_and_opened_by_its_link()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        string obsidian = await IdOfAsync(app.Client, id, "Obsidian");
        int calls = await ModelCallsAsync(app);

        // Reading one keeps nothing.
        var read = await GetJsonAsync(app.Client, "/api/maps", new { link = EtnaPage });
        Assert.Equal(("Mount Etna", "https://www.google.com/maps/search/?api=1&query=Mount%20Etna"), (read.GetProperty("title").GetString(), read.GetProperty("mapUrl").GetString()));
        Assert.Equal("""{"place":"Mount Etna","latitude":37.7510042,"longitude":14.9934349,"zoom":12}""", read.GetProperty("map").GetRawText());
        Assert.Equal((HttpStatusCode.BadRequest, "mapLinkShortened"), await RefusedAsync(app.Client, "/api/maps", new { link = "https://maps.app.goo.gl/AbCdEf123" }));
        Assert.Equal((HttpStatusCode.BadRequest, "mapInvalid"), await RefusedAsync(app.Client, "/api/maps", new { }));
        // Numbers that aren't get the same answer, not one with nothing to show the reader.
        foreach (object map in new object[] { new { latitude = 1, longitude = 2, zoom = 12.5 }, new { latitude = 1, longitude = 2, zoom = 2147483648 }, new { latitude = "north", longitude = 2 } })
        {
            Assert.Equal((HttpStatusCode.BadRequest, "mapInvalid"), await RefusedAsync(app.Client, "/api/maps", new { map }));
            Assert.Equal((HttpStatusCode.BadRequest, "mapInvalid"), await RefusedAsync(app.Client, $"/api/journeys/{id}/assets/maps", new { map }));
        }

        Assert.Equal((HttpStatusCode.BadRequest, "mapInvalid"), await RefusedAsync(app.Client, "/api/maps", new[] { 1 }));
        Assert.Empty((await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets")).EnumerateArray());

        // Changed by the reader, then kept as they left it.
        var kept = await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/maps", new
        {
            map = new { place = "Mount Etna, Sicily", latitude = 37.7510042, longitude = 14.9934349, zoom = 12 },
            title = " ",
            concepts = new[] { root },
        });
        string assetId = kept.GetProperty("id").GetString()!;
        Assert.Equal(("Map", "Upload", "Mount Etna, Sicily", "personal", "Ada"), (
            kept.GetProperty("kind").GetString(), kept.GetProperty("origin").GetString(), kept.GetProperty("title").GetString(),
            kept.GetProperty("visibility").GetString(), kept.GetProperty("reader").GetString()));
        await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/{assetId}/concepts/{obsidian}", method: HttpMethod.Put);

        var listed = Assert.Single((await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets?concept={obsidian}")).EnumerateArray());
        Assert.Equal([root, obsidian], Uses(listed));
        Assert.Equal("https://www.google.com/maps/search/?api=1&query=Mount%20Etna%2C%20Sicily", listed.GetProperty("mapUrl").GetString());
        Assert.Equal(12, listed.GetProperty("map").GetProperty("zoom").GetInt32());
        // It has no file, and none is said to be missing.
        Assert.False(listed.TryGetProperty("url", out _));
        Assert.False(listed.TryGetProperty("fileMissing", out _));
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync($"/api/journeys/{id}/assets/{assetId}/file")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync($"/api/journeys/{id}/assets/{assetId}/text")).StatusCode);

        // From a link, with a title of its own.
        var named = await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/maps", new { link = "https://www.google.com/maps/@37.75,14.99,9z", title = "Around the volcano" });
        Assert.Equal(("Around the volcano", "https://www.google.com/maps/@?api=1&map_action=map&center=37.75%2C14.99&zoom=9"), (named.GetProperty("title").GetString(), named.GetProperty("mapUrl").GetString()));

        Assert.Equal((HttpStatusCode.BadRequest, "assetTitleInvalid"), await RefusedAsync(app.Client, $"/api/journeys/{id}/assets/maps", new { map = new { place = "Etna" }, title = "www.example.com" }));
        Assert.Equal((HttpStatusCode.NotFound, "conceptNotFound"), await RefusedAsync(app.Client, $"/api/journeys/{id}/assets/maps", new { map = new { place = "Etna" }, concepts = new[] { "c9999" } }));
        Assert.Equal((HttpStatusCode.NotFound, "conceptNotFound"), await RefusedAsync(app.Client, $"/api/journeys/{id}/assets/maps", new { map = new { place = "Etna" }, concepts = new[] { "x" } }));
        Assert.Equal(calls, await ModelCallsAsync(app));

        // It is deleted as any Asset is.
        Assert.Equal(HttpStatusCode.Conflict, (await app.Client.DeleteAsync($"/api/journeys/{id}/assets/{assetId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.Client.DeleteAsync($"/api/journeys/{id}/assets/{assetId}?uses=2")).StatusCode);
        Assert.Single((await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets")).EnumerateArray());
    }

    [Fact]
    public async Task Only_those_who_may_change_the_journey_add_a_map_and_a_public_link_shows_only_a_public_one()
    {
        var app = await StartWithAdminAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        await ExploreAsync(app.Client, id, root);
        var etna = new { map = new { place = "Mount Etna" }, concepts = new[] { root } };
        Assert.Equal(HttpStatusCode.NotFound, (await bea.PostAsJsonAsync($"/api/journeys/{id}/assets/maps", etna)).StatusCode);
        await ShareAsync(app.Client, id, "read");
        Assert.Equal(HttpStatusCode.Forbidden, (await bea.PostAsJsonAsync($"/api/journeys/{id}/assets/maps", etna)).StatusCode);
        string assetId = (await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/maps", etna)).GetProperty("id").GetString()!;
        // Someone it is shared with sees it, and leaves with only what is public.
        Assert.Single((await GetJsonAsync(bea, $"/api/journeys/{id}/assets")).EnumerateArray());
        Assert.Empty((await GetJsonAsync(bea, $"/api/journeys/{id}/export")).GetProperty("assets").EnumerateArray());

        string link = (await GetJsonAsync(app.Client, $"/api/journeys/{id}/public", method: HttpMethod.Put)).GetProperty("link").GetString()!;
        string token = link[(link.LastIndexOf('/') + 1)..];
        var anyone = Anyone(app);
        Assert.Empty((await GetJsonAsync(anyone, $"/api/public/{token}/assets")).EnumerateArray());
        await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/{assetId}/visibility", new { visibility = "public" }, HttpMethod.Put);

        var shown = Assert.Single((await GetJsonAsync(anyone, $"/api/public/{token}/assets")).EnumerateArray());
        Assert.Equal(("Mount Etna", "https://www.google.com/maps/search/?api=1&query=Mount%20Etna"), (shown.GetProperty("map").GetProperty("place").GetString(), shown.GetProperty("mapUrl").GetString()));
        Assert.Equal(JsonValueKind.Null, shown.GetProperty("reader").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await anyone.GetAsync($"/api/public/{token}/assets/{assetId}/file")).StatusCode);
        Assert.Single((await GetJsonAsync(bea, $"/api/journeys/{id}/export")).GetProperty("assets").EnumerateArray());
        // Reading a map is the app's, not a public link's.
        Assert.NotEqual(HttpStatusCode.OK, (await anyone.PostAsJsonAsync("/api/maps", new { map = new { place = "Etna" } })).StatusCode);
    }

    [Fact]
    public async Task Every_export_that_may_hold_a_map_holds_it_whole_and_another_server_takes_it()
    {
        var app = await StartWithAdminAsync();
        var (id, root) = await StartJourneyAsync(app.Client, "Lava");
        object everything = new { place = "Mount Etna", latitude = 37.7510042, longitude = 14.9934349, zoom = 12, googlePlaceId = EtnaId };
        await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/maps", new { map = everything, title = "The volcano", concepts = new[] { root } });
        string shared = (await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/maps", new { map = new { latitude = -0.5, longitude = 14.99 } })).GetProperty("id").GetString()!;
        await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/{shared}/visibility", new { visibility = "public" }, HttpMethod.Put);

        string file = await app.Client.GetStringAsync($"/api/journeys/{id}/export");
        var exported = JsonDocument.Parse(file).RootElement.GetProperty("assets").EnumerateArray().ToList();
        Assert.Equal(2, exported.Count);
        Assert.Equal(JsonSerializer.Serialize(everything), JsonSerializer.Serialize(exported[0].GetProperty("map")));
        Assert.All(exported, a => Assert.Equal(JsonValueKind.Null, a.GetProperty("data").ValueKind));
        Assert.All(exported, a => Assert.False(a.TryGetProperty("reference", out _)));
        // A link is built where it is shown, so no file carries one.
        Assert.DoesNotContain("google.com", file, StringComparison.Ordinal);
        foreach (string publicOnly in new[] { "personalText=false", "for=repository" })
        {
            var only = Assert.Single((await GetJsonAsync(app.Client, $"/api/journeys/{id}/export?{publicOnly}")).GetProperty("assets").EnumerateArray());
            Assert.Equal("""{"latitude":-0.5,"longitude":14.99}""", JsonSerializer.Serialize(only.GetProperty("map")));
        }

        var elsewhere = await StartWithAdminAsync();
        var imported = await elsewhere.Client.PostAsync("/api/journeys/import", new StringContent(file));
        Assert.Equal(HttpStatusCode.OK, imported.StatusCode);
        var copy = await imported.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(copy.TryGetProperty("assetsLeftOut", out var left) && left.ValueKind != JsonValueKind.Null);
        var copied = (await GetJsonAsync(elsewhere.Client, $"/api/journeys/{copy.GetProperty("id").GetString()}/assets")).EnumerateArray().ToList();
        Assert.Equal(["The volcano", "-0.5, 14.99"], copied.Select(a => a.GetProperty("title").GetString()));
        Assert.Equal(["personal", "public"], copied.Select(a => a.GetProperty("visibility").GetString()));
        Assert.Equal(["Lava"], copied[0].GetProperty("concepts").EnumerateArray().Select(c => c.GetProperty("name").GetString()));
        Assert.Equal(JsonSerializer.Serialize(everything), copied[0].GetProperty("map").GetRawText());
        Assert.Equal($"https://www.google.com/maps/search/?api=1&query=Mount%20Etna&query_place_id={EtnaId}", copied[0].GetProperty("mapUrl").GetString());
    }

    [Fact]
    public async Task An_import_takes_only_a_map_the_server_would_keep()
    {
        var app = await StartWithAdminAsync();
        var (id, _) = await StartJourneyAsync(app.Client, "Lava");
        await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/maps", new { map = new { place = "Mount Etna", latitude = 37.75, longitude = 14.99 } });
        string file = await app.Client.GetStringAsync($"/api/journeys/{id}/export");

        foreach (var change in new Action<JsonNode>[]
        {
            a => a["map"] = null,
            a => a["map"] = new JsonObject(),
            a => a["map"]!["place"] = "https://example.com/x",
            a => a["map"]!["place"] = " Mount Etna",
            a => a["map"]!["latitude"] = 90.5,
            a => a["map"]!.AsObject().Remove("longitude"),
            a => a["map"]!["zoom"] = 22,
            a => a["map"]!["googlePlaceId"] = "&x=1",
            a => a["data"] = Convert.ToBase64String(Images.Png),
            a => a["text"] = "flowchart LR\nA --> B",
            a => a["origin"] = "Chat",
        })
        {
            var changed = JsonNode.Parse(file)!;
            change(changed["assets"]![0]!);
            var refused = await app.Client.PostAsync("/api/journeys/import", new StringContent(changed.ToJsonString()));
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("$.assets[0]", await refused.Content.ReadAsStringAsync());
        }

        // A link in a file counts for nothing: the server builds its own.
        var linked = JsonNode.Parse(file)!;
        linked["assets"]![0]!["mapUrl"] = "https://example.com/";
        var taken = await app.Client.PostAsync("/api/journeys/import", new StringContent(linked.ToJsonString()));
        Assert.Equal(HttpStatusCode.OK, taken.StatusCode);
        string copy = (await taken.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        Assert.Equal("https://www.google.com/maps/search/?api=1&query=Mount%20Etna",
            (await GetJsonAsync(app.Client, $"/api/journeys/{copy}/assets"))[0].GetProperty("mapUrl").GetString());
    }

    [Fact]
    public async Task A_backup_and_the_check_for_missing_files_ask_for_no_file_of_a_map_or_a_Diagram()
    {
        var app = await StartWithAdminAsync();
        var (id, _) = await StartJourneyAsync(app.Client, "Lava");
        await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/maps", new { map = new { place = "Mount Etna" } });
        await UploadAsync(app.Client, id, Images.Png);
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var person = await db.Assets.Select(a => a.PersonId).FirstAsync();
            db.Assets.Add(new JourneyAsset
            {
                JourneyId = Guid.Parse(id),
                Kind = AssetKind.Diagram,
                Title = "Flowchart",
                MediaType = DiagramTitles.MediaType,
                Text = "flowchart LR\nA --> B",
                PersonId = person,
            });
            await db.SaveChangesAsync();
            // Every kind that is whole in its row is left out by the same names the query of the files has.
            Assert.Equal(["Diagram", "Map"], AssetKinds.Defined.Select(k => k.ToString()));
        }

        var files = await AssetFiles.NamedByAsync(app.Services.GetRequiredService<DatabaseFile>().Path, default);

        var image = Assert.Single(files);
        Assert.Equal(AssetStore.Hash(Images.Png), image.Sha256);
        Assert.Empty(await app.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<AssetFileCheck>().Single().RunAsync(default));
    }

    [Fact]
    public async Task A_map_counts_toward_the_Assets_a_journey_keeps()
    {
        var app = await StartWithAdminAsync();
        var (id, _) = await StartJourneyAsync(app.Client, "Lava");
        for (int i = 0; i < AssetLimits.MaxPerJourney; i++)
        {
            await GetJsonAsync(app.Client, $"/api/journeys/{id}/assets/maps", new { map = new { latitude = i, longitude = 0 } });
        }

        Assert.Equal((HttpStatusCode.Conflict, "assetsFull"), await RefusedAsync(app.Client, $"/api/journeys/{id}/assets/maps", new { map = new { place = "Mount Etna" } }));
    }

    private static async Task<(HttpStatusCode, string?)> RefusedAsync(HttpClient client, string address, object body)
    {
        var refused = await client.PostAsJsonAsync(address, body);
        return (refused.StatusCode, await CodeAsync(refused));
    }

    private static async Task<int> ModelCallsAsync(RunningApp app)
    {
        using var scope = app.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<LapillosDb>().ModelCalls.CountAsync();
    }

    private static async Task UploadAsync(HttpClient client, string id, byte[] bytes)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(bytes), "file", "lava.png");
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsync($"/api/journeys/{id}/assets", form)).StatusCode);
    }

    private static List<string?> Uses(JsonElement asset) =>
        [.. asset.GetProperty("concepts").EnumerateArray().Select(c => c.GetProperty("id").GetString())];

    private static async Task<string> IdOfAsync(HttpClient client, string id, string name) =>
        (await GetJsonAsync(client, $"/api/journeys/{id}")).GetProperty("concepts").EnumerateArray()
            .First(c => c.GetProperty("name").GetString() == name).GetProperty("id").GetString()!;

    private async Task<RunningApp> StartWithAdminAsync(params string[] settings)
    {
        var app = await RunningApp.StartAsync(
            s => s.AddSingleton<ILoggerProvider>(logs),
            ["--SignIn:Mode", "Links", "--SignIn:PublicUrl", "http://127.0.0.1", .. settings]);
        apps.Add(app);
        string token = logs.Newest("SetupLink")!.Split('#')[1];
        await GetJsonAsync(app.Client, "/api/invites/accept", new { token, name = "Ada", email = "ada@example.com" });
        return app;
    }

    private async Task<HttpClient> AddPersonAsync(RunningApp app, string name, string email)
    {
        var made = await GetJsonAsync(app.Client, "/api/admin/invites", new { role = "reader" });
        var client = new HttpClient { BaseAddress = app.Client.BaseAddress };
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        clients.Add(client);
        await GetJsonAsync(client, "/api/invites/accept", new { token = made.GetProperty("link").GetString()!.Split('#')[1], name, email });
        return client;
    }

    private HttpClient Anyone(RunningApp app)
    {
        var client = new HttpClient { BaseAddress = app.Client.BaseAddress };
        clients.Add(client);
        return client;
    }

    private static async Task<(string Id, string Root)> StartJourneyAsync(HttpClient client, string concept)
    {
        var journey = await GetJsonAsync(client, "/api/journeys", new { concept });
        return (journey.GetProperty("id").GetString()!, journey.GetProperty("rootId").GetString()!);
    }

    private static async Task ShareAsync(HttpClient client, string id, string sharing) =>
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync($"/api/journeys/{id}/sharing", new { sharing })).StatusCode);

    private static async Task ExploreAsync(HttpClient client, string id, string concept)
    {
        var response = await client.PostAsync($"/api/journeys/{id}/concepts/{concept}/explore", null);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        Assert.Contains("\"type\":\"done\"", text, StringComparison.Ordinal);
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string address, object? body = null, HttpMethod? method = null)
    {
        using var request = new HttpRequestMessage(method ?? (body is null ? HttpMethod.Get : HttpMethod.Post), address);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        var response = await client.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{address} answered {(int)response.StatusCode}: {text}");
        return response.StatusCode == HttpStatusCode.NoContent ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();
}
