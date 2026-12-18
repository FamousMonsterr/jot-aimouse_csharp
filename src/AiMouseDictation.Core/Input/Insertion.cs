using AiMouseDictation.Core.Storage;
using AiMouseDictation.Core.Platform;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace AiMouseDictation.Core.Input;

/// <summary>What became of an insertion.</summary>
public enum InsertOutcome
{
    Inserted, FrontmostChanged, FellBackToClipboard, BlockedSecureField,
    /// <summary>Pasted into a page that showed UI Automation nothing, without a check: the text stands on the clipboard too.</summary>
    InsertedBlind,
}

/// <summary>Puts recognized text into the app the user was dictating into.</summary>
public interface IInsertionCoordinator
{
    InsertOutcome InsertText(string text, nint targetWindow);
    /// <summary>Puts text into whatever is in the foreground right now ("Paste Last").</summary>
    InsertOutcome InsertIntoForeground(string text);
    bool PressEnter();
    bool PressCopy();
    void CopyToClipboard(string text);
}

/// <summary>Clipboard + Ctrl+V by default (restores the user's clipboard a second later), or
/// Unicode typing for apps where paste is awkward. If the user switched to another app during
/// the dictation, the text is only copied — never typed into the wrong window.</summary>
public sealed class InsertionCoordinator(Func<InsertionMode> mode) : IInsertionCoordinator
{
    private static readonly TimeSpan RestoreDelay = TimeSpan.FromSeconds(1.0);

    /// <summary>The app's look at the window in front before a paste (UI Automation): true when the element with the
    /// keyboard focus can take text, false when it cannot — a pane, not an input field — and null when it cannot be
    /// told. Null when no check is installed: the paste is simply sent.</summary>
    public static Func<bool?>? FocusCheck;

    /// <summary>The app's way to put the focus back into the input field the user last worked in, in the window in front, when
    /// no text field has the focus. True when it succeeded — the paste goes ahead then. False: there is no field to put it in.
    /// Null: the window in front is a page that shows nothing to UI Automation (a Chromium window right after its start) —
    /// nothing can be focused or checked from there — the text is pasted without a check (InsertedBlind) when BlindPasteAllowed
    /// says so, and only copied otherwise, exactly as with false. Null when nothing
    /// is installed.</summary>
    public static Func<bool?>? FocusRestore;

    /// <summary>The app's look at the text that stands before the caret in the focused field; null when it cannot be told.
    /// The space in front of the dictated text is decided from it.</summary>
    public static Func<string?>? TextBeforeCaret;

    /// <summary>
    /// The app's answer to «may the text be pasted into the page in front that shows UI Automation nothing at all?»: true only into
    /// a Chromium page of a program dictations were inserted into before. Null when nothing is installed: never then.
    /// </summary>
    public static Func<bool>? BlindPasteAllowed;

    /// <summary>
    /// How a text is pasted without a check: laid on the clipboard — to stay there — and sent with Ctrl+V to the window in front.
    /// False when the clipboard could not be set or the keystroke not sent. The checks put their own here: no keystroke of a check
    /// ever reaches a window of the user's.
    /// </summary>
    public static Func<string, bool> UncheckedPaste = PasteByKeyboard;

    /// <summary>How text is laid on the clipboard for the user, to stay there. The checks put their own here: the clipboard of the
    /// user's is never touched by a check.</summary>
    public static Action<string> CopyForUser = text => _ = Clipboard.SetText(text, null, out _);

    /// <summary>A dictation was pasted while a text field of the window in front had the keyboard focus: the app remembers the
    /// program of the window for the day its page shows nothing.</summary>
    public static Action? PastedIntoField;

    public InsertOutcome InsertText(string text, nint targetWindow)
    {
        if (!OperatingSystem.IsWindows())
            return InsertOutcome.FellBackToClipboard;
        var foreground = Native.GetForegroundWindow();
        if (targetWindow != 0 && foreground != 0)
        {
            _ = Native.GetWindowThreadProcessId(targetWindow, out var targetPid);
            _ = Native.GetWindowThreadProcessId(foreground, out var foregroundPid);
            if (targetPid != foregroundPid)
            {
                // The user switched apps while dictating: respect that, copy only.
                CopyToClipboard(text);
                return InsertOutcome.FrontmostChanged;
            }
        }
        return InsertIntoForeground(text);
    }

    public InsertOutcome InsertIntoForeground(string text)
    {
        if (!OperatingSystem.IsWindows())
            return InsertOutcome.FellBackToClipboard;
        var typed = mode() == InsertionMode.Type;
        if (typed)
        {
            // Typing never uses the clipboard.
            if (KeyboardInput.TypeText(WithLeadingSpace(text)))
                return InsertOutcome.Inserted;
            CopyToClipboard(text);
            return InsertOutcome.FellBackToClipboard;
        }
        return Paste(text);
    }

