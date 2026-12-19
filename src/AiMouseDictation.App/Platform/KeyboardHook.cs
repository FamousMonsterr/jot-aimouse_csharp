using System.Runtime.InteropServices;
using AiMouseDictation.Core.Input;
using AiMouseDictation.Core.Mouse;

namespace AiMouseDictation.App.Platform;

/// <summary>A global low-level keyboard hook. Every key is given to the router — the buttons of the keyboard, any key among
/// them (Print Screen too: swallowed, it takes no picture). Our own synthetic keystrokes are ignored. Must be installed on a
/// thread with a message loop (the UI thread).</summary>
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

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private readonly KeyboardRouter _router;
    private readonly HookProc _proc;              // keep the delegate alive for the unmanaged caller
    private nint _hook;
    private bool _neverAct;                        // a demo or probe copy: the mode «tell of, do not act» never falls

    /// <summary>Shift, Ctrl, Alt and Win — the general codes and the left / right ones.</summary>
    private static readonly ushort[] ModifierKeys = [0x10, 0x11, 0x12, 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C];

    public KeyboardHook(KeyboardRouter router)
    {
        _router = router;
        _proc = Callback;
    }

    public bool IsInstalled => _hook != 0;

    /// <summary>A demo, screenshot or probe copy shares the keyboard with the user's real copy: its hook sees every key and
    /// swallows none — whatever its own throwaway settings say.</summary>
    public bool Passive { get; set; }

    /// <summary>True while the quick menu is open: then digits and Esc go to the menu.</summary>
    public Func<bool>? MenuOpen { get; set; }

    /// <summary>Receives key-down codes while the menu is open; returns true to swallow the key.</summary>
    public Func<ushort, bool>? MenuKey { get; set; }

    /// <summary>Set while a page waits for the key of a new button: the next key pressed is given to it and swallowed. The page
    /// is told whether a program sent the key (the on-screen keyboard of Windows): such a key is tapped, not held.</summary>
    public Func<ushort, ushort, bool, bool>? Captured
    {
        get => _router.Captured;
        set => _router.Captured = value;
    }

    /// <summary>A demo, screenshot or probe copy never does a key. Every change of the settings makes the program set the
    /// mode anew from the settings — and the throwaway settings of a copy have the box off. The first probe of 0.1.28 lost
    /// the mode that way: a real dictation of the copy began (2026-12-19).</summary>
    public bool NeverAct
    {
        set
        {
            _neverAct = value;
            if (value)
                _router.TestMode = true;
        }
    }

    /// <summary>True while the page tests its buttons: a key of a button is told of and swallowed, and nothing is done. A
    /// copy that never acts stays in it whatever is set.</summary>
    public bool TestMode
    {
        get => _router.TestMode;
        set => _router.TestMode = _neverAct || value;
    }

    /// <summary>Every key that went down and what became of it — for the card «Проверка кнопок» of the page.</summary>
    public event Action<KeySeen>? Seen
    {
        add => _router.Seen += value;
        remove => _router.Seen -= value;
    }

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
        if (Passive)
            return CallNext(code, wParam, lParam);
        var key = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
        // Only our OWN keystrokes pass on: they carry our tag (KeyboardInput). A keystroke of ANOTHER program is a key of the
        // user: they press Print Screen on the on-screen keyboard of Windows (osk.exe), which injects its keys. Until 0.1.28
        // every injected key was let through: the page never saw that Print Screen, and it took its picture (2026-12-19).
        if (key.dwExtraInfo == (nint)SyntheticTag)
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
        return _router.OnKey(isUp, vk, (key.flags & LlkhfInjected) != 0) ? 1 : CallNext(code, wParam, lParam);
    }

    /// <summary>The modifiers held right now, asked of the system: a key that another program swallowed before us is not
    /// held either, and the keys this hook swallows are never held (the system does not see them).</summary>
    public static ushort HeldModifiers()
    {
        ushort held = 0;
        foreach (var vk in ModifierKeys)
        {
            if ((GetAsyncKeyState(vk) & 0x8000) != 0)
                held |= KeyTrigger.BitOf(vk);
        }
        return held;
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
