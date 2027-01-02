using System.ComponentModel;

using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Lapillos;

/// <summary>The tools with which an agent reads what a journey dates, and dates it (ADR 0037).</summary>
[McpServerToolType]
public static class AgentTimelineTools
{
    public static readonly IReadOnlyList<string> WriteTools = ["set_timeline"];

    [McpServerTool(Name = "get_timeline", ReadOnly = true, Idempotent = true)]
    [Description(
        "What a journey dates, in the order of time: the Events of its Concepts, each with its quote and the Passage it was " +
        "found in, and the journey's Eras. One with correctedBy is as a Person made it by hand. An Event with no citation is its writer's claim: its quote is no longer in what " +
        "the Concept cites, or it never had one.")]
    public static async Task<CallToolResult> GetTimeline(
        IHttpContextAccessor accessor,
        [Description("The journey's id, a GUID.")] Guid journeyId,
        CancellationToken ct = default)
    {
        var (http, me) = AgentTools.Caller(accessor);
        return await AgentTools.CheckAsync(http, me, journeyId, JourneyAccess.Read, ct) is { } refused
            ? refused
            : await AnswerAsync(http, me, journeyId, null, ct);
    }

    [McpServerTool(Name = "set_timeline", Destructive = true, Idempotent = true)]
    [Description(
        "Dates Concepts of a journey, and divides its time into Eras. For each Concept given, its events replace every Event " +
        "agents gave it for this Person, and in their own journey those of the app's own model, so give them all. One a Person corrected by hand stays as it is. eras replaces all the journey's Eras. What " +
        "is left out stays as it was, so date a large journey a few Concepts at a time. For an ask to find dates events only adds to what a " +
        "Concept has: no Event there is changed or removed, and one given again by its name is left out. All of a call is saved, or none, with " +
        "every problem and where it is. Read the Concept first with read_concept, and give the few Events a reader would want on a " +
        "timeline, each once, at the Concept that tells most about it, with a quote where a Passage there dates it.")]
    public static async Task<CallToolResult> SetTimeline(
        IHttpContextAccessor accessor, JourneyWriter writer,
        [Description("The journey's id, a GUID.")] Guid journeyId,
        [Description("The model you are, as your client reports it.")] string model,
        [Description("The Concepts to date, each with its whole list of Events. No Concept's change when left out.")]
        IReadOnlyList<AgentConceptEvents>? concepts = null,
        [Description("The journey's Eras, whole: at most 8, none overlapping, with gaps if need be. An Event may fall outside them or run across two. They stay as they are when left out.")]
        IReadOnlyList<AgentEraPart>? eras = null,
        [Description(AgentTools.ForAsk)] Guid? askId = null,
        CancellationToken ct = default)
    {
        var (http, me) = AgentTools.Caller(accessor);
        if (await AgentTools.CheckAsync(http, me, journeyId, JourneyAccess.Edit, ct) is { } refused)
        {
            return refused;
        }

        var (ask, notYours) = await AgentAskTools.ForAsync(http, me, askId, journeyId, adds: false, ct);
        if (notYours is not null)
        {
            return notYours;
        }

        if (string.IsNullOrWhiteSpace(model) || !MapLimits.Fits(model.Trim(), DatedEvent.MaxModel))
        {
            string problem = $"The model is one line of 1 to {DatedEvent.MaxModel} characters.";
            return AgentTools.Refused(StatusCodes.Status400BadRequest, "journeyInvalid", problem, [new("$.model", problem)]);
        }

        try
        {
            return await writer.SetTimelineByAgentAsync(
                journeyId, me.Person.Id, me.Writer, model.Trim(), concepts, eras, ask is { Kind: Ask.Dates } ? ask : null) switch
            {
                AgentChange.Done => await AnswerAsync(
                    http, me, journeyId, [.. (concepts ?? []).Select(c => JourneyEndpoints.IdOf(c.ConceptId))], ct),
                AgentChange.ErasOfOthers => AgentTools.Refused(StatusCodes.Status403Forbidden, JourneyAccessCodes.OwnerOnly,
                    "Another Person's agent gave this journey its Eras. Only the journey's owner may replace them."),
                AgentChange.AskClosed => AgentAskTools.NotYours(),
                _ => AgentTools.NotFound(),
            };
        }
        catch (ImportException e)
        {
            return AgentTools.Invalid(e);
        }
    }

    /// <param name="only">Only the Events of these Concepts, for the answer to a change. Every one's, when null.</param>
    private static async Task<CallToolResult> AnswerAsync(
        HttpContext http, AgentCaller me, Guid journeyId, IReadOnlyCollection<int>? only, CancellationToken ct)
    {
        var db = AgentTools.Db(http);
        return await Timelines.FindAsync(
            db, db.Journeys.ReadableBy(me.Person.Id).Where(j => j.Id == journeyId), ct, only) is { } timeline
            ? AgentTools.Answer(timeline, JourneyEndpoints.Json)
            : AgentTools.NotFound();
    }
}
