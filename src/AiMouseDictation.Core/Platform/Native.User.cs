using static AiMouseDictation.Core.Platform.Native;
using System.Runtime.InteropServices;
using System.Text;

namespace AiMouseDictation.Core.Platform;

/// <summary>Win32 declarations for windows, keyboard input and the clipboard (user32 / kernel32 / dwmapi).</summary>
internal static partial class Native
{
    private const string User32 = "user32.dll";
    private const string Dwmapi = "dwmapi.dll";

    internal const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    internal const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    internal const uint GMEM_MOVEABLE = 0x0002;
    public const uint CF_UNICODETEXT = 13;
    internal const uint INPUT_KEYBOARD = 1;
    internal const uint KEYEVENTF_KEYUP = 0x0002;
    internal const uint KEYEVENTF_UNICODE = 0x0004;
    internal const ushort VK_CONTROL = 0x11, VK_V = 0x56, VK_C = 0x43, VK_RETURN = 0x0D, VK_MENU = 0x12;
    /// <summary>Tag for our synthetic keystrokes (as Jot does), so hooks can tell them from real ones.</summary>
    internal const nint SyntheticTag = 0x4A4F0001;
    internal const int DWMWA_CLOAKED = 14;

    internal delegate void WinEventDelegate(nint hook, uint evt, nint hwnd, int idObject, int idChild, uint thread, uint time);

    [StructLayout(LayoutKind.Sequential)]
    internal struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public nint dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MOUSEINPUT
    {
        public int dx, dy;
        public uint mouseData, dwFlags, time;
        public nint dwExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    internal struct INPUTUNION
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct INPUT
    {
        public uint type;
        public INPUTUNION u;
    }

    /// <summary>Where the keyboard focus of a thread is (GetGUIThreadInfo).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct GUITHREADINFO
    {
        public uint cbSize, flags;
        public nint hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret;
        public RECT rcCaret;
    }

    internal delegate nint WindowProcedure(nint hwnd, uint message, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct WNDCLASS
    {
        public uint style;
        public nint lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public nint hInstance, hIcon, hCursor, hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MSG
    {
        public nint hwnd;
        public uint message;
        public nint wParam, lParam;
        public uint time;
        public int x, y;
    }

    [DllImport(User32)] internal static extern nint GetForegroundWindow();
    [DllImport(User32)] internal static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);
    [DllImport(User32)] internal static extern bool SetForegroundWindow(nint hwnd);
    [DllImport(User32)] internal static extern bool ShowWindow(nint hwnd, int command);
    [DllImport(User32)] internal static extern bool BringWindowToTop(nint hwnd);
    [DllImport(User32)] internal static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);
    [DllImport(User32)] internal static extern bool IsWindow(nint hwnd);
    [DllImport(User32, CharSet = CharSet.Unicode)] internal static extern int GetClassNameW(nint hwnd, StringBuilder name, int max);
    [DllImport(User32, CharSet = CharSet.Unicode)] internal static extern int GetWindowTextW(nint hwnd, StringBuilder text, int max);
    [DllImport(User32, CharSet = CharSet.Unicode)] internal static extern int GetWindowTextLengthW(nint hwnd);
    [DllImport(User32)] internal static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport(User32)] internal static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport(User32)] internal static extern bool OpenClipboard(nint owner);
    [DllImport(User32)] internal static extern bool EmptyClipboard();
    [DllImport(User32)] internal static extern bool CloseClipboard();
    [DllImport(User32)] internal static extern nint SetClipboardData(uint format, nint data);
    [DllImport(User32)] internal static extern nint GetClipboardData(uint format);
    [DllImport(User32)] internal static extern uint EnumClipboardFormats(uint format);
    [DllImport(User32)] internal static extern uint GetClipboardSequenceNumber();
    [DllImport(User32)] internal static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport(User32)] internal static extern uint MapVirtualKeyW(uint code, uint mapType);
    [DllImport(User32)] internal static extern bool GetGUIThreadInfo(uint threadId, ref GUITHREADINFO info);
    [DllImport(User32, CharSet = CharSet.Unicode)] internal static extern ushort RegisterClassW(ref WNDCLASS windowClass);
    [DllImport(User32, CharSet = CharSet.Unicode)] internal static extern nint CreateWindowExW(uint exStyle, string className, string windowName, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);
    [DllImport(User32)] internal static extern nint DefWindowProcW(nint hwnd, uint message, nint wParam, nint lParam);
    [DllImport(User32)] internal static extern int GetMessageW(out MSG message, nint hwnd, uint min, uint max);
    [DllImport(User32)] internal static extern bool TranslateMessage(ref MSG message);
    [DllImport(User32)] internal static extern nint DispatchMessageW(ref MSG message);
    [DllImport(Kernel32, CharSet = CharSet.Unicode)] internal static extern nint GetModuleHandleW(string? moduleName);
    [DllImport(User32)] internal static extern nint SetWinEventHook(uint min, uint max, nint module, WinEventDelegate proc, uint processId, uint threadId, uint flags);
    [DllImport(User32)] internal static extern bool UnhookWinEvent(nint hook);
    [DllImport(User32)] internal static extern bool IsIconic(nint hwnd);
    [DllImport(Dwmapi)] internal static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);

    [DllImport(Kernel32, SetLastError = true)]
    internal static extern nint GlobalAlloc(uint flags, nint bytes);

    [DllImport(Kernel32, SetLastError = true)]
    internal static extern nint GlobalLock(nint memory);

    [DllImport(Kernel32, SetLastError = true)]
    internal static extern bool GlobalUnlock(nint memory);

    [DllImport(Kernel32, SetLastError = true)]
    internal static extern nint GlobalSize(nint memory);

    [DllImport(Kernel32, SetLastError = true)]
    internal static extern nint GlobalFree(nint memory);

    [DllImport(Kernel32)]
    internal static extern uint GetCurrentThreadId();
}

