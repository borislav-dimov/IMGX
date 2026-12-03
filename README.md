<p align="center">
  <img src="assets/imgx.png" alt="IMGX Logo" width="72" height="72" />
</p>

<h1 align="center">IMGX</h1>

<p align="center">
  <strong>Beyond the pixels.</strong><br />
  Offline-first Windows digital forensics, metadata extraction, binary inspection, and privacy analysis.
</p>

---

## Overview

**IMGX** is a native Windows desktop application built with C#, .NET 10 LTS, and WinUI 3. It inspects raw binary structures, extracts recoverable metadata across images, video, audio, documents, and archives, identifies embedded sensitive information, and provides lossless metadata sanitization—all without requiring an internet connection or cloud services.

## Screenshots

| Overview & Content Breakdown | Metadata & Field Inspector |
|---|---|
| ![Overview](docs/screenshots/overview.png) | ![Metadata](docs/screenshots/metadata.png) |

| Virtualized Binary Hex Viewer | File Structure & Byte Map |
|---|---|
| ![Binary](docs/screenshots/binary.png) | ![Structure](docs/screenshots/structure.png) |

| Deep Scan & Entropy Analysis | Privacy & Sanitization |
|---|---|
| ![Deep Scan](docs/screenshots/deep-scan.png) | ![Privacy](docs/screenshots/privacy.png) |

## Core Capabilities

- **True Format Detection:** Identifies 40+ image, video, audio, document, and archive formats by binary signatures and internal container inspection rather than filename extensions.
- **Metadata Extraction & Byte Mapping:** Combines ExifTool and native binary parsers (EXIF, XMP, IPTC, ICC, MakerNotes, PNG chunks, ID3, QuickTime, PDF, Open XML) with direct jump-to-offset navigation in the binary viewer.
- **Virtualized Hex & Structure Inspector:** Memory-mapped hex viewer for large files, hex/ASCII/UTF-8/UTF-16 search, Little/Big-Endian data inspector, and synchronized hierarchical structure tree + flat horizontal byte map.
- **Deep Scan & Image Forensics:** Embedded object carving, appended data detection, ASCII/Unicode string extraction with pattern classifiers, sliding-window Shannon entropy & 256-byte histogram, RGB/Alpha/Bit-plane visualization, experimental ELA, JPEG DQT analysis, perceptual hashes (`aHash`, `dHash`, `pHash`), and AI generation / C2PA metadata parsing.
- **Privacy Scanner & Lossless Sanitization:** Transparent rule-based exposure assessment, selective or full metadata removal to a separate clean copy, and independent rescan verification.
- **Comparison, Batch Scan & Reporting:** Side-by-side metadata/image/binary diffing, multi-threaded folder scanning with duplicate detection, local SQLite history (without persisting sensitive GPS/PII), and JSON/CSV/TXT/HTML/PDF report exports.
- **Offline-First & Non-Executing:** Never uploads files, never executes embedded scripts/macros, and requires explicit user permission before loading online map tiles or reverse geocoding.

## Installation

### Windows Installer (Recommended)
Download `IMGX-Setup-<version>-x64.exe` from the [GitHub Releases](../../releases) page and run the setup wizard.

### Portable Build
Download `IMGX-Portable-x64.zip` (or `arm64`), extract, and run `IMGX.exe`.

## Building from Source

### Prerequisites
- Windows 10 (19041+) or Windows 11 (x64 or ARM64)
- [.NET 10 SDK](https://dotnet.microsoft.com/)
- Optional: [ExifTool](https://exiftool.org/) and [FFmpeg](https://ffmpeg.org/) (staged automatically via `scripts/setup-tools.ps1`)

```powershell
# 1. Stage optional CLI tools (ExifTool & FFmpeg) into tools/
pwsh ./scripts/setup-tools.ps1

# 2. Run automated tests
pwsh ./scripts/test.ps1

# 3. Build & publish portable release
pwsh ./scripts/publish.ps1 -Runtime win-x64

# 4. Build Windows Setup Wizard (requires Inno Setup 6)
pwsh ./scripts/build-installer.ps1 -Runtime win-x64 -Version 1.0.0
```

## Documentation

- [Architecture](docs/ARCHITECTURE.md)
- [Building & Publishing](docs/BUILDING.md)
- [Adding Format Parsers](docs/ADDING_PARSERS.md)
- [Analysis Limitations](docs/LIMITATIONS.md)
- [Third-Party Notices](docs/THIRD_PARTY_NOTICES.md)

## License

MIT License — see [LICENSE](LICENSE).
