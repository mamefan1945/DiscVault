using System.Security.Cryptography;
using System.Text;
using DiscVault.Core.OpticalDisc;

namespace DiscVault.Core.Identification;

/// <summary>Builds the MusicBrainz Disc ID from the CD TOC read by Windows.</summary>
public static class MusicBrainzDiscId
{
    private const int FramesPerSecond = 75;
    private const int LeadInFrames = 150;

    public static string Create(IReadOnlyList<CdTrack> tracks)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        if (tracks.Count is < 1 or > 99)
            throw new ArgumentOutOfRangeException(nameof(tracks), "A CD must contain between 1 and 99 tracks.");

        var ordered = tracks.OrderBy(track => track.Number).ToArray();
        for (var i = 0; i < ordered.Length; i++)
        {
            if (ordered[i].Number != i + 1)
                throw new ArgumentException("Track numbers must be contiguous and start at one.", nameof(tracks));
        }

        var offsets = ordered.Select(track => ToLba(track.Start)).ToArray();
        var leadOut = ToLba(ordered[^1].Start + ordered[^1].Duration);
        if (offsets[0] < 0 || leadOut <= offsets[^1])
            throw new ArgumentException("The supplied track positions do not form a valid CD TOC.", nameof(tracks));

        var toc = new StringBuilder(804);
        toc.Append(1.ToString("X2"));
        toc.Append(ordered.Length.ToString("X2"));
        toc.Append(leadOut.ToString("X8"));
        for (var i = 0; i < 99; i++)
            toc.Append((i < offsets.Length ? offsets[i] : 0).ToString("X8"));

        var digest = SHA1.HashData(Encoding.ASCII.GetBytes(toc.ToString()));
        return Convert.ToBase64String(digest)
            .Replace('+', '.')
            .Replace('/', '_')
            [..28];
    }


    /// <summary>Builds the MusicBrainz fuzzy-lookup TOC: first track, last track,
    /// lead-out frame offset, then each track's absolute frame offset.</summary>
    public static string CreateToc(IReadOnlyList<CdTrack> tracks)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        if (tracks.Count is < 1 or > 99)
            throw new ArgumentOutOfRangeException(nameof(tracks), "A CD must contain between 1 and 99 tracks.");

        var ordered = tracks.OrderBy(track => track.Number).ToArray();
        for (var i = 0; i < ordered.Length; i++)
        {
            if (ordered[i].Number != i + 1)
                throw new ArgumentException("Track numbers must be contiguous and start at one.", nameof(tracks));
        }

        var offsets = ordered.Select(track => checked((int)Math.Round(
            track.Start.TotalSeconds * FramesPerSecond, MidpointRounding.AwayFromZero))).ToArray();
        var leadOut = checked((int)Math.Round(
            (ordered[^1].Start + ordered[^1].Duration).TotalSeconds * FramesPerSecond,
            MidpointRounding.AwayFromZero));
        if (offsets[0] < LeadInFrames || leadOut <= offsets[^1])
            throw new ArgumentException("The supplied track positions do not form a valid CD TOC.", nameof(tracks));

        return string.Join(" ", new[] { "1", ordered.Length.ToString(), leadOut.ToString() }
            .Concat(offsets.Select(offset => offset.ToString())));
    }

    private static int ToLba(TimeSpan position)
        => checked((int)Math.Round(position.TotalSeconds * FramesPerSecond, MidpointRounding.AwayFromZero) - LeadInFrames);
}
