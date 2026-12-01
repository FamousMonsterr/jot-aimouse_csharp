# Builds the release notes for a tag: that version's section of CHANGELOG.md plus a short install
# guide. Used by the release build and to backfill existing releases.
# Usage: pwsh -NoProfile -File tools/release-notes.ps1 -Tag win-v0.1.4 [-SizeMB 67] -Out release-notes.md
param(
  [Parameter(Mandatory)][string]$Tag,
  [string]$SizeMB = "67",
  [Parameter(Mandatory)][string]$Out
)
$ErrorActionPreference = "Stop"
$lines = Get-Content (Join-Path (Split-Path -Parent $PSScriptRoot) "CHANGELOG.md") -Encoding utf8
$heading = $lines | Select-String -Pattern ("^## " + [regex]::Escape($Tag) + "(\s|$)") | Select-Object -First 1
if (-not $heading) { throw "CHANGELOG.md has no section for $Tag" }
$rest = $lines[$heading.LineNumber..($lines.Length - 1)]
$next = $rest | Select-String -Pattern "^## " | Select-Object -First 1
$section = if ($next) { ($rest[0..($next.LineNumber - 2)] -join "`n").TrimEnd() } else { ($rest -join "`n").TrimEnd() }
if ($section.Length -lt 20) { throw "CHANGELOG.md section for $Tag is empty" }
$notes = @"
# Jot for Windows — AiMouse AI mice ($Tag)

$section

---

**Установка:** один файл, Windows 10/11 x64, установка не нужна ($SizeMB МБ).
Скачайте `AiMouseDictation.exe` и запустите, воткните USB-приёмник мыши AiMouse, пройдите мастер настройки.
Зажмите голосовую кнопку и говорите — текст вставится в активное окно; щёлкните кнопку — режим «без рук».
Пользователям предыдущих версий: обновление доступно прямо в программе — «О программе» → «Скачать и обновить».
"@
$notes | Set-Content -Path $Out -Encoding utf8
Write-Output $Out