    /// <summary>A space in front when the caret stands after other text, so that the new words do not stick to the old ones.
    /// Asked for here, after the focus is where it should be: putting the focus into a field moves the caret.</summary>
    private static string WithLeadingSpace(string text)
    {
        string? before = null;
        try
        {
            before = TextBeforeCaret?.Invoke();
        }
        catch (Exception e)
        {
            AppLog.Info($"insert: the text before the caret could not be read: {e.GetType().Name}");
        }
        if (!LeadingSpace.Needed(text, before))
            return text;
        AppLog.Info($"insert: a space in front (the caret stands after '{Tail(before)}')");
        return " " + text;
    }

    private static string Tail(string? text) => text is null ? "" : text.Length <= 24 ? text : "…" + text[^24..];

    /// <summary>Clipboard + Ctrl+V. First the look at the focus: with no input field focused the keystroke would go
    /// nowhere (found with a desktop chat app that takes the focus out of its input box once a message is sent: pastes
    /// in a row were reported as inserted and never appeared). The focus is put back into the field the user last worked
    /// in; when that cannot be done, the text goes to the clipboard with a notice instead. That holds for a Chromium page
    /// that shows nothing to UI Automation too, with one exception (PasteWithoutACheck: a program dictations were inserted into
    /// before): a keystroke sent there «for the page to decide» went nowhere three times on 2026-12-04, was reported as inserted,
    /// and the previous clipboard was put back over the dictated text.</summary>
    private InsertOutcome Paste(string text)
    {
        var focus = FocusCheck?.Invoke();
        if (focus == false && FocusRestore is not null)
        {
            focus = FocusRestore();                      // true: the focus is in a field again; false: nowhere to put it; null: a page that shows nothing
            if (focus is null && BlindPasteAllowed?.Invoke() == true)
                return PasteWithoutACheck(text);
            if (focus is null)
            {
                CopyForUser(text);
                AppLog.Info($"insert: {text.Length} chars not pasted, the page in front shows nothing to UI Automation: {ForegroundDescription()}");
                return InsertOutcome.FellBackToClipboard;
            }
        }
        if (focus == false)
        {
            CopyForUser(text);
            AppLog.Info($"insert: {text.Length} chars not pasted, no text field has the focus: {ForegroundDescription()}");
            return InsertOutcome.FellBackToClipboard;
        }
        text = WithLeadingSpace(text);
        var snapshot = Clipboard.Take();              // null: the clipboard is being read by someone, or holds only what is not read (a picture alone) — it will not be restored then
        if (snapshot is null)
            AppLog.Info($"insert: the previous clipboard will not be restored, it holds: {Clipboard.Describe()}");
        var promise = DeferredText.Put(text);
        if (promise is null)
        {
            // No clipboard owner window: the plain way, without the check.
            if (!Clipboard.SetText(text, snapshot, out var plainSequence))
                return InsertOutcome.FellBackToClipboard;
            var plain = KeyboardInput.Paste();
            Clipboard.RestoreAfter(snapshot, plainSequence, text, RestoreDelay);
            if (!plain)
                return InsertOutcome.FellBackToClipboard;
            NotePastedIntoField(focus == true);
            return InsertOutcome.Inserted;
        }
        // A clipboard manager (or the Windows clipboard history) reads every new clipboard at once. Then the first
        // request says nothing about the paste, and the keystroke is trusted as before.
        var watched = !promise.WaitUntilRead(TimeSpan.FromMilliseconds(150));
        var sequence = Native.GetClipboardSequenceNumber();
        Thread.Sleep(120);                 // a program that reacts to every new clipboard (the target app included) is done by now
        var clock = Stopwatch.StartNew();
        var free = Clipboard.WaitUntilFree(TimeSpan.FromMilliseconds(500));   // still read by someone: the paste would fail silently
        var sent = free && KeyboardInput.Paste();
        var pasted = sent && (!watched || promise.WaitUntilRead(TimeSpan.FromSeconds(1.5)));
        AppLog.Info($"insert: {text.Length} chars, Ctrl+V to {ForegroundDescription()}: clipboard free after {clock.ElapsedMilliseconds} ms, sent={sent} taken={(watched ? pasted.ToString() : "not watched")}, sequence={sequence}, focus={focus?.ToString() ?? "unchecked"}");
        if (!pasted)
            return InsertOutcome.FellBackToClipboard;      // the text is still on the clipboard: "Copied — press Ctrl+V"
        Clipboard.RestoreAfter(snapshot, sequence, text, RestoreDelay);
        NotePastedIntoField(focus == true);
        return InsertOutcome.Inserted;
    }

