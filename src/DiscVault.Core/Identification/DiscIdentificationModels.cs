namespace DiscVault.Core.Identification;

public sealed record DiscIdentificationRequest(
    string? MusicBrainzDiscId = null,
    string? Barcode = null,
    string? VolumeLabel = null);

public sealed record DiscCandidate(
    string Provider,
    string ProviderId,
    string Title,
    string? Artist,
    string? Year,
    string? Url,
    string Evidence);

public sealed record ProviderFailure(string Provider, string Message);

public sealed record DiscIdentificationReport(
    IReadOnlyList<DiscCandidate> Candidates,
    IReadOnlyList<ProviderFailure> Failures);

public interface IDiscIdentificationProvider
{
    string Name { get; }
    Task<IReadOnlyList<DiscCandidate>> IdentifyAsync(
        DiscIdentificationRequest request, CancellationToken cancellationToken = default);
}
