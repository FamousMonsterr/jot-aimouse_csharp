# Compiles the installer with Inno Setup 6 -> publish\installer\AiMouseDictation-Setup-x64.exe (the name never changes, so
# the README can link to releases/latest/download; the version is inside the file).
# (the single AiMouseDictation.exe stays the portable version). Inno Setup: winget install JRSoftware.InnoSetup
# Usage: pwsh -NoProfile -File tools/build-installer.ps1 [-Version 0.1.9] [-Exe <AiMouseDictation.exe>]
param([string]$Version = "", [string]$Exe = "")
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
if (-not $Version) {
  # Version from the release tag, as tools/build.ps1 does it
  $describe = (git describe --tags --match "win-v*" 2>$null)
  if ($describe -match '^win-v(\d+\.\d+\.\d+)(?:-(\d+)-g[0-9a-f]+)?$') {
    $Version = $Matches[1]
    if ($Matches[2]) { $Version += "-dev.$($Matches[2])" }
  } else { $Version = "0.0.0-dev" }
}
# The file version must be numeric: "0.1.9-dev.4" becomes "0.1.9.4"
$numeric = $Version -replace '^(\d+\.\d+\.\d+).*$', '$1'
if ($Version -match '-dev\.(\d+)$') { $numeric += "." + $Matches[1] }
if (-not $Exe) { $Exe = if (Test-Path publish\AiMouseDictation.exe) { "publish\AiMouseDictation.exe" } else { "AiMouseDictation.exe" } }
$Exe = (Resolve-Path $Exe).Path
$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "Inno Setup 6 not found: winget install -e --id JRSoftware.InnoSetup" }
Write-Host "installer version $Version (file version $numeric), exe $Exe"
New-Item -ItemType Directory -Force -Path publish\installer | Out-Null
& $iscc installer\AiMouseDictation.iss "/DVersion=$Version" "/DNumericVersion=$numeric" "/DExe=$Exe" /Qp
if ($LASTEXITCODE -ne 0) { throw "ISCC failed ($LASTEXITCODE)" }
Get-Item "publish\installer\AiMouseDictation-Setup-x64.exe" | Select-Object Name, @{n = "MB"; e = { [math]::Round($_.Length / 1MB, 1) }}, LastWriteTime
