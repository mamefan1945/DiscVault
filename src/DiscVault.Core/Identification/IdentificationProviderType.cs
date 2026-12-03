namespace DiscVault.Core.Identification;

/// <summary>Independent catalog and lookup services used to identify physical media.</summary>
public enum IdentificationProviderType
{
    MusicBrainz,
    Discogs,
    BarcodeLookup,
    GnuDb,
    AcoustId,
    Omdb,
    Tmdb,
    TheMovieDatabase,
    LocalDiscMetadata
}
