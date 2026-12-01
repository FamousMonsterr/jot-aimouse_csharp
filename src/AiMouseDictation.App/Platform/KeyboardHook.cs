using System.Runtime.InteropServices;
using AiMouseDictation.Core.Input;
using AiMouseDictation.Core.Sessions;

namespace AiMouseDictation.App.Platform;

/// <summary>A global low-level keyboard hook feeding the hotkey grammar. Must be installed on a
/// thread with a message loop (the UI thread). Our own synthetic keystrokes are ignored.</summary>
public sealed class KeyboardHook : IDisposable
{
    private const int WhKeyboardLl = 13;
    private const uint LlkhfInjected = 0x10;
    private const long SyntheticTag = 0x4A4F0001;

    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLlHookStruct
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public nint dwExtraInfo;
    }

    private delegate nint HookProc(int code, nint wParam, nint lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetWindowsHookEx(int idHook, HookProc proc, nint module, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(nint hook);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandleW(string? moduleName);

    private readonly HotkeyProcessor _processor;
    private readonly Func<ushort> _hotkeyVk;
    private readonly Func<DictationState> _sessionState;
    private readonly Action<DictationState>? _cancelSession;
    private readonly HookProc _proc;              // keep the delegate alive for the unmanaged caller
    private nint _hook;
    private bool _down;

    public KeyboardHook(HotkeyProcessor processor, Func<ushort> hotkeyVk, Func<DictationState> sessionState, Action<DictationState> cancelSession)
    {
        _processor = processor;
        _hotkeyVk = hotkeyVk;
        _sessionState = sessionState;
        _cancelSession = cancelSession;
        _proc = Callback;
    }

    public bool IsInstalled => _hook != 0;

    /// <summary>True while the quick menu is open: then digits and Esc go to the menu.</summary>
    public Func<bool>? MenuOpen { get; set; }

    /// <summary>Receives key-down codes while the menu is open; returns true to swallow the key.</summary>
    public Func<ushort, bool>? MenuKey { get; set; }

    public bool Install()
    {
        if (!OperatingSystem.IsWindows())
            return false;
        _hook = SetWindowsHookEx(WhKeyboardLl, _proc, GetModuleHandleW(null), 0);
        AiMouseDictation.Core.AppLog.Info(_hook != 0 ? "keyboard hook installed" : "keyboard hook failed");
        return _hook != 0;
    }

    private nint Callback(int code, nint wParam, nint lParam)
    {
        if (code != 0)
            return CallNext(code, wParam, lParam);
        var key = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
        if ((key.flags & LlkhfInjected) != 0 || key.dwExtraInfo == (nint)SyntheticTag)
            return CallNext(code, wParam, lParam);
        var message = (int)wParam;                  // WM_KEYDOWN 0x100, WM_KEYUP 0x101, WM_SYSKEYDOWN 0x104, WM_SYSKEYUP 0x105
        var isUp = message is 0x101 or 0x105;
        var vk = (ushort)key.vkCode;
        if (MenuOpen?.Invoke() == true)
        {
            if (isUp)
                return CallNext(code, wParam, lParam);
            return MenuKey?.Invoke(vk) == true ? 1 : CallNext(code, wParam, lParam);
        }
        if (_hotkeyVk() == 0)
            return CallNext(code, wParam, lParam);
        var isHotkey = vk == _hotkeyVk();
        var swallow = false;
        if (isUp)
        {
            if (!isHotkey || !_down)
                return CallNext(code, wParam, lParam);
            _down = false;
            swallow = _processor.KeyUp();
        }
        else
        {
            if (_down && isHotkey)
                return CallNext(code, wParam, lParam);        // autorepeat
            if (isHotkey)
                _down = true;
            if (vk == HotkeyKeys.Escape && _processor.CurrentPhase == HotkeyProcessor.Phase.Idle)
            {
                // Esc cancels a session started from the mouse or the UI, as in Jot.
                var state = _sessionState();
                if (state.Kind is DictationStateKind.Warming or DictationStateKind.Recording)
                    _cancelSession(state);
                return CallNext(code, wParam, lParam);
            }
            swallow = _processor.KeyDown(isHotkey, vk == HotkeyKeys.Space, vk == HotkeyKeys.Escape);
        }
        return swallow ? 1 : CallNext(code, wParam, lParam);
    }

    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hhk, int nCode, nint wParam, nint lParam);

    private nint CallNext(int code, nint wParam, nint lParam) => CallNextHookEx(_hook, code, wParam, lParam);

    public void Dispose()
    {
        if (_hook != 0)
            UnhookWindowsHookEx(_hook);
        _hook = 0;
    }
}
