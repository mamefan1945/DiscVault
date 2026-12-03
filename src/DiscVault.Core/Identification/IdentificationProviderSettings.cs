namespace DiscVault.Core.Identification;

/// <summary>
/// Configuration for one identification service. Multiple instances of the same
/// provider type are allowed (for example, different API accounts or endpoints).
/// Credentials are stored separately and referenced by key.
/// </summary>
public sealed record IdentificationProviderSettings
{
    public required string Id { get; init; }
    public required IdentificationProviderType Type { get; init; }
    public required string Name { get; init; }
    public bool Enabled { get; init; }
    public Uri? ServiceUri { get; init; }
    public string? CredentialReference { get; init; }
}
