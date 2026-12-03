namespace DiscVault.Core.Identification;

/// <summary>Runs every enabled identification provider independently and preserves provenance.</summary>
public sealed class DiscIdentificationCoordinator(
    IEnumerable<(IDiscIdentificationProvider Provider, IdentificationProviderSettings Settings)> providers)
{
    private readonly IReadOnlyList<(IDiscIdentificationProvider Provider, IdentificationProviderSettings Settings)> _providers =
        providers.Where(item => item.Settings.Enabled).ToArray();

    public async Task<DiscIdentificationReport> IdentifyAsync(
        DiscIdentificationInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var tasks = _providers.Select(async item =>
        {
            try
            {
                var candidates = await item.Provider.IdentifyAsync(item.Settings, input, cancellationToken)
                    .ConfigureAwait(false);
                return (item.Settings.Name, Candidates: candidates, Error: (string?)null);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                return (item.Settings.Name, Candidates: (IReadOnlyList<DiscIdentificationCandidate>)Array.Empty<DiscIdentificationCandidate>(),
                    Error: ex.Message);
            }
        });

        var candidates = new List<DiscIdentificationCandidate>();
        var failures = new List<ProviderFailure>();
        foreach (var result in await Task.WhenAll(tasks).ConfigureAwait(false))
        {
            candidates.AddRange(result.Candidates);
            if (result.Error is not null)
                failures.Add(new ProviderFailure(result.Name, result.Error));
        }
        return new DiscIdentificationReport(candidates, failures);
    }
}
