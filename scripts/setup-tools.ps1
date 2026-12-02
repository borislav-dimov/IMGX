$ErrorActionPreference = "Stop"
$toolsDir = Join-Path $PSScriptRoot "..\tools"
$exifDir = Join-Path $toolsDir "exiftool"
$ffmpegDir = Join-Path $toolsDir "ffmpeg"
New-Item -ItemType Directory -Force -Path $exifDir, $ffmpegDir | Out-Null

# Stage ExifTool if installed locally via WinGet/OliverBetz
$localExif = Join-Path $env:LOCALAPPDATA "Programs\ExifTool"
if (Test-Path (Join-Path $localExif "ExifTool.exe")) {
    Copy-Item (Join-Path $localExif "*") $exifDir -Recurse -Force
    Write-Host "Staged ExifTool from $localExif into tools/exiftool"
} else {
    Write-Host "ExifTool not found locally. Install via: winget install OliverBetz.ExifTool"
}

# Stage FFmpeg / FFprobe if present in PATH or WinGet
$ffprobe = Get-Command ffprobe -ErrorAction SilentlyContinue
if ($ffprobe) {
    $srcBin = Split-Path $ffprobe.Source -Parent
    Copy-Item (Join-Path $srcBin "ffprobe.exe") $ffmpegDir -Force -ErrorAction SilentlyContinue
    Copy-Item (Join-Path $srcBin "ffmpeg.exe") $ffmpegDir -Force -ErrorAction SilentlyContinue
    Write-Host "Staged FFmpeg/FFprobe from $srcBin into tools/ffmpeg"
} else {
    Write-Host "FFprobe not found on PATH. Install via: winget install Gyan.FFmpeg.Essentials"
}
