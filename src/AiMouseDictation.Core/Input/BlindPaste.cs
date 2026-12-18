namespace AiMouseDictation.Core.Input;

/// <summary>
/// Whether dictated text may be pasted into a page that shows UI Automation nothing at all. Decided from facts alone, so that it
/// can be checked without a window (the app gathers the facts: FocusedInput.BlindPasteAllowed).
/// </summary>
public static class BlindPaste
{
    /// <param name="pageShowsNothing">The page of the window in front shows UI Automation not one element: nothing can be focused
    /// or checked there.</param>
    /// <param name="chromiumWindow">The window in front is a page of a Chromium program (Electron apps, Edge, Chrome): Ctrl+V goes
    /// nowhere in such a program when no field has the keyboard focus.</param>
    /// <param name="dictationsInsertedIntoThisProgramBefore">In this run of the program, or by the records of History: the user
    /// dictates into this program, and its page took the text before.</param>
    /// <param name="fullScreenInFront">A program runs full screen in front: a film or a game is never sent a keystroke.</param>
    public static bool Decide(bool pageShowsNothing, bool chromiumWindow, bool dictationsInsertedIntoThisProgramBefore, bool fullScreenInFront) =>
        pageShowsNothing && chromiumWindow && dictationsInsertedIntoThisProgramBefore && !fullScreenInFront;
}