    /// <summary>
    /// The page in front shows UI Automation nothing at all, and the program is one dictations were inserted into before: the text
    /// is laid on the clipboard — to stay there — and Ctrl+V goes to the window all the same. Nothing checks where it lands: it goes
    /// to whatever has the keyboard focus in that page. When the keystroke went nowhere the user is where a copy would have put
    /// them: the text is on the clipboard. Into any other window the text is only copied: a keystroke sent «for the page to
    /// decide» went nowhere three times on 2026-12-04, was reported as inserted, and the previous clipboard was put back over the
    /// dictated text.
    /// </summary>
    private InsertOutcome PasteWithoutACheck(string text)
    {
        text = WithLeadingSpace(text);             // asked all the same: the focused element may answer where the search found nothing
        bool sent;
        try
        {
            sent = UncheckedPaste(text);
        }
        catch (Exception e)
        {
            AppLog.Info($"insert: pasted without a check — {e.GetType().Name}");
            sent = false;
        }
        if (!sent)
            CopyForUser(text);                     // the keystroke could not be sent, or the clipboard was not free: the text must at least be on the clipboard
        AppLog.Info(sent
            ? $"insert: {text.Length} chars pasted WITHOUT A CHECK (the page in front shows nothing), Ctrl+V to {ForegroundDescription()}; the text stays on the clipboard"
            : $"insert: {text.Length} chars not pasted without a check, Ctrl+V could not be sent: {ForegroundDescription()}");
        return sent ? InsertOutcome.InsertedBlind : InsertOutcome.FellBackToClipboard;
    }

    /// <summary>
    /// The text goes on the clipboard — to stay — and Ctrl+V goes to the window in front. The clipboard is given a moment and
    /// asked whether it is free, as before every paste: a program that reads every new clipboard at once (a clipboard manager, the
    /// clipboard history of Windows) makes the paste of the target fail silently.
    /// </summary>
    public static bool PasteByKeyboard(string text)
    {
        if (!Clipboard.SetText(text, null, out _))
            return false;
        Thread.Sleep(120);
        return Clipboard.WaitUntilFree(TimeSpan.FromMilliseconds(500)) && KeyboardInput.Paste();
    }

    /// <summary>The app remembers the program of the window — only when a text field of it had the keyboard focus: the paste
    /// certainly went into a field then. Never let it spoil the result of the paste.</summary>
    private static void NotePastedIntoField(bool intoAField)
    {
        if (!intoAField)
            return;
        try
        {
            PastedIntoField?.Invoke();
        }
        catch (Exception e)
        {
            AppLog.Info($"insert: the program of the window in front was not noted: {e.GetType().Name}");
        }
    }

    /// <summary>The window in front and where its keyboard focus is, for the log.</summary>
    private static string ForegroundDescription()
    {
        var foreground = Native.GetForegroundWindow();
        if (foreground == 0)
            return "no window in front";
        var thread = Native.GetWindowThreadProcessId(foreground, out var pid);
        var title = new StringBuilder(128);
        _ = Native.GetWindowTextW(foreground, title, title.Capacity);
        var text = $"0x{foreground:X} pid {pid} \"{title.ToString()[..Math.Min(title.Length, 40)]}\"";
        var info = new Native.GUITHREADINFO { cbSize = (uint)Marshal.SizeOf<Native.GUITHREADINFO>() };
        if (thread != 0 && Native.GetGUIThreadInfo(thread, ref info) && info.hwndFocus != 0)
        {
            var Class = new StringBuilder(64);
            _ = Native.GetClassNameW(info.hwndFocus, Class, Class.Capacity);
            text += $" focus 0x{info.hwndFocus:X} {Class}";
        }
        return text;
    }

    /// <summary>Enter for the window in front — with the same look first: with the focus outside any text field the keystroke
    /// would be lost (it goes nowhere, or the wrong control takes it), so the focus goes into the field found for the window.</summary>
    public bool PressEnter()
    {
        if (FocusCheck?.Invoke() == false)
            _ = FocusRestore?.Invoke();
        var sent = KeyboardInput.PressEnter();
        AppLog.Info($"enter: sent={sent}, focus {(FocusCheck?.Invoke()?.ToString() ?? "unchecked")}, {ForegroundDescription()}");
        return sent;
    }

    public bool PressCopy() => KeyboardInput.Copy();

    public void CopyToClipboard(string text)
    {
        CopyForUser(text);
    }
}

/// <summary>Does nothing (tests).</summary>
public sealed class NullInsertion(Action<string>? onInsert = null) : IInsertionCoordinator
{
    public InsertOutcome InsertText(string text, nint targetWindow)
    {
        onInsert?.Invoke(text);
        return InsertOutcome.Inserted;
    }

    public InsertOutcome InsertIntoForeground(string text)
    {
        onInsert?.Invoke(text);
        return InsertOutcome.Inserted;
    }

    public bool PressEnter() => true;
    public bool PressCopy() => true;
    public void CopyToClipboard(string text) => onInsert?.Invoke(text);
}
