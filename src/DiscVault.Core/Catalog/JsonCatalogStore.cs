using System.Text.Json;
using System.Text.Json.Serialization;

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
    [JsonIgnore]
    public string DisplayLabel => $"{Title}{(string.IsNullOrWhiteSpace(ArtistOrDirector) ? "" : $" — {ArtistOrDirector}")}{(Year is null ? "" : $" ({Year})")}  ·  {MediaType}";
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

    public async Task UpdateAsync(CatalogEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Id == Guid.Empty)
            throw new ArgumentException("A catalog entry must have an ID.", nameof(entry));
        if (string.IsNullOrWhiteSpace(entry.Title))
            throw new ArgumentException("A catalog entry must have a title.", nameof(entry));

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entries = await ReadEntriesAsync(cancellationToken).ConfigureAwait(false);
            var index = entries.FindIndex(existing => existing.Id == entry.Id);
            if (index < 0)
                throw new InvalidOperationException("The catalog entry no longer exists.");
            entries[index] = entry;
            await WriteEntriesAsync(entries, cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        if (id == Guid.Empty) throw new ArgumentException("A catalog entry ID is required.", nameof(id));
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entries = await ReadEntriesAsync(cancellationToken).ConfigureAwait(false);
            if (entries.RemoveAll(entry => entry.Id == id) == 0)
                throw new InvalidOperationException("The catalog entry no longer exists.");
            await WriteEntriesAsync(entries, cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private async Task<List<CatalogEntry>> ReadEntriesAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_filePath)) return new List<CatalogEntry>();
        await using var stream = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.Read,
            4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return await JsonSerializer.DeserializeAsync<List<CatalogEntry>>(stream, JsonOptions, cancellationToken)
            .ConfigureAwait(false) ?? new List<CatalogEntry>();
    }

    private async Task WriteEntriesAsync(List<CatalogEntry> entries, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var temporaryPath = _filePath + ".tmp";
        await using (var output = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None,
            4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
        {
            await JsonSerializer.SerializeAsync(output, entries, JsonOptions, cancellationToken).ConfigureAwait(false);
            await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        File.Move(temporaryPath, _filePath, true);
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
