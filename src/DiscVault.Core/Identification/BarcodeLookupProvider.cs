using System.Text.Json;

namespace DiscVault.Core.Identification;

/// <summary>BarcodeLookup product catalog search; results are evidence, not automatic confirmations.</summary>
public sealed class BarcodeLookupProvider(
    HttpClient httpClient,
    Func<string, CancellationToken, Task<string?>> resolveCredential) : IDiscIdentificationProvider
{
    public IdentificationProviderType ProviderType => IdentificationProviderType.BarcodeLookup;

    public async Task<IReadOnlyList<DiscIdentificationCandidate>> IdentifyAsync(
        IdentificationProviderSettings settings, DiscIdentificationInput input,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(input.Barcode)) return Array.Empty<DiscIdentificationCandidate>();
        if (string.IsNullOrWhiteSpace(settings.CredentialReference))
            throw new InvalidOperationException("BarcodeLookup requires an API key in Settings.");
        var key = await resolveCredential(settings.CredentialReference, cancellationToken);
        if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("The BarcodeLookup API key could not be read.");
        var baseUri = settings.ServiceUri ?? new Uri("https://api.barcodelookup.com/v3/products");
        var endpoint = new Uri(baseUri + $"?barcode={Uri.EscapeDataString(input.Barcode)}&key={Uri.EscapeDataString(key)}");
        using var response = await httpClient.GetAsync(endpoint, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        if (!doc.RootElement.TryGetProperty("products", out var products) || products.ValueKind != JsonValueKind.Array)
            return Array.Empty<DiscIdentificationCandidate>();
        return products.EnumerateArray().Select(item =>
        {
            string? Read(string name) => item.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var title = Read("product_name");
            var id = Read("barcode_number") ?? input.Barcode!;
            return (title, id, brand: Read("brand"), category: Read("category"));
        }).Where(x => !string.IsNullOrWhiteSpace(x.title))
          .Select(x => new DiscIdentificationCandidate
          {
              ProviderId = settings.Id, ProviderName = settings.Name, ExternalId = x.id,
              Title = x.title!, ArtistOrDirector = x.brand, Confidence = 65,
              Detail = $"Barcode catalog result{(string.IsNullOrWhiteSpace(x.category) ? "" : " — " + x.category)}"
          }).ToArray();
    }
}
