using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

using Microsoft.AspNetCore.WebUtilities;

namespace Lapillos;

/// <summary>
/// What a Map Asset is (ADR 0033): a place, a point or an area to open in Google Maps. It has a place, coordinates or
/// both. The link is built from it each time (<see cref="GoogleMaps.UrlOf"/>) and never kept, and what the link doesn't use
/// is kept all the same, so that a map can be drawn from it later.
/// </summary>
/// <param name="Place">A name or address as Google Maps is searched for it, such as <c>Mount Etna, Sicily</c>: one line of at most 200 characters.</param>
/// <param name="Latitude">From -90 to 90, with <paramref name="Longitude"/>. Beside a place, the point it is at or the view it was seen in.</param>
/// <param name="Longitude">From -180 to 180, with <paramref name="Latitude"/>.</param>
/// <param name="Zoom">How close, from 0 for the whole world to 21, only with coordinates. Coordinates with a zoom, and no place or id, are an area.</param>
/// <param name="GooglePlaceId">Google's id for one exact place, only beside a place or coordinates.</param>
public sealed record MapDefinition(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Place = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Latitude = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Longitude = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Zoom = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? GooglePlaceId = null)
{
    /// <summary>The media type of what a Map is, as JSON. No file of it is kept or sent.</summary>
    public const string MediaType = "application/vnd.lapillos.map+json";

    /// <summary>The longest a place may be, in characters.</summary>
    public const int MaxPlace = 200;

    /// <summary>The closest zoom a Google Maps link takes.</summary>
    public const int MaxZoom = 21;

    /// <summary>The longest a Google place ID may be. Google gives no limit; most are 27 characters.</summary>
    public const int MaxGooglePlaceId = 255;

    /// <summary>What is wrong with it, as a sentence, or nothing when it is one Lapillos keeps. An import checks a file's by it too.</summary>
    public string? Problem() => this switch
    {
        { Place: null, Latitude: null, Longitude: null } => "A map needs a place, or a latitude and a longitude.",
        { Place: { } place } when place.Length == 0 || place != place.Trim() || !MapLimits.Fits(place, MaxPlace) =>
            $"A map's place is one line of 1 to {MaxPlace} characters, with no web address.",
        { Latitude: null, Longitude: not null } or { Latitude: not null, Longitude: null } => "A map's latitude and longitude go together.",
        // Written so that anything that isn't a number fails too.
        { Latitude: { } latitude } when latitude is not (>= -90 and <= 90) => "A map's latitude is from -90 to 90.",
        { Longitude: { } longitude } when longitude is not (>= -180 and <= 180) => "A map's longitude is from -180 to 180.",
        { Zoom: not null, Latitude: null } => "A map's zoom goes with its latitude and longitude.",
        { Zoom: { } zoom } when zoom is not (>= 0 and <= MaxZoom) => $"A map's zoom is a whole number from 0 to {MaxZoom}.",
        { GooglePlaceId: { } id } when !GoogleMaps.IsPlaceId(id) => "A map's Google place ID isn't one Google gives.",
        _ => null,
    };

    /// <summary>
    /// As it is kept: the place as one line, coordinates to a centimetre, a place that is only a pair of coordinates as
    /// those, and nothing for what was left empty.
    /// </summary>
    public MapDefinition Tidy()
    {
        string? place = Place is null ? null : string.Join(' ', Place.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var tidy = this with
        {
            Place = place is { Length: > 0 } ? place : null,
            Latitude = Rounded(Latitude),
            Longitude = Rounded(Longitude),
            GooglePlaceId = GooglePlaceId?.Trim() is { Length: > 0 } id ? id : null,
        };
        return tidy is { Place: { } pair, Latitude: null, Longitude: null } && GoogleMaps.PairIn(pair) is { } point
            ? tidy with { Place = null, Latitude = Rounded(point.Latitude), Longitude = Rounded(point.Longitude) }
            : tidy;

        // Adding zero makes -0 plain 0.
        static double? Rounded(double? degrees) => degrees is { } d ? Math.Round(d, 7) + 0.0 : null;
    }

    /// <summary>What a Map nobody named is called: its place, cut to a title's length, or its coordinates.</summary>
    public string DefaultTitle()
    {
        if (Place is not { } place)
        {
            return $"{GoogleMaps.Degrees(Latitude!.Value)}, {GoogleMaps.Degrees(Longitude!.Value)}";
        }

        // Never in the middle of a character.
        int cut = Math.Min(place.Length, AssetLimits.Title);
        return place[..(cut < place.Length && char.IsHighSurrogate(place[cut - 1]) ? cut - 1 : cut)].TrimEnd();
    }

    /// <summary>What it is, as the bytes its size and hash are of.</summary>
    internal byte[] ToBytes() => JsonSerializer.SerializeToUtf8Bytes(this, JsonSerializerOptions.Web);
}

/// <summary>Why a pasted link gives no map to keep.</summary>
public enum MapLinkProblem
{
    /// <summary>Not an https link on Google Maps.</summary>
    NotGoogleMaps,
    /// <summary>A link on Google Maps with no place, search, point or area in it.</summary>
    NothingInIt,
    /// <summary>A shortened one, such as Google's Share gives: where it leads is known only by asking Google.</summary>
    Shortened,
    Directions,
    StreetView,
    /// <summary>A map someone made in My Maps.</summary>
    MyMaps,
    SavedList,
}

/// <summary>
/// Google Maps' links, both ways: the one that opens a Map, by <see href="https://developers.google.com/maps/documentation/urls/get-started">Maps
/// URLs</see>, which need no key, and what a link the reader pastes says. Nothing here asks Google for anything.
/// </summary>
public static partial class GoogleMaps
{
    /// <summary>The longest link read, in characters. One copied from a browser can be over a thousand.</summary>
    public const int MaxLink = 4_000;

