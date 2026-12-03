namespace DiscVault.Core.Sources;

public interface ICollectionSourceProvider
{
    CollectionSourceType SourceType { get; }

    Task<IReadOnlyList<CollectionMatch>> FindMatchesAsync(
        CollectionSourceSettings settings,
        DiscFingerprint disc,
        CancellationToken cancellationToken = default);
}
