using AiMouseDictation.Core.Storage;
using AiMouseDictation.Core.Platform;

namespace AiMouseDictation.Core.Input;

public enum InsertOutcome { Inserted, FrontmostChanged, FellBackToClipboard, BlockedSecureField }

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
        var snapshot = Clipboard.Take();
        if (!Clipboard.SetText(text, snapshot, out var sequence))
            return InsertOutcome.FellBackToClipboard;
        var typed = mode() == InsertionMode.Type;
        var ok = typed ? KeyboardInput.TypeText(text) : KeyboardInput.Paste();
        if (typed)
        {
            Clipboard.Set(snapshot);          // typing never used the clipboard: put it back at once
            return ok ? InsertOutcome.Inserted : InsertOutcome.FellBackToClipboard;
        }
        Clipboard.RestoreAfter(snapshot, sequence, RestoreDelay);
        return ok ? InsertOutcome.Inserted : InsertOutcome.FellBackToClipboard;
    }

    public bool PressEnter() => KeyboardInput.PressEnter();

    public bool PressCopy() => KeyboardInput.Copy();

    public void CopyToClipboard(string text)
    {
        _ = Clipboard.SetText(text, null, out _);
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
