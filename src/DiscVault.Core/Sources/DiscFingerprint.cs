namespace DiscVault.Core.Sources;

/// <summary>
/// Data extracted from a physical disc that collection providers can compare.
/// Track durations are in seconds and remain in disc order.
/// </summary>
public sealed record DiscFingerprint
{
    public string? DiscId { get; init; }
    public IReadOnlyList<int> TrackDurationsSeconds { get; init; } = Array.Empty<int>();
    public string? VolumeLabel { get; init; }
}
