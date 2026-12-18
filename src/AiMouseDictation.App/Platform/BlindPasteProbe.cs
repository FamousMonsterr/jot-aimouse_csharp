using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using AiMouseDictation.Core.History;
using AiMouseDictation.Core.Platform;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.App.Platform;

/// <summary>
/// For a check (`--shots --blind-paste-probe &lt;report&gt;`): whether a paste without a check is allowed, asked of windows of this
/// copy that are never shown. The windows are «Chromium» by their class name alone or not; the names of their programs are given
/// here; the records of History come from this copy too (its throwaway data folder). Nothing is pasted, no keystroke is sent,
/// nothing appears: the check may run while the user works.
/// </summary>
internal static class BlindPasteProbe
{
    public static string Run(AppContext ctx)
    {
        var lines = new List<string>();
        using var a = new HiddenWindow("Chrome_WidgetWin_1");
        using var b = new HiddenWindow("Chrome_WidgetWin_1");
        using var c = new HiddenWindow("AiMouseDictation.ProbeWindow");
        using var d = new HiddenWindow("Chrome_WidgetWin_1");
        var names = new Dictionary<nint, string> { [a.Handle] = "ProbeA", [b.Handle] = "probeb", [c.Handle] = "ProbeA", [d.Handle] = "ProbeC" };
        var real = FocusedInput.ProgramOf;
        FocusedInput.ProgramOf = window => names.TryGetValue(window, out var name) ? name : real(window);
        try
        {
            lines.Add($"chrome-class={FocusedInput.LooksLikeChromium(a.Handle)}/{FocusedInput.LooksLikeChromium(c.Handle)}");
            lines.Add($"a0={FocusedInput.BlindPasteAllowedFor(a.Handle)}");          // nothing is known about ProbeA
            FocusedInput.NotePastedIntoFieldFor(a.Handle);
            lines.Add($"a1={FocusedInput.BlindPasteAllowedFor(a.Handle)}");          // a dictation went into a text field of it in this run
            lines.Add($"c={FocusedInput.BlindPasteAllowedFor(c.Handle)}");           // the same program, a window that is not Chromium
            FocusedInput.NotePastedIntoFieldFor(c.Handle);
            lines.Add($"b0={FocusedInput.BlindPasteAllowedFor(b.Handle)}");          // ProbeB: nothing is known
            ctx.History.Upsert(new SessionMeta { Status = SessionStatus.CopiedToClipboard, TargetAppId = "ProbeB", TargetAppName = "probe",
                RawTranscript = "copied only", CleanedTranscript = "copied only" });
            lines.Add($"b1={FocusedInput.BlindPasteAllowedFor(b.Handle)}");          // dictations were only copied into ProbeB
            ctx.History.Upsert(new SessionMeta { Status = SessionStatus.Inserted, TargetAppId = "ProbeB", TargetAppName = "probe",
                RawTranscript = "inserted", CleanedTranscript = "inserted" });
            lines.Add($"b2={FocusedInput.BlindPasteAllowedFor(b.Handle)}");          // a dictation was inserted into ProbeB (History; whatever the case of the name)
            lines.Add($"d0={FocusedInput.BlindPasteAllowedFor(d.Handle)}");          // ProbeC: nothing is known
            ctx.History.Upsert(new SessionMeta { Status = SessionStatus.InsertedBlind, TargetAppId = "ProbeC", TargetAppName = "probe",
                RawTranscript = "pasted without a check", CleanedTranscript = "pasted without a check" });
            lines.Add($"d1={FocusedInput.BlindPasteAllowedFor(d.Handle)}");          // only pastes without a check are known of ProbeC: it was known before the first of them
            lines.Add($"fullscreen={FullScreen.InFront()}");
            // The look at a page that shows nothing: a window built like one of Chromium — a page window among its children
            // that has nothing under it.
            using var page = new HiddenWindow("Chrome_WidgetWin_1", withPage: true);
            var clock = Stopwatch.StartNew();
            var first = FocusedInput.TryFocusInputFieldFor(page.Handle);
            lines.Add($"ask1={first?.ToString() ?? "null"}");
            lines.Add($"ask1-ms={clock.ElapsedMilliseconds}");
            clock.Restart();
            var second = FocusedInput.TryFocusInputFieldFor(page.Handle);
            lines.Add($"ask2={second?.ToString() ?? "null"}");
            lines.Add($"ask2-ms={clock.ElapsedMilliseconds}");
            lines.Add($"cover-windows={WindowsOfClass("AiMouseDictation.Cover")}");
        }
        finally
        {
            FocusedInput.ProgramOf = real;
        }
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>How many windows of this process have the given class name — the cover of 0.1.17 was a window of its own; there must be none.</summary>
    private static int WindowsOfClass(string className)
    {
        var count = 0;
        var name = new StringBuilder(128);
        EnumWindows((window, parameter) =>
        {
            GetWindowThreadProcessId(window, out var pid);
            if (pid == Environment.ProcessId)
            {
                name.Clear();
                _ = GetClassNameW(window, name, name.Capacity);
                if (name.ToString() == className)
                    count++;
            }
            return true;
        }, 0);
        return count;
    }

    private delegate bool EnumProc(nint hwnd, nint lparam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumProc callback, nint lparam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(nint hwnd, StringBuilder name, int max);

    /// <summary>A window of this process that is never shown: by its class name alone it is — or is not — «a Chromium window»;
    /// with a child window of the class Chromium keeps for the page of a window it is built like one.</summary>
    private sealed class HiddenWindow : IDisposable
    {
        private delegate nint WndProc(nint hwnd, uint message, nint wparam, nint lparam);

        [StructLayout(LayoutKind.Sequential)]
        private struct WNDCLASS
        {
            public uint Style;
            public nint WindowProc;
            public int ClassExtra, WindowExtra;
            public nint Instance, Icon, Cursor, Background;
            [MarshalAs(UnmanagedType.LPWStr)] public string? MenuName;
            [MarshalAs(UnmanagedType.LPWStr)] public string ClassName;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern ushort RegisterClassW(ref WNDCLASS windowClass);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern nint CreateWindowExW(uint extendedStyle, string className, string title, uint style, int x, int y, int width, int height,
            nint parent, nint menu, nint instance, nint parameter);

        [DllImport("user32.dll")]
        private static extern nint DefWindowProcW(nint hwnd, uint message, nint wparam, nint lparam);

        [DllImport("user32.dll")]
        private static extern bool DestroyWindow(nint hwnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool UnregisterClassW(string className, nint instance);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern nint GetModuleHandleW(string? name);

        private static readonly WndProc Procedure = DefWindowProcW;
        /// <summary>The classes this probe registered: a class is registered in a process once, however many windows ask for it.</summary>
        private static readonly HashSet<string> Registered = [];
        private readonly string _class = "AiMouseDictation.Probe." + Guid.NewGuid().ToString("N");
        private readonly nint _instance = GetModuleHandleW(null);
        private bool _registeredIt;

        private const uint WsChild = 0x40000000;
        private readonly HiddenWindow? _page;

        /// <param name="className">The name of the class of the window: «a Chromium window» is known by nothing but its class name.</param>
        /// <param name="parent">A parent window: a child window of the given class is made then — never shown either.</param>
        public HiddenWindow(string className, nint parent = 0)
        {
            _class = className;
            if (!Registered.Contains(_class))
            {
                var windowClass = new WNDCLASS
                {
                    WindowProc = Marshal.GetFunctionPointerForDelegate(Procedure),
                    Instance = _instance,
                    ClassName = _class,
                };
                var atom = RegisterClassW(ref windowClass);
                if (atom == 0)
                    throw new InvalidOperationException($"RegisterClassW({_class}): {Marshal.GetLastWin32Error()}");
                Registered.Add(_class);
                _registeredIt = true;
            }
            Handle = parent == 0
                ? CreateWindowExW(0, _class, "", 0, 0, 0, 120, 80, 0, 0, _instance, 0)           // no style at all: never shown
                : CreateWindowExW(0, _class, "", WsChild, 0, 0, 80, 60, parent, 0, _instance, 0); // a child window is never shown by itself
            if (Handle == 0)
                throw new InvalidOperationException($"CreateWindowExW({_class}): {Marshal.GetLastWin32Error()}");
        }

        /// <param name="withPage">A child window of the class Chromium keeps for the page of a window — with nothing under it.</param>
        public HiddenWindow(string className, bool withPage) : this(className)
        {
            _page = withPage ? new HiddenWindow("Chrome_RenderWidgetHostHWND", Handle) : null;
        }

        public nint Handle { get; }

        public void Dispose()
        {
            _page?.Dispose();
            if (Handle != 0)
                _ = DestroyWindow(Handle);
            if (_registeredIt)
            {
                _ = UnregisterClassW(_class, _instance);
                Registered.Remove(_class);
            }
        }
    }
}
