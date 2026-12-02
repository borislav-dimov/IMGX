param(
    [ValidateSet("win-x64", "win-arm64")]
    [string]$Runtime = "win-x64",
    [string]$Version = "1.0.0"
)

$ErrorActionPreference = "Stop"

# 1. Stage optional tools and publish self-contained app
& "$PSScriptRoot\setup-tools.ps1"
& "$PSScriptRoot\publish.ps1" -Runtime $Runtime -Configuration Release

# 2. Locate Inno Setup Compiler (ISCC.exe)
$isccCandidates = @(
    (Get-Command iscc -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
    (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles}\Inno Setup 6\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) }

$iscc = $isccCandidates | Select-Object -First 1
if (-not $iscc) {
    throw "Inno Setup 6 (ISCC.exe) not found. Install via: winget install JRSoftware.InnoSetup"
}

$archSuffix = if ($Runtime -eq "win-arm64") { "arm64" } else { "x64" }
$publishDir = Resolve-Path (Join-Path $PSScriptRoot "..\publish\$Runtime")
$distDir = Join-Path $PSScriptRoot "..\dist"
New-Item -ItemType Directory -Force -Path $distDir | Out-Null

& $iscc `
    "/DMyAppVersion=$Version" `
    "/DPublishDir=$publishDir" `
    "/DOutputDir=$distDir" `
    "/DArchSuffix=$archSuffix" `
    (Join-Path $PSScriptRoot "..\installer\IMGX.iss")

Write-Host "Installer created in $distDir\IMGX-Setup-$Version-$archSuffix.exe"
