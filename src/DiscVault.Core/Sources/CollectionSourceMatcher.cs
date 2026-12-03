namespace DiscVault.Core.Sources;

/// <summary>
/// Runs only enabled providers for which an implementation has been registered.
/// Missing or disabled providers are skipped rather than treated as errors.
/// </summary>
public sealed class CollectionSourceMatcher
{
    private readonly IReadOnlyDictionary<CollectionSourceType, ICollectionSourceProvider> _providers;

    public CollectionSourceMatcher(IEnumerable<ICollectionSourceProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);
        _providers = providers.ToDictionary(provider => provider.SourceType);
    }

    public async Task<IReadOnlyList<CollectionMatch>> FindMatchesAsync(
        IEnumerable<CollectionSourceSettings> sources,
        DiscFingerprint disc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(disc);

        var enabledSources = sources.Where(source => source.Enabled).ToArray();
        var duplicateId = enabledSources
            .GroupBy(source => source.Id, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicateId is not null)
            throw new ArgumentException($"Collection source ID '{duplicateId.Key}' is configured more than once.", nameof(sources));

        var matches = new List<CollectionMatch>();
        foreach (var source in enabledSources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_providers.TryGetValue(source.Type, out var provider))
                continue;

            var sourceMatches = await provider.FindMatchesAsync(source, disc, cancellationToken)
                .ConfigureAwait(false);
            matches.AddRange(sourceMatches);
        }

        return matches;
    }
}