    /// <summary>
    /// The link that opens it: a search for its place or point, or a view of its area. Google's id names one exact place, so
    /// with one it is that place, whatever the zoom.
    /// </summary>
    public static string UrlOf(MapDefinition map)
    {
        if (map is { Place: null, GooglePlaceId: null, Zoom: { } zoom })
        {
            return string.Create(CultureInfo.InvariantCulture,
                $"https://www.google.com/maps/@?api=1&map_action=map&center={Uri.EscapeDataString(PairOf(map))}&zoom={zoom}");
        }

        string found = $"https://www.google.com/maps/search/?api=1&query={Uri.EscapeDataString(map.Place ?? PairOf(map))}";
        return map.GooglePlaceId is { } id ? $"{found}&query_place_id={Uri.EscapeDataString(id)}" : found;
    }

    /// <summary>
    /// What a pasted link says, or nothing, with why. A link by Google's own rules is read whole. One copied from the
    /// browser's address bar follows no rules Google gives, so it is read as far as it can be: its place, the point that
    /// place is at or else the middle of the view, and the zoom. Everything else in it is dropped.
    /// </summary>
    public static MapDefinition? Read(string link, out MapLinkProblem? problem)
    {
        problem = null;
        // A user name or a port is no part of a link Google gives. What a link says is only read, and the link itself is
        // neither opened nor kept, so a host need only be shaped as Google's are in each country.
        if (link.Length > MaxLink || !Uri.TryCreate(link.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length > 0)
        {
            problem = MapLinkProblem.NotGoogleMaps;
            return null;
        }

        string[] path = [.. uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => Uri.UnescapeDataString(p.Replace('+', ' ')).Trim())];
        if (uri.Host == "maps.app.goo.gl" || uri.Host == "share.google" || (uri.Host == "goo.gl" && path is ["maps", ..]) || (uri.Host == "g.co" && path is ["kgs", ..]))
        {
            problem = MapLinkProblem.Shortened;
            return null;
        }

        bool own = uri.Host.StartsWith("maps.", StringComparison.Ordinal);
        if (!Host().IsMatch(uri.Host) || !(own || path is ["maps", ..]))
        {
            problem = MapLinkProblem.NotGoogleMaps;
            return null;
        }

        path = path is ["maps", .. var rest] ? rest : path;
        var query = QueryHelpers.ParseQuery(uri.Query);
        string? Of(string name) => query.TryGetValue(name, out var values) && values[0]?.Trim() is { Length: > 0 } value ? value : null;
        string view = path.FirstOrDefault(p => p.StartsWith('@')) ?? "";
        string data = path.FirstOrDefault(p => p.StartsWith("data=", StringComparison.Ordinal)) ?? "";
        bool place = path is ["place", ..];
        if (path is ["dir", ..] || Of("saddr") is not null || Of("daddr") is not null)
        {
            problem = MapLinkProblem.Directions;
        }
        else if (Of("map_action") == "pano" || Of("layer") == "c" || Of("cbll") is not null || path is ["streetview", ..]
            || (Panorama().IsMatch(view) && !Satellite().IsMatch(data)))
        {
            problem = MapLinkProblem.StreetView;
        }
        else if (path is ["d", ..] || Of("mid") is not null)
        {
            problem = MapLinkProblem.MyMaps;
        }
        else if (path is ["placelists", ..] || (!place && List().IsMatch(data)))
        {
            problem = MapLinkProblem.SavedList;
        }

        if (problem is not null)
        {
            return null;
        }

        string? name = path is ["place" or "search", { Length: > 0 } first, ..] && first[0] != '@' && !first.StartsWith("data=", StringComparison.Ordinal)
            ? first
            : Of("query") ?? Of("q");
        // An older way to say a point, and one to name a place by its id, which alone says nothing a reader could know it by.
        name = name?.StartsWith("loc:", StringComparison.Ordinal) == true ? name[4..].Trim() : name;
        string? named = name?.StartsWith("place_id:", StringComparison.Ordinal) == true ? name["place_id:".Length..].Trim() : null;
        name = named is null ? name : null;

        var seen = View().Match(view);
        var middle = seen.Success ? Pair(seen) : AnyPairIn(Of("center") ?? Of("ll"));
        // The view's zoom can be a fraction, and closer than a link by Google's own rules may ask for.
        int? zoom = seen.Groups["zoom"] is { Success: true } close
            ? (int)Math.Min(Math.Round(Number(close.Value), MidpointRounding.AwayFromZero), MapDefinition.MaxZoom)
            : ZoomIn(Of("zoom") ?? Of("z"));
        var pins = place ? Pin().Matches(data).Select(Pair).Distinct().ToList() : [];
        (double Latitude, double Longitude)? pin = pins is [var only] ? only : null;
        var point = PairIn(name);
        if (point is not null && zoom is null)
        {
            // Only a point, however its link wrote it.
            name = null;
        }

        var at = pin ?? point ?? middle;
        if (name is null && at is null)
        {
            problem = MapLinkProblem.NothingInIt;
            return null;
        }

        string? id = Of("query_place_id") ?? named ?? (place && PlaceId().Match(data) is { Success: true } found ? found.Groups["id"].Value : null);
        return new MapDefinition(
            name, at?.Latitude, at?.Longitude,
            // With no name, a zoom makes it an area, which a link to one place isn't.
            at is null || (name is null && (pin ?? point) is not null) ? null : zoom,
            id is not null && IsPlaceId(id) ? id : null).Tidy();
    }

