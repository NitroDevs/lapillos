namespace ConceptExplorer.Domain;

public class Asset
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid ConceptId { get; set; }
    public AssetType Type { get; set; }
    public string Url { get; set; } = string.Empty;
    public DateTimeOffset RetrievalDate { get; set; } = DateTimeOffset.UtcNow;
    public bool Accessed { get; set; }
    public string Reason { get; set; } = string.Empty;
}
