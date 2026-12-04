using System.Runtime.InteropServices;

namespace AiMouseDictation.Core.Platform;

internal static partial class Native
{
    private const string Shell32 = "shell32.dll";
    internal const long WS_CAPTION = 0x00C00000, WS_THICKFRAME = 0x00040000;

    /// <summary>What the shell thinks the user is doing right now (QUNS_*).</summary>
    [DllImport(Shell32)] internal static extern int SHQueryUserNotificationState(out int state);
}

/// <summary>
/// Is a full-screen program in front — a game, a film, a video in the browser? Such a window covers its whole monitor
/// and has neither a title bar nor a frame (a maximised window keeps its title bar and leaves the taskbar its strip).
/// The shell is asked as well about what geometry cannot see: an exclusive Direct3D full screen, a slide show. The
/// shell's plain «busy» answer is not used: it stays on for a while after the full-screen program has gone.
/// </summary>
public static class FullScreen
{
    private const int QUNS_RUNNING_D3D_FULL_SCREEN = 3, QUNS_PRESENTATION_MODE = 4;
    private const int Tolerance = 2;
    private static readonly HashSet<string> NeverFullScreen = ["Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Shell_ChangeWindowMessageFilter"];

    /// <summary>True while a full-screen program is the window in front.</summary>
    public static bool InFront()
    {
        if (!OperatingSystem.IsWindows())
            return false;
        try
        {
            var window = Native.GetForegroundWindow();
            if (window == 0)
                return false;
            var name = new System.Text.StringBuilder(64);
            _ = Native.GetClassNameW(window, name, 64);
            if (NeverFullScreen.Contains(name.ToString()))
                return false;                               // the desktop, the taskbar
            if (LooksFullScreen(CoversMonitor(window), HasStyle(window, Native.WS_CAPTION), HasStyle(window, Native.WS_THICKFRAME)))
                return true;
            if (Native.SHQueryUserNotificationState(out var state) == 0)
                return state is QUNS_RUNNING_D3D_FULL_SCREEN or QUNS_PRESENTATION_MODE;
        }
        catch (Exception e)
        {
            AppLog.Info($"full screen: {e.GetType().Name}");
        }
        return false;
    }

    /// <summary>The decision on its own, for the checks: covers the monitor, no title bar, no frame.</summary>
    public static bool LooksFullScreen(bool coversMonitor, bool hasTitleBar, bool hasFrame) => coversMonitor && !hasTitleBar && !hasFrame;

    /// <summary>The window covers the whole monitor it stands on. A frameless window reaches exactly to its edges; a maximised one
    /// a few pixels beyond them, because of its invisible resize border.</summary>
    public static bool CoversMonitor(nint window)
    {
        if (!OperatingSystem.IsWindows())
            return false;
        var monitor = Native.MonitorFromWindow(window, Native.MONITOR_DEFAULTTONEAREST);
        var info = new Native.MONITORINFO { cbSize = (uint)Marshal.SizeOf<Native.MONITORINFO>() };
        if (window == 0 || monitor == 0 || !Native.GetMonitorInfoW(monitor, ref info) || !Native.GetWindowRect(window, out var rect))
            return false;
        var m = info.rcMonitor;
        return rect.Left <= m.Left + Tolerance && rect.Top <= m.Top + Tolerance && rect.Right >= m.Right - Tolerance && rect.Bottom >= m.Bottom - Tolerance;
    }

    private static bool HasStyle(nint window, long style) => (Native.GetWindowLong(window, Native.GWL_STYLE) & style) != 0;

    /// <summary>For the log and the checks: what the window in front is and why it counts as full screen or not.</summary>
    public static string Describe()
    {
        if (!OperatingSystem.IsWindows())
            return "not Windows";
        try
        {
            var window = Native.GetForegroundWindow();
            if (window == 0)
                return "no window in front";
            var name = new System.Text.StringBuilder(64);
            _ = Native.GetClassNameW(window, name, 64);
            var title = new System.Text.StringBuilder(64);
            _ = Native.GetWindowTextW(window, title, 64);
            _ = Native.GetWindowRect(window, out var rect);
            var covers = CoversMonitor(window);
            var style = Native.GetWindowLong(window, Native.GWL_STYLE);
            var shell = Native.SHQueryUserNotificationState(out var state) == 0 ? $"shell state {state}" : "shell not asked";
            return $"0x{window:X} '{name}' \"{title}\" {rect.Width}x{rect.Height} covers monitor={covers} title bar={(style & Native.WS_CAPTION) != 0} frame={(style & Native.WS_THICKFRAME) != 0}, {shell}";
        }
        catch (Exception e)
        {
            return e.GetType().Name;
        }
    }
}
