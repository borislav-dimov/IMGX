# Building and Publishing IMGX

## Prerequisites

- Windows 10 (19041+) or Windows 11 (x64 or ARM64)
- [.NET 10 SDK](https://dotnet.microsoft.com/)
- Windows App SDK 2.7 (restored automatically via NuGet)
- Visual Studio 2022 (17.14+) with **.NET Desktop Development** and **Windows Application Development** workloads (optional if building via `dotnet` CLI)

## Staging Bundled External Tools

IMGX runs core binary, structural, image, document, and native metadata inspection without external binaries. For extended camera/video/audio metadata (MakerNotes, QuickTime, HEIC, MKV, etc.), stage portable ExifTool and FFmpeg into `tools/`:

```powershell
pwsh ./scripts/setup-tools.ps1
```

## Building from Source

```powershell
# Restore & build Debug x64
dotnet build IMGX.sln -p:Platform=x64 -c Debug

# Run automated tests
dotnet test tests/IMGX.Tests/IMGX.Tests.csproj
```

## Publishing a Portable Self-Contained Release

```powershell
pwsh ./scripts/publish.ps1 -Runtime win-x64
# or for ARM64:
pwsh ./scripts/publish.ps1 -Runtime win-arm64
```

Outputs are placed in `publish/win-x64/` (or `publish/win-arm64/`).