    /// <summary>Whether it has the form of the ids Google gives places.</summary>
    internal static bool IsPlaceId(string id) => id.Length <= MapDefinition.MaxGooglePlaceId && PlaceIdForm().IsMatch(id);

    /// <summary>The latitude and longitude in words that are only those, in degrees, or nothing.</summary>
    internal static (double Latitude, double Longitude)? PairIn(string? words) =>
        AnyPairIn(words) is ( >= -90 and <= 90, >= -180 and <= 180) point ? point : null;

    /// <summary>The same, in range or not: where a link has only coordinates, those that can't be are refused, not left out.</summary>
    private static (double Latitude, double Longitude)? AnyPairIn(string? words) =>
        words is not null && OnlyAPair().Match(words) is { Success: true } pair ? Pair(pair) : null;

    /// <summary>The zoom a link asks for, to the nearest whole one, or one that is refused when it asks for none there is.</summary>
    private static int? ZoomIn(string? asked) =>
        asked is null ? null
        : double.TryParse(asked, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double zoom)
            && zoom is >= 0 and <= MapDefinition.MaxZoom ? (int)Math.Round(zoom, MidpointRounding.AwayFromZero)
        : -1;

    /// <summary>Degrees as a link and a title give them, never as a power of ten.</summary>
    internal static string Degrees(double degrees) => degrees.ToString("0.#######", CultureInfo.InvariantCulture);

    private static string PairOf(MapDefinition map) => $"{Degrees(map.Latitude!.Value)},{Degrees(map.Longitude!.Value)}";

    private static (double Latitude, double Longitude) Pair(Match match) => (Number(match.Groups["lat"].Value), Number(match.Groups["lng"].Value));

    private static double Number(string digits) => double.Parse(digits, NumberStyles.Float, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"\A(?:www\.|maps\.)?google\.(?:com|[a-z]{2}|com?\.[a-z]{2})\z")]
    private static partial Regex Host();

    [GeneratedRegex(@"\A@(?<lat>-?[0-9]+(?:\.[0-9]+)?),(?<lng>-?[0-9]+(?:\.[0-9]+)?)(?:,(?<zoom>[0-9]+(?:\.[0-9]+)?)z)?(?=,|\z)", RegexOptions.ExplicitCapture)]
    private static partial Regex View();

