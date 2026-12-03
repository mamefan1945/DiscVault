namespace DiscVault.Core.Identification;

/// <summary>Runs all configured identification providers independently.</summary>
public sealed class DiscIdentificationCoordinator(IEnumerable<IDiscIdentificationProvider> providers)
{
    private readonly IReadOnlyList<IDiscIdentificationProvider> _providers = providers.ToArray();

    public async Task<DiscIdentificationReport> IdentifyAsync(
        DiscIdentificationRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var candidates = new List<DiscCandidate>();
        var failures = new List<ProviderFailure>();

        var tasks = _providers.Select(async provider =>
        {
            try
            {
                var results = await provider.IdentifyAsync(request, cancellationToken).ConfigureAwait(false);
                return (Provider: provider.Name, Results: results, Error: (string?)null);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                return (Provider: provider.Name, Results: (IReadOnlyList<DiscCandidate>)Array.Empty<DiscCandidate>(),
                    Error: ex.Message);
            }
        });

        foreach (var result in await Task.WhenAll(tasks).ConfigureAwait(false))
        {
            candidates.AddRange(result.Results);
            if (result.Error is not null)
                failures.Add(new ProviderFailure(result.Provider, result.Error));
        }

        return new DiscIdentificationReport(candidates, failures);
    }
}
