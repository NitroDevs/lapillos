using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lapillos;

/// <summary>An Event an agent gives a Concept through the MCP server.</summary>
public record AgentEventPart(
    [property: Description("What happened: one line of at most 60 characters.")] string Name,
    [property: Description(AgentEventPart.Dates)] string Date,
    [property: Description(
        "Words that give its date, or part of it, such as one end of a stretch, copied from one Passage the Concept's text cites now: " +
        "8 letters to 300 characters. Leave it out when no Passage there does: the Event then shows as your claim.")] string? Quote = null)
{
    internal const string Dates =
        "A day 1841-03-04, a month 1841-03, a year 1841, a decade 163X or a century 17XX, each with ~ after it for about or ? for " +
        "disputed. What lasted, such as a term, a war or a time under one ruler, is one Event from its start to its end when the " +
        "journey gives both, even in different sentences or Concepts, and even when it is the Concept itself: Roman Britain 0043/0410. " +
        "When the journey gives only one end, date that end alone: 1789/.. is only for what still goes on. A start or an end is an " +
        "Event as well only when it matters by itself, such as a founding or a surrender. Add no stretch for the whole life of a " +
        "person, a place or an institution. Ends may be of different kinds, as in 1865?/1877-03. A year before the common era " +
        "is negative, with 0000 for 1 BCE. Be as exact as the journey is, at this Concept or another, and no more, in the Source's calendar. " +
        "A double year for one act is no stretch. Before 1752, a day or month from January to March with one is in the later year, as " +
        "14 March 1643/44 is 1644-03-14, and so is an English or colonial year alone. For any other, such as an act in the winter of " +
        "1607/08 or in 594/3 BCE, give the earlier as about: 1607~, -0593~.";

    /// <summary>Members it doesn't have, such as the visibility it once had (<see cref="FormerMarks"/>).</summary>
    [JsonExtensionData]
    public IDictionary<string, JsonElement>? Others { get; init; }
}

/// <summary>One Concept's Events, whole, as an agent gives them.</summary>
public record AgentConceptEvents(
    [property: Description("The Concept's id, such as c12.")] string ConceptId,
    [property: Description("Every Event this agent gives the Concept, at most 20. Empty takes away those it gave before. With readSectionIds only those to add, and empty when there are none.")]
    IReadOnlyList<AgentEventPart> Events,
    [property: Description("Only with the askId of an ask to find dates, and always then: the ids of the Concept's Sections you have read for dates, also where they gave none.")]
    IReadOnlyList<int>? ReadSectionIds = null);

/// <summary>An Era an agent gives a journey.</summary>
public record AgentEraPart(
    [property: Description("Its name: one line of at most 60 characters.")] string Name,
    [property: Description("When it ran, in the same forms as an Event's date. One may end on the date the next starts on.")] string Date,
    [property: Description("The Concept it is about, such as c12, if one is on the map.")] string? ConceptId = null);

public static partial class JourneyImport
{
    /// <summary>An Event from a file, an agent or the app's own model, checked, with any problem's path within it.</summary>
    /// <exception cref="ImportException">Something in it can't be taken.</exception>
    internal static DatedEvent EventFrom(
        string? name, string? date, string? quote, AgentWriter? agent, string? model, DateTime writtenAt)
    {
        Require(quote is null || (quote.Length is > 0 and <= DatedEvent.MaxQuote && !quote.Any(char.IsControl)), "$.quote",
            $"An Event's quote is 1 to {DatedEvent.MaxQuote} characters of a Passage, with no line breaks.");
        return new(TimelineName(name, "An Event"), TimelineDate(date).Text, writtenAt)
        {
            Quote = quote,
            Agent = agent,
            Model = model,
        };
    }

    /// <summary>An Era from a file, an agent or the app's own model, checked, with any problem's path within it.</summary>
    /// <exception cref="ImportException">Something in it can't be taken.</exception>
    internal static Era EraFrom(string? name, string? date, Concept? concept, AgentWriter? agent, string? model, DateTime writtenAt) =>
        new(TimelineName(name, "An Era"), TimelineDate(date).Text, writtenAt) { Concept = concept, Agent = agent, Model = model };

