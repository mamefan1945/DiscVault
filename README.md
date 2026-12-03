# DiscVault

A Windows desktop application for cataloging physical music CDs and movie DVDs, with optional comparison against one or more digital music collections.

## Technology

- **Platform:** Windows 10/11
- **Language:** C#
- **Framework:** .NET 10 / WPF
- **Local catalog:** SQLite (planned)
- **Collection sources:** Plex, Jellyfin, Subsonic-compatible servers, and local filesystem folders
- **Music identification:** CD table of contents, MusicBrainz Disc ID, and collection-provider matching
- **Movie identification:** DVD filesystem and IFO metadata, with online metadata lookup

## Collection sources

Collection comparison is provider-based and configurable. Each configured source has its own enabled state, identity, connection settings, and scope. A user can enable any combination of providers—or disable all comparison and catalog discs independently.

- **Plex / Jellyfin / Subsonic:** connect through their supported APIs; never read or modify server databases directly.
- **Filesystem:** configure one or more roots. The planned default is on-demand comparison; incremental indexing is an explicit option. Disc insertion must not trigger a mandatory full scan of a multi-terabyte library.
- **Credentials:** settings store a credential reference, not a plaintext password or API token. Actual secure credential storage is still to be implemented.
- **Partial availability:** a missing provider implementation or disabled source is skipped; one unavailable source should not prevent cataloging or comparison against other sources.

## Development principles

1. Never scan or fingerprint the entire music collection on each disc insertion.
2. Treat every collection source as optional; DiscVault must catalog physical media without any digital library.
3. Keep optical-drive access behind interfaces so hardware-specific code can be tested independently.
4. Never modify media files or the databases of external media servers.
5. Preserve user-confirmed catalog entries and support duplicate physical copies.
6. Build and test on Windows using GitHub Actions.

## Current implementation

- Initial WPF desktop shell.
- Platform-independent core library.
- Configurable collection-source model and provider interface for Plex, Jellyfin, Subsonic, and filesystem sources.
- Matcher that invokes only enabled providers that have implementations registered.
- First-pass track-duration matcher for comparing a physical CD TOC with collection album tracks.
- Unit tests for track-duration matching and source selection/configuration behavior.
- GitHub Actions workflow runs unit tests, builds the WPF app, and publishes a self-contained Windows x64 artifact.

Provider implementations, settings UI/persistence, optical-drive reading, persistent catalog storage, and DVD parsing remain to be implemented. The duration matcher is an initial candidate-ranking primitive, not yet a complete album-identification algorithm.

## Build and test

Install the .NET 10 SDK.

```powershell
dotnet test tests/DiscVault.Core.Tests/DiscVault.Core.Tests.csproj --configuration Release
dotnet build src/DiscVault/DiscVault.csproj --configuration Release
```

The WPF application targets Windows. The core matching library and its tests are platform-independent.
