using System.Runtime.InteropServices;
using System.Text;

namespace AiMouseDictation.Core.Platform;

/// <summary>
/// Puts text on the clipboard as a promise and tells when a program actually takes it. Nothing is rendered at
/// first: the clipboard only announces the format, and the moment a program pastes and asks for the text, Windows
/// turns to the owner window (WM_RENDERFORMAT). That request is the one reliable sign that a paste happened —
/// a Ctrl+V that nobody handles looks exactly like one that worked. One hidden window on its own thread owns the
/// clipboard for the whole process.
/// </summary>
public sealed class DeferredText
{
    private const uint WM_RENDERFORMAT = 0x0305, WM_RENDERALLFORMATS = 0x0306, WM_DESTROYCLIPBOARD = 0x0307;
    private static readonly Lazy<DeferredText> Instance = new(() => new DeferredText());
    private readonly object _gate = new();
    private readonly ManualResetEventSlim _read = new(false);
    private readonly Native.WindowProcedure _procedure;
    private nint _window;
    private string? _text;
    private bool _putting;

    private DeferredText()
    {
        var ready = new ManualResetEventSlim();
        var thread = new Thread(() => Run(ready)) { IsBackground = true, Name = "clipboard text" };
        _procedure = Procedure;
        thread.Start();
        ready.Wait();
    }

    /// <summary>The text on the clipboard, not rendered yet. Null when the clipboard could not be opened: the
    /// caller then pastes the plain way, without the check.</summary>
    public static Promise? Put(string text)
    {
        if (!OperatingSystem.IsWindows())
            return null;
        var owner = Instance.Value;
        if (owner._window == 0)
            return null;
        lock (owner._gate)
        {
            owner._text = text;
            owner._putting = true;
            owner._read.Reset();
        }
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                if (Native.OpenClipboard(owner._window))
                    break;
                if (attempt == 9)
                {
                    lock (owner._gate)
                        owner._text = null;
                    return null;
                }
                Thread.Sleep(50);
            }
            try
            {
                Native.EmptyClipboard();
                Native.SetClipboardData(Native.CF_UNICODETEXT, 0);      // the promise: no data yet
            }
            finally
            {
                Native.CloseClipboard();
            }
            return new Promise(owner);
        }
        finally
        {
            lock (owner._gate)
                owner._putting = false;
        }
    }

    /// <summary>Waits until a program asks for the text (it pastes), or the timeout is over.</summary>
    public sealed class Promise(DeferredText owner)
    {
        public bool WaitUntilRead(TimeSpan timeout) => owner._read.Wait(timeout);
    }

    private void Run(ManualResetEventSlim ready)
    {
        var module = Native.GetModuleHandleW(null);
        const string name = "AiMouseDictation.Clipboard";
        var windowClass = new Native.WNDCLASS { lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_procedure), hInstance = module, lpszClassName = name };
        Native.RegisterClassW(ref windowClass);
        _window = Native.CreateWindowExW(0, name, "AiMouseDictation", 0, 0, 0, 0, 0, 0, 0, module, 0);
        ready.Set();
        while (Native.GetMessageW(out var message, 0, 0, 0) > 0)
        {
            Native.TranslateMessage(ref message);
            Native.DispatchMessageW(ref message);
        }
    }

    private nint Procedure(nint hwnd, uint message, nint wParam, nint lParam)
    {
        switch (message)
        {
            case WM_RENDERFORMAT:                 // a program is pasting
                if ((uint)wParam == Native.CF_UNICODETEXT)
                    Render();
                return 0;
            case WM_RENDERALLFORMATS:             // the window goes away while it still owes the text
                Render();
                return 0;
            case WM_DESTROYCLIPBOARD:             // another program (or our own restore) took the clipboard
                lock (_gate)
                {
                    if (!_putting)
                        _text = null;
                }
                return 0;
            default:
                return Native.DefWindowProcW(hwnd, message, wParam, lParam);
        }
    }

    private void Render()
    {
        string? text;
        lock (_gate)
            text = _text;
        if (text is null)
            return;
        var bytes = Encoding.Unicode.GetBytes(text + "\0");
        var handle = Native.GlobalAlloc(Native.GMEM_MOVEABLE, bytes.Length);
        if (handle == 0)
            return;
        var pointer = Native.GlobalLock(handle);
        if (pointer == 0)
        {
            Native.GlobalFree(handle);
            return;
        }
        Marshal.Copy(bytes, 0, pointer, bytes.Length);
        Native.GlobalUnlock(handle);                                 // the HANDLE: until 0.1.25 the pointer was unlocked instead, and the block stayed locked
        Native.SetClipboardData(Native.CF_UNICODETEXT, handle);      // the system owns the block from now on
        _read.Set();
    }
}
