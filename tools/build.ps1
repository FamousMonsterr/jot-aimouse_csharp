# Publishes the single-file self-contained exe and copies it to the repository root.
# Usage: pwsh -NoProfile -File tools/build.ps1 [-Configuration Release]
param([string]$Configuration = "Release")
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
dotnet publish src/AiMouseDictation.App/AiMouseDictation.App.csproj -c $Configuration -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
  -p:PublishTrimmed=false -o publish --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "publish failed" }
Copy-Item publish/AiMouseDictation.exe (Join-Path $root "AiMouseDictation.exe") -Force
Get-Item (Join-Path $root "AiMouseDictation.exe") | Select-Object Name, @{n = "MB"; e = { [math]::Round($_.Length / 1MB, 1) }}, LastWriteTime
