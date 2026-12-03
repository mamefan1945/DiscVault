using System.Net.Http.Headers;
using System.Text.Json;

namespace DiscVault.Core.Identification;

/// <summary>Independent Discogs release lookup by barcode. Requires a user-supplied personal token.</summary>
public sealed class DiscogsBarcodeProvider(HttpClient httpClient) : IDiscIdentificationProvider
{
    public IdentificationProviderType ProviderType => IdentificationProviderType.Discogs;

    public async Task<IReadOnlyList<DiscIdentificationCandidate>> IdentifyAsync(
        IdentificationProviderSettings settings, DiscIdentificationInput input,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(input.Barcode))
            return Array.Empty<DiscIdentificationCandidate>();
        if (string.IsNullOrWhiteSpace(settings.CredentialReference))
            throw new InvalidOperationException("Discogs is enabled but no credential reference is configured.");

        // The credential reference is resolved by the application credential store and supplied
        // through ServiceUri's user-info-free query configuration in a later settings integration.
        // Never interpret the reference itself as a token or send it over the network.
        throw new InvalidOperationException("Discogs credential resolution is not yet connected to Windows Credential Manager.");
    }
}
