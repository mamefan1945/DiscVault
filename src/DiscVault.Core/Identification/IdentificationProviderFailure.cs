namespace DiscVault.Core.Identification;

public sealed record IdentificationProviderFailure
{
    public required string ProviderId { get; init; }
    public required string ProviderName { get; init; }
    public required string Message { get; init; }
}

public sealed record DiscIdentificationResult
{
    public IReadOnlyList<DiscIdentificationCandidate> Candidates { get; init; } =
        Array.Empty<DiscIdentificationCandidate>();

    public IReadOnlyList<IdentificationProviderFailure> ProviderFailures { get; init; } =
        Array.Empty<IdentificationProviderFailure>();
}