    /// <summary>Finds each Era that starts before an earlier one is over.</summary>
    /// <param name="eras">Those that could be read, each with its place in the list.</param>
    internal static IEnumerable<ProblemAt> OverlapsOf(IEnumerable<(int Index, Era Era)> eras)
    {
        var ordered = eras.Select(e => (e.Index, e.Era.Name, Date: EventDate.From(e.Era.Date)!)).OrderBy(e => e.Date.Order).ToList();
        for (int i = 1; i < ordered.Count; i++)
        {
            var later = ordered[i];
            // Not only the one just before it: a vague date can sort between two that overlap.
            if (ordered.Take(i).Where(e => e.Date.Overlaps(later.Date)).Select(e => e.Name).FirstOrDefault() is { } earlier)
            {
                yield return new($"$.eras[{later.Index}].date",
                    $"The Era \"{later.Name}\" starts before \"{earlier}\" is over. No two Eras overlap, though one may end on the date the next starts on.");
            }
        }
    }

    private static string TimelineName(string? name, string what)
    {
        Require(name is not null && name == name.Trim() && name.Length > 0 && MapLimits.Fits(name, MapLimits.Name), "$.name",
            $"{what}'s name is one line of 1 to {MapLimits.Name} characters, with no web address.");
        return name!;
    }

    private static EventDate TimelineDate(string? date) => EventDate.From(date) ?? throw new ImportException(EventDate.Problem, "$.date");

    private static void Require(bool ok, string path, string problem)
    {
        if (!ok)
        {
            throw new ImportException(problem, path);
        }
    }

    private static IEnumerable<DatedEvent> EventsOf(JourneyExport.ConceptPart part, string name) =>
        (part.Events ?? []).Select((e, i) => At($"$.events[{i}]", () =>
        {
            Require(e is not null, $"An Event of \"{name}\" is empty.");
            return EventFrom(
                e!.Name, e.Date, e.Quote, AgentOf(e.Agent, $"an Event of \"{name}\""),
                Optional(e.Model, Short, "The model that gave an Event"), ByNow(e.WrittenAt));
        }));

    /// <summary>
    /// When a file says it was given, and no later than now: a look for Eras goes by which Events are newer than the last
    /// (ADR 0049), and one from the future would hide those after it.
    /// </summary>
    private static DateTime ByNow(DateTime writtenAt) => Utc(writtenAt) is var at && at > DateTime.UtcNow ? DateTime.UtcNow : at;

    /// <summary>Puts a path in front of that of any problem found.</summary>
    private static T At<T>(string path, Func<T> read)
    {
        var problems = new List<ProblemAt>();
        T made = default!;
        return Collect(problems, path, () => made = read())
            ? made
            : throw new ImportException(problems[0].Message, problems[0].Path) { Problems = problems };
    }

    private static void ErasFrom(
        IReadOnlyList<JourneyExport.EraPart> parts, KnowledgeJourney journey, Dictionary<string, Concept> concepts, List<ProblemAt> problems)
    {
        Require(parts.Count <= Era.Most, $"A journey has at most {Era.Most} Eras.");
        var read = new List<(int Index, Era Era)>();
        for (int index = 0; index < parts.Count; index++)
        {
            var part = parts[index];
            Collect(problems, $"$.eras[{index}]", () =>
            {
                Require(part is not null, "An Era in the file is empty.");
                read.Add((index, EraFrom(
                    part!.Name, part.Date, part.ConceptId is { } id ? Find(concepts, id, "An Era") : null, AgentOf(part.Agent, "an Era"),
                    Optional(part.Model, Short, "The model that gave an Era"), ByNow(part.WrittenAt))));
            });
        }

        problems.AddRange(OverlapsOf(read));
        journey.Eras.AddRange(read.Select(e => e.Era));
    }
}
