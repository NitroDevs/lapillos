using Microsoft.EntityFrameworkCore;

namespace Lapillos;

public record ApprovedJourney(PlanRequest Request, ProposedMap Map, string[] Sources, bool FromPicture = false);
public record PlannedWriting(int MaxCrossLinks, bool Detailed = false, decimal? StopAt = null);

/// <summary>Save the approved tree once. Each subsequent request writes one stone under normal writing limits.</summary>
public static class JourneyGeneration
{
    public static async Task<IResult> CreateAsync(ApprovedJourney input, CurrentPerson me, SourceRegistry registry,
        SourceAccess access, JourneyWriter writer)
    {
        if (input.Request is null || input.Map is null || input.Sources is null || input.Sources.Any(string.IsNullOrWhiteSpace)
            || JourneyPlans.Normalize(input.Request) is not { } request
            || JourneyPlans.Check(request, input.Map) is not { Missing.Length: 0, Conflicts.Length: 0 })
        {
            return Results.BadRequest(new { message = "Resolve missing coverage and limit conflicts before writing." });
        }

        var allowed = registry.Usable(input.Sources).Where(access.For(me).MayUse).ToList();
        if (allowed.Count != input.Sources.Length)
        {
            return Results.BadRequest(new { message = "A selected Source is unavailable. Review the Sources and try again." });
        }

        var journey = await writer.StartAsync(request.Concept, me.Id, allowed, me.ReaderName, goal: request.Goal,
            began: new JourneyBeginning(StartWay.Home, input.FromPicture ? HomeStart.Picture : HomeStart.Name), planned: input.Map.Concepts);
        return Results.Json(View.Of(journey, me, new OwnerView(me.Id, me.Name)), JourneyEndpoints.Json);
    }

    public static async Task<IResult> WriteAsync(Guid id, string conceptId, PlannedWriting options, CurrentPerson me,
        SourceAccess access, JourneyWriter writer, LapillosDb db, CancellationToken ct)
    {
        if (options.MaxCrossLinks is < 0 or > 200 || options.StopAt is <= 0)
        {
            return Results.BadRequest(new { message = "Check the Cross-link and spending limits." });
        }

        // Check before each Concept. An in-flight request can take the journey past the threshold.
        if (options.StopAt is { } limit)
        {
            var costs = await db.ModelCalls.Where(c => c.JourneyId == id && c.PersonId == me.Id).Select(c => c.Cost).ToListAsync(ct);
            if (costs.Contains(null) || costs.Sum() >= limit)
            {
                return Results.Conflict(new { message = "Writing paused. The spending threshold was reached or a Model Call has no price." });
            }
        }

        var answer = await writer.AskAsync(id, me.Id, JourneyEndpoints.IdOf(conceptId), RequestKind.Explore,
            grant: access.For(me), plan: options);
        if (!answer.Found)
        {
            return Results.NotFound();
        }

        if (answer.Events is null)
        {
            return Results.Conflict(new { message = "This Concept has already started. Refresh the map before continuing." });
        }

        bool written = false;
        await foreach (var item in answer.Events.ReadAllAsync(ct))
        {
            if (item is FailedEvent failed)
            {
                return Results.Json(new { message = failed.Message }, statusCode: StatusCodes.Status502BadGateway);
            }
            written |= item is WrittenEvent;
        }
        return written ? Results.NoContent() : Results.Conflict(new { message = "The map changed while writing." });
    }
}
