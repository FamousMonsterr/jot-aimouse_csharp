using System.Runtime.InteropServices;
using static AiMouseDictation.Core.Platform.Native;

namespace AiMouseDictation.Core.Platform;

/// <summary>Window-style helpers for the pill and other frames (physical pixels).</summary>
public static class WindowInterop
{
    public record struct Rect(int Left, int Top, int Width, int Height);

    /// <summary>Makes the window a tool window that never takes the focus.</summary>
    public static void MakeNonActivating(nint hwnd)
    {
        if (!OperatingSystem.IsWindows() || hwnd == 0)
            return;
        var ex = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST);
    }

    /// <summary>WS_EX_TRANSPARENT: mouse messages pass through to the windows below.</summary>
    public static void SetClickThrough(nint hwnd, bool passThrough)
    {
        if (!OperatingSystem.IsWindows() || hwnd == 0)
            return;
        var ex = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, passThrough ? ex | WS_EX_TRANSPARENT : ex & ~WS_EX_TRANSPARENT);
    }

    public static Rect? GetRect(nint hwnd)
    {
        if (!OperatingSystem.IsWindows() || hwnd == 0 || !GetWindowRect(hwnd, out var rect))
            return null;
        return new Rect(rect.Left, rect.Top, rect.Width, rect.Height);
    }

    public static (long Style, long ExStyle) GetStyles(nint hwnd) =>
        OperatingSystem.IsWindows() && hwnd != 0 ? (GetWindowLong(hwnd, GWL_STYLE), GetWindowLong(hwnd, GWL_EXSTYLE)) : (0, 0);

    public static void Move(nint hwnd, int x, int y) =>
        SetWindowPos(hwnd, 0, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
}
