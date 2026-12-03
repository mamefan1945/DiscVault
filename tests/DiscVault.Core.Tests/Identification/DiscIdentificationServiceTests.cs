using DiscVault.Core.Identification;

namespace DiscVault.Core.Tests.Identification;

public sealed class DiscIdentificationServiceTests
{
    [Fact]
    public async Task QueriesEveryEnabledProviderAndReturnsAllCandidates()
    {
        var musicBrainz = new FakeProvider(IdentificationProviderType.MusicBrainz, "MusicBrainz");
        var discogs = new FakeProvider(IdentificationProviderType.Discogs, "Discogs");
        var service = new DiscIdentificationService([musicBrainz, discogs]);

        var result = await service.IdentifyAsync(
        [
            new() { Id = "mb", Type = IdentificationProviderType.MusicBrainz, Name = "MusicBrainz", Enabled = true },
            new() { Id = "discogs", Type = IdentificationProviderType.Discogs, Name = "Discogs", Enabled = true },
            new() { Id = "barcode", Type = IdentificationProviderType.BarcodeLookup, Name = "Barcode", Enabled = false }
        ],
        new DiscIdentificationInput { MediaType = DiscMediaType.AudioCd, DiscId = "disc-id" });

        Assert.Equal(1, musicBrainz.CallCount);
        Assert.Equal(1, discogs.CallCount);
        Assert.Equal(2, result.Candidates.Count);
        Assert.Empty(result.ProviderFailures);
    }

    [Fact]
    public async Task ProviderFailureDoesNotDiscardOtherProviderResults()
    {
        var good = new FakeProvider(IdentificationProviderType.MusicBrainz, "MusicBrainz");
        var bad = new FakeProvider(IdentificationProviderType.Discogs, "Discogs", shouldFail: true);
        var service = new DiscIdentificationService([good, bad]);

        var result = await service.IdentifyAsync(
        [
            new() { Id = "mb", Type = IdentificationProviderType.MusicBrainz, Name = "MusicBrainz", Enabled = true },
            new() { Id = "discogs", Type = IdentificationProviderType.Discogs, Name = "Discogs", Enabled = true }
        ],
        new DiscIdentificationInput());

        Assert.Single(result.Candidates);
        Assert.Single(result.ProviderFailures);
        Assert.Equal("discogs", result.ProviderFailures[0].ProviderId);
    }

    [Fact]
    public async Task NoEnabledProvidersReturnsEmptyResult()
    {
        var service = new DiscIdentificationService([]);
        var result = await service.IdentifyAsync(
            [new() { Id = "mb", Type = IdentificationProviderType.MusicBrainz, Name = "MusicBrainz", Enabled = false }],
            new DiscIdentificationInput());

        Assert.Empty(result.Candidates);
        Assert.Empty(result.ProviderFailures);
    }

    private sealed class FakeProvider(
        IdentificationProviderType providerType,
        string providerName,
        bool shouldFail = false) : IDiscIdentificationProvider
    {
        public IdentificationProviderType ProviderType { get; } = providerType;
        public int CallCount { get; private set; }

        public Task<IReadOnlyList<DiscIdentificationCandidate>> IdentifyAsync(
            IdentificationProviderSettings settings,
            DiscIdentificationInput input,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            if (shouldFail)
                throw new InvalidOperationException("Service unavailable.");

            return Task.FromResult<IReadOnlyList<DiscIdentificationCandidate>>(
            [
                new()
                {
                    ProviderId = settings.Id,
                    ProviderName = providerName,
                    ExternalId = $"{settings.Id}-result",
                    Title = "Test album",
                    Confidence = 90
                }
            ]);
        }
    }
}
