using System.Text.Json;

namespace DiscVault.Core.Catalog;

public sealed record CatalogEntry
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Title { get; init; }
    public string? ArtistOrDirector { get; init; }
    public int? Year { get; init; }
    public required string MediaType { get; init; }
    public string? DiscId { get; init; }
    public string? Barcode { get; init; }
    public string? IdentificationProvider { get; init; }
    public string? MusicBrainzReleaseId { get; init; }
    public string? MusicBrainzArtistId { get; init; }
    public IReadOnlyList<CatalogTrackMetadata> Tracks { get; init; } = Array.Empty<CatalogTrackMetadata>();
    public DateTimeOffset AddedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}

public sealed record CatalogTrackMetadata
{
    public int Position { get; init; }
    public string? Title { get; init; }
    public string? RecordingId { get; init; }
    public string? ArtistId { get; init; }
}

/// <summary>
/// Small local JSON catalog. Every confirmation creates a distinct physical-copy entry;
/// identical discs are intentionally not deduplicated.
/// </summary>
public sealed class JsonCatalogStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _filePath;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public JsonCatalogStore(string? filePath = null)
    {
        _filePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DiscVault", "catalog.json");
    }

    public async Task<IReadOnlyList<CatalogEntry>> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_filePath))
                return Array.Empty<CatalogEntry>();
            await using var stream = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
            return await JsonSerializer.DeserializeAsync<List<CatalogEntry>>(stream, JsonOptions, cancellationToken)
                .ConfigureAwait(false) ?? new List<CatalogEntry>();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task AddAsync(CatalogEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (string.IsNullOrWhiteSpace(entry.Title))
            throw new ArgumentException("A catalog entry must have a title.", nameof(entry));

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entries = new List<CatalogEntry>();
            if (File.Exists(_filePath))
            {
                await using var existing = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                    4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
                entries = await JsonSerializer.DeserializeAsync<List<CatalogEntry>>(existing, JsonOptions, cancellationToken)
                    .ConfigureAwait(false) ?? new List<CatalogEntry>();
            }
            entries.Add(entry);
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            var temporaryPath = _filePath + ".tmp";
            await using (var output = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(output, entries, JsonOptions, cancellationToken).ConfigureAwait(false);
                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            File.Move(temporaryPath, _filePath, true);
        }
        finally
        {
            _gate.Release();
        }
    }
}
