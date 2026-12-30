namespace Lapillos;

/// <summary>A completed assessment. No quote means the passages examined did not support the Hop.</summary>
public sealed record HopEvidence(string? SourceId, string? Title, string? Quote, bool Personal)
{
    public HopEvidence? Visible(bool personalText) => Personal && !personalText ? null : this;

    // No item key is stored. For a mixed Source, a personal quote needs access to
    // the whole Source: checking a missing key could mistake a local item for a public one.
    public HopEvidence? ForAgent(SourceGrant? grant) =>
        !Personal || grant is { All: true } || (SourceId is not null && grant?.Everyone.Contains(SourceId) == true)
            ? this : null;
}
