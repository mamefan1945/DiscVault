namespace DiscVault.Core.Identification;

/// <summary>A candidate returned by one identification provider, with provider evidence intact.</summary>
public sealed record DiscIdentificationCandidate
{
    public required string ProviderId { get; init; }
    public required string ProviderName { get; init; }
    public required string ExternalId { get; init; }
    public required string Title { get; init; }
    public string? ArtistOrDirector { get; init; }
    public string? MusicBrainzArtistId { get; init; }
    public IReadOnlyList<MusicBrainzTrack> Tracks { get; init; } = Array.Empty<MusicBrainzTrack>();
    public int? Year { get; init; }
    public int Confidence { get; init; }
    public string? Detail { get; init; }
    public Uri? ResultUri { get; init; }
}

/// <summary>Recording-level MusicBrainz metadata for one physical CD track.</summary>
public sealed record MusicBrainzTrack
{
    public int Position { get; init; }
    public string? Title { get; init; }
    public string? RecordingId { get; init; }
    public string? ArtistId { get; init; }
}
