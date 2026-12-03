using System.Net.Http.Headers;
using System.Text.Json;

namespace DiscVault.Core.Identification;

/// <summary>Independent Discogs release lookup by barcode using an externally resolved secret.</summary>
public sealed class DiscogsBarcodeProvider(
    HttpClient httpClient,
    Func<string, CancellationToken, Task<string?>> resolveCredential) : IDiscIdentificationProvider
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

        var token = await resolveCredential(settings.CredentialReference, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token))
            throw new InvalidOperationException("The configured Discogs credential could not be resolved.");

        var baseUri = settings.ServiceUri ?? new Uri("https://api.discogs.com/");
        var endpoint = new Uri(baseUri,
            $"database/search?type=release&barcode={Uri.EscapeDataString(input.Barcode)}&per_page=20");
        using var message = new HttpRequestMessage(HttpMethod.Get, endpoint);
        message.Headers.UserAgent.ParseAdd("DiscVault/0.1.0");
        message.Headers.Authorization = new AuthenticationHeaderValue("Discogs", $"token={token}");
        using var response = await httpClient.SendAsync(message, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!document.RootElement.TryGetProperty("results", out var results) ||
            results.ValueKind != JsonValueKind.Array)
            return Array.Empty<DiscIdentificationCandidate>();

        var candidates = new List<DiscIdentificationCandidate>();
        foreach (var item in results.EnumerateArray())
        {
            var id = item.TryGetProperty("id", out var idValue) ? idValue.ToString() : null;
            var title = item.TryGetProperty("title", out var titleValue) ? titleValue.GetString() : null;
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(title))
                continue;
            var yearText = item.TryGetProperty("year", out var yearValue) ? yearValue.ToString() : null;
            int? year = int.TryParse(yearText, out var parsedYear) ? parsedYear : null;
            var uriText = item.TryGetProperty("uri", out var uriValue) ? uriValue.GetString() : null;
            candidates.Add(new DiscIdentificationCandidate
            {
                ProviderId = settings.Id, ProviderName = settings.Name, ExternalId = id,
                Title = title, Year = year, Confidence = 80,
                Detail = $"Barcode {input.Barcode}",
                ResultUri = Uri.TryCreate(uriText, UriKind.Absolute, out var resultUri) ? resultUri : null
            });
        }
        return candidates;
    }
}
