using System.Net.Http.Headers;
using System.Text.Json;

namespace DiscVault.Core.Identification;

/// <summary>AcoustID lookup for a Chromaprint fingerprint supplied by a local fingerprinting stage.</summary>
public sealed class AcoustIdProvider(
    HttpClient httpClient,
    Func<string, CancellationToken, Task<string?>> resolveCredential) : IDiscIdentificationProvider
{
    public IdentificationProviderType ProviderType => IdentificationProviderType.AcoustId;

    public async Task<IReadOnlyList<DiscIdentificationCandidate>> IdentifyAsync(
        IdentificationProviderSettings settings, DiscIdentificationInput input,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(input.AcoustIdFingerprint) || input.AcoustIdDurationSeconds <= 0)
            return Array.Empty<DiscIdentificationCandidate>();
        if (string.IsNullOrWhiteSpace(settings.CredentialReference))
            throw new InvalidOperationException("AcoustID requires an application API key in Settings.");
        var key = await resolveCredential(settings.CredentialReference, cancellationToken);
        if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("The AcoustID API key could not be read.");
        using var request = new HttpRequestMessage(HttpMethod.Post, settings.ServiceUri ?? new Uri("https://api.acoustid.org/v2/lookup"));
        request.Headers.Add("Acoustid-App-Key", key);
        request.Content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["format"] = "json", ["duration"] = input.AcoustIdDurationSeconds.ToString(),
            ["fingerprint"] = input.AcoustIdFingerprint, ["meta"] = "recordings+releasegroups"
        });
        using var response = await httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            return Array.Empty<DiscIdentificationCandidate>();
        var candidates = new List<DiscIdentificationCandidate>();
        foreach (var result in results.EnumerateArray())
        {
            var score = result.TryGetProperty("score", out var scoreValue) && scoreValue.TryGetDouble(out var s) ? s : 0;
            if (!result.TryGetProperty("recordings", out var recordings) || recordings.ValueKind != JsonValueKind.Array) continue;
            foreach (var recording in recordings.EnumerateArray())
            {
                var title = recording.TryGetProperty("title", out var titleValue) ? titleValue.GetString() : null;
                if (string.IsNullOrWhiteSpace(title)) continue;
                var artist = recording.TryGetProperty("artists", out var artists) && artists.ValueKind == JsonValueKind.Array
                    ? string.Join(", ", artists.EnumerateArray().Select(a => a.TryGetProperty("name", out var n) ? n.GetString() : null).Where(n => !string.IsNullOrWhiteSpace(n)))
                    : null;
                candidates.Add(new DiscIdentificationCandidate
                {
                    ProviderId = settings.Id, ProviderName = settings.Name,
                    ExternalId = recording.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "",
                    Title = title, ArtistOrDirector = artist,
                    Confidence = (int)Math.Round(score * 100),
                    Detail = $"AcoustID audio fingerprint score {score:P0}"
                });
            }
        }
        return candidates;
    }
}
