namespace DiscVault.Core.Identification;

/// <summary>
/// Queries all enabled identification providers. Provider failures are isolated:
/// one offline service does not prevent results from other services being returned.
/// Candidates are deliberately not auto-merged; the UI can display corroborating
/// evidence and conflicts for user confirmation.
/// </summary>
public sealed class DiscIdentificationService
{
    private readonly IReadOnlyDictionary<IdentificationProviderType, IDiscIdentificationProvider> _providers;

    public DiscIdentificationService(IEnumerable<IDiscIdentificationProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);
        _providers = providers.ToDictionary(provider => provider.ProviderType);
    }

    public async Task<DiscIdentificationResult> IdentifyAsync(
        IEnumerable<IdentificationProviderSettings> configuredProviders,
        DiscIdentificationInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuredProviders);
        ArgumentNullException.ThrowIfNull(input);

        var enabled = configuredProviders.Where(provider => provider.Enabled).ToArray();
        var duplicateId = enabled
            .GroupBy(provider => provider.Id, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicateId is not null)
            throw new ArgumentException($"Identification provider ID '{duplicateId.Key}' is configured more than once.", nameof(configuredProviders));

        var candidates = new List<DiscIdentificationCandidate>();
        var failures = new List<IdentificationProviderFailure>();

        foreach (var settings in enabled)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_providers.TryGetValue(settings.Type, out var provider))
                continue;

            try
            {
                var results = await provider.IdentifyAsync(settings, input, cancellationToken)
                    .ConfigureAwait(false);
                candidates.AddRange(results);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                failures.Add(new IdentificationProviderFailure
                {
                    ProviderId = settings.Id,
                    ProviderName = settings.Name,
                    Message = exception.Message
                });
            }
        }

        return new DiscIdentificationResult
        {
            Candidates = candidates,
            ProviderFailures = failures
        };
    }
}
