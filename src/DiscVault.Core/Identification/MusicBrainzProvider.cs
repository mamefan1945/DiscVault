using System.Net;
using System.Text.Json;

namespace DiscVault.Core.Identification;

/// <summary>MusicBrainz CD lookup by the standards-based Disc ID.</summary>
public sealed class MusicBrainzProvider(HttpClient httpClient) : IDiscIdentificationProvider
{
    private static readonly SemaphoreSlim RateLimit = new(1, 1);
    private static DateTimeOffset _lastRequestUtc;
    public IdentificationProviderType ProviderType => IdentificationProviderType.MusicBrainz;

    public async Task<IReadOnlyList<DiscIdentificationCandidate>> IdentifyAsync(
        IdentificationProviderSettings settings, DiscIdentificationInput input,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(input.DiscId))
            return Array.Empty<DiscIdentificationCandidate>();

        await RateLimit.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var wait = TimeSpan.FromSeconds(1.1) - (DateTimeOffset.UtcNow - _lastRequestUtc);
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, cancellationToken).ConfigureAwait(false);

            var baseUri = settings.ServiceUri ?? new Uri("https://musicbrainz.org/");
            var tocQuery = string.IsNullOrWhiteSpace(input.MusicBrainzToc)
                ? ""
                : $"&toc={Uri.EscapeDataString(input.MusicBrainzToc)}&cdstubs=no";
            var endpoint = new Uri(baseUri,
                $"ws/2/discid/{Uri.EscapeDataString(input.DiscId)}?fmt=json&inc=artists+recordings{tocQuery}");
            var response = await SendWithRetryAsync(httpClient, endpoint, baseUri, cancellationToken)
                .ConfigureAwait(false);

            using (response)
            {
                _lastRequestUtc = DateTimeOffset.UtcNow;
                if (response.StatusCode == HttpStatusCode.NotFound)
                    return Array.Empty<DiscIdentificationCandidate>();
                if ((int)response.StatusCode == 429 || response.StatusCode == HttpStatusCode.ServiceUnavailable)
                {
                    var retry = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(3);
                    throw new HttpRequestException($"MusicBrainz is rate-limiting or temporarily unavailable (HTTP {(int)response.StatusCode}). Retry after {retry.TotalSeconds:0} seconds.");
                }
                if (!response.IsSuccessStatusCode)
                    throw new HttpRequestException($"MusicBrainz returned HTTP {(int)response.StatusCode} ({response.ReasonPhrase}).");


                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
                if (!document.RootElement.TryGetProperty("releases", out var releases) ||
                    releases.ValueKind != JsonValueKind.Array)
                    return Array.Empty<DiscIdentificationCandidate>();

                var results = new List<DiscIdentificationCandidate>();
                foreach (var release in releases.EnumerateArray())
                {
                    var id = GetString(release, "id");
                    var title = GetString(release, "title");
                    if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(title))
                        continue;
                    var date = GetString(release, "date");
                    int? year = date is { Length: >= 4 } && int.TryParse(date[..4], out var parsedYear)
                        ? parsedYear : null;
                    results.Add(new DiscIdentificationCandidate
                    {
                        ProviderId = settings.Id, ProviderName = settings.Name, ExternalId = id,
                        Title = title, ArtistOrDirector = ReadArtist(release), MusicBrainzArtistId = ReadArtistId(release), Tracks = ReadTracks(release), Year = year,
                        Confidence = 95, Detail = "Matched using exact MusicBrainz Disc ID or fuzzy CD table-of-contents lookup",
                        ResultUri = new Uri($"https://musicbrainz.org/release/{id}")
                    });
                }
                return results;
            }
        }
        finally
        {
            RateLimit.Release();
        }
    }

    private static async Task<HttpResponseMessage> SendWithRetryAsync(
        HttpClient client, Uri endpoint, Uri baseUri, CancellationToken cancellationToken)
    {
        const int maxAttempts = 3;
        for (var attempt = 1; ; attempt++)
        {
            using var message = new HttpRequestMessage(HttpMethod.Get, endpoint);
            message.Headers.UserAgent.ParseAdd("DiscVault/0.1.0 (https://github.com/mamefan1945/DiscVault)");
            HttpResponseMessage response;
            try
            {
                response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                var detail = ex.InnerException?.Message;
                throw new HttpRequestException(
                    $"Could not reach MusicBrainz at {baseUri.Host}. Check internet access, DNS, firewall/proxy, and TLS settings." +
                    (string.IsNullOrWhiteSpace(detail) ? "" : $" Network detail: {detail}"), ex);
            }
            catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"MusicBrainz did not respond within the request timeout ({client.Timeout}).", ex);
            }

            if (response.StatusCode != HttpStatusCode.ServiceUnavailable && (int)response.StatusCode != 429)
                return response;

            if (attempt >= maxAttempts)
            {
                var status = (int)response.StatusCode;
                var reason = response.ReasonPhrase;
                response.Dispose();
                throw new HttpRequestException(
                    $"MusicBrainz is temporarily unavailable (HTTP {status} {reason}). Disc data is intact; try identification again later.");
            }

            var delay = GetRetryDelay(response, attempt);
            response.Dispose();
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        }
    }

    private static TimeSpan GetRetryDelay(HttpResponseMessage response, int attempt)
    {
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter?.Delta is { } delta)
            return TimeSpan.FromSeconds(Math.Clamp(delta.TotalSeconds, 1, 30));
        if (retryAfter?.Date is { } date)
            return TimeSpan.FromSeconds(Math.Clamp((date - DateTimeOffset.UtcNow).TotalSeconds, 1, 30));
        return TimeSpan.FromSeconds(attempt == 1 ? 2 : 5);
    }

    private static string? GetString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    private static string? ReadArtistId(JsonElement release)
    {
        if (!release.TryGetProperty("artist-credit", out var credits) || credits.ValueKind != JsonValueKind.Array)
            return null;
        foreach (var credit in credits.EnumerateArray())
            if (credit.TryGetProperty("artist", out var artist) && GetString(artist, "id") is { Length: > 0 } id)
                return id;
        return null;
    }

    private static IReadOnlyList<MusicBrainzTrack> ReadTracks(JsonElement release)
    {
        var tracks = new List<MusicBrainzTrack>();
        if (!release.TryGetProperty("media", out var media) || media.ValueKind != JsonValueKind.Array)
            return tracks;
        foreach (var medium in media.EnumerateArray())
        {
            if (!medium.TryGetProperty("tracks", out var items) || items.ValueKind != JsonValueKind.Array)
                continue;
            foreach (var item in items.EnumerateArray())
            {
                var positionText = GetString(item, "position");
                var position = item.TryGetProperty("position", out var pos) && pos.TryGetInt32(out var parsed)
                    ? parsed : int.TryParse(positionText, out parsed) ? parsed : tracks.Count + 1;
                if (!item.TryGetProperty("recording", out var recording))
                    recording = item;
                tracks.Add(new MusicBrainzTrack
                {
                    Position = position,
                    Title = GetString(recording, "title") ?? GetString(item, "title"),
                    RecordingId = GetString(recording, "id"),
                    ArtistId = ReadArtistId(recording)
                });
            }
        }
        return tracks.OrderBy(track => track.Position).ToArray();
    }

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
