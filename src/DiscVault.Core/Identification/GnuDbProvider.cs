using System.Net;
using System.Text;
using DiscVault.Core.Identification;

namespace DiscVault.Core.Identification;

/// <summary>CDDB-compatible lookup against the free gnudb service.</summary>
public sealed class GnuDbProvider(HttpClient httpClient) : IDiscIdentificationProvider
{
    public IdentificationProviderType ProviderType => IdentificationProviderType.GnuDb;

    public async Task<IReadOnlyList<DiscIdentificationCandidate>> IdentifyAsync(
        IdentificationProviderSettings settings, DiscIdentificationInput input,
        CancellationToken cancellationToken = default)
    {
        if (input.MediaType != DiscMediaType.AudioCd || string.IsNullOrWhiteSpace(input.MusicBrainzToc))
            return Array.Empty<DiscIdentificationCandidate>();

        var toc = input.MusicBrainzToc.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (toc.Length < 4 || !int.TryParse(toc[0], out var first) ||
            !int.TryParse(toc[1], out var last) || !int.TryParse(toc[2], out var leadOut) ||
            last < first || last - first + 1 > 99 || toc.Length < last - first + 4)
            return Array.Empty<DiscIdentificationCandidate>();

        var offsets = new List<int>();
        for (var i = 0; i <= last - first; i++)
        {
            if (!int.TryParse(toc[i + 3], out var frameOffset)) return Array.Empty<DiscIdentificationCandidate>();
            offsets.Add(frameOffset / 75 + 150);
        }
        var totalSeconds = leadOut / 75;
        var checksum = offsets.Sum(offset => DigitSum(offset / 75)) % 0xFF;
        var discId = ((checksum << 24) | (totalSeconds << 8) | offsets.Count).ToString("x8");
        var hello = "discVault localhost DiscVault 0.1.0";
        var baseUri = settings.ServiceUri ?? new Uri("https://gnudb.gnudb.org/~cddb/cddb.cgi");
        var query = $"cmd=cddb+query+{discId}+{offsets.Count}+{string.Join("+", offsets)}+{totalSeconds}" +
                    $"&hello={Uri.EscapeDataString(hello)}&proto=6";
        using var response = await httpClient.GetAsync(new Uri(baseUri + "?" + query), cancellationToken);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var lines = body.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0 || !(lines[0].StartsWith("200 ") || lines[0].StartsWith("210 ") || lines[0].StartsWith("211 ")))
            return Array.Empty<DiscIdentificationCandidate>();

        var matches = lines.Skip(1).TakeWhile(line => line != ".")
            .Select(line => line.Split(' ', 3))
            .Where(parts => parts.Length == 3)
            .Select(parts => (Category: parts[0], Id: parts[1], Title: parts[2])).ToArray();
        var results = new List<DiscIdentificationCandidate>();
        foreach (var match in matches)
        {
            var readQuery = $"cmd=cddb+read+{Uri.EscapeDataString(match.Category)}+{match.Id}" +
                            $"&hello={Uri.EscapeDataString(hello)}&proto=6";
            using var readResponse = await httpClient.GetAsync(new Uri(baseUri + "?" + readQuery), cancellationToken);
            if (!readResponse.IsSuccessStatusCode) continue;
            var entry = await readResponse.Content.ReadAsStringAsync(cancellationToken);
            var title = Field(entry, "DTITLE");
            if (string.IsNullOrWhiteSpace(title)) title = match.Title;
            var split = title.IndexOf(" / ", StringComparison.Ordinal);
            var artist = split > 0 ? title[..split] : null;
            var album = split > 0 ? title[(split + 3)..] : title;
            var yearText = Field(entry, "DYEAR");
            int? year = int.TryParse(yearText, out var y) ? y : null;
            results.Add(new DiscIdentificationCandidate
            {
                ProviderId = settings.Id, ProviderName = settings.Name,
                ExternalId = match.Id, Title = album, ArtistOrDirector = artist,
                Year = year, Confidence = 82,
                Detail = $"gnudb CDDB match ({match.Category}); track titles: {Enumerable.Range(0, 99).Select(i => Field(entry, $"TTITLE{i}")).TakeWhile(v => !string.IsNullOrWhiteSpace(v)).Count()}"
            });
        }
        return results;
    }

    private static int DigitSum(int value)
    {
        var sum = 0;
        while (value > 0) { sum += value % 10; value /= 10; }
        return sum;
    }

    private static string? Field(string text, string name)
    {
        var value = new StringBuilder();
        var collecting = false;
        foreach (var line in text.Replace("\r", "").Split('\n'))
        {
            if (line.StartsWith(name + "=", StringComparison.Ordinal)) { value.Append(line[(name.Length + 1)..]); collecting = true; }
            else if (collecting && line.StartsWith(name + "+", StringComparison.Ordinal)) value.Append(line[(name.Length + 1)..]);
            else if (collecting) break;
        }
        return value.ToString().Trim();
    }
}
