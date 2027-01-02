using System.Text.Json.Serialization;
using System.Threading.Channels;

namespace Lapillos;

/// <param name="Name">The topic, as the reader names it: one line of at most <see cref="MapLimits.Name"/> characters.</param>
/// <param name="Why">Why they want it, if they say: one line of at most <see cref="MapLimits.Why"/> characters.</param>
/// <param name="Entry">The reply in their own Chat it is kept from, such as <c>m12</c>, if it is.</param>
public record LooseTopicRequest(string? Name, string? Why, string? Entry = null);

/// <param name="Reach">How far the Bridge may reach: <c>close</c>, <c>middling</c> (the default) or <c>far</c>.</param>
/// <param name="From">The explored Concept to start from, such as <c>c12</c>. The model picks when it is left out.</param>
/// <param name="Replacing">The Bridge that ends on this Loose topic now, to replace with a new one: Try another.</param>
public record BridgeRequest(
    [property: JsonConverter(typeof(CamelCaseEnum<BridgeReach>))] BridgeReach? Reach, string? From, Guid? Replacing);

/// <param name="From">The explored Concept the Bridge starts from, such as <c>c12</c>: its stones hang from it.</param>
/// <param name="To">The explored Concept it ends on, other than <paramref name="From"/>.</param>
/// <param name="Reach">How far the Bridge may reach: <c>close</c>, <c>middling</c> (the default) or <c>far</c>, at least 2 Hops.</param>
/// <param name="Why">The way the reader would like it to go, if they say: one line of at most <see cref="MapLimits.Why"/> characters.</param>
/// <param name="Replacing">A Bridge between the same two, from the same start, to replace: Try another or Reach further.</param>
public record BridgeBetweenRequest(
    string? From, string? To, [property: JsonConverter(typeof(CamelCaseEnum<BridgeReach>))] BridgeReach? Reach, string? Why,
    Guid? Replacing);

/// <summary>Why a request about a Loose topic or a Bridge was refused, as the api answers it.</summary>
public static class BridgeCodes
{
    /// <summary>409, with <c>conceptId</c>: a Concept of this name is explored on the map already.</summary>
    public const string AlreadyOnMap = "alreadyOnMap";

    /// <summary>409: the tray holds 50 Loose topics already.</summary>
    public const string TrayFull = "trayFull";

    /// <summary>409: the Loose topic is on the map already, at the end of a Bridge. Replacing that Bridge is Try another.</summary>
    public const string LooseTopicJoined = "looseTopicJoined";

    /// <summary>409: a Bridge to this Loose topic is being made.</summary>
    public const string Bridging = "bridging";

    /// <summary>400: the name or the reason isn't one line that fits, or holds a web address.</summary>
    public const string LooseTopicInvalid = "looseTopicInvalid";

    /// <summary>400: the stone to start from isn't an explored Concept that stays on the map.</summary>
    public const string FromInvalid = "fromInvalid";

    /// <summary>
    /// 409: one of the Bridge's stones is explored, so it is part of the map and can't be replaced or removed as a
    /// Bridge. Deleting a Concept on it takes it away.
    /// </summary>
    public const string BridgeCemented = "bridgeCemented";

    /// <summary>409: Write the bridge is running for this Bridge already.</summary>
    public const string BridgeWriting = "bridgeWriting";

    /// <summary>The reach asked for allows a single Hop at most, too short for a Bridge between two Concepts.</summary>
    public const string ReachTooShort = "reachTooShort";
    /// <summary>
    /// 409: nothing is kept for one more try at this Loose topic: its first try didn't reach its cap, or the one more
    /// try was used, or what was kept ran out, or it was another Person's.
    /// </summary>
    public const string NoMoreTry = "noMoreTry";

    /// <summary>400: the Concept a Bridge between two Concepts ends on isn't an explored Concept, other than its start, that stays on the map.</summary>
    public const string ToInvalid = "toInvalid";

    /// <summary>400: the steer for a Bridge between two Concepts isn't one line that fits, or holds a web address.</summary>
    public const string WhyInvalid = "whyInvalid";
}

