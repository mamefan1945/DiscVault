namespace DiscVault.Core.Matching;

/// <summary>
/// Compares a physical disc's track durations with a candidate album's track durations.
/// CD table-of-contents durations are commonly whole-second values, while media-library
/// durations may include encoder padding or small mastering/read offsets.
/// </summary>
public static class TrackDurationMatcher
{
    /// <summary>
    /// Scores a candidate from 0 to 100. A track-count mismatch is not considered a match.
    /// The default tolerance is deliberately conservative for CD TOC versus file durations.
    /// </summary>
    public static int Score(
        IReadOnlyList<TimeSpan> discTracks,
        IReadOnlyList<TimeSpan> candidateTracks,
        TimeSpan? perTrackTolerance = null)
    {
        ArgumentNullException.ThrowIfNull(discTracks);
        ArgumentNullException.ThrowIfNull(candidateTracks);

        if (discTracks.Count == 0 || discTracks.Count != candidateTracks.Count)
            return 0;

        var tolerance = perTrackTolerance ?? TimeSpan.FromSeconds(4);
        if (tolerance < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(perTrackTolerance));

        var totalError = 0d;
        for (var i = 0; i < discTracks.Count; i++)
        {
            var error = Math.Abs((discTracks[i] - candidateTracks[i]).TotalSeconds);
            if (error > tolerance.TotalSeconds)
                return 0;

            totalError += error;
        }

        if (tolerance == TimeSpan.Zero)
            return totalError == 0 ? 100 : 0;

        var averageError = totalError / discTracks.Count;
        return Math.Clamp((int)Math.Round(100d * (1d - averageError / tolerance.TotalSeconds)), 0, 100);
    }
}