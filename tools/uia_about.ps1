# Drives the About page of a demo instance through UI Automation (its own window only):
# opens About, optionally presses «Проверить обновления», then «Скачать и обновить», capturing
# the window at each step. Never presses «Перезапустить и обновить».
# Usage: pwsh -NoProfile -File tools/uia_about.ps1 -ProcessId <pid> -OutDir <dir> [-Download] [-TimeoutSec 300]
param(
  [Parameter(Mandatory)][int]$ProcessId,
  [Parameter(Mandatory)][string]$OutDir,
  [switch]$Download,
  [switch]$Install,
  [int]$TimeoutSec = 300
)
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class OwnCap {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
  public static List<IntPtr> ForPid(uint pid) {
    var list = new List<IntPtr>();
    EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (p == pid && IsWindowVisible(h)) list.Add(h); return true; }, IntPtr.Zero);
    return list;
  }
}
'@
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
[void][OwnCap]::SetThreadDpiAwarenessContext([IntPtr](-4))

function Save-Shots($tag) {
  foreach ($h in [OwnCap]::ForPid([uint32]$ProcessId)) {
    $r = New-Object OwnCap+RECT
    [void][OwnCap]::GetWindowRect($h, [ref]$r)
    $w = $r.R - $r.L; $hgt = $r.B - $r.T
    if ($w -lt 400 -or $hgt -lt 300) { continue }
    $bmp = New-Object System.Drawing.Bitmap $w, $hgt
    $g = [System.Drawing.Graphics]::FromImage($bmp); $hdc = $g.GetHdc()
    [void][OwnCap]::PrintWindow($h, $hdc, 2); $g.ReleaseHdc($hdc); $g.Dispose()
    $bmp.Save((Join-Path $OutDir ("{0}.png" -f $tag)), [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
  }
}

$root = $null
for ($i = 0; $i -lt 20 -and -not $root; $i++) {
  foreach ($h in [OwnCap]::ForPid([uint32]$ProcessId)) {
    $el = [System.Windows.Automation.AutomationElement]::FromHandle($h)
    if ($el.Current.Name -eq "Диктовка AiMouse") { $root = $el }
  }
  if (-not $root) { Start-Sleep -Milliseconds 500 }
}
if (-not $root) { "ABOUT: main window not found"; exit 1 }

function Find-Button($name) {
  $cond = New-Object System.Windows.Automation.AndCondition(
    (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)),
    (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $name)))
  return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}
function Get-StatusTexts {
  $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
  $texts = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
  return ($texts | ForEach-Object { $_.Current.Name } | Where-Object { $_ -match "Версия|верси|Проверя|скачан|Скачан|Доступна|последняя|Не удалось|обновлени" })
}

Start-Sleep -Milliseconds 1500
"ABOUT step 0: " + ((Get-StatusTexts) -join " | ")
$check = Find-Button "Проверить обновления"
if ($check) {
  $check.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
  "ABOUT: pressed «Проверить обновления»"
  Start-Sleep -Seconds 6
  "ABOUT step 1: " + ((Get-StatusTexts) -join " | ")
  Save-Shots "about_1_checked"
} else { "ABOUT: no «Проверить обновления» button (state: " + ((Get-StatusTexts) -join " | ") + ")" }

if ($Download) {
  $dl = Find-Button "Скачать и обновить"
  if (-not $dl) { "ABOUT: no «Скачать и обновить» button"; Save-Shots "about_2_nodownload"; exit 1 }
  $dl.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
  "ABOUT: pressed «Скачать и обновить»"
  $sw = [Diagnostics.Stopwatch]::StartNew()
  while ($sw.Elapsed.TotalSeconds -lt $TimeoutSec) {
    Start-Sleep -Seconds 5
    $st = (Get-StatusTexts) -join " | "
    if ($st -match "Скачано и проверено|Не удалось") { break }
  }
  "ABOUT step 2: " + ((Get-StatusTexts) -join " | ") + " after $([int]$sw.Elapsed.TotalSeconds) s"
  Save-Shots "about_3_downloaded"
  "ABOUT: install button present: " + [bool](Find-Button "Перезапустить и обновить")
  $inst = Find-Button "Перезапустить и обновить"
  if ($Install -and $inst) {
    $inst.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    "ABOUT: pressed «Перезапустить и обновить»"
    try { Wait-Process -Id $ProcessId -Timeout 30 -ErrorAction Stop } catch { }
    "ABOUT: app exited: " + -not [bool](Get-Process -Id $ProcessId -ErrorAction SilentlyContinue)
  }
}