/// <summary>Keyboard input via SendInput. Never touches the mouse; every keystroke carries our tag.</summary>
public static class KeyboardInput
{
    /// <summary>A keystroke as the keyboard would send it: the virtual key and its scan code. Programs that read
    /// the scan code (editors telling keys apart by it) ignore a key that has none.</summary>
    private static INPUT Key(ushort vk, uint flags) => new()
    {
        type = Native.INPUT_KEYBOARD,
        u = new Native.INPUTUNION { ki = new Native.KEYBDINPUT { wVk = vk, wScan = (ushort)Native.MapVirtualKeyW(vk, 0), dwFlags = flags, time = 0, dwExtraInfo = Native.SyntheticTag } },
    };

    private static INPUT UnicodeKey(ushort code, uint flags) => new()
    {
        type = Native.INPUT_KEYBOARD,
        u = new Native.INPUTUNION { ki = new Native.KEYBDINPUT { wVk = 0, wScan = code, dwFlags = flags | Native.KEYEVENTF_UNICODE, time = 0, dwExtraInfo = Native.SyntheticTag } },
    };

    private static bool Send(params INPUT[] inputs) =>
        OperatingSystem.IsWindows() && Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Native.INPUT>()) == inputs.Length;

    public static bool CtrlKey(ushort vk) =>
        Send(Key(Native.VK_CONTROL, 0), Key(vk, 0), Key(vk, Native.KEYEVENTF_KEYUP), Key(Native.VK_CONTROL, Native.KEYEVENTF_KEYUP));

    public static bool Paste() => CtrlKey(Native.VK_V);

    public static bool Copy() => CtrlKey(Native.VK_C);

    public static bool PressEnter() => Send(Key(Native.VK_RETURN, 0), Key(Native.VK_RETURN, Native.KEYEVENTF_KEYUP));

    /// <summary>A key combination («Ctrl + Shift + M»): the keys go down in order and come up in reverse, as a hand does it.</summary>
    public static bool SendCombo(ReadOnlySpan<ushort> keys)
    {
        if (keys.Length is 0 or > 5)
            return false;
        var inputs = new INPUT[keys.Length * 2];
        var i = 0;
        foreach (var key in keys)
            inputs[i++] = Key(key, 0);
        for (var k = keys.Length - 1; k >= 0; k--)
            inputs[i++] = Key(keys[k], Native.KEYEVENTF_KEYUP);
        return Send(inputs);
    }

    /// <summary>Types text as Unicode keystrokes. Newlines become Enter. The clipboard is not touched.</summary>
    public static bool TypeText(string text)
    {
        var units = text.ToCharArray();      // UTF-16 code units; surrogate pairs arrive as two units
        var inputs = new List<INPUT>(units.Length * 2);
        foreach (var ch in units)
        {
            if (ch == '\r')
                continue;
            if (ch == '\n')
            {
                inputs.Add(Key(Native.VK_RETURN, 0));
                inputs.Add(Key(Native.VK_RETURN, Native.KEYEVENTF_KEYUP));
                continue;
            }
            inputs.Add(UnicodeKey(ch, 0));
            inputs.Add(UnicodeKey(ch, Native.KEYEVENTF_KEYUP));
        }
        for (var i = 0; i < inputs.Count; i += 64)
        {
            var batch = inputs.GetRange(i, Math.Min(64, inputs.Count - i)).ToArray();
            if (!Send(batch))
                return false;
            Thread.Sleep(10);
        }
        return true;
    }
}

/// <summary>Clipboard with a snapshot: the user's clipboard is restored a second after our paste,
/// provided nothing else changed it in the meantime (as Jot does).</summary>
public static class Clipboard
{
    public sealed record Snapshot(List<(uint Format, byte[] Data)> Items)
    {
        public static readonly Snapshot Empty = new([]);
    }

