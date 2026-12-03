namespace DiscVault.Core.Sources;

public enum CollectionSourceType
{
    Plex,
    Jellyfin,
    Subsonic,
    FileSystem
}

public enum FileSystemScanMode
{
    OnDemand,
    Incremental
}
