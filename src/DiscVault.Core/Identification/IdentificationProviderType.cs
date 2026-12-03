namespace DiscVault.Core.Identification;

/// <summary>Independent catalog and lookup services used to identify physical media.</summary>
public enum IdentificationProviderType
{
    MusicBrainz,
    Discogs,
    BarcodeLookup,
    Tmdb,
    TheMovieDatabase,
    LocalDiscMetadata
}