    /// <summary>The clipboard as it is now. Null when it could not be opened (a program is reading it): nothing may be
    /// restored then — an empty snapshot put back would wipe the user's clipboard.</summary>
    public static Snapshot? Take()
    {
        if (!OperatingSystem.IsWindows())
            return null;
        for (var attempt = 0; ; attempt++)
        {
            if (Native.OpenClipboard(0))
                break;
            if (attempt == 19)
                return null;
            Thread.Sleep(25);
        }
        try
        {
            var items = new List<(uint, byte[])>();
            uint format = 0;
            while ((format = Native.EnumClipboardFormats(format)) != 0)
            {
                var handle = Native.GetClipboardData(format);
                if (handle == 0)
                    continue;
                var size = Native.GlobalSize(handle);
                if (size == 0 || size > 64 * 1024 * 1024)
                    continue;                 // not a movable block (bitmap, metafile) or absurdly large
                var pointer = Native.GlobalLock(handle);
                if (pointer == 0)
                    continue;
                try
                {
                    var data = new byte[size];
                    Marshal.Copy(pointer, data, 0, (int)size);
                    items.Add((format, data));
                }
                finally
                {
                    Native.GlobalUnlock(handle);
                }
            }
            return new Snapshot(items);
        }
        finally
        {
            Native.CloseClipboard();
        }
    }

    /// <summary>Waits until the clipboard can be opened. A program that is reading the clipboard (a clipboard manager that
    /// takes every new entry at once) makes the next paste fail silently: the target's paste cannot open the clipboard.</summary>
    public static bool WaitUntilFree(TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (true)
        {
            if (Native.OpenClipboard(0))
            {
                Native.CloseClipboard();
                return true;
            }
            if (DateTime.UtcNow > until)
                return false;
            Thread.Sleep(10);
        }
    }

    /// <summary>Replaces the clipboard contents. Returns false when the clipboard could not be opened.</summary>
    public static bool Set(Snapshot? snapshot)
    {
        if (!OperatingSystem.IsWindows() || snapshot is null)
            return false;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (Native.OpenClipboard(0))
                break;
            Thread.Sleep(50);
            if (attempt == 9)
                return false;
        }
        try
        {
            Native.EmptyClipboard();
            foreach (var (format, data) in snapshot.Items)
            {
                var handle = Native.GlobalAlloc(Native.GMEM_MOVEABLE, data.Length);
                if (handle == 0)
                    continue;
                var pointer = Native.GlobalLock(handle);
                if (pointer == 0)
                {
                    Native.GlobalFree(handle);
                    continue;
                }
                Marshal.Copy(data, 0, pointer, data.Length);
                Native.GlobalUnlock(pointer);
                Native.SetClipboardData(format, handle);   // the system now owns the block
            }
            return true;
        }
        finally
        {
            Native.CloseClipboard();
        }
    }

    /// <summary>Changes whenever the clipboard contents change (what RestoreAfter watches).</summary>
    public static uint Sequence => Native.GetClipboardSequenceNumber();

    /// <summary>The Unicode text of a snapshot (null when there is none or the clipboard could not be read).</summary>
    public static string? TextOf(Snapshot? snapshot)
    {
        if (snapshot is null)
            return null;
        foreach (var (format, data) in snapshot.Items)
        {
            if (format != Native.CF_UNICODETEXT || data.Length < 2)
                continue;
            return Encoding.Unicode.GetString(data).TrimEnd('\0');
        }
        return null;
    }

    public static Snapshot TextOnly(string text)
    {
        var bytes = Encoding.Unicode.GetBytes(text + "\0");
        return new Snapshot([(Native.CF_UNICODETEXT, bytes)]);
    }

    public static bool SetText(string text, Snapshot? previous, out uint sequence)
    {
        sequence = 0;
        if (!Set(TextOnly(text)))
            return false;
        sequence = Native.GetClipboardSequenceNumber();
        return true;
    }

    /// <summary>Puts the user's clipboard back — unless something else was copied in the meantime. The sequence number is only a
    /// fast path: a reader alone changes it (asking for CF_TEXT of a Unicode clipboard makes the system synthesize it), so when it
    /// differs the clipboard is read: as long as it still holds our text, nothing else was copied.</summary>
    public static void RestoreAfter(Snapshot? snapshot, uint sequence, string text, TimeSpan delay)
    {
        if (snapshot is null)
            return;
        Task.Delay(delay).ContinueWith(_ =>
        {
            var current = Native.GetClipboardSequenceNumber();
            var ours = current == sequence || TextOf(Take()) == text;
            var restored = ours && Set(snapshot);
            AppLog.Info($"insert: clipboard restore: sequence {sequence} -> {current}, {(ours ? "still our text" : "something else was copied")}, restored={restored}");
        }, TaskScheduler.Default);
    }
}
