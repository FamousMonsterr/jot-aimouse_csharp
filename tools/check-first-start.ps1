# Starts the built exe the way a user does, in data folders of its own, and looks at the engine it comes to by itself: a new
# installation and an update of a user of Parakeet go to TinyASR; an update of a user of the cloud stays on the cloud and
# downloads nothing. Shows the icon and the setup window of the program, so it is meant for the CI or a computer without a
# running copy. Needs the net (39 MB for each of the two downloads).
# Usage: pwsh -NoProfile -File tools/check-first-start.ps1 [-Exe <AiMouseDictation.exe>] [-Previous <the exe of 0.1.29>] [-Seconds 180]
# With -Previous that version is started on a clean computer first and then replaced by -Exe as the update does it.
param([string]$Exe = "AiMouseDictation.exe", [string]$Previous = "", [int]$Seconds = 180)
$ErrorActionPreference = "Stop"
$Exe = (Resolve-Path $Exe).Path
$running = [IO.Path]::GetFileNameWithoutExtension($Exe)
if (Get-Process $running -ErrorAction SilentlyContinue) { throw "a copy of $running is running: close it first" }

function New-DataFolder([string]$name) {
  Join-Path ([IO.Path]::GetTempPath()) "aimouse-$name-Данные-$([guid]::NewGuid().ToString('N').Substring(0, 6))"
}

function Stop-Started($process) {
  if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force; $process.WaitForExit() }
}

# $prepare puts into the data folder what was there before the start; $toTinyAsr is where the program must come to by itself.
function Test-Start([string]$name, [bool]$toTinyAsr, [scriptblock]$prepare, [string]$program = $Exe) {
  $data = New-DataFolder $name
  $log = Join-Path $data "app.log"
  $model = Join-Path $data "models/tinyasr-en-ru-uk"
  $old = Join-Path $data "models/parakeet-tdt-0.6b-v3/encoder.int8.onnx"
  $env:AIMOUSE_DATA_DIR = $data
  $process = $null
  try {
    & $prepare $data
    $hadOld = Test-Path $old
    $before = if (Test-Path $log) { (Get-Content $log -Encoding utf8).Count } else { 0 }
    $process = Start-Process $program -PassThru
    # A user who stays is watched for twenty seconds: the new installation has its model in less.
    $limit = if ($toTinyAsr) { $Seconds } else { 20 }
    $clock = [Diagnostics.Stopwatch]::StartNew()
    do {
      Start-Sleep -Milliseconds 500
      $lines = if (Test-Path $log) { @(Get-Content $log -Encoding utf8 | Select-Object -Skip $before) } else { @() }
      $done = [bool]($lines -match "engine: \w+ -> TinyASR")
    } until ($done -or $process.HasExited -or $clock.Elapsed.TotalSeconds -gt $limit)
    Start-Sleep -Seconds 2
    $kept = Get-Content (Join-Path $data "settings.json") -Raw -ErrorAction SilentlyContinue | ConvertFrom-Json
    $lines | Where-Object { $_ -match "start |tinyasr|engine:|WARN|ERROR" } | ForEach-Object { Write-Host "     $_" }
    if ($process.HasExited) { throw "${name}: the program ended with $($process.ExitCode)" }
    if (-not ($lines -match "INFO  start ")) { throw "${name}: the program wrote no journal" }
    if ($toTinyAsr) {
      if (-not $done) { throw "${name}: TinyASR did not become the engine in $([int]$clock.Elapsed.TotalSeconds) s" }
      if ($kept.provider -ne 4) { throw "${name}: the settings keep the engine $($kept.provider), not 4" }
      Write-Host "ok   ${name}: TinyASR by itself in $([int]$clock.Elapsed.TotalSeconds) s"
    } else {
      if ($done -or (Test-Path $model)) { throw "${name}: TinyASR was downloaded or came on, though nobody asked for it" }
      if ($kept -and ($kept.provider -or $kept.switchToTinyAsr)) { throw "${name}: the settings keep the engine $($kept.provider), TinyASR awaited: $($kept.switchToTinyAsr)" }
      Write-Host "ok   ${name}: the cloud stays, nothing was downloaded in $([int]$clock.Elapsed.TotalSeconds) s"
    }
    if ($hadOld) {
      if (-not (Test-Path $old)) { throw "${name}: the file of the old model is gone" }
      Write-Host "ok   ${name}: the files of the old model are in place"
    }
  } finally {
    if ($process) { Stop-Started $process }
    Remove-Item Env:AIMOUSE_DATA_DIR
    Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue
  }
}

function Write-Settings([string]$data, [string]$json) {
  New-Item -ItemType Directory -Force -Path $data | Out-Null
  Set-Content (Join-Path $data "app.log") "==== 2026-12-20 10:00:00 start ====" -Encoding utf8NoBOM
  if ($json) { Set-Content (Join-Path $data "settings.json") $json -Encoding utf8NoBOM }
}

Test-Start "new" $true {
  param($data)
  # The setup runs the new program with --quit before the first start: that must not make the computer look used.
  Start-Process $Exe "--quit" -Wait
  if (Test-Path $data) { throw "new: --quit left a data folder behind" }
}
Test-Start "parakeet" $true {
  param($data)
  Write-Settings $data '{"provider":3,"micLinkLanguage":"RU_RU","hasCompletedOnboarding":true}'
  $old = Join-Path $data "models/parakeet-tdt-0.6b-v3/encoder.int8.onnx"
  New-Item -ItemType Directory -Force -Path (Split-Path $old) | Out-Null
  Set-Content $old "a file of the old model"
}
Test-Start "cloud-saved" $false { param($data) Write-Settings $data '{"provider":0,"micLinkLanguage":"RU_RU","hasCompletedOnboarding":true}' }
Test-Start "cloud-no-engine" $false { param($data) Write-Settings $data '{"micLinkLanguage":"RU_RU","hasCompletedOnboarding":true}' }
Test-Start "cloud-no-settings" $false { param($data) Write-Settings $data "" }

if ($Previous) {
  $folder = New-DataFolder "program"
  New-Item -ItemType Directory -Force -Path $folder | Out-Null
  $installed = Join-Path $folder "AiMouseDictation.exe"
  Copy-Item (Resolve-Path $Previous).Path $installed
  try {
    Test-Start "updated-from-previous" $false {
      param($data)
      $process = Start-Process $installed -PassThru
      Start-Sleep -Seconds 12
      $alive = -not $process.HasExited
      Stop-Started $process
      if (-not $alive -or -not (Test-Path (Join-Path $data "app.log"))) { throw "the previous version did not start" }
      Write-Host "     the previous version left: $((Get-ChildItem $data -Name) -join ', ')"
      $update = Start-Process $Exe "--apply-update `"$installed`" $($process.Id) --no-start" -Wait -PassThru
      if ($update.ExitCode -ne 0 -or (Get-FileHash $installed).Hash -ne (Get-FileHash $Exe).Hash) { throw "the update did not replace the previous version ($($update.ExitCode))" }
    } $installed
  } finally { Remove-Item $folder -Recurse -Force -ErrorAction SilentlyContinue }
}
