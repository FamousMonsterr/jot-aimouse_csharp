# Drives the app's OWN windows through UI Automation (no mouse, no keyboard, nothing else is touched):
#  - tray: looks for a notification-area button whose name starts with the tooltip;
#  - onboarding: walks every step with the Next button.
# Usage: pwsh -NoProfile -File tools/uia_walk.ps1 [-ProcessName AiMouseDictation] [-WalkOnboarding] [-OutDir <dir>]
param(
  [string]$ProcessName = "AiMouseDictation",
  [switch]$WalkOnboarding,
  [string]$OutDir = "",
  [int]$CaptureMs = 1200
)
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Drawing
if ($OutDir) { New-Item -ItemType Directory -Force -Path $OutDir | Out-Null }

function Get-AppRoot($name) {
  $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $name)
  return [System.Windows.Automation.AutomationElement]::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Children, $cond)
}
function Get-ById($root, $id) {
  $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
  return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

# ---- tray: notification-area buttons (names come from the tooltip)
$trayCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ClassNameProperty, "Shell_TrayWnd")
$taskbar = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Children, $trayCond)
if ($taskbar) {
  $buttonCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
  $buttons = $taskbar.FindAll([System.Windows.Automation.TreeScope]::Descendants, $buttonCond)
  $mine = $buttons | Where-Object { $_.Current.Name -like "Диктовка AiMouse*" }
  if ($mine) { "TRAY: found notification-area button '" + $mine[0].Current.Name + "'" } else { "TRAY: button not found among " + $buttons.Count + " taskbar buttons (it may be hidden in the overflow area)" }
} else { "TRAY: taskbar not found" }

if (-not $WalkOnboarding) { exit 0 }

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class OwnWinCap {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
  public static System.Collections.Generic.List<IntPtr> ForPid(uint pid) {
    var list = new System.Collections.Generic.List<IntPtr>();
    EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (p == pid && IsWindowVisible(h)) list.Add(h); return true; }, IntPtr.Zero);
    return list;
  }
}
'@
function Save-Shots($tag) {
  if (-not $OutDir) { return }
  [void][OwnWinCap]::SetThreadDpiAwarenessContext([IntPtr](-4))
  foreach ($p in Get-Process -Name $ProcessName -ErrorAction SilentlyContinue) {
    foreach ($h in [OwnWinCap]::ForPid([uint32]$p.Id)) {
      $r = New-Object OwnWinCap+RECT
      [void][OwnWinCap]::GetWindowRect($h, [ref]$r)
      $w = $r.R - $r.L; $hgt = $r.B - $r.T
      if ($w -lt 200 -or $hgt -lt 150) { continue }
      $bmp = New-Object System.Drawing.Bitmap $w, $hgt
      $g = [System.Drawing.Graphics]::FromImage($bmp); $hdc = $g.GetHdc()
      [void][OwnWinCap]::PrintWindow($h, $hdc, 2); $g.ReleaseHdc($hdc); $g.Dispose()
      $bmp.Save((Join-Path $OutDir ("{0}.png" -f $tag)), [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
    }
  }
}

# ---- onboarding walk
$root = $null
for ($i = 0; $i -lt 20 -and -not $root; $i++) { $root = Get-AppRoot "Настройка диктовки"; if (-not $root) { Start-Sleep -Milliseconds 500 } }
if (-not $root) { "ONBOARDING: window not found"; exit 1 }
$steps = 0
while ($steps -lt 10) {
  Start-Sleep -Milliseconds $CaptureMs
  Save-Shots ("step_{0:00}" -f $steps)
  $titleCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, "TitleText")
  $title = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $titleCond)
  $next = Get-ById $root "NextButton"
  $header = if ($title) { $title.Current.Name } else { "?" }
  $caption = if ($next) { $next.Current.Name } else { "(no Next button)" }
  "STEP {0}: '{1}'  button='{2}' enabled={3}" -f $steps, $header, $caption, $(if ($next) { $next.Current.IsEnabled } else { $false })
  if (-not $next -or -not $next.Current.IsEnabled) { break }
  $pattern = $next.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
  $pattern.Invoke()
  $steps++
  Start-Sleep -Milliseconds 700
  # the window closes on the last step
  $root = Get-AppRoot "Настройка диктовки"
  if (-not $root) { "ONBOARDING: closed after step $($steps - 1)"; break }
}