public static class BridgeEndpoints
{
    /// <summary>A Concept of this name is explored on the map already: where to go instead.</summary>
    public record AlreadyOnMapProblem(string Code, string Message, string ConceptId);

    public static void MapBridges(this IEndpointRouteBuilder app)
    {
        var journeys = app.MapGroup("/api/journeys");

        // Puts a topic in the tray beside the map, to bridge later. Asks nothing of the model, so costs nothing.
        journeys.MapPost("{id:guid}/loose-topics", async (Guid id, LooseTopicRequest request, JourneyWriter writer, CurrentPerson me) =>
        {
            string? name = MapLimits.Line(request.Name, MapLimits.Name);
            string? why = string.IsNullOrWhiteSpace(request.Why) ? null : MapLimits.Line(request.Why, MapLimits.Why);
            if (name is not { Length: > 0 } || (why is null && !string.IsNullOrWhiteSpace(request.Why)))
            {
                return SignIn.Problem(StatusCodes.Status400BadRequest, BridgeCodes.LooseTopicInvalid,
                    $"Name the topic in one line of at most {MapLimits.Name} characters, and say why in at most {MapLimits.Why}, with no web address.");
            }

            var added = await writer.AddLooseTopicAsync(id, me.Id, name, why, me.ReaderName, ChatEndpoints.EntryOf(request.Entry));
            return added switch
            {
                { Refused: null, Made: true } => Results.Json(added.Loose, JourneyEndpoints.Json, statusCode: StatusCodes.Status201Created),
                { Refused: null } => Results.Json(added.Loose, JourneyEndpoints.Json),
                _ => Refused(added.Refused.Value, added.ConceptId, name),
            };
        }).RequireJourney(JourneyAccess.Edit);

        // Takes a Loose topic out of the tray, for good. Its maker's, or the Owner's.
        journeys.MapDelete("{id:guid}/loose-topics/{looseId:guid}", async (Guid id, Guid looseId, JourneyWriter writer, CurrentPerson me) =>
            await writer.DeleteLooseTopicAsync(id, me.Id, looseId) is { } refused ? Refused(refused) : Results.NoContent())
            .RequireJourney(JourneyAccess.Edit);

        // Asks the model for a Bridge to a Loose topic, and streams what happens: progress as "step" lines, with what it
        // has spent, then "bridged" with its new Concepts, already saved, or "noBridge" with the reason, or "capReached"
        // when it spent its cap with no Bridge, then "done" or "error". It finishes, and is saved, if the reader leaves.
        journeys.MapPost("{id:guid}/loose-topics/{looseId:guid}/bridge", (
            Guid id, Guid looseId, BridgeRequest request, JourneyWriter writer, CurrentPerson me) =>
            BridgeAsync(id, looseId, request, writer, me, more: false))
            .RequireJourney(JourneyAccess.Edit).LimitWriting();

        // One more try after "capReached": the same events, with more room to think, under a cap of its own. If it finds
        // no Bridge either, it answers "noBridge", and nothing more is offered.
        journeys.MapPost("{id:guid}/loose-topics/{looseId:guid}/bridge/more", (
            Guid id, Guid looseId, BridgeRequest request, JourneyWriter writer, CurrentPerson me) =>
            BridgeAsync(id, looseId, request, writer, me, more: true))
            .RequireJourney(JourneyAccess.Edit).LimitWriting();

        // Asks the model for a Bridge between two explored Concepts, by another way than the one the map shows (ADR 0020),
        // and streams the same events as a Bridge to a Loose topic. "bridged" carries its stones and, as "closing", the
        // Cross-link from its last stone to where it ends.
        journeys.MapPost("{id:guid}/bridges", (Guid id, BridgeBetweenRequest request, JourneyWriter writer, CurrentPerson me) =>
            BridgeBetweenAsync(id, request, writer, me, more: false))
            .RequireJourney(JourneyAccess.Edit).LimitWriting();

        // One more try at a Bridge between two Concepts after "capReached", as for a Bridge to a Loose topic.
        journeys.MapPost("{id:guid}/bridges/more", (Guid id, BridgeBetweenRequest request, JourneyWriter writer, CurrentPerson me) =>
            BridgeBetweenAsync(id, request, writer, me, more: true))
            .RequireJourney(JourneyAccess.Edit).LimitWriting();

        // What a Bridge may cost, for the estimate beside Bridge it.
        journeys.MapGet("{id:guid}/bridge-costs", (JourneyWriter writer) => Results.Json(writer.BridgeCosts(), JourneyEndpoints.Json))
            .RequireJourney(JourneyAccess.Edit);

        // Write the bridge: explores the Bridge's Unexplored stones in order, each knowing its neighbours, and streams what
        // happens: "writing" with a stone's conceptId, what exploring it streams, and "written" once it is saved, for each
        // stone in turn, then "done" or "error". It finishes, and is saved, if the reader leaves. Each stone counts once
        // against the writing limit, as exploring it would.
        journeys.MapPost("{id:guid}/bridges/{bridgeId:guid}/write", async Task<IResult> (
            Guid id, Guid bridgeId, JourneyWriter writer, HttpResponse response, CancellationToken ct, CurrentPerson me,
            SourceAccess access, McpSettings mcp, AgentAsks asks) =>
        {
            // Their own agent is to write it, until they cancel that.
            if (mcp.Asks && await asks.IsToWriteAsync(me.Id, bridgeId, ct))
            {
                return Refused(BridgeRefusal.Writing);
            }

            var start = await writer.WriteBridgeAsync(id, me.Id, bridgeId, me.ReaderName, access.For(me));
            if (start.Events is null)
            {
                return Refused(start.Refused!.Value);
            }

            await JourneyEndpoints.StreamAsync(new JourneyWriter.Answer(true, start.Events), response, ct);
            return Results.Empty;
        })
            .RequireJourney(JourneyAccess.Edit)
            .LimitWriting(
                writesNothing: async c => await StonesToWrite(c) == 0,
                pieces: StonesToWrite);

        static Task<int> StonesToWrite(EndpointFilterInvocationContext c) => c.GetArgument<JourneyWriter>(2).UnexploredStoneCountAsync(
            c.GetArgument<Guid>(0), CurrentPerson.Of(c.HttpContext).Id, c.GetArgument<Guid>(1));

        // Removes a Bridge, its stones and whatever grew from them. Its Loose topic goes back to the tray.
        journeys.MapDelete("{id:guid}/bridges/{bridgeId:guid}", async (Guid id, Guid bridgeId, JourneyWriter writer, CurrentPerson me) =>
            await writer.RemoveBridgeAsync(id, me.Id, bridgeId) switch
            {
                { Refused: null } removed => Results.Json(new ConceptDeletionView(
                    [.. removed.Deleted!.Select(View.Id)], View.Id(removed.OpenId!.Value), removed.Returned ?? []), JourneyEndpoints.Json),
                var refused => Refused(refused.Refused!.Value),
            })
            .RequireJourney(JourneyAccess.Edit);
    }

