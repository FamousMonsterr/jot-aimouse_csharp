# Publishes the single-file self-contained exe and copies it to the repository root.
# Usage: pwsh -NoProfile -File tools/build.ps1 [-Configuration Release]
param([string]$Configuration = "Release", [string]$Version = "")
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
if (-not $Version) {
  # Version from the release tag: "win-v0.1.3" on the tag, "win-v0.1.3-2-g1a2b3c" when ahead of it.
  $describe = (git describe --tags --match "win-v*" 2>$null)
  if ($describe -match '^win-v(\d+\.\d+\.\d+)(?:-(\d+)-g[0-9a-f]+)?$') {
    $Version = $Matches[1]
    if ($Matches[2]) { $Version += "-dev.$($Matches[2])" }
  } else { $Version = "0.0.0-dev" }
}
Write-Host "version $Version"
& (Join-Path $PSScriptRoot "build-tinyasr.ps1")       # the library of the default engine: goes into the exe
dotnet publish src/AiMouseDictation.App/AiMouseDictation.App.csproj -c $Configuration -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
  -p:PublishTrimmed=false -p:Version=$Version -o publish --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "publish failed" }
Copy-Item publish/AiMouseDictation.exe (Join-Path $root "AiMouseDictation.exe") -Force
Get-Item (Join-Path $root "AiMouseDictation.exe") | Select-Object Name, @{n = "MB"; e = { [math]::Round($_.Length / 1MB, 1) }}, LastWriteTime
