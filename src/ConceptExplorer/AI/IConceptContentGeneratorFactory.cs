namespace ConceptExplorer.AI;

public interface IConceptContentGeneratorFactory
{
    Task<IConceptContentGenerator> GetCurrentAsync(CancellationToken ct = default);
}
