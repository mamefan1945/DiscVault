namespace DiscVault.Core.Sources;

/// <summary>
/// User-configurable connection and scope for one digital collection source.
/// Secrets are referenced by key; they are not stored in this settings object.
/// </summary>
public sealed record CollectionSourceSettings
{
    public required string Id { get; init; }
    public required CollectionSourceType Type { get; init; }
    public required string Name { get; init; }
    public bool Enabled { get; init; }
    public Uri? ServerUri { get; init; }
    public string? CredentialReference { get; init; }
    public IReadOnlyList<string> LibraryIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> FileSystemRoots { get; init; } = Array.Empty<string>();
    public FileSystemScanMode FileSystemScanMode { get; init; } = FileSystemScanMode.OnDemand;
}
