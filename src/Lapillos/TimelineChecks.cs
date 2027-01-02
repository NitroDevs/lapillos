namespace Lapillos;

/// <summary>
/// What an Event or an Era is held to, whoever gives it: an agent, whose call is refused over any problem and who can mend
/// it, or the app's own model (<see cref="JourneyDating"/>), which gets no second turn, so that what holds is kept.
/// </summary>
internal static class TimelineChecks
{
    /// <summary>On one line, as a Passage breaks its lines where a quote of it needn't.</summary>
    public static string? OneLine(string? text) =>
        text is null ? null : string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <param name="text">What the Event's Concept cites now.</param>
    /// <returns>The Event, and whether its quote is in what its Concept cites: true when it has none.</returns>
    /// <exception cref="ImportException">Something in it can't be taken.</exception>
    public static (DatedEvent Event, bool HasQuote) EventFrom(
        string? name, string? date, string? quote, AgentWriter? agent, string model, DateTime now, Timelines.CitedText text)
    {
        string? words = OneLine(quote);
        var made = JourneyImport.EventFrom(name?.Trim(), date?.Trim(), words, agent, model, now);
        return (made, words is null || text.Find(words) is not null);
    }

    /// <exception cref="ImportException">Something in it can't be taken.</exception>
    public static Era EraFrom(string? name, string? date, Concept? concept, AgentWriter? agent, string model, DateTime now) =>
        JourneyImport.EraFrom(name?.Trim(), date?.Trim(), concept, agent, model, now);
}
