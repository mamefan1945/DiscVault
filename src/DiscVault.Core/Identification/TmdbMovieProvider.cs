using System.Text.Json;

namespace DiscVault.Core.Identification;

/// <summary>TMDB movie lookup by a user-supplied title, with the API key resolved externally.</summary>
public sealed class TmdbMovieProvider(
    HttpClient httpClient,
    Func<string, CancellationToken, Task<string?>> resolveCredential) : IDiscIdentificationProvider
{
    public IdentificationProviderType ProviderType => IdentificationProviderType.Tmdb;

    public async Task<IReadOnlyList<DiscIdentificationCandidate>> IdentifyAsync(
        IdentificationProviderSettings settings, DiscIdentificationInput input,
        CancellationToken cancellationToken = default)
    {
        if (input.MediaType != DiscMediaType.DvdVideo || string.IsNullOrWhiteSpace(input.UserEnteredTitle))
            return Array.Empty<DiscIdentificationCandidate>();
        if (string.IsNullOrWhiteSpace(settings.CredentialReference))
            throw new InvalidOperationException("TMDB is enabled but no API key credential reference is configured.");

        var apiKey = await resolveCredential(settings.CredentialReference, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("The configured TMDB API key could not be resolved.");

        var baseUri = settings.ServiceUri ?? new Uri("https://api.themoviedb.org/3/");
        var endpoint = new Uri(baseUri,
            $"search/movie?query={Uri.EscapeDataString(input.UserEnteredTitle)}&api_key={Uri.EscapeDataString(apiKey)}");
        using var response = await httpClient.GetAsync(endpoint, cancellationToken).ConfigureAwait(false);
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
            var title = GetString(item, "title");
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(title))
                continue;
            var releaseDate = GetString(item, "release_date");
            int? year = releaseDate is { Length: >= 4 } && int.TryParse(releaseDate[..4], out var parsedYear)
                ? parsedYear : null;
            candidates.Add(new DiscIdentificationCandidate
            {
                ProviderId = settings.Id, ProviderName = settings.Name, ExternalId = id,
                Title = title, Year = year, Confidence = 75,
                Detail = GetString(item, "overview"),
                ResultUri = new Uri($"https://www.themoviedb.org/movie/{id}")
            });
        }
        return candidates;
    }

    private static string? GetString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;
}
