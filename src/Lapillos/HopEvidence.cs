namespace Lapillos;

/// <summary>A completed assessment. No quote means the passages examined did not support the Hop.</summary>
/// <param name="OwnSource">
/// The quote came from a Source of somebody's own, such as a folder on the server's disk. Kept, as its Source's id doesn't
/// say so where a Source holds both, such as code repositories.
/// </param>
public sealed record HopEvidence(string? SourceId, string? Title, string? Quote, bool OwnSource = false);
