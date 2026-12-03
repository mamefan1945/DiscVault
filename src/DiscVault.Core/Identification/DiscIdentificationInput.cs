namespace DiscVault.Core.Identification;

/// <summary>
/// Facts gathered from the physical disc and user-provided input.
/// Providers may use whichever fields they understand.
/// </summary>
public sealed record DiscIdentificationInput
{
    public DiscMediaType MediaType { get; init; } = DiscMediaType.Unknown;
    public string? Barcode { get; init; }
    public string? DiscId { get; init; }
    public string? MusicBrainzToc { get; init; }
    public string? AcoustIdFingerprint { get; init; }
    public int AcoustIdDurationSeconds { get; init; }
    public string? VolumeLabel { get; init; }
    public string? UserEnteredTitle { get; init; }
    public IReadOnlyList<int> TrackDurationsSeconds { get; init; } = Array.Empty<int>();
}
