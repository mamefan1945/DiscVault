namespace DiscVault.Core.Identification;

public interface IDiscIdentificationProvider
{
    IdentificationProviderType ProviderType { get; }

    Task<IReadOnlyList<DiscIdentificationCandidate>> IdentifyAsync(
        IdentificationProviderSettings settings,
        DiscIdentificationInput input,
        CancellationToken cancellationToken = default);
}
