# Captures the visible top-level windows of one process again and again (window content only,
# via PrintWindow, so unrelated windows on screen are not captured) into numbered PNG files.
# Usage: pwsh -NoProfile -File gallery_shots.ps1 -ProcessName AiMouseDictation -OutDir <dir> -Count 24 -IntervalMs 1100
param(
  [Parameter(Mandatory)][string]$ProcessName,
  [Parameter(Mandatory)][string]$OutDir,
  [int]$Count = 24,
  [int]$IntervalMs = 1100,
  [int]$MinWidth = 60,
  [int]$MinHeight = 40
)
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class WinCap2 {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
  public static List<IntPtr> ForPid(uint pid) {
    var list = new List<IntPtr>();
    EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (p == pid && IsWindowVisible(h)) list.Add(h); return true; }, IntPtr.Zero);
    return list;
  }
}
'@
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
[void][WinCap2]::SetThreadDpiAwarenessContext([IntPtr](-4))
for ($i = 1; $i -le $Count; $i++) {
  $procs = Get-Process -Name $ProcessName -ErrorAction SilentlyContinue
  $n = 0
  foreach ($p in $procs) {
    foreach ($h in [WinCap2]::ForPid([uint32]$p.Id)) {
      $r = New-Object WinCap2+RECT
      [void][WinCap2]::GetWindowRect($h, [ref]$r)
      $w = $r.R - $r.L; $hgt = $r.B - $r.T
      if ($w -lt $MinWidth -or $hgt -lt $MinHeight) { continue }
      $n++
      $bmp = New-Object System.Drawing.Bitmap $w, $hgt
      $g = [System.Drawing.Graphics]::FromImage($bmp)
      $hdc = $g.GetHdc()
      $ok = [WinCap2]::PrintWindow($h, $hdc, 2)
      $g.ReleaseHdc($hdc); $g.Dispose()
      $c = New-Object System.Text.StringBuilder 256; [void][WinCap2]::GetClassNameW($h, $c, 256)
      $file = Join-Path $OutDir ("{0:00}_{1}x{2}_{3}.png" -f $i, $w, $hgt, $c.ToString().Substring(0, [Math]::Min(8, $c.Length)))
      $bmp.Save($file, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
      "{0:00} {1:HH:mm:ss.fff} {2}x{3} ok={4}" -f $i, (Get-Date), $w, $hgt, $ok
    }
  }
  if (-not $procs) { "{0:00} process gone" -f $i; break }
  if ($n -eq 0) { "{0:00} no window" -f $i }
  Start-Sleep -Milliseconds $IntervalMs
}
