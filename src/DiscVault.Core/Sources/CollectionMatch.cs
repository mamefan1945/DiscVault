namespace DiscVault.Core.Sources;

public sealed record CollectionMatch
{
    public required string SourceId { get; init; }
    public required string SourceName { get; init; }
    public required string ItemId { get; init; }
    public required string Title { get; init; }
    public string? Artist { get; init; }
    public int Confidence { get; init; }
    public string? Detail { get; init; }
}
