# Builds the release notes for a tag: that version's section of CHANGELOG.md plus a short install guide, in English and
# in Russian. Used by the release build and to backfill existing releases.
# Usage: pwsh -NoProfile -File tools/release-notes.ps1 -Tag win-v0.1.10 [-SizeMB 67] -Out release-notes.md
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

**Install** (Windows 10/11 x64):
* **Installer** — ``AiMouseDictation-Setup-x64.exe``: into «C:\Program Files» (or «only for me», without administrator rights — your choice), the «AiMouse Dictation» folder in the Start menu, a desktop shortcut and autostart (both optional), a proper uninstall entry.
* **Portable** — ``AiMouseDictation.exe`` ($SizeMB MB): one file, nothing is installed.

Start it, plug in the mouse's USB receiver and walk through the setup.
Hold the voice button and speak — the text goes into the window you worked in; click the button for hands-free dictation.
Updating from an earlier version: the update is available right in the app — About → «Download and update».

---

**Установка** (Windows 10/11 x64):
* **Установщик** — ``AiMouseDictation-Setup-x64.exe``: в «C:\Program Files» (или «только для меня», без прав администратора — на выбор), папка «Диктовка AiMouse» в меню «Пуск», ярлык на рабочем столе и автозапуск (оба — по желанию), штатное удаление через список программ.
* **Портативная версия** — ``AiMouseDictation.exe`` ($SizeMB МБ): один файл, устанавливать ничего не нужно.

Запустите, воткните USB-приёмник мыши и пройдите мастер настройки.
Зажмите голосовую кнопку и говорите — текст вставится в окно, где вы работали; щёлкните кнопку — режим «без рук».
Пользователям предыдущих версий: обновление доступно прямо в программе — «О программе» → «Скачать и обновить».
"@
$notes | Set-Content -Path $Out -Encoding utf8
Write-Output $Out
