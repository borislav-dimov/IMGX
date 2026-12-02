# IMGX Architecture

IMGX separates presentation, orchestration, format parsing, binary access, privacy evaluation, persistence, and reporting into distinct libraries under `src/`:

| Project | Target | Responsibility |
|---|---|---|
| `IMGX.Core` | `net10.0` | Domain models, enums, format capability registry, DI interfaces, centralized solid-color design tokens |
| `IMGX.Binary` | `net10.0` | Memory-mapped read-only `IBinaryDataSource`, pattern search (Hex/ASCII/UTF-8/UTF-16), endian-aware `DataInspectorService`, `BinaryDiffService` |
| `IMGX.Forensics` | `net10.0` | Magic-byte `FormatDetector`, streaming hashes (`MD5`, `SHA-1`, `SHA-256`, `SHA-512`, `CRC32`), structural parsers (JPEG, PNG, TIFF, RIFF, ISO BMFF, GIF, ZIP, PDF), `DeepScanner` |
| `IMGX.Metadata` | `net10.0` | `NativeBinaryMetadataProvider` (with exact byte offsets), `ExifToolMetadataProvider`, `GpsExtractor`, `AiMetadataParser`, `MetadataSanitizer` |
| `IMGX.Imaging` | `net10.0` | SkiaSharp channel/bit-plane separation, RGB/Luma histograms, JPEG DQT quality estimation, experimental ELA, perceptual hashes (`aHash`/`dHash`/`pHash`), LSB statistical indicators |
| `IMGX.Documents` | `net10.0` | Non-executing inspection for DOCX/XLSX/PPTX (Open XML SDK), PDF (PdfPig), ZIP/ODT (with path-traversal & expansion-ratio guards), SVG, RTF |
| `IMGX.Multimedia` | `net10.0` | FFprobe stream/HDR/chapter/tag extraction, FFmpeg cover art extraction and audio waveform peak computation |
| `IMGX.Privacy` | `net10.0` | Sensitive field detector (`Confirmed` vs `PatternBased`) and deterministic rule-based `PrivacyExposureLevel` evaluator |
| `IMGX.Infrastructure` | `net10.0` | `ExternalToolLocator`, SQLite persistence (`AnalysisHistory` & `AppSettings`), `AnalysisOrchestrator`, `FileComparator`, HKCU Explorer context menu |
| `IMGX.Reporting` | `net10.0` | Exporters for JSON, CSV, TXT, HTML, and multi-page PDF with sensitive-field redaction |
| `IMGX.App` | `net10.0-windows10.0.19041.0` | WinUI 3 desktop workspace, custom title bar, collapsible sidebar, virtualized hex view, vector graphs, WebView2 opt-in Leaflet map |
| `IMGX.Tests` | `net10.0` | xUnit automated tests across synthetic valid, malformed, appended, embedded, document, archive, sanitization, and comparison fixtures |
