using System.Net.Http.Headers;
using System.Text.Json;

namespace DiscVault.Core.Identification;

/// <summary>Independent Discogs release lookup. A personal Discogs token is optional configuration.</summary>
public sealed class DiscogsBarcodeProvider(HttpClient httpClient, string? personalAccessToken = null)
    : IDiscIdentificationProvider
{
    public string Name => "Discogs";

    public async Task<IReadOnlyList<DiscCandidate>> IdentifyAsync(
        DiscIdentificationRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Barcode) || string.IsNullOrWhiteSpace(personalAccessToken))
            return Array.Empty<DiscCandidate>();

        using var message = new HttpRequestMessage(HttpMethod.Get,
            $"https://api.discogs.com/database/search?type=release&barcode={Uri.EscapeDataString(request.Barcode)}&per_page=20");
        message.Headers.UserAgent.ParseAdd("DiscVault/0.1.0");
        message.Headers.Authorization = new AuthenticationHeaderValue("Discogs", $"token={personalAccessToken}");
        using var response = await httpClient.SendAsync(message, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!document.RootElement.TryGetProperty("results", out var results) ||
            results.ValueKind != JsonValueKind.Array)
            return Array.Empty<DiscCandidate>();

        var candidates = new List<DiscCandidate>();
        foreach (var item in results.EnumerateArray())
        {
            var id = item.TryGetProperty("id", out var idValue) ? idValue.ToString() : null;
            var title = item.TryGetProperty("title", out var titleValue) ? titleValue.GetString() : null;
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(title))
                continue;
            var year = item.TryGetProperty("year", out var yearValue) ? yearValue.ToString() : null;
            var uri = item.TryGetProperty("uri", out var uriValue) ? uriValue.GetString() : null;
            candidates.Add(new DiscCandidate(Name, id, title, null, year, uri,
                $"Barcode {request.Barcode}"));
        }
        return candidates;
    }
}
