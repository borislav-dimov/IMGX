$ErrorActionPreference = "Stop"
$dotnet = if (Get-Command dotnet -ErrorAction SilentlyContinue) { "dotnet" } elseif (Test-Path "D:\dotnet\dotnet.exe") { "D:\dotnet\dotnet.exe" } else { throw "dotnet CLI not found." }

& $dotnet test "$PSScriptRoot\..\tests\IMGX.Tests\IMGX.Tests.csproj" -c Release --logger "console;verbosity=normal"
