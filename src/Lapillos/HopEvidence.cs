namespace Lapillos;

/// <summary>A completed assessment. No quote means the passages examined did not support the Hop.</summary>
public sealed record HopEvidence(string? SourceId, string? Title, string? Quote);
