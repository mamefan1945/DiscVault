namespace DiscVault.Core.OpticalDisc;

public sealed record CdTrack(int Number, TimeSpan Start, TimeSpan Duration, bool IsDataTrack);

public static class CdTocParser
{
    private const int HeaderLength = 4;
    private const int DescriptorLength = 8;
    private const int FramesPerSecond = 75;
    private const byte LeadOutTrack = 0xAA;
    private const byte DataTrackControlBit = 0x04;

    /// <summary>Parses the MSF-format buffer returned by IOCTL_CDROM_READ_TOC.</summary>
    public static IReadOnlyList<CdTrack> Parse(ReadOnlySpan<byte> toc, int bytesReturned)
    {
        if (bytesReturned < HeaderLength || bytesReturned > toc.Length)
            throw new ArgumentOutOfRangeException(nameof(bytesReturned));

        var firstTrack = toc[2];
        var lastTrack = toc[3];
        if (firstTrack == 0 || lastTrack < firstTrack || lastTrack >= LeadOutTrack)
            throw new InvalidDataException("The CD table of contents has an invalid track range.");

        var trackCount = lastTrack - firstTrack + 1;
        var requiredLength = HeaderLength + (trackCount + 1) * DescriptorLength;
        if (bytesReturned < requiredLength)
            throw new InvalidDataException("The CD table of contents is incomplete.");

        var starts = new List<(int Number, int Frames, bool IsData)>(trackCount + 1);
        for (var i = 0; i <= trackCount; i++)
        {
            var offset = HeaderLength + i * DescriptorLength;
            var number = toc[offset + 2];
            var expectedNumber = i == trackCount ? LeadOutTrack : firstTrack + i;
            if (number != expectedNumber)
                throw new InvalidDataException("The CD table of contents contains an unexpected track descriptor.");

            // TRACK_DATA.Address is a 4-byte union. In MSF form its first
            // byte is reserved, followed by minute, second, and frame.
            var minute = toc[offset + 5];
            var second = toc[offset + 6];
            var frame = toc[offset + 7];
            if (second >= 60 || frame >= FramesPerSecond)
                throw new InvalidDataException("The CD table of contents contains an invalid MSF address.");

            var absoluteFrames = ((minute * 60) + second) * FramesPerSecond + frame;
            var isData = (toc[offset + 1] & DataTrackControlBit) != 0;
            if (starts.Count > 0 && absoluteFrames <= starts[^1].Frames)
                throw new InvalidDataException("The CD table of contents track positions are not increasing.");

            starts.Add((number, absoluteFrames, isData));
        }

        var tracks = new List<CdTrack>(trackCount);
        for (var i = 0; i < trackCount; i++)
        {
            var current = starts[i];
            var next = starts[i + 1];
            tracks.Add(new CdTrack(
                current.Number,
                TimeSpan.FromSeconds(current.Frames / (double)FramesPerSecond),
                TimeSpan.FromSeconds((next.Frames - current.Frames) / (double)FramesPerSecond),
                current.IsData));
        }

        return tracks;
    }
}
