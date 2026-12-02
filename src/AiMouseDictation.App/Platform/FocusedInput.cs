using System.Runtime.InteropServices;
using System.Windows.Automation;
using AiMouseDictation.Core;

namespace AiMouseDictation.App.Platform;

/// <summary>
/// Looks, through UI Automation, at what has the keyboard focus in the window in front. An input field takes a
/// paste; a pane or a label does not — the keystroke would vanish without a trace, and the dictation would be
/// reported as inserted. When the answer cannot be read (another integrity level, a window that went away, an
/// element that tells nothing) the result is null and the paste is sent as it always was.
/// </summary>
public static class FocusedInput
{
    private const double KeepMinutes = 30;

    private sealed record Remembered(AutomationElement Element, int ProcessId, DateTime At);

    /// <summary>The field the user last typed in, per window: where the focus goes back when nothing text-capable has it.</summary>
    private static readonly Dictionary<nint, Remembered> LastTextField = [];
    private static bool _tracking;

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern nint SetFocus(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint own, uint target, bool on);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    /// <summary>True: the focused element can take text. False: it cannot. Null: cannot tell.</summary>
    public static bool? CanTakeText()
    {
        try
        {
            var focused = AutomationElement.FocusedElement;
            if (focused is null)
                return null;
            var current = focused.Current;
            if (!current.IsKeyboardFocusable)
                return false;                         // a pane, a scroll area: Ctrl+V has nowhere to go
            if (current.ControlType == ControlType.Window)
                return false;                         // the window itself has the focus, no control of it: nowhere to go either
            if (current.ControlType == ControlType.Edit || current.ControlType == ControlType.Document)
                return true;
            object pattern;
            if (focused.TryGetCurrentPattern(ValuePattern.Pattern, out pattern) || focused.TryGetCurrentPattern(TextPattern.Pattern, out pattern))
                return true;
            return null;                              // a button, a list, a terminal: unknown — the paste is tried
        }
        catch (Exception e)
        {
            AppLog.Info($"focus check: {e.GetType().Name}");
            return null;
        }
    }

    /// <summary>Remembers, from here on, the input field that gets the focus in every window the user works in.</summary>
    public static void StartTracking()
    {
        if (_tracking)
            return;
        _tracking = true;
        Automation.AddAutomationFocusChangedEventHandler(OnFocusChanged);
    }

    private static void OnFocusChanged(object sender, AutomationFocusChangedEventArgs e)
    {
        try
        {
            if (sender is not AutomationElement element)
                return;
            var current = element.Current;
            if (!current.IsKeyboardFocusable || (current.ControlType != ControlType.Edit && current.ControlType != ControlType.Document))
                return;
            if (current.IsPassword)
                return;                               // never on its own into a field for passwords
            // Electron's elements carry no window handle of their own: the window is the one in front, when it is the element's own process.
            var window = GetForegroundWindow();
            GetWindowThreadProcessId(window, out var pid);
            if (window == 0 || pid != current.ProcessId)
                return;
            lock (LastTextField)
            {
                var now = DateTime.UtcNow;
                foreach (var stale in LastTextField.Where(kv => (now - kv.Value.At).TotalMinutes > KeepMinutes).Select(kv => kv.Key).ToList())
                    LastTextField.Remove(stale);
                LastTextField[window] = new Remembered(element, current.ProcessId, now);
            }
        }
        catch (Exception ex)
        {
            AppLog.Info($"focus event: not read: {ex.GetType().Name}");
        }
    }

    /// <summary>
    /// Puts the keyboard focus back into the input field the user last worked in, in the window in front. Chat apps take
    /// the focus out of their input box once a message is sent — the next dictation would go nowhere. Nothing happens when
    /// the field is not known for this window, is too old or refuses the focus.
    /// </summary>
    public static bool TryFocusLastTextField()
    {
        try
        {
            var window = GetForegroundWindow();
            if (window == 0 || !LastTextField.TryGetValue(window, out var remembered) || (DateTime.UtcNow - remembered.At).TotalMinutes > KeepMinutes)
            {
                AppLog.Info($"focus: no input field is remembered for the window in front (0x{window:X}), {LastTextField.Count} known");
                return false;
            }
            GetWindowThreadProcessId(window, out var pid);
            if (pid != remembered.ProcessId)
                return false;                       // the window was reused by another program in the meantime
            Focus(remembered.Element);

            Thread.Sleep(60);                                   // the focus arrives through the other program
            var now = CanTakeText();
            AppLog.Info($"focus: back into the last input field of 0x{window:X}: {Describe()} -> {now?.ToString() ?? "null"}");
            return now == true;
        }
        catch (Exception e)
        {
            AppLog.Info($"focus: the last input field would not take the focus: {e.GetType().Name}");
            return false;
        }
    }

    /// <summary>The focus into the field. A field that is a real window (edit boxes of ordinary programs) refuses UI Automation's
    /// SetFocus from another process: its thread is attached for a moment and Win32's SetFocus is used instead. Fields inside
    /// one big window (Electron, browsers, Office) take UI Automation's SetFocus.</summary>
    private static void Focus(AutomationElement element)
    {
        var handle = (nint)element.Current.NativeWindowHandle;
        if (handle == 0)
        {
            element.SetFocus();
            return;
        }
        var target = GetWindowThreadProcessId(handle, out _);
        var own = GetCurrentThreadId();
        var attached = target != 0 && target != own && AttachThreadInput(own, target, on: true);
        try
        {
            _ = SetFocus(handle);
        }
        finally
        {
            if (attached)
                _ = AttachThreadInput(own, target, on: false);
        }
    }

    /// <summary>What has the focus and what was read, for the log and the `--focus-check` probe.</summary>
    public static string Describe()
    {
        try
        {
            var focused = AutomationElement.FocusedElement;
            if (focused is null)
                return "no focused element";
            var current = focused.Current;
            return $"{current.ControlType.ProgrammaticName} class '{current.ClassName}' focusable={current.IsKeyboardFocusable} pid={current.ProcessId}";
        }
        catch (Exception e)
        {
            return e.GetType().Name;
        }
    }
}