    private static async Task<IResult> BridgeAsync(
        Guid id, Guid looseId, BridgeRequest request, JourneyWriter writer, CurrentPerson me, bool more)
    {
        int? from = null;
        if (request.From is { } picked)
        {
            from = JourneyEndpoints.IdOf(picked);
            if (from == 0)
            {
                return Refused(BridgeRefusal.FromInvalid);
            }
        }

        var start = await writer.BridgeAsync(
            id, me.Id, looseId, request.Reach ?? BridgeReach.Middling, from, request.Replacing, me.ReaderName, more);
        return start.Events is { } events ? new Streamed(events) : Refused(start.Refused!.Value, start.ConceptId);
    }

    private static async Task<IResult> BridgeBetweenAsync(
        Guid id, BridgeBetweenRequest request, JourneyWriter writer, CurrentPerson me, bool more)
    {
        int from = request.From is { } f ? JourneyEndpoints.IdOf(f) : 0;
        if (from == 0)
        {
            return Refused(BridgeRefusal.FromInvalid);
        }

        int to = request.To is { } t ? JourneyEndpoints.IdOf(t) : 0;
        if (to == 0 || to == from)
        {
            return Refused(BridgeRefusal.ToInvalid);
        }

        if (Steer(request.Why, out string? why) is { } invalid)
        {
            return invalid;
        }

        var start = await writer.BridgeBetweenAsync(
            id, me.Id, from, to, request.Reach ?? BridgeReach.Middling, why, request.Replacing, me.ReaderName, more);
        return start.Events is { } events ? new Streamed(events) : Refused(start.Refused!.Value);
    }

