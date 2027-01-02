namespace Lapillos;

/// <summary>What a press of Find dates would read now, for the app to say what it costs before anything is spent.</summary>
/// <param name="Concepts">How many Concepts have text to read, those that couldn't be read at the last try included.</param>
/// <param name="WithNewText">How many of those were read or dated before, and have text written since, which alone is read.</param>
/// <param name="Calls">In how many calls they are read. Each call carries the whole map in outline.</param>
/// <param name="Characters">About how long the text to read is, with the Passages it cites.</param>
/// <param name="Eras">Whether one more call may look for Eras at the end, or look again at those there are, if there are enough Events then.</param>
/// <param name="ErasToAsk">
/// How many Eras an agent or a file gave, which stay as they are unless the press says <c>reviseEras</c>. 0 when nothing calls
/// for a look at them.
/// </param>
public sealed record DatesToRead(int Concepts, int WithNewText, int Calls, int Characters, bool Eras, int ErasToAsk);

/// <summary>Find dates pressed.</summary>
/// <param name="ReviseEras">
/// Whether the Eras that an agent or a file gave are revised too, and become the in-app model's. Kept until the press is done.
/// As it was for a press that is underway, when left out.
/// </param>
public sealed record FindDatesRequest(bool? ReviseEras = null);

/// <summary>Finding a journey's dates with the in-app model: what there is to read, and how far a press has come (ADR 0049).</summary>
/// <param name="ToRead">What is left to read. With no Concepts and no Eras the dates are up to date, and a press does nothing.</param>
/// <param name="Concepts">How many Concepts the whole map has.</param>
/// <param name="Price">What the in-app model costs now. Empty when it has no price set.</param>
/// <param name="Underway">Whether Find dates was pressed and isn't done, so that it can go on, from any browser.</param>
/// <param name="Progress">How many Concepts that press has been through, of how many.</param>
/// <param name="RevisesEras">Whether that press revises the Eras of an agent or a file too.</param>
/// <param name="More">Whether the next step has something to do.</param>
/// <param name="Busy">Whether a step is being done now, for whoever asked.</param>
/// <param name="Failed">The Concepts that couldn't be read at the last try, and why. Another press tries them again.</param>
/// <param name="ErasProblem">Why Eras couldn't be looked for at the last try.</param>
/// <param name="Events">How many Events the journey has, whoever gave them.</param>
/// <param name="Eras">How many Eras it has, whoever gave them.</param>
/// <param name="AgentAsked">Whether an agent, of anyone's, has an open ask for the journey's dates. The in-app model waits for it.</param>
/// <param name="Writing">Whether a plan is still being written, which can find dates after.</param>
/// <param name="Stopped">Why finding dates stopped just now, if it did.</param>
public sealed record DatesView(
    DatesToRead ToRead, int Concepts, ModelPrice? Price, bool Underway, AskProgress? Progress, bool RevisesEras, bool More, bool Busy,
    PlanUndated[] Failed, string? ErasProblem, int Events, int Eras, bool AgentAsked, bool Writing, string? Stopped = null);

/// <summary>
/// Find dates, answered by the in-app model for the journey's owner, whether the journey was planned or explored topic by
/// topic (ADR 0049). A press is remembered, and each request after it reads a few Concepts.
/// </summary>
public static class JourneyDates
{
    private const string Waits = "An agent has been asked to find this journey’s dates. Wait until it is done, or cancel that.";

    public static void MapDates(this IEndpointRouteBuilder journeys)
    {
        // Someone who can edit has an agent to ask, and sees as much of what is new.
        journeys.MapGet("{id:guid}/dates", ViewAsync).RequireJourney(JourneyAccess.Edit, heedLock: false);
        journeys.MapPost("{id:guid}/dates", StartAsync).RequireJourney(JourneyAccess.Owner, heedLock: true);
        journeys.MapPost("{id:guid}/dates/next", NextAsync).RequireJourney(JourneyAccess.Owner, heedLock: true).LimitWriting();
        journeys.MapDelete("{id:guid}/dates", StopAsync).RequireJourney(JourneyAccess.Owner);
    }

    private static async Task<IResult> ViewAsync(Guid id, CurrentPerson me, [AsParameters] Dating dating, CancellationToken ct) =>
        await dating.AnswerAsync(id, me.Id, null, ct);

