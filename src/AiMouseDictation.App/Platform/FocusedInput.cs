using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using AiMouseDictation.Core;
using AiMouseDictation.Core.Input;
using AiMouseDictation.Core.Platform;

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

    /// <summary>
    /// The name of the program a window belongs to (the tracker of the app). By it a program is known again on the day its page
    /// shows UI Automation nothing at all.
    /// </summary>
    public static Func<nint, string> ProgramOf = _ => "";

    /// <summary>Whether History holds a dictation that was inserted into the given program (the name of its process).</summary>
    public static Func<string, bool> DictationsInsertedInto = _ => false;

    /// <summary>The programs whose page got a dictation while a text field of it had the keyboard focus — in this run of the
    /// program. History knows the earlier runs.</summary>
    private static readonly HashSet<string> InsertedIntoThisRun = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// When the page of a window last showed UI Automation nothing at all, by window and by the process of the window (a handle
    /// is given to another window sooner or later). Such a page is not asked again for a minute: it stays empty for the whole
    /// life of the program behind it (33 dictations into one desktop chat program in five days, from two launches of it), and
    /// every ask costs the user 2,4 seconds.
    /// </summary>
    private static readonly Dictionary<nint, (DateTime At, uint ProcessId)> BlindAt = [];
    private const double BlindMemorySeconds = 60;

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

    private const int WarmBudgetMs = 1500;

    /// <summary>
    /// Called when a dictation starts. Chromium — Electron apps such as desktop chats, Edge, Chrome — gives a window
    /// its accessibility tree only while somebody keeps asking for it: after a pause the first ask finds no field.
    /// The window in front is asked while the user is still speaking, and the field found is remembered for the
    /// moment the text arrives. Nothing is focused here.
    /// </summary>
    public static void WarmForeground()
    {
        try
        {
            var window = GetForegroundWindow();
            if (window == 0 || !IsChromium(window))
                return;
            lock (LastTextField)
            {
                if (LastTextField.TryGetValue(window, out var known) && IsAlive(known.Element))
                    return;                                   // still there: the ask itself was made just now
            }
            var clock = Stopwatch.StartNew();
            for (var attempt = 1; ; attempt++)
            {
                var found = Search(window, $"warm-up {attempt}, {clock.ElapsedMilliseconds} ms");
                if (found is not null)
                {
                    GetWindowThreadProcessId(window, out var pid);
                    lock (LastTextField)
                        LastTextField[window] = new Remembered(found, (int)pid, DateTime.UtcNow);
                    AppLog.Info($"focus: warm-up: the input field of 0x{window:X} is known ({clock.ElapsedMilliseconds} ms)");
                    return;
                }
                if (clock.ElapsedMilliseconds + SearchStepMs >= WarmBudgetMs)
                    break;
                Thread.Sleep(SearchStepMs);
                Touch(window);
            }
            AppLog.Info($"focus: warm-up: no input field in the window in front (0x{window:X}) after {clock.ElapsedMilliseconds} ms");
        }
        catch (Exception e)
        {
            AppLog.Info($"focus: warm-up: {e.GetType().Name}");
        }
    }

    /// <summary>
    /// Now and then while the program runs: a property of the field remembered for the window in front is read. That
    /// one ask is enough for Chromium to keep the tree up; without it the tree is taken down after a few minutes of
    /// silence and the next dictation has to wait for it. When nothing is remembered for the window in front, the
    /// window is asked once: its field may have been looked for only while its page showed nothing (right after the
    /// start of a desktop chat app), and the tree has come back since — a field found now is kept alive from here on.
    /// </summary>
    public static void KeepAlive()
    {
        try
        {
            var window = GetForegroundWindow();
            if (window == 0)
                return;
            lock (LastTextField)
            {
                if (LastTextField.TryGetValue(window, out var known))
                {
                    GetWindowThreadProcessId(window, out var pid);
                    if (pid != known.ProcessId || !IsAlive(known.Element))
                        LastTextField.Remove(window);             // it went away: the next dictation looks for another
                    return;
                }
            }
            if (!IsChromium(window))
                return;
            var found = Search(window, "keep-alive", quiet: true);
            if (found is null)
                return;
            GetWindowThreadProcessId(window, out var owner);
            lock (LastTextField)
                LastTextField[window] = new Remembered(found, (int)owner, DateTime.UtcNow);
            AppLog.Info($"focus: keep-alive: the input field of 0x{window:X} is now known");
        }
        catch (Exception e)
        {
            AppLog.Info($"focus: keep-alive: {e.GetType().Name}");
        }
    }

    /// <summary>
    /// A dictation was pasted while a text field of the window in front had the keyboard focus. A Chromium window remembers its
    /// program from here on: the day its page shows nothing, the text is pasted into it all the same (BlindPasteAllowed).
    /// </summary>
    public static void NotePastedIntoField() => NotePastedIntoFieldFor(GetForegroundWindow());

    /// <summary>The same for a given window (for a check).</summary>
    public static void NotePastedIntoFieldFor(nint window)
    {
        try
        {
            var program = window != 0 && IsChromium(window) ? ProgramOf(window) : "";
            if (program.Length == 0)
                return;
            lock (InsertedIntoThisRun)
                InsertedIntoThisRun.Add(program);
        }
        catch (Exception e)
        {
            AppLog.Info($"focus: the program of the window in front was not noted: {e.GetType().Name}");
        }
    }

    /// <summary>
    /// Whether dictated text may be pasted without a check into the window in front, whose page shows UI Automation nothing at all
    /// (the insertion asks when its look at the window gave exactly that): only into a Chromium window of a program a dictation
    /// was inserted into before — in this run of the program or by the records of History — and never while a program runs full
    /// screen in front. Into anything else the text is only copied, as before: a keystroke sent into a page that shows nothing
    /// «for the page to decide» went nowhere three times on 2026-12-04.
    /// </summary>
    public static bool BlindPasteAllowed() => BlindPasteAllowedFor(GetForegroundWindow());

    /// <summary>The same for a given window (for a check).</summary>
    public static bool BlindPasteAllowedFor(nint window)
    {
        try
        {
            if (window == 0 || !IsChromium(window))
            {
                AppLog.Info($"focus: a paste without a check is not allowed: 0x{window:X} is not a window of a Chromium program");
                return false;
            }
            var program = ProgramOf(window);
            if (program.Length == 0)
            {
                AppLog.Info($"focus: a paste without a check is not allowed: the program of 0x{window:X} is not known");
                return false;
            }
            bool known;
            lock (InsertedIntoThisRun)
                known = InsertedIntoThisRun.Contains(program);
            known |= DictationsInsertedInto(program);
            var allowed = BlindPaste.Decide(pageShowsNothing: true, chromiumWindow: true, dictationsInsertedIntoThisProgramBefore: known, FullScreen.InFront());
            AppLog.Info($"focus: a paste without a check into \"{program}\" is {(allowed ? "allowed" : "not allowed")}" +
                $" (the program is {(known ? "known" : "not known")} for dictations, a program runs full screen in front: {FullScreen.InFront()})");
            return allowed;
        }
        catch (Exception e)
        {
            AppLog.Info($"focus: whether a paste without a check is allowed could not be told: {e.GetType().Name}");
            return false;
        }
    }

    /// <summary>Whether a window is «a Chromium window» by its class name alone (for a check).</summary>
    public static bool LooksLikeChromium(nint window) => IsChromium(window);

    /// <summary>Can the field still be read? (A field of a window whose accessibility tree is down answers nothing.)</summary>
    private static bool IsAlive(AutomationElement element)
    {
        try
        {
            _ = element.Current.ClassName;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>For a check: asks the given window for its input field the way the warm-up does, and says what came of it.
    /// Nothing is focused: a window of a test can stay behind everything.</summary>
    public static string ProbeSearch(nint window)
    {
        var clock = Stopwatch.StartNew();
        var found = Search(window, "probe");
        string what;
        try
        {
            what = found is null ? "nothing" : $"{found.Current.ControlType.ProgrammaticName} class '{found.Current.ClassName}' focusable={found.Current.IsKeyboardFocusable}";
        }
        catch (Exception e)
        {
            what = "a field that would not answer: " + e.GetType().Name;
        }
        return $"{found is not null} in {clock.ElapsedMilliseconds} ms: {what}{(found is null ? "; " + PageLook(window) : "")}";
    }

    /// <summary>
    /// Puts the keyboard focus into the input field of the window in front: the one the user last worked in or — when
    /// nothing is remembered for this window, as with a user who dictates without ever clicking into the field — the field
    /// a search finds. Chat apps take the focus out of their input box once a message is sent; the next dictation would go
    /// nowhere. False when there is no such field or it refuses the focus. Null when the window is a Chromium page that
    /// shows nothing to UI Automation even after it was asked again: nothing can be focused from here — the text is pasted without
    /// a check when the program is known for dictations (BlindPasteAllowed), and only copied otherwise.
    /// </summary>
    public static bool? TryFocusInputField() => TryFocusInputFieldFor(GetForegroundWindow());

    /// <summary>The same for a given window (for a check: a window that is never shown).</summary>
    public static bool? TryFocusInputFieldFor(nint window)
    {
        if (window == 0)
            return false;
        try
        {
            if (IntoRemembered(window))
                return true;
            var found = Search(window, "try 1");
            if (found is not null && IntoField(found, "found by search"))
                return true;
            var edit = FindEditWindow(window);
            if (edit != 0)
            {
                FocusWindow(edit);
                Thread.Sleep(60);
                var now = CanTakeText();
                AppLog.Info($"focus: into the edit box 0x{edit:X} of 0x{window:X} (found among the child windows): {Describe()} -> {now?.ToString() ?? "null"}");
                return now == true;
            }
            // Chromium — Electron apps such as desktop chats, Edge, Chrome — drops its accessibility tree when nobody has
            // asked for it for a few minutes, and does not put it back for a single ask: after a pause every dictation
            // found no field. Such a window is asked again for a moment before its page is taken for one that shows nothing.
            if (IsChromium(window))
                return AskChromiumPage(window);
            AppLog.Info($"focus: no input field found in the window in front (0x{window:X}), {LastTextField.Count} known");
            return false;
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

    private const int SearchBudgetMs = 2400;
    private const int SearchStepMs = 200;

    /// <summary>The window of a Chromium-based program (its class name starts with "Chrome_WidgetWin").</summary>
    private static bool IsChromium(nint window)
    {
        var name = new StringBuilder(64);
        _ = GetClassNameW(window, name, 64);
        return name.ToString().StartsWith("Chrome_WidgetWin", StringComparison.Ordinal);
    }

    private static bool IntoRemembered(nint window)
    {
        Remembered? remembered;
        lock (LastTextField)
        {
            if (!LastTextField.TryGetValue(window, out remembered) || (DateTime.UtcNow - remembered.At).TotalMinutes > KeepMinutes)
                return false;
        }
        GetWindowThreadProcessId(window, out var pid);
        if (pid == remembered.ProcessId && IntoField(remembered.Element, "remembered"))
            return true;
        lock (LastTextField)
            LastTextField.Remove(window);               // it went away or is no text field any more, or the window was reused by another program: look for another
        return false;
    }

    /// <summary>
    /// The page of a Chromium window that gave no field is asked again for a moment — the tree of a page comes up on the first
    /// ask, and the search that follows finds the fields. A page that showed nothing a moment ago is not asked again (BlindAt).
    /// False when the page shows elements, only no usable field: the keystroke would go nowhere. Null when the page shows UI
    /// Automation nothing at all: nothing can be focused or checked from there — the text is then pasted without a check when
    /// the program is one dictations were inserted into before (BlindPasteAllowed), and only copied otherwise.
    /// Until 0.1.25 such a window was covered for two seconds by a black window of ours and asked again: 26 times in ten days,
    /// and it helped never — the user saw it as the shell of the program reloading, and waited 8–15 seconds.
    /// </summary>
    private static bool? AskChromiumPage(nint window)
    {
        GetWindowThreadProcessId(window, out var pid);
        lock (BlindAt)
        {
            if (BlindAt.TryGetValue(window, out var blind) && blind.ProcessId == pid && (DateTime.UtcNow - blind.At).TotalSeconds < BlindMemorySeconds)
            {
                AppLog.Info($"focus: the page of 0x{window:X} showed nothing {(DateTime.UtcNow - blind.At).TotalSeconds:0} s ago: not asked again");
                return null;
            }
        }
        var verdict = SearchRound(window);
        lock (BlindAt)
        {
            if (verdict is null)
                BlindAt[window] = (DateTime.UtcNow, pid);
            else
                BlindAt.Remove(window);             // the page shows its field again: the next time it shows nothing, it is asked again
        }
        return verdict;
    }

    private static bool? SearchRound(nint window)
    {
        var clock = Stopwatch.StartNew();
        for (var attempt = 2; ; attempt++)
        {
            Thread.Sleep(SearchStepMs);
            Touch(window);
            var found = Search(window, $"try {attempt}, {clock.ElapsedMilliseconds} ms");
            if (found is not null && IntoField(found, $"found by search, try {attempt}"))
                return true;
            if (clock.ElapsedMilliseconds + SearchStepMs >= SearchBudgetMs)
                break;
        }
        AppLog.Info($"focus: no input field found in the window in front (0x{window:X}) in {clock.ElapsedMilliseconds} ms, {LastTextField.Count} known");
        return PageVerdict(window);
    }

    /// <summary>
    /// The window in front is Chromium and no field was found. A Chromium window carries its page as a child window (class
    /// Chrome_RenderWidgetHostHWND). When that page shows UI Automation nothing of the kinds looked for — no field, no
    /// document, not one — the tree of the page is simply not built (seen for a quarter of an hour after a restart of a
    /// desktop chat app: six dictations in a row found nothing, while the page itself worked). Nothing can be focused or
    /// checked from here then: null. When the page does show elements, only no usable field, the keystroke would go
    /// nowhere: false.
    /// </summary>
    private static bool? PageVerdict(nint window)
    {
        AppLog.Info($"focus: the window in front (0x{window:X}) is Chromium: {PageLook(window)}");
        var page = PageWindow(window, out _);
        return page != 0 && _lastSearchSeen == 0 ? null : false;
    }

    /// <summary>For the log and the probe: of what a Chromium window is made and what its page shows to UI Automation.</summary>
    public static string PageLook(nint window)
    {
        if (!IsChromium(window))
            return "not a Chromium window";
        var page = PageWindow(window, out var classes);
        return $"{classes}" + (page == 0 ? "" : $"; page 0x{page:X}: {PageSummary(page)}; the last search met {_lastSearchSeen} text fields and documents");
    }

    /// <summary>The number of text fields and documents the last search met under a window (-1 when it could not read the window).</summary>
    private static int _lastSearchSeen = -1;

    /// <summary>The page of a Chromium window: its child window of the class Chrome_RenderWidgetHostHWND (the first one), with
    /// all child windows of the window by class for the log. 0 when the window has none — an ordinary program, or a Chromium
    /// window whose page is hidden at the moment (it gives its page window up while it is covered by other windows).</summary>
    private static nint PageWindow(nint window, out string classes)
    {
        nint page = 0;
        var counts = new Dictionary<string, int>();
        var name = new StringBuilder(64);
        EnumChildWindows(window, (hwnd, _) =>
        {
            name.Clear();
            _ = GetClassNameW(hwnd, name, 64);
            var cls = name.ToString();
            counts[cls] = counts.TryGetValue(cls, out var n) ? n + 1 : 1;
            if (page == 0 && cls.StartsWith("Chrome_RenderWidgetHost", StringComparison.Ordinal))
                page = hwnd;
            return true;
        }, 0);
        classes = counts.Count == 0 ? "no child windows" : string.Join(", ", counts.OrderByDescending(kv => kv.Value).Select(kv => $"'{kv.Key}' x{kv.Value}"));
        return page;
    }

    /// <summary>What UI Automation sees in a page: the kind of its root and how many elements stand under it. The walk asks
    /// every element what it is — the kind of ask that makes Chromium put the tree of a page up.</summary>
    private static string PageSummary(nint page)
    {
        try
        {
            var clock = Stopwatch.StartNew();
            var root = AutomationElement.FromHandle(page);
            var kind = root.Current.ControlType.ProgrammaticName.Replace("ControlType.", "");
            var count = root.FindAll(TreeScope.Descendants, Condition.TrueCondition).Count;
            return $"{count} elements under a {kind} ({clock.ElapsedMilliseconds} ms)";
        }
        catch (Exception e)
        {
            return "would not answer: " + e.GetType().Name;
        }
    }

    /// <summary>
    /// The ask that makes Chromium build the tree of a page. A search only walks what is already there; the child
    /// window Chromium keeps for a page (class Chrome_RenderWidgetHostHWND) has the page document as its accessible
    /// object, so a property of that child is a question about the page — and Chromium answers questions about a
    /// page by putting its tree up. The search that follows then finds the fields.
    /// </summary>
    private static void Touch(nint window)
    {
        var name = new StringBuilder(64);
        EnumChildWindows(window, (hwnd, unused) =>
        {
            name.Clear();
            _ = GetClassNameW(hwnd, name, 64);
            if (!name.ToString().StartsWith("Chrome_RenderWidgetHost", StringComparison.Ordinal))
                return true;
            try
            {
                var type = AutomationElement.FromHandle(hwnd).Current.ControlType;
            }
            catch (Exception e)
            {
                AppLog.Info($"focus: the page window 0x{hwnd:X} would not answer: {e.GetType().Name}");
            }
            return true;
        }, 0);
    }

    private static AutomationElement? Search(nint window, string how, bool quiet = false)
    {
        try
        {
            var found = FindInputField(window, how, quiet);
            return found;
        }
        catch (Exception e)
        {
            _lastSearchSeen = -1;
            AppLog.Info($"focus: the search ({how}) could not read the window in front (0x{window:X}): {e.GetType().Name}");
            return null;
        }
    }

    /// <summary>
    /// The input field a dictation most likely belongs to in a window: the lowest visible text field on the screen — chat
    /// apps keep theirs at the bottom — that is not for passwords and not the text part of a combo box. Documents (a page,
    /// an editor) count only when the window has no text field and they do not cover nearly the whole window (focusing the
    /// page itself gives no caret). Null when the window has none.
    /// </summary>
    private static AutomationElement? FindInputField(nint window, string how, bool quiet = false)
    {
        var clock = Stopwatch.StartNew();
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
        var unreadable = 0;
        string? unreadableWhy = null;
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
                if (seen <= (quiet ? 3 : 12))                // a browser page can have dozens of fields; the quiet ask of the keep-alive says less
                    AppLog.Info($"focus: search ({how}): {current.ControlType.ProgrammaticName.Replace("ControlType.", "")} class '{current.ClassName}' id '{current.AutomationId}' focusable={current.IsKeyboardFocusable} {rect.Width:F0}x{rect.Height:F0} -> {verdict}");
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
            catch (Exception e)
            {
                unreadable++;                                  // a field that went away while it was read — or a tree that is being taken down
                unreadableWhy ??= e.GetType().Name;
            }
        }
        if (seen > (quiet ? 3 : 12))
            AppLog.Info($"focus: search ({how}): … and {seen - (quiet ? 3 : 12)} more");
        _lastSearchSeen = seen + unreadable;
        if (!quiet && seen == 0 && unreadable == 0)
            AppLog.Info($"focus: search ({how}): no text field and no document in the window in front (0x{window:X}), {clock.ElapsedMilliseconds} ms");
        if (unreadable > 0)
            AppLog.Info($"focus: search ({how}): {unreadable} of {seen + unreadable} elements could not be read ({unreadableWhy}), {clock.ElapsedMilliseconds} ms");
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
            if (!IsEditClass(cls) || !IsWindowVisible(hwnd) || !IsWindowEnabled(hwnd))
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

    /// <summary>A window class that is an edit box: the plain one, Rich Edit, the text parts of combo-less controls, Word's text window.</summary>
    private static bool IsEditClass(string cls) =>
        cls.Equals("Edit", StringComparison.OrdinalIgnoreCase) || cls.Equals("_WwG", StringComparison.OrdinalIgnoreCase)
        || cls.StartsWith("RICHEDIT", StringComparison.OrdinalIgnoreCase) || cls.StartsWith("WindowsForms10.Edit", StringComparison.OrdinalIgnoreCase)
        || cls.StartsWith("WindowsForms10.RichEdit", StringComparison.OrdinalIgnoreCase) || cls.StartsWith("TextBox", StringComparison.OrdinalIgnoreCase);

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

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint SendMessageTimeoutW(nint hwnd, uint message, nint wParam, nint lParam, uint flags, uint timeout, out nint result);

    private const uint EM_GETSEL = 0x00B0, WM_GETTEXT = 0x000D, SMTO_ABORTIFHUNG = 0x0002;
    private const int MaxEditText = 65536;

    /// <summary>
    /// The text that stands before the caret in the focused field — for the space in front of dictated text. Read through
    /// UI Automation's text pattern (pages of Chromium programs, editors of modern apps), or, for the edit boxes of
    /// ordinary programs, through the edit box itself. Only the end matters: through the text pattern the one character
    /// before the caret is read, and "" when the caret is at the very start. Null when it cannot be told — then no space
    /// is added.
    /// </summary>
    public static string? TextBeforeCaret()
    {
        try
        {
            var focused = AutomationElement.FocusedElement;
            if (focused is null)
            {
                AppLog.Info("caret: no focused element");
                return null;
            }
            if (focused.TryGetCurrentPattern(TextPattern.Pattern, out var raw) && raw is TextPattern pattern)
            {
                var selection = pattern.GetSelection();
                if (selection is null || selection.Length == 0)
                {
                    AppLog.Info("caret: the text pattern of the focused element tells no selection");
                    return null;                             // the caret is not in this element
                }
                var caret = selection[0];
                caret.MoveEndpointByRange(TextPatternRangeEndpoint.End, caret, TextPatternRangeEndpoint.Start);   // collapsed where the selection begins
                var head = pattern.DocumentRange.Clone();      // from the start of the text up to the caret
                head.MoveEndpointByRange(TextPatternRangeEndpoint.End, caret, TextPatternRangeEndpoint.Start);
                var atStart = head.CompareEndpoints(TextPatternRangeEndpoint.Start, caret, TextPatternRangeEndpoint.Start) == 0;
                var before = "";
                if (!atStart)
                {
                    _ = caret.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -1);
                    before = caret.GetText(-1) ?? "";
                    if (before.Length == 0)
                        before = "…";                         // something stands before the caret, the field does not say what
                }
                AppLog.Info($"caret: {DescribeLength(before)} before the caret (text pattern)");
                return before;
            }
            var handle = (nint)focused.Current.NativeWindowHandle;
            if (handle == 0 || !IsEditClass(ClassOf(handle)))
            {
                AppLog.Info($"caret: the focused element has no text pattern and is not an edit box (window 0x{handle:X}, class '{(handle == 0 ? "" : ClassOf(handle))}')");
                return null;
            }
            var text = TextBeforeCaretOfEdit(handle);
            AppLog.Info($"caret: {(text is null ? "not readable" : DescribeLength(text))} before the caret (edit box 0x{handle:X})");
            return text;
        }
        catch (Exception e)
        {
            AppLog.Info($"caret: the text before the caret could not be read: {e.GetType().Name}");
            return null;
        }
    }

    private static string DescribeLength(string text) => text.Length == 0 ? "nothing" : $"{text.Length} char{(text.Length == 1 ? "" : "s")}";

    private static string ClassOf(nint hwnd)
    {
        var name = new StringBuilder(64);
        _ = GetClassNameW(hwnd, name, 64);
        return name.ToString();
    }

    /// <summary>What stands before the caret in an edit box of an ordinary program: where the selection begins (EM_GETSEL) and the
    /// text up to there. Null when the box does not tell.</summary>
    private static string? TextBeforeCaretOfEdit(nint edit)
    {
        var selection = Marshal.AllocHGlobal(8);
        try
        {
            Marshal.WriteInt32(selection, 0, 0);
            Marshal.WriteInt32(selection, 4, 0);
            if (SendMessageTimeoutW(edit, EM_GETSEL, selection, selection + 4, SMTO_ABORTIFHUNG, 200, out _) == 0)
                return null;
            var start = Marshal.ReadInt32(selection);
            if (start < 0)
                return null;
            if (start == 0)
                return "";
            if (start > MaxEditText)
                return "…";                                 // a long text stands before the caret; its end is not worth reading
            var block = Marshal.AllocHGlobal((nint)(start + 1) * 2);
            try
            {
                if (SendMessageTimeoutW(edit, WM_GETTEXT, (nint)(start + 1), block, SMTO_ABORTIFHUNG, 200, out _) == 0)
                    return null;
                var text = Marshal.PtrToStringUni(block) ?? "";
                return text.Length >= start ? text[..start] : text;
            }
            finally
            {
                Marshal.FreeHGlobal(block);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(selection);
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