    /// <summary>The reader's steer for a Bridge between two Concepts, tidied, or why it can't be used.</summary>
    internal static IResult? Steer(string? said, out string? why)
    {
        why = string.IsNullOrWhiteSpace(said) ? null : MapLimits.Line(said, MapLimits.Why);
        return why is not null || string.IsNullOrWhiteSpace(said) ? null : SignIn.Problem(StatusCodes.Status400BadRequest, BridgeCodes.WhyInvalid,
            $"Say which way you'd like the bridge to go in one line of at most {MapLimits.Why} characters, with no web address.");
    }

    internal static IResult Refused(BridgeRefusal refused, int? conceptId = null, string? name = null) => refused switch
    {
        BridgeRefusal.AlreadyOnMap => Results.Json(
            new AlreadyOnMapProblem(BridgeCodes.AlreadyOnMap,
                $"{name ?? "This topic"} is on the map already.", View.Id(conceptId ?? 0)),
            JourneyEndpoints.Json, statusCode: StatusCodes.Status409Conflict),
        BridgeRefusal.TrayFull => SignIn.Problem(StatusCodes.Status409Conflict, BridgeCodes.TrayFull,
            $"The tray holds {LooseTopic.TrayLimit} loose topics already. Bridge or remove one first."),
        BridgeRefusal.Joined => SignIn.Problem(StatusCodes.Status409Conflict, BridgeCodes.LooseTopicJoined,
            "This loose topic is on the map already, at the end of a bridge."),
        BridgeRefusal.Bridging => SignIn.Problem(StatusCodes.Status409Conflict, BridgeCodes.Bridging,
            "A bridge is being made here already. Try again once it's done."),
        BridgeRefusal.FromInvalid => SignIn.Problem(StatusCodes.Status400BadRequest, BridgeCodes.FromInvalid,
            "A bridge starts from an explored Concept on the map."),
        BridgeRefusal.NotYours => SignIn.Problem(StatusCodes.Status403Forbidden, JourneyAccessCodes.OwnerOnly,
            "Only the journey's owner can do that, or whoever made it while nothing has grown from it."),
        BridgeRefusal.Cemented => SignIn.Problem(StatusCodes.Status409Conflict, BridgeCodes.BridgeCemented,
            "This bridge is part of the map now: delete one of its topics to take it away."),
        BridgeRefusal.Writing => SignIn.Problem(StatusCodes.Status409Conflict, BridgeCodes.BridgeWriting,
            "This bridge is being written. Its topics will appear as each is written."),
        BridgeRefusal.Busy => SignIn.Problem(StatusCodes.Status409Conflict, JourneyAccessCodes.ConceptBusy,
            "Part of this bridge is being written. Try again once it's done."),
        BridgeRefusal.ToInvalid => SignIn.Problem(StatusCodes.Status400BadRequest, BridgeCodes.ToInvalid,
            "A bridge between two Concepts ends on an explored Concept on the map, other than where it starts."),
        BridgeRefusal.ReachTooShort => SignIn.Problem(StatusCodes.Status400BadRequest, BridgeCodes.ReachTooShort,
            "This reach allows a single hop, too short for a bridge between two Concepts. Reach further."),
        BridgeRefusal.NoMoreTry => SignIn.Problem(StatusCodes.Status409Conflict, BridgeCodes.NoMoreTry,
            "There's no earlier try to carry on from. Ask for the bridge again."),
        _ => Results.NotFound(),
    };

    /// <summary>One JSON event per line, as the writing requests stream them.</summary>
    private sealed class Streamed(ChannelReader<JourneyEvent> events) : IResult
    {
        public Task ExecuteAsync(HttpContext http) =>
            JourneyEndpoints.StreamAsync(new JourneyWriter.Answer(true, events), http.Response, http.RequestAborted);
    }
}
