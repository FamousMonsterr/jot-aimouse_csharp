# Starts the built exe the way a user does, in data folders of its own, and waits until TinyASR has become the engine by itself:
# once as a new installation, once as an update of a copy that dictated with Parakeet. Shows the icon and the setup window of the
# program, so it is meant for the CI or a computer without a running copy. Needs the net (39 MB for each start).
# Usage: pwsh -NoProfile -File tools/check-first-start.ps1 [-Exe <AiMouseDictation.exe>] [-Seconds 180]
param([string]$Exe = "AiMouseDictation.exe", [int]$Seconds = 180)
$ErrorActionPreference = "Stop"
$Exe = (Resolve-Path $Exe).Path
$running = [IO.Path]::GetFileNameWithoutExtension($Exe)
if (Get-Process $running -ErrorAction SilentlyContinue) { throw "a copy of $running is running: close it first" }

function Test-Start([string]$name, [string]$settings) {
  $data = Join-Path ([IO.Path]::GetTempPath()) "aimouse-$name-Данные-$([guid]::NewGuid().ToString('N').Substring(0, 6))"
  $old = Join-Path $data "models/parakeet-tdt-0.6b-v3/encoder.int8.onnx"
  New-Item -ItemType Directory -Force -Path (Split-Path $old) | Out-Null
  Set-Content $old "a file of the old model"
  if ($settings) { Set-Content (Join-Path $data "settings.json") $settings -Encoding utf8NoBOM }
  $log = Join-Path $data "app.log"
  $env:AIMOUSE_DATA_DIR = $data
  $process = Start-Process $Exe -PassThru
  try {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    do {
      Start-Sleep -Milliseconds 500
      $text = if (Test-Path $log) { Get-Content $log -Raw -Encoding utf8 } else { "" }
      $done = $text -match "engine: \w+ -> TinyASR"
    } until ($done -or $process.HasExited -or $clock.Elapsed.TotalSeconds -gt $Seconds)
    Start-Sleep -Seconds 2
    $kept = Get-Content (Join-Path $data "settings.json") -Raw -ErrorAction SilentlyContinue | ConvertFrom-Json
    Get-Content $log -Encoding utf8 -ErrorAction SilentlyContinue | Where-Object { $_ -match "tinyasr|engine:|WARN|ERROR" } | ForEach-Object { Write-Host "     $_" }
    if (-not $done) { throw "${name}: TinyASR did not become the engine in $([int]$clock.Elapsed.TotalSeconds) s (the program $(if ($process.HasExited) { "ended with $($process.ExitCode)" } else { "is running" }))" }
    if ($process.HasExited) { throw "${name}: the program ended after the change with $($process.ExitCode)" }
    if ($kept.provider -ne 4) { throw "${name}: the settings keep the engine $($kept.provider), not 4" }
    if (-not (Test-Path $old)) { throw "${name}: the file of the old model is gone" }
    Write-Host "ok   ${name}: TinyASR by itself in $([int]$clock.Elapsed.TotalSeconds) s, the files of the old model are in place"
  } finally {
    if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force; $process.WaitForExit() }
    Remove-Item Env:AIMOUSE_DATA_DIR
    Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue
  }
}

Test-Start "new" ""
Test-Start "update" '{"provider":3,"micLinkLanguage":"RU_RU","hasCompletedOnboarding":true}'
