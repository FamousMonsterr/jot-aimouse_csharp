using System.Runtime.InteropServices;

namespace AiMouseDictation.Core.Platform;

/// <summary>Monitor geometry and window placement (physical pixels).</summary>
internal static partial class Native
{
    private const string Shcore = "shcore.dll";

    internal const int GWL_EXSTYLE = -20;
    internal const int GWL_STYLE = -16;
    internal const long WS_EX_NOACTIVATE = 0x08000000;
    internal const long WS_EX_TOOLWINDOW = 0x00000080;
    internal const long WS_EX_TRANSPARENT = 0x00000020;
    internal const long WS_EX_TOPMOST = 0x00000008;
    internal const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;
    internal const uint MONITOR_DEFAULTTONEAREST = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT
    {
        public int Left, Top, Right, Bottom;
        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct POINT
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MONITORINFO
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport(User32)] internal static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport(User32)] internal static extern nint MonitorFromPoint(POINT point, uint flags);
    [DllImport(User32, CharSet = CharSet.Unicode)] internal static extern bool GetMonitorInfoW(nint monitor, ref MONITORINFO info);
    [DllImport(Shcore)] internal static extern int GetDpiForMonitor(nint monitor, int type, out uint dpiX, out uint dpiY);
    [DllImport(User32)] internal static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);
    [DllImport(User32)] internal static extern bool GetWindowRect(nint hwnd, out RECT rect);
    [DllImport(User32)] internal static extern bool GetCursorPos(out POINT point);
    [DllImport(User32, EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtrW(nint hwnd, int index);
    [DllImport(User32, EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtrW(nint hwnd, int index, nint newLong);

    internal static long GetWindowLong(nint hwnd, int index) => GetWindowLongPtrW(hwnd, index);
    internal static void SetWindowLong(nint hwnd, int index, long value) => SetWindowLongPtrW(hwnd, index, (nint)value);
}

/// <summary>A monitor work area in physical pixels.</summary>
public readonly record struct ScreenArea(int Left, int Top, int Width, int Height, double Scale)
{
    public int Right => Left + Width;
    public int Bottom => Top + Height;
}

public static class Screens
{
    public static ScreenArea ForWindow(nint hwnd)
    {
        if (!OperatingSystem.IsWindows())
            return new ScreenArea(0, 0, 1920, 1080, 1.0);
        var monitor = Native.MonitorFromWindow(hwnd, Native.MONITOR_DEFAULTTONEAREST);
        return FromMonitor(monitor);
    }

    public record struct Point(int X, int Y);

    public static Point Cursor
    {
        get
        {
            if (!OperatingSystem.IsWindows())
                return new Point(0, 0);
            Native.GetCursorPos(out var point);
            return new Point(point.X, point.Y);
        }
    }

    public static ScreenArea ForCursor()
    {
        if (!OperatingSystem.IsWindows())
            return new ScreenArea(0, 0, 1920, 1080, 1.0);
        Native.GetCursorPos(out var point);
        return FromMonitor(Native.MonitorFromPoint(point, Native.MONITOR_DEFAULTTONEAREST));
    }

    private static ScreenArea FromMonitor(nint monitor)
    {
        var info = new Native.MONITORINFO { cbSize = (uint)Marshal.SizeOf<Native.MONITORINFO>() };
        if (monitor == 0 || !Native.GetMonitorInfoW(monitor, ref info))
            return new ScreenArea(0, 0, 1920, 1080, 1.0);
        var scale = 1.0;
        if (Native.GetDpiForMonitor(monitor, 0, out var dx, out _) == 0 && dx > 0)
            scale = dx / 96.0;
        return new ScreenArea(info.rcWork.Left, info.rcWork.Top, info.rcWork.Width, info.rcWork.Height, scale);
    }
}
