using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using AiMouseDictation.Core.Platform;
using static AiMouseDictation.Core.Platform.Native;

namespace AiMouseDictation.Core.Input;

/// <summary>Knows which window of which app the user is working in.</summary>
public interface IForegroundTracker
{
    /// <summary>The last window the user was in, excluding our own windows and the shell.</summary>
    nint LastUserWindow { get; }
    nint ForegroundWindow { get; }
    string ProcessName(nint hwnd);
    string WindowTitle(nint hwnd);
    uint ProcessId(nint hwnd);
}

public sealed class NullForegroundTracker : IForegroundTracker
{
    public nint LastUserWindow => 0;
    public nint ForegroundWindow => 0;
    public string ProcessName(nint hwnd) => "";
    public string WindowTitle(nint hwnd) => "";
    public uint ProcessId(nint hwnd) => 0;
}

/// <summary>Follows the foreground window with a WinEvent hook. Must be installed on a thread
/// that runs a message loop (the UI thread).</summary>
public sealed class ForegroundTracker : IForegroundTracker, IDisposable
{
    private static readonly HashSet<string> ShellClasses = ["Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW", "Shell_ChangeWindowMessageFilter"];
    private readonly WinEventDelegate _proc;
    private nint _hook;
    private volatile nint _last;
    private readonly uint _ownProcessId = (uint)Environment.ProcessId;

    public ForegroundTracker()
    {
        _proc = OnForeground;
    }

    public nint LastUserWindow => _last;
    public nint ForegroundWindow => OperatingSystem.IsWindows() ? GetForegroundWindow() : 0;

    public void Install()
    {
        if (!OperatingSystem.IsWindows())
            return;
        _hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, 0, _proc, 0, 0, WINEVENT_OUTOFCONTEXT);
        var fg = GetForegroundWindow();
        if (!IsOurs(fg))
            _last = fg;
        AppLog.Info($"foreground tracker installed (hook {_hook != 0}, current {ProcessName(fg)})");
    }

    private void OnForeground(nint hook, uint evt, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (!IsOurs(hwnd))
            _last = hwnd;
    }

    private bool IsOurs(nint hwnd)
    {
        if (hwnd == 0 || !IsWindow(hwnd))
            return true;
        _ = GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == _ownProcessId)
            return true;
        var sb = new StringBuilder(64);
        _ = GetClassNameW(hwnd, sb, sb.Capacity);
        if (ShellClasses.Contains(sb.ToString()))
            return true;
        try
        {
            if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 && cloaked != 0)
                return true;
        }
        catch { }
        return false;
    }

    public uint ProcessId(nint hwnd)
    {
        if (hwnd == 0 || !OperatingSystem.IsWindows())
            return 0;
        _ = GetWindowThreadProcessId(hwnd, out var pid);
        return pid;
    }

    public string ProcessName(nint hwnd)
    {
        var pid = ProcessId(hwnd);
        if (pid == 0)
            return "";
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName;
        }
        catch
        {
            return "";
        }
    }

    public string WindowTitle(nint hwnd)
    {
        if (hwnd == 0 || !OperatingSystem.IsWindows())
            return "";
        var length = GetWindowTextLengthW(hwnd);
        var sb = new StringBuilder(length + 1);
        _ = GetWindowTextW(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    public void Dispose()
    {
        if (_hook != 0)
            UnhookWinEvent(_hook);
        _hook = 0;
    }
}
