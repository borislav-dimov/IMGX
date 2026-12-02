param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [ValidateSet("x64", "ARM64")]
    [string]$Platform = "x64"
)

$ErrorActionPreference = "Stop"
$dotnet = if (Get-Command dotnet -ErrorAction SilentlyContinue) { "dotnet" } elseif (Test-Path "D:\dotnet\dotnet.exe") { "D:\dotnet\dotnet.exe" } else { throw "dotnet CLI not found." }

& $dotnet build "$PSScriptRoot\..\src\IMGX.App\IMGX.App.csproj" -c $Configuration -p:Platform=$Platform
