using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace DiscVault.Core.Identification;

/// <summary>MusicBrainz CD lookup by the standards-based Disc ID.</summary>
public sealed class MusicBrainzProvider(HttpClient httpClient) : IDiscIdentificationProvider
{
    private static readonly SemaphoreSlim RateLimit = new(1, 1);
    private static DateTimeOffset _lastRequestUtc;
    public string Name => "MusicBrainz";

    public async Task<IReadOnlyList<DiscCandidate>> IdentifyAsync(
        DiscIdentificationRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.MusicBrainzDiscId))
            return Array.Empty<DiscCandidate>();

        await RateLimit.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var wait = TimeSpan.FromSeconds(1.1) - (DateTimeOffset.UtcNow - _lastRequestUtc);
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, cancellationToken).ConfigureAwait(false);

            using var message = new HttpRequestMessage(HttpMethod.Get,
                $"https://musicbrainz.org/ws/2/discid/{Uri.EscapeDataString(request.MusicBrainzDiscId)}?fmt=json&inc=artists+recordings");
            message.Headers.UserAgent.ParseAdd("DiscVault/0.1.0 (https://github.com/mamefan1945/DiscVault)");
            using var response = await httpClient.SendAsync(message, cancellationToken).ConfigureAwait(false);
            _lastRequestUtc = DateTimeOffset.UtcNow;

            if (response.StatusCode == HttpStatusCode.NotFound)
                return Array.Empty<DiscCandidate>();
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!document.RootElement.TryGetProperty("releases", out var releases) ||
                releases.ValueKind != JsonValueKind.Array)
                return Array.Empty<DiscCandidate>();

            var results = new List<DiscCandidate>();
            foreach (var release in releases.EnumerateArray())
            {
                var id = GetString(release, "id");
                var title = GetString(release, "title");
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(title))
                    continue;

                var artist = ReadArtist(release);
                var date = GetString(release, "date");
                results.Add(new DiscCandidate(Name, id, title, artist,
                    date is { Length: >= 4 } ? date[..4] : date,
                    $"https://musicbrainz.org/release/{id}", "CD table of contents / MusicBrainz Disc ID"));
            }
            return results;
        }
        finally
        {
            RateLimit.Release();
        }
    }

    private static string? GetString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    private static string? ReadArtist(JsonElement release)
    {
        if (!release.TryGetProperty("artist-credit", out var credits) || credits.ValueKind != JsonValueKind.Array)
            return null;
        var names = new List<string>();
        foreach (var credit in credits.EnumerateArray())
        {
            if (GetString(credit, "name") is { Length: > 0 } creditedName)
                names.Add(creditedName);
            else if (credit.TryGetProperty("artist", out var artist) && GetString(artist, "name") is { } artistName)
                names.Add(artistName);
        }
        return names.Count == 0 ? null : string.Join("", names);
    }
}
