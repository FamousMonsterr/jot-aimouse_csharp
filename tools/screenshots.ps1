# Regenerates the README screenshots (docs/screenshots/*.png). Everything is drawn by the app itself: the pill strip,
# the quick menu and the windows (their client area, without the system frame) come out of WPF's own renderer, so the
# pictures do not depend on what is on screen. The settings pages are laid out without their window ever being shown;
# the setup wizard is shown briefly and may stay covered by other windows the whole time. The app runs
# in its screenshot mode (`--shots`): a throwaway data folder with the sample history, English by default, and it
# closes by itself after every picture. The user's own copy, history and clipboard are not touched.
# Usage: pwsh -NoProfile -File tools/screenshots.ps1 [-Exe publish\AiMouseDictation.exe] [-OutDir docs\screenshots] [-Lang en]
param(
  [string]$Exe = (Join-Path $PSScriptRoot "..\publish\AiMouseDictation.exe"),
  [string]$OutDir = (Join-Path $PSScriptRoot "..\docs\screenshots"),
  [string]$Lang = "en"
)
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = "Stop"

$Exe = (Resolve-Path $Exe).Path
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$render = Join-Path ([System.IO.Path]::GetTempPath()) ("AiMouseDictation-shots-" + [Guid]::NewGuid().ToString("N").Substring(0, 8))
New-Item -ItemType Directory -Force -Path $render | Out-Null

# One short run of the app per picture: the arguments, and the file the app writes.
$shots = @(
  @{ Args = @(); Files = @("pill-states.png", "quick-menu.png", "quick-menu-phrases.png", "quick-menu-changed.png") },
  @{ Args = @("--settings", "history"); Files = @("history.png") },
  @{ Args = @("--settings", "general"); Files = @("general.png") },
  @{ Args = @("--settings", "dictation"); Files = @("dictation.png") },
  @{ Args = @("--settings", "mouse"); Files = @("mouse.png") },
  # The cards of the page «Mouse & buttons» that sit below the fold — the buttons of the keyboard, the commands of the
  # user's own list, the quick menu — with sample content (a fresh data folder has nothing of the user's own to show).
  @{ Args = @("--settings", "mouse", "--render-part", "buttons", "--buttons-sample"); Files = @("mouse-buttons.png") },
  @{ Args = @("--settings", "mouse", "--render-part", "check", "--buttons-sample"); Files = @("mouse-check.png") },
  @{ Args = @("--settings", "mic4apps"); Files = @("mic4apps.png") },
  @{ Args = @("--onboarding"); Files = @("setup-intro.png") },
  @{ Args = @("--onboarding", "2"); Files = @("setup-mouse.png") }
)
# The names under docs/screenshots: settings pages as "settings-<page>.png", the rest as they are.
$names = @{ "history.png" = "settings-history.png"; "general.png" = "settings-general.png"; "dictation.png" = "settings-dictation.png"; "mouse.png" = "settings-mouse.png"; "mouse-buttons.png" = "settings-buttons.png"; "mouse-check.png" = "settings-check.png"; "mic4apps.png" = "settings-mic4apps.png" }
try {
  foreach ($shot in $shots) {
    $arguments = @("--shots", "--lang", $Lang, "--render", "`"$render`"") + $shot.Args
    $process = Start-Process -FilePath $Exe -ArgumentList $arguments -PassThru
    if (-not $process.WaitForExit(90000)) { $process.Kill(); throw "the app did not finish: $($shot.Args -join ' ')" }
    # The app ends with another code when a picture went wrong (and writes why to its journal): such a picture is not taken.
    if ($null -ne $process.ExitCode -and $process.ExitCode -ne 0) { throw "the app ended with the code $($process.ExitCode): $($shot.Args -join ' ')" }
    foreach ($file in $shot.Files) {
      $source = Join-Path $render $file
      if (-not (Test-Path $source)) { throw "the app drew no $file ($($shot.Args -join ' '))" }
      $target = Join-Path $OutDir $(if ($names.ContainsKey($file)) { $names[$file] } else { $file })
      Copy-Item $source $target -Force
      "{0} {1}" -f (Split-Path $target -Leaf), $((Get-Item $target).Length / 1KB).ToString("0") + " KB"
    }
  }
}
finally {
  if (Test-Path $render) { Remove-Item $render -Recurse -Force }
}
"done: " + (Resolve-Path $OutDir).Path
