using System.Runtime.InteropServices;

namespace AiMouseDictation.Core.Platform;

/// <summary>How long nobody has touched the mouse or the keyboard (as the screen saver sees it).</summary>
public static class UserActivity
{
    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint Size;
        public uint Time;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);

    /// <summary>Milliseconds since the last mouse movement, button or key, on the whole desktop.</summary>
    public static long IdleMilliseconds()
    {
        if (!OperatingSystem.IsWindows())
            return 0;
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref info))
            return 0;
        return Math.Max(0, (long)unchecked((uint)Environment.TickCount - info.Time));
    }
}