    /// <summary>A view from the ground, such as <c>@37.75,14.99,3a,75y,90t</c>, which a photo's is written as too.</summary>
    [GeneratedRegex(@"\A@[^,]*,[^,]*,[0-9.]+a,", RegexOptions.NonBacktracking)]
    private static partial Regex Panorama();

    /// <summary>The satellite layer, whose tilted view is written as one from the ground is, with its height for a panorama's 3.</summary>
    [GeneratedRegex(@"!1e3(?:!|\z)", RegexOptions.NonBacktracking)]
    private static partial Regex Satellite();

    /// <summary>Where a place is, in the address of its page.</summary>
    [GeneratedRegex(@"!3d(?<lat>-?[0-9]+(?:\.[0-9]+)?)!4d(?<lng>-?[0-9]+(?:\.[0-9]+)?)", RegexOptions.ExplicitCapture)]
    private static partial Regex Pin();

    /// <summary>A place's id, in the address of its page.</summary>
    [GeneratedRegex("!19s(?<id>[A-Za-z0-9_-]+)", RegexOptions.ExplicitCapture)]
    private static partial Regex PlaceId();

    /// <summary>A list someone saved, in the address of the map that shows it.</summary>
    [GeneratedRegex("!11m[0-9]+!2s", RegexOptions.NonBacktracking)]
    private static partial Regex List();

    [GeneratedRegex(@"\A[A-Za-z0-9_-]{10,}\z", RegexOptions.NonBacktracking)]
    private static partial Regex PlaceIdForm();

    [GeneratedRegex(@"\A(?<lat>[+-]?[0-9]{1,3}(?:\.[0-9]+)?) ?, ?(?<lng>[+-]?[0-9]{1,3}(?:\.[0-9]+)?)\z", RegexOptions.ExplicitCapture)]
    private static partial Regex OnlyAPair();
}

/// <summary>A map as a reader or an agent gives it, a definition or a pasted link, read by one set of rules for both.</summary>
/// <param name="Map">The map to keep, when it is one.</param>
/// <param name="Code">Why it isn't, one of <see cref="AssetCodes"/>.</param>
/// <param name="Message">The same, for the reader.</param>
public sealed record GivenMap(MapDefinition? Map, string Code = "", string Message = "")
{
    public static GivenMap Of(MapDefinition? map, string? link)
    {
        // What is left empty isn't given, as an agent may fill in every field it is offered.
        link = string.IsNullOrWhiteSpace(link) ? null : link;
        map = map?.Tidy() is { } tidy && tidy != new MapDefinition() ? tidy : null;
        // One of the two, so that nobody wonders which was kept.
        if ((map is null) == (link is null))
        {
            return new(null, AssetCodes.MapInvalid, "Give a map either as a Google Maps link, or as a place or coordinates.");
        }

        MapLinkProblem? problem = null;
        var read = link is null ? map : GoogleMaps.Read(link, out problem);
        return problem is { } refused ? Refused(refused)
            : read!.Problem() is { } unsound ? new(null, AssetCodes.MapInvalid, unsound)
            : new(read);
    }

    private static GivenMap Refused(MapLinkProblem problem) => problem switch
    {
        MapLinkProblem.Shortened => new(null, AssetCodes.MapLinkShortened,
            "This is a shortened link, which doesn't say what place it leads to. Open it, and paste the address your browser then shows, or type the place."),
        MapLinkProblem.Directions => NotKept("This link is to directions, which Lapillos doesn't keep. Give the place at either end instead."),
        MapLinkProblem.StreetView => NotKept("This link is to Street View or a photo, which Lapillos doesn't keep. Give the place it shows instead."),
        MapLinkProblem.MyMaps => NotKept("This link is to a map made in My Maps, which Lapillos doesn't keep. Give one of its places instead."),
        MapLinkProblem.SavedList => NotKept("This link is to a saved list, which Lapillos doesn't keep. Give one of its places instead."),
        MapLinkProblem.NothingInIt => new(null, AssetCodes.MapLinkInvalid,
            "This Google Maps link has no place or coordinates Lapillos can read. Type the place instead."),
        _ => new(null, AssetCodes.MapLinkInvalid,
            "This isn't a Google Maps link. Paste one that starts with https://www.google.com/maps, or type the place."),
    };

    private static GivenMap NotKept(string message) => new(null, AssetCodes.MapLinkNotSupported, message);
}
