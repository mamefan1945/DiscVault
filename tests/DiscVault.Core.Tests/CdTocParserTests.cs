using DiscVault.Core.OpticalDisc;

namespace DiscVault.Core.Tests;

public class CdTocParserTests
{
    [Fact]
    public void ParsesTrackNumbersStartTimesDurationsAndDataFlags()
    {
        var toc = new byte[20];
        toc[2] = 1;
        toc[3] = 1;
        WriteDescriptor(toc, 4, 1, 0x00, 0, 2, 0);
        WriteDescriptor(toc, 12, 0xAA, 0x00, 3, 2, 0);

        var tracks = CdTocParser.Parse(toc, toc.Length);

        Assert.Single(tracks);
        Assert.Equal(1, tracks[0].Number);
        Assert.Equal(TimeSpan.FromSeconds(2), tracks[0].Start);
        Assert.Equal(TimeSpan.FromSeconds(180), tracks[0].Duration);
        Assert.False(tracks[0].IsDataTrack);
    }

    [Fact]
    public void IdentifiesDataTracks()
    {
        var toc = new byte[20];
        toc[2] = 1;
        toc[3] = 1;
        WriteDescriptor(toc, 4, 1, 0x04, 0, 0, 0);
        WriteDescriptor(toc, 12, 0xAA, 0x00, 4, 0, 0);

        Assert.True(CdTocParser.Parse(toc, toc.Length)[0].IsDataTrack);
    }

    [Fact]
    public void RejectsIncompleteToc()
    {
        var toc = new byte[20];
        toc[2] = 1;
        toc[3] = 1;

        Assert.Throws<InvalidDataException>(() => CdTocParser.Parse(toc, 12));
    }

    private static void WriteDescriptor(byte[] buffer, int offset, byte number, byte control,
        byte minute, byte second, byte frame)
    {
        buffer[offset + 1] = control;
        buffer[offset + 2] = number;
        buffer[offset + 4] = 0; // Reserved byte in TRACK_DATA.Address.Msf.
        buffer[offset + 5] = minute;
        buffer[offset + 6] = second;
        buffer[offset + 7] = frame;
    }
}
