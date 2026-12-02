# IMGX

**Beyond the pixels.**

IMGX is an offline-first, native Windows digital forensics, metadata extraction, binary inspection, and privacy analysis desktop application built with C#, .NET 10 LTS, and WinUI 3.

## Key Capabilities

- **True File Signature Detection:** Identifies 40+ image, video, audio, document, and archive formats by binary signatures and internal container inspection rather than filename extensions.
- **Metadata Extraction & Byte Mapping:** Combines ExifTool and native binary parsers (EXIF, XMP, IPTC, ICC, MakerNotes, PNG chunks, ID3, QuickTime, PDF, Open XML) with direct jump-to-offset navigation in the virtualized hex viewer.
- **Virtualized Binary & Structure Inspector:** Memory-mapped hex viewer for multi-GB files, hex/ASCII/UTF-8/UTF-16 search, Little/Big-Endian data inspector, and synchronized hierarchical structure tree + flat horizontal byte map.
- **Deep Scan & Image Forensics:** Embedded object carving, appended data detection, ASCII/Unicode string extraction with pattern classifiers, sliding-window Shannon entropy & 256-byte histogram, RGB/Alpha/Bit-plane visualization, experimental ELA, JPEG DQT analysis, perceptual hashes (`aHash`, `dHash`, `pHash`), and AI generation / C2PA metadata parsing.
- **Privacy Scanner & Lossless Sanitization:** Transparent rule-based exposure assessment, selective or full metadata removal to a separate clean copy, and independent rescan verification.
- **Comparison, Batch Scan & Reporting:** Side-by-side metadata/image/binary diffing, multi-threaded folder scanning with duplicate detection, local SQLite history (without persisting sensitive GPS/PII), and JSON/CSV/TXT/HTML/PDF report exports.

## Quick Start

```powershell
# 1. Stage optional bundled CLI tools (ExifTool & FFmpeg) into tools/
pwsh ./scripts/setup-tools.ps1

# 2. Run automated tests
pwsh ./scripts/test.ps1

# 3. Build & run IMGX (x64)
pwsh ./scripts/build.ps1 -Configuration Release -Platform x64
```

See [docs/BUILDING.md](docs/BUILDING.md) for prerequisites, Visual Studio setup, and publishing portable/self-contained releases.

## Documentation

- [Architecture](docs/ARCHITECTURE.md)
- [Building & Publishing](docs/BUILDING.md)
- [Adding Format Parsers](docs/ADDING_PARSERS.md)
- [Analysis Limitations](docs/LIMITATIONS.md)
- [Third-Party Notices](docs/THIRD_PARTY_NOTICES.md)

## License

MIT License — see [LICENSE](LICENSE).
