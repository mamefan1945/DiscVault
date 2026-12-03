using System.Text.Json;

namespace DiscVault.Core.Identification;

/// <summary>DVD movie title lookup through the free-tier OMDb API.</summary>
public sealed class OmdbMovieProvider(
    HttpClient httpClient,
    Func<string, CancellationToken, Task<string?>> resolveCredential) : IDiscIdentificationProvider
{
    public IdentificationProviderType ProviderType => IdentificationProviderType.Omdb;

    public async Task<IReadOnlyList<DiscIdentificationCandidate>> IdentifyAsync(
        IdentificationProviderSettings settings, DiscIdentificationInput input,
        CancellationToken cancellationToken = default)
    {
        if (input.MediaType != DiscMediaType.DvdVideo || string.IsNullOrWhiteSpace(input.UserEnteredTitle))
            return Array.Empty<DiscIdentificationCandidate>();
        if (string.IsNullOrWhiteSpace(settings.CredentialReference))
            throw new InvalidOperationException("OMDb is enabled but no API key is configured.");
        var key = await resolveCredential(settings.CredentialReference, cancellationToken);
        if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("The OMDb API key could not be read.");
        var baseUri = settings.ServiceUri ?? new Uri("https://www.omdbapi.com/");
        var endpoint = new Uri(baseUri + $"?apikey={Uri.EscapeDataString(key)}&s={Uri.EscapeDataString(input.UserEnteredTitle)}&type=movie");
        using var response = await httpClient.GetAsync(endpoint, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        if (!doc.RootElement.TryGetProperty("Search", out var search) || search.ValueKind != JsonValueKind.Array)
        {
            var error = doc.RootElement.TryGetProperty("Error", out var errorValue) ? errorValue.GetString() : null;
            if (!string.IsNullOrWhiteSpace(error) && error != "Movie not found!")
                throw new HttpRequestException("OMDb: " + error);
            return Array.Empty<DiscIdentificationCandidate>();
        }
        return search.EnumerateArray().Select(item =>
        {
            var id = item.TryGetProperty("imdbID", out var idValue) ? idValue.GetString() : null;
            var title = item.TryGetProperty("Title", out var titleValue) ? titleValue.GetString() : null;
            var yearText = item.TryGetProperty("Year", out var yearValue) ? yearValue.GetString() : null;
            var yearMatch = yearText is not null ? System.Text.RegularExpressions.Regex.Match(yearText, @"\d{4}") : null;
            int? year = yearMatch?.Success == true && int.TryParse(yearMatch.Value, out var parsed) ? parsed : null;
            return (id, title, year);
        }).Where(x => !string.IsNullOrWhiteSpace(x.id) && !string.IsNullOrWhiteSpace(x.title))
          .Select(x => new DiscIdentificationCandidate
          {
              ProviderId = settings.Id, ProviderName = settings.Name, ExternalId = x.id!,
              Title = x.title!, Year = x.year, Confidence = 78,
              Detail = "OMDb movie search result",
              ResultUri = new Uri($"https://www.imdb.com/title/{x.id}/")
          }).ToArray();
    }
}