    private static async Task<IResult> StartAsync(Guid id, FindDatesRequest? request, CurrentPerson me, [AsParameters] Dating dating, CancellationToken ct)
    {
        if (await dating.IsAskedAsync(id, ct))
        {
            return SignIn.Problem(StatusCodes.Status409Conflict, AskCodes.DatesAsked, Waits);
        }

        await dating.Writer.StartDatesAsync(id, me.Id, request?.ReviseEras);
        return await dating.AnswerAsync(id, me.Id, null, ct);
    }

    private static async Task<IResult> NextAsync(Guid id, CurrentPerson me, [AsParameters] Dating dating, LapillosDb db, CancellationToken ct)
    {
        string? stopped = null;
        if (await dating.Writer.FindForDatesAsync(id, me.Id) is var (_, plan, _) && plan.State.Dating is { Run: not null })
        {
            stopped = await dating.IsAskedAsync(id, ct) ? Waits
                : await JourneyGeneration.AtThresholdAsync(db, id, me.Id, plan.State, ct)
                    ?? await dating.Writer.DateNextAsync(id, me.Id, pressed: true).WaitAsync(ct);
        }

        return await dating.AnswerAsync(id, me.Id, stopped, ct);
    }

    private static async Task<IResult> StopAsync(Guid id, CurrentPerson me, JourneyWriter writer)
    {
        await writer.StopDatesAsync(id, me.Id);
        return Results.NoContent();
    }

    /// <summary>What the requests share.</summary>
    internal sealed record Dating(JourneyWriter Writer, AgentAsks Asks, McpSettings Mcp, LapillosDb Db, ILanguageModel Model, Spending Spending)
    {
        /// <summary>Whether an agent is to date the journey. None is while asks are off, whatever was asked before.</summary>
        public async Task<bool> IsAskedAsync(Guid id, CancellationToken ct) => Mcp.Asks && await Asks.IsOpenAsync(id, Ask.Dates, ct);

        public async Task<IResult> AnswerAsync(Guid id, Guid personId, string? stopped, CancellationToken ct)
        {
            if (await Writer.FindForDatesAsync(id, personId) is not var (journey, plan, texts))
            {
                return Results.NotFound();
            }

            var (state, record) = (plan.State, plan.State.Dating!);
            bool underway = record.Run is not null && !journey.IsDated(state, texts);
            if (record.Run is not null && !underway && journey.OwnerId == personId)
            {
                await Writer.SettleDatesAsync(id, personId);
            }

            // As it would be once pressed, which tries again what failed.
            var pressed = state with { Dating = record.Pressed(plan.IsDone) };
            var left = journey.Undated(pressed, texts);
            var again = record.Failures.Select(f => f.Id).ToHashSet();
            var unread = texts.Unread(record.Read);
            var lengths = left.Count == 0 ? [] : await JourneyDating.LengthsAsync(Db, [.. left.SelectMany(unread)], ct);
            int LengthOf(Concept c) => lengths.GetValueOrDefault(c.Id);
            bool mayDivide = (left.Count > 0 || JourneyDating.HasNewsForEras(journey, record)) && !journey.DividesLater(pressed);
            var toRead = new DatesToRead(
                left.Count, left.Count(texts.WasRead(record.Read)),
                left.Count(c => again.Contains(c.Id)) + JourneyDating.CallsFor([.. left.Where(c => !again.Contains(c.Id)).Select(LengthOf)]),
                left.Sum(LengthOf),
                mayDivide && JourneyDating.MayDivide(journey, pressed.Dating), mayDivide ? JourneyDating.ErasOfOthers(journey).Count : 0);
            int tried = record.Run?.Tried ?? 0;
            return Results.Json(
                new DatesView(
                    toRead, journey.Concepts.Count, Model is ModelChoice { Current: var now } ? Spending.PriceOf(now.Provider, now.Name) : null,
                    underway, underway ? new(tried, tried + journey.WaitingForDates(state, texts).Count) : null,
                    underway && record.Run!.RevisedEras is { Length: > 0 } && JourneyDating.MayDivide(journey, record), underway && journey.HasMoreToDate(state, texts),
                    Writer.IsLooking(id),
                    [.. left.Where(c => record.Failures.Any(f => f.Id == c.Id && !f.Again))
                        .Select(c => new PlanUndated(View.Id(c), c.Name, record.Failures.First(f => f.Id == c.Id).Message))],
                    JourneyDating.HasNewsForEras(journey, record) ? record.ErasProblem : null, JourneyDating.EventsIn(journey), journey.Eras.Count,
                    await IsAskedAsync(id, ct), !plan.IsDone && !journey.IsFinished(state), stopped),
                JourneyEndpoints.Json);
        }
    }
}
