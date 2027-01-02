using System.ComponentModel.DataAnnotations.Schema;

namespace Lapillos;

/// <summary>
/// Something in time that a Concept's text describes, such as a battle or a law, for the journey's Timeline (ADR 0037). An
/// "Event" in the app: a <see cref="JourneyEvent"/> is what the browser hears while text is written.
/// </summary>
/// <param name="name">One line of at most <see cref="MapLimits.Name"/> characters.</param>
/// <param name="date">As <see cref="EventDate"/> reads it.</param>
public class DatedEvent(string name, string date, DateTime writtenAt)
{
    /// <summary>The most an agent gives one Concept.</summary>
    public const int MostGiven = 20;

    /// <summary>The most a journey keeps, and so the most a Concept may have once others were merged into it.</summary>
    public const int MostInJourney = 500;

    /// <summary>The longest quote.</summary>
    public const int MaxQuote = 300;

    /// <summary>The longest name of a model an agent gives.</summary>
    public const int MaxModel = 100;

#pragma warning disable S1144 // EF Core sets it.
    public int Id { get; private set; }
#pragma warning restore S1144
    public string Name { get; private set; } = name;
    public string Date { get; private set; } = date;
    /// <summary>
    /// Words of a Passage the Concept's text cites that say so. They are looked for in what it cites each time the Event is
    /// shown, so nothing breaks when the text is written afresh: without them there it is only its writer's claim.
    /// </summary>
    public string? Quote { get; set; }
    public string? AgentName { get; private set; }
    /// <summary>For whom the agent gave it or, with no agent, the Person who corrected it (<see cref="CorrectedBy"/>).</summary>
    public Guid? AgentReaderId { get; private set; }
    public string? AgentReader { get; private set; }
    /// <summary>The model the agent said it was or, with no agent, the app's own that gave it. Empty once a Person corrected it.</summary>
    public string? Model { get; set; }
    public DateTime WrittenAt { get; private set; } = writtenAt;

    /// <summary>The agent that gave it, if one did.</summary>
    [NotMapped]
    public AgentWriter? Agent
    {
        get => AgentName is null ? null : new(AgentName, AgentReaderId, AgentReader);
        init => (AgentName, AgentReaderId, AgentReader) = (value?.Name, value?.ReaderId, value?.Reader);
    }

    /// <summary>The Person who last corrected it by hand, which makes it theirs: no agent changes it then.</summary>
    [NotMapped]
    public EventCorrector? CorrectedBy => AgentName is null && AgentReaderId is { } id ? new(id, AgentReader) : null;

    /// <summary>Makes it say what another does, by a Person's own hand.</summary>
    public void Correct(DatedEvent to, EventCorrector by)
    {
        (Name, Date, Quote, WrittenAt) = (to.Name, to.Date, to.Quote, to.WrittenAt);
        (AgentName, AgentReaderId, AgentReader, Model) = (null, by.Id, by.Name, null);
    }

    /// <summary>Whether two say the same thing happened at the same time.</summary>
    public bool IsSame(DatedEvent other) => Concept.KeyOf(Name) == Concept.KeyOf(other.Name) && Date == other.Date;
}

/// <summary>A Person who corrected a <see cref="DatedEvent"/> by hand.</summary>
/// <param name="Name">What they were called then, if they had a name.</param>
public record EventCorrector(Guid Id, string? Name);

/// <summary>A named stretch of a journey's time, such as "Founding", which colours its Timeline. No two overlap.</summary>
/// <param name="date">When it ran, as <see cref="EventDate"/> reads it.</param>
public class Era(string name, string date, DateTime writtenAt)
{
    /// <summary>The most a journey has: no more colours than that can be told apart.</summary>
    public const int Most = 8;

#pragma warning disable S1144 // EF Core sets it.
    public int Id { get; private set; }
#pragma warning restore S1144
    public string Name { get; private set; } = name;
    public string Date { get; private set; } = date;
    /// <summary>The Concept it is about, if one is on the map.</summary>
    public Concept? Concept { get; init; }
    public string? AgentName { get; init; }
    public Guid? AgentReaderId { get; init; }
    public string? AgentReader { get; init; }
    /// <summary>The model the agent said it was or, with no agent, the app's own that gave it.</summary>
    public string? Model { get; init; }
    public DateTime WrittenAt { get; private set; } = writtenAt;

    /// <summary>The agent that gave it, if one did.</summary>
    [NotMapped]
    public AgentWriter? Agent
    {
        get => AgentName is null ? null : new(AgentName, AgentReaderId, AgentReader);
        init => (AgentName, AgentReaderId, AgentReader) = (value?.Name, value?.ReaderId, value?.Reader);
    }
}
