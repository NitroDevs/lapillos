namespace ConceptExplorer.Domain;

public class KnowledgeJourney
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public DateTimeOffset StartDate { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastExpandedDate { get; set; } = DateTimeOffset.UtcNow;
    public JourneyStatus Status { get; set; } = JourneyStatus.Active;
    public Guid RootConceptId { get; set; }
}
