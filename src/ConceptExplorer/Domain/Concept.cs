namespace ConceptExplorer.Domain;

public class Concept
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid JourneyId { get; set; }
    public string Name { get; set; } = string.Empty;
    public ExplorationStatus ExplorationStatus { get; set; } = ExplorationStatus.Unexplored;
    public DateTimeOffset? RetrievalDate { get; set; }
    public Guid? ParentConceptId { get; set; }
    public List<Source> Sources { get; set; } = [];
}
