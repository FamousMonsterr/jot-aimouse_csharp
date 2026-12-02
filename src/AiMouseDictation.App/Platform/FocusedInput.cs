using System.Runtime.InteropServices;
using System.Text;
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

    private delegate bool EnumProc(nint hwnd, nint lparam);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(nint parent, EnumProc callback, nint lparam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(nint hwnd, StringBuilder name, int max);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(nint hwnd);

    [DllImport("user32.dll")]
    private static extern nint GetParent(nint hwnd);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hwnd, out RECT rect);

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
            if (IsThePageItself(current))
                return false;                         // a Chromium page with nothing focused in it: no caret either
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

    /// <summary>The document of a Chromium page (Electron apps, Edge, Chrome): the page as a whole, not a field — it has the
    /// focus whenever nothing in the page has.</summary>
    private static bool IsThePageItself(AutomationElement.AutomationElementInformation current) =>
        current.ControlType == ControlType.Document && current.AutomationId == "RootWebArea";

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
            if (current.IsPassword || IsThePageItself(current))
                return;                               // never on its own into a field for passwords, never into the page as such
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
    /// Puts the keyboard focus into the input field of the window in front: the one the user last worked in or — when
    /// nothing is remembered for this window, as with a user who dictates without ever clicking into the field — the field
    /// a search finds. Chat apps take the focus out of their input box once a message is sent; the next dictation would go
    /// nowhere. False when there is no such field or it refuses the focus.
    /// </summary>
    public static bool TryFocusInputField()
    {
        try
        {
            var window = GetForegroundWindow();
            if (window == 0)
                return false;
            Remembered? remembered = null;
            lock (LastTextField)
            {
                if (LastTextField.TryGetValue(window, out var known) && (DateTime.UtcNow - known.At).TotalMinutes <= KeepMinutes)
                    remembered = known;
            }
            if (remembered is not null)
            {
                GetWindowThreadProcessId(window, out var pid);
                if (pid == remembered.ProcessId && IntoField(remembered.Element, "remembered"))
                    return true;
                lock (LastTextField)
                    LastTextField.Remove(window);           // it went away or is no text field any more, or the window was reused by another program: look for another
            }
            var found = FindInputField(window);
            if (found is not null)
                return IntoField(found, "found by search");
            var edit = FindEditWindow(window);
            if (edit == 0)
            {
                AppLog.Info($"focus: no input field found in the window in front (0x{window:X}), {LastTextField.Count} known");
                return false;
            }
            FocusWindow(edit);
            Thread.Sleep(60);
            var now = CanTakeText();
            AppLog.Info($"focus: into the edit box 0x{edit:X} of 0x{window:X} (found among the child windows): {Describe()} -> {now?.ToString() ?? "null"}");
            return now == true;
        }
        catch (Exception e)
        {
            AppLog.Info($"focus: the input field would not take the focus: {e.GetType().Name}");
            return false;
        }
    }

    /// <summary>The focus into the field, then the look: is a text field focused now?</summary>
    private static bool IntoField(AutomationElement element, string how)
    {
        try
        {
            Focus(element);
            Thread.Sleep(60);                                   // the focus arrives through the other program
            var now = CanTakeText();
            AppLog.Info($"focus: into the input field ({how}) of 0x{GetForegroundWindow():X}: {Describe()} -> {now?.ToString() ?? "null"}");
            return now == true;
        }
        catch (Exception e)
        {
            AppLog.Info($"focus: the input field ({how}) would not take the focus: {e.GetType().Name}");
            return false;
        }
    }

    /// <summary>
    /// The input field a dictation most likely belongs to in a window: the lowest visible text field on the screen — chat
    /// apps keep theirs at the bottom — that is not for passwords and not the text part of a combo box. Documents (a page,
    /// an editor) count only when the window has no text field and they do not cover nearly the whole window (focusing the
    /// page itself gives no caret). Null when the window has none.
    /// </summary>
    private static AutomationElement? FindInputField(nint window)
    {
        var root = AutomationElement.FromHandle(window);
        var condition = new OrCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document));
        AutomationElement? bestEdit = null, bestDocument = null;
        var bestEditBottom = -1.0;
        var bestEditWidth = 0.0;
        var bestDocumentBottom = -1.0;
        var windowRect = root.Current.BoundingRectangle;
        var seen = 0;
        foreach (AutomationElement element in root.FindAll(TreeScope.Descendants, condition))
        {
            try
            {
                var current = element.Current;
                var rect = current.BoundingRectangle;
                var verdict = !current.IsEnabled ? "disabled" : current.IsOffscreen ? "off screen" : current.IsPassword ? "password" : rect.IsEmpty || rect.Width < 40 || rect.Height < 10 ? "too small" : "";
                if (verdict.Length == 0 && current.ControlType == ControlType.Edit && InComboBox(element))
                    verdict = "combo box";
                if (verdict.Length == 0 && IsThePageItself(current))
                    verdict = "the whole page";
                seen++;
                if (seen <= 12)                                 // a browser page can have dozens of fields
                    AppLog.Info($"focus: search: {current.ControlType.ProgrammaticName.Replace("ControlType.", "")} class '{current.ClassName}' id '{current.AutomationId}' focusable={current.IsKeyboardFocusable} {rect.Width:F0}x{rect.Height:F0} -> {verdict}");
                if (verdict.Length > 0)
                    continue;
                if (current.ControlType == ControlType.Edit)
                {
                    if (rect.Bottom > bestEditBottom || (rect.Bottom == bestEditBottom && rect.Width > bestEditWidth))
                    {
                        bestEdit = element;
                        bestEditBottom = rect.Bottom;
                        bestEditWidth = rect.Width;
                    }
                }
                else if (!windowRect.IsEmpty && rect.Bottom > bestDocumentBottom
                         && rect.Width * rect.Height < windowRect.Width * windowRect.Height * 0.85)
                {
                    bestDocument = element;
                    bestDocumentBottom = rect.Bottom;
                }
            }
            catch
            {
                // a field that went away while it was read
            }
        }
        if (seen > 12)
            AppLog.Info($"focus: search: … and {seen - 12} more");
        return bestEdit ?? bestDocument;
    }

    /// <summary>An ordinary program's edit boxes are not in UI Automation's tree (a plain window with an edit control shows no
    /// children at all): they are found by their window handles — the lowest visible, enabled child window of an edit class that
    /// does not sit inside a combo box. 0 when the window has none.</summary>
    private static nint FindEditWindow(nint window)
    {
        nint best = 0;
        var bestBottom = int.MinValue;
        var name = new StringBuilder(64);
        string Class(nint hwnd)
        {
            name.Clear();
            _ = GetClassNameW(hwnd, name, 64);
            return name.ToString();
        }
        EnumChildWindows(window, (hwnd, _) =>
        {
            var cls = Class(hwnd);
            var isEdit = cls.Equals("Edit", StringComparison.OrdinalIgnoreCase) || cls.Equals("_WwG", StringComparison.OrdinalIgnoreCase)
                         || cls.StartsWith("RICHEDIT", StringComparison.OrdinalIgnoreCase) || cls.StartsWith("WindowsForms10.Edit", StringComparison.OrdinalIgnoreCase)
                         || cls.StartsWith("WindowsForms10.RichEdit", StringComparison.OrdinalIgnoreCase) || cls.StartsWith("TextBox", StringComparison.OrdinalIgnoreCase);
            if (!isEdit || !IsWindowVisible(hwnd) || !IsWindowEnabled(hwnd))
                return true;
            var parent = GetParent(hwnd);
            var parentClass = parent == 0 ? "" : Class(parent);
            if (parentClass.Contains("ComboBox", StringComparison.OrdinalIgnoreCase))
                return true;
            if (GetWindowRect(hwnd, out var rect) && rect.Bottom > bestBottom)
            {
                best = hwnd;
                bestBottom = rect.Bottom;
            }
            return true;
        }, 0);
        return best;
    }

    private static bool InComboBox(AutomationElement element)
    {
        var walker = TreeWalker.ControlViewWalker;
        for (var parent = walker.GetParent(element); parent is not null; parent = walker.GetParent(parent))
        {
            var type = parent.Current.ControlType;
            if (type == ControlType.ComboBox)
                return true;
            if (type == ControlType.Window)
                break;
        }
        return false;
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
        FocusWindow(handle);
    }

    /// <summary>Win32's SetFocus into a window of another thread: its input queue is attached for a moment (alone it refuses).</summary>
    private static void FocusWindow(nint handle)
    {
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
