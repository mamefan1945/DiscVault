using DiscVault.Core.Sources;

namespace DiscVault.Core.Tests.Sources;

public sealed class CollectionSourceMatcherTests
{
    [Fact]
    public async Task OnlyEnabledConfiguredProvidersAreQueried()
    {
        var plex = new FakeProvider(CollectionSourceType.Plex);
        var jellyfin = new FakeProvider(CollectionSourceType.Jellyfin);
        var matcher = new CollectionSourceMatcher([plex, jellyfin]);

        await matcher.FindMatchesAsync(
        [
            new() { Id = "plex-home", Type = CollectionSourceType.Plex, Name = "Plex", Enabled = true },
            new() { Id = "jellyfin-home", Type = CollectionSourceType.Jellyfin, Name = "Jellyfin", Enabled = false },
            new() { Id = "subsonic-home", Type = CollectionSourceType.Subsonic, Name = "Subsonic", Enabled = true }
        ],
        new DiscFingerprint());

        Assert.Equal(1, plex.CallCount);
        Assert.Equal(0, jellyfin.CallCount);
    }

    [Fact]
    public async Task FilesystemSourceCanBeConfiguredWithoutServerUrl()
    {
        var fileSystem = new FakeProvider(CollectionSourceType.FileSystem);
        var matcher = new CollectionSourceMatcher([fileSystem]);

        await matcher.FindMatchesAsync(
        [
            new()
            {
                Id = "music-drive",
                Type = CollectionSourceType.FileSystem,
                Name = "Music archive",
                Enabled = true,
                FileSystemRoots = [@"D:\Music", @"E:\FLAC"],
                FileSystemScanMode = FileSystemScanMode.OnDemand
            }
        ],
        new DiscFingerprint());

        Assert.Equal(1, fileSystem.CallCount);
    }

    [Fact]
    public async Task DuplicateEnabledSourceIdsAreRejected()
    {
        var matcher = new CollectionSourceMatcher([new FakeProvider(CollectionSourceType.Plex)]);
        var sources = new[]
        {
            new CollectionSourceSettings { Id = "same", Type = CollectionSourceType.Plex, Name = "One", Enabled = true },
            new CollectionSourceSettings { Id = "SAME", Type = CollectionSourceType.Plex, Name = "Two", Enabled = true }
        };

        await Assert.ThrowsAsync<ArgumentException>(() =>
            matcher.FindMatchesAsync(sources, new DiscFingerprint()));
    }

    private sealed class FakeProvider(CollectionSourceType sourceType) : ICollectionSourceProvider
    {
        public CollectionSourceType SourceType { get; } = sourceType;
        public int CallCount { get; private set; }

        public Task<IReadOnlyList<CollectionMatch>> FindMatchesAsync(
            CollectionSourceSettings settings,
            DiscFingerprint disc,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult<IReadOnlyList<CollectionMatch>>([]);
        }
    }
}
