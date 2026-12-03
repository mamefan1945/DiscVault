namespace DiscVault.Core.Identification;

public sealed record ProviderFailure(string Provider, string Message);

public sealed record DiscIdentificationReport(
    IReadOnlyList<DiscIdentificationCandidate> Candidates,
    IReadOnlyList<ProviderFailure> Failures);
