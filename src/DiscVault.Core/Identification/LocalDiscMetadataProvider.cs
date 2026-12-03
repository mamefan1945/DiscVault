namespace DiscVault.Core.Identification;

/// <summary>
/// Extracts identification evidence already present on the physical disc. This
/// provider deliberately treats a DVD volume label as a weak title hint, never
/// as a confirmed movie identity.
/// </summary>
public sealed class LocalDiscMetadataProvider : IDiscIdentificationProvider
{
    public IdentificationProviderType ProviderType => IdentificationProviderType.LocalDiscMetadata;

    public Task<IReadOnlyList<DiscIdentificationCandidate>> IdentifyAsync(
        IdentificationProviderSettings settings,
        DiscIdentificationInput input,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (input.MediaType != DiscMediaType.DvdVideo ||
            string.IsNullOrWhiteSpace(input.VolumeLabel))
            return Task.FromResult<IReadOnlyList<DiscIdentificationCandidate>>(
                Array.Empty<DiscIdentificationCandidate>());

        var title = NormalizeVolumeLabel(input.VolumeLabel);
        if (string.IsNullOrWhiteSpace(title))
            return Task.FromResult<IReadOnlyList<DiscIdentificationCandidate>>(
                Array.Empty<DiscIdentificationCandidate>());

        IReadOnlyList<DiscIdentificationCandidate> candidates =
        [
            new DiscIdentificationCandidate
            {
                ProviderId = settings.Id,
                ProviderName = settings.Name,
                ExternalId = input.VolumeLabel,
                Title = title,
                Confidence = 30,
                Detail = $"Local disc metadata only — volume label: {input.VolumeLabel}. Confirm against an online catalog before saving."
            }
        ];
        return Task.FromResult(candidates);
    }

    private static string NormalizeVolumeLabel(string value)
    {
        var title = value.Trim().Replace('_', ' ').Replace('.', ' ');
        while (title.Contains("  ", StringComparison.Ordinal))
            title = title.Replace("  ", " ", StringComparison.Ordinal);
        return title;
    }
}
