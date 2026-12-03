# DiscVault

A Windows desktop application for cataloging physical music CDs and movie DVDs, with optional Plex integration to identify discs already represented in a digital library.

## Technology

- **Platform:** Windows 10/11
- **Language:** C#
- **Framework:** .NET 10 / WPF
- **Local catalog:** SQLite (planned)
- **Digital-library integration:** Plex Media Server HTTP API (read-only)
- **Music identification:** CD table of contents, MusicBrainz Disc ID, Plex track comparison
- **Movie identification:** DVD filesystem and IFO metadata, with online metadata lookup

## Development principles

1. Never scan or fingerprint the entire music collection on each disc insertion. Plex is the existing digital-library index.
2. Treat Plex as optional. DiscVault must still catalog physical media when Plex is unavailable.
3. Keep optical-drive access behind interfaces so hardware-specific code can be tested independently.
4. Never modify Plex's database or media files.
5. Preserve user-confirmed catalog entries and support duplicate physical copies.
6. Build and test on Windows using GitHub Actions.

## Current implementation

- Initial WPF desktop shell.
- Platform-independent core library.
- First-pass track-duration matcher for comparing a physical CD TOC with Plex album tracks.
- Unit tests for exact matches, small duration offsets, track-count mismatches, out-of-tolerance tracks, and empty discs.
- GitHub Actions workflow runs unit tests, builds the WPF app, and publishes a self-contained Windows x64 artifact.

Optical-drive reading, Plex API integration, persistent catalog storage, and DVD parsing remain to be implemented. The duration matcher is an initial candidate-ranking primitive, not yet a complete album-identification algorithm.

## Build and test

Install the .NET 10 SDK.

```powershell
dotnet test tests/DiscVault.Core.Tests/DiscVault.Core.Tests.csproj --configuration Release
dotnet build src/DiscVault/DiscVault.csproj --configuration Release
```

The WPF application targets Windows. The core matching library and its tests are platform-independent.