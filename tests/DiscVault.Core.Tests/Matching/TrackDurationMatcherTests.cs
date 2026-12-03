using DiscVault.Core.Matching;

namespace DiscVault.Core.Tests.Matching;

public sealed class TrackDurationMatcherTests
{
    [Fact]
    public void ExactDurations_ReturnPerfectScore()
    {
        var tracks = new[] {  TimeSpan.FromSeconds(185), TimeSpan.FromSeconds(242), TimeSpan.FromSeconds(199) };

        Assert.Equal(100, TrackDurationMatcher.Score(tracks, tracks));
    }

    [Fact]
    public void SmallDurationOffsets_AreAccepted()
    {
        var disc = new[] { TimeSpan.FromSeconds(185), TimeSpan.FromSeconds(242), TimeSpan.FromSeconds(199) };
        var files = new[] { TimeSpan.FromSeconds(187), TimeSpan.FromSeconds(240), TimeSpan.FromSeconds(200) };

        Assert.InRange(TrackDurationMatcher.Score(disc, files), 0, 100);
        Assert.True(TrackDurationMatcher.Score(disc, files) > 50);
    }

    [Fact]
    public void DifferentTrackCount_IsNotAMatch()
    {
        var disc = new[] { TimeSpan.FromSeconds(185), TimeSpan.FromSeconds(242) };
        var files = new[] { TimeSpan.FromSeconds(185) };

        Assert.Equal(0, TrackDurationMatcher.Score(disc, files));
    }

    [Fact]
    public void OneTrackOutsideTolerance_RejectsCandidate()
    {
        var disc = new[] { TimeSpan.FromSeconds(185), TimeSpan.FromSeconds(242) };
        var files = new[] { TimeSpan.FromSeconds(185), TimeSpan.FromSeconds(250) };

        Assert.Equal(0, TrackDurationMatcher.Score(disc, files));
    }

    [Fact]
    public void EmptyDisc_IsNotAMatch()
    {
        Assert.Equal(0, TrackDurationMatcher.Score(Array.Empty<TimeSpan>(), Array.Empty<TimeSpan>()));
    }
}