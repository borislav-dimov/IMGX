param(
    [ValidateSet("win-x64", "win-arm64")]
    [string]$Runtime = "win-x64",
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$dotnet = if (Get-Command dotnet -ErrorAction SilentlyContinue) { "dotnet" } elseif (Test-Path "D:\dotnet\dotnet.exe") { "D:\dotnet\dotnet.exe" } else { throw "dotnet CLI not found." }
$platform = if ($Runtime -eq "win-arm64") { "ARM64" } else { "x64" }
$outDir = Join-Path $PSScriptRoot "..\publish\$Runtime"

& $dotnet publish "$PSScriptRoot\..\src\IMGX.App\IMGX.App.csproj" `
    -c $Configuration `
    -p:Platform=$platform `
    -r $Runtime `
    --self-contained true `
    -p:WindowsPackageType=None `
    -p:WindowsAppSDKSelfContained=true `
    -o $outDir

Write-Host "Published portable IMGX build to $outDir"
