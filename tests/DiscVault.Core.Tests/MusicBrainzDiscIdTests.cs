using DiscVault.Core.Identification;
using DiscVault.Core.OpticalDisc;

namespace DiscVault.Core.Tests;

public sealed class MusicBrainzDiscIdTests
{
    [Fact]
    public void CreatesStableMusicBrainzDiscIdFromToc()
    {
        var tracks = new[]
        {
            new CdTrack(1, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(180), false),
            new CdTrack(2, TimeSpan.FromSeconds(182), TimeSpan.FromSeconds(200), false)
        };

        var first = MusicBrainzDiscId.Create(tracks);
        var second = MusicBrainzDiscId.Create(tracks);

        Assert.Equal(28, first.Length);
        Assert.Equal(first, second);
        Assert.DoesNotContain("+", first);
        Assert.DoesNotContain("/", first);
    }

    [Fact]
    public void RejectsNonContiguousTrackNumbers()
    {
        var tracks = new[]
        {
            new CdTrack(1, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(180), false),
            new CdTrack(3, TimeSpan.FromSeconds(182), TimeSpan.FromSeconds(200), false)
        };

        Assert.Throws<ArgumentException>(() => MusicBrainzDiscId.Create(tracks));
    }
}
