# DiscVault

A Windows desktop application for cataloging physical music CDs and movie DVDs, with optional comparison against one or more digital music collections.

## Technology

- **Platform:** Windows 10/11
- **Language:** C#
- **Framework:** .NET 10 / WPF
- **Local catalog:** SQLite (planned)
- **Collection sources:** Plex, Jellyfin, Subsonic-compatible servers, and local filesystem folders
- **Identification sources:** MusicBrainz, Discogs, barcode lookup, movie metadata services, and locally read disc metadata
- **Music identification:** CD table of contents, MusicBrainz Disc ID, barcode, and independent provider lookups
- **Movie identification:** DVD filesystem and IFO metadata, with online metadata lookup

## Collection sources

Collection comparison is provider-based and configurable. Each configured source has its own enabled state, identity, connection settings, and scope. A user can enable any combination of providers—or disable all comparison and catalog discs independently.

- **Plex / Jellyfin / Subsonic:** connect through their supported APIs; never read or modify server databases directly.
- **Filesystem:** configure one or more roots. The planned default is on-demand comparison; incremental indexing is an explicit option. Disc insertion must not trigger a mandatory full scan of a multi-terabyte library.
- **Credentials:** settings store a credential reference, not a plaintext password or API token. Actual secure credential storage is still to be implemented.
- **Partial availability:** a missing provider implementation or disabled source is skipped; one unavailable source should not prevent cataloging or comparison against other sources.

## Identification providers

Disc identification is separate from digital-collection comparison. Multiple identification providers can be enabled at the same time, and each has its own settings and credential reference. The identification service queries every enabled provider with an available implementation and retains each provider's candidate and evidence. A failed provider is reported without discarding results from other providers.

Candidates are not automatically collapsed into one answer. The application will present corroborating results and disagreements so the user can confirm the correct release. This avoids treating a weak or ambiguous lookup as definitive. Audio CD and DVD inputs carry different evidence (for example, track durations and Disc ID for CDs; barcode, volume label, and DVD metadata for movies).

## Development principles

1. Never scan or fingerprint the entire music collection on each disc insertion.
2. Treat every collection source as optional; DiscVault must catalog physical media without any digital library.
3. Keep optical-drive access behind interfaces so hardware-specific code can be tested independently.
4. Never modify media files or the databases of external media servers.
5. Preserve user-confirmed catalog entries and support duplicate physical copies.
6. Build and test on Windows using GitHub Actions.

## Current implementation

- WPF desktop shell with optical-drive detection, disc scanning, barcode entry, candidate selection, and confirmation UI.
- Windows CD table-of-contents reading for audio/data tracks, including track numbers, start positions, durations, and data-track flags.
- MusicBrainz Disc ID generation from the CD TOC and live release lookup through the MusicBrainz web service.
- Disc identification coordinator that runs enabled providers independently and retains each candidate's provider provenance and isolated provider failures.
- Independent identification sources: MusicBrainz by CD Disc ID, Discogs by barcode, and TMDB by a user-entered DVD movie title. Results retain provider provenance and provider failures are isolated.
- Discogs personal token and TMDB API key are stored using Windows Credential Manager; neither is written to the catalog or application settings file.
- DVD fallback scanning checks the mounted volume for VIDEO_TS, IFO, and VOB files and reports volume label and video-file size. A user-entered title can be searched against TMDB.
- Local JSON catalog persisted under the current user's LocalAppData folder. Confirmed matches and manually entered titles are stored as separate physical-copy records; duplicate discs are intentionally preserved.
- First-pass track-duration matcher for ranking candidate albums against digital-library tracks.
- GitHub Actions workflow runs unit tests, builds the WPF app, and publishes a self-contained Windows x64 artifact.

Still to implement: actual Plex, Jellyfin, Subsonic, and filesystem collection connectors; settings UI for enabling/configuring multiple collection sources; collection comparison UI; deeper DVD IFO parsing and automatic movie identification without a user-entered title; catalog browsing, editing, and deletion; and richer duplicate-management UI. DVD filesystem recognition is not a full DVD metadata parser. The duration matcher remains a ranking primitive, not a complete album-identification algorithm.

## Build and test

Install the .NET 10 SDK.

```powershell
dotnet test tests/DiscVault.Core.Tests/DiscVault.Core.Tests.csproj --configuration Release
dotnet build src/DiscVault/DiscVault.csproj --configuration Release
```

The WPF application targets Windows. The core matching library and its tests are platform-independent.
