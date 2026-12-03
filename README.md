# DiscVault

A Windows desktop application for cataloging physical music CDs and movie DVDs, with optional Plex integration to identify discs already represented in a digital library.

## Initial direction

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

## Current status

The initial commit establishes the WPF application shell and automated Windows build. Optical-drive reading, Plex matching, persistence, and DVD parsing will be added in independently testable increments.

## Build

Install the .NET 10 SDK, then run:

```powershell
dotnet build src/DiscVault/DiscVault.csproj
```

The project currently targets Windows because it uses WPF.