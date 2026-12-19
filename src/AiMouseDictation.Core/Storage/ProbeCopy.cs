namespace AiMouseDictation.Core.Storage;

/// <summary>
/// Is this a copy that a check or a session of pictures started? Such a copy shows no error box of its own: the user sees
/// every window, and the box stops the copy until somebody presses it. On 2026-12-19 at 15:10 the box of a probe copy
/// («Specified element is already the logical child of another element») stood on the user's screen for 38 seconds, until
/// the check took the copy away. The error goes to the journal all the same.
/// </summary>
public static class ProbeCopy
{
    public static bool IsQuiet(IEnumerable<string> args) => args.Any(a =>
        a is "--shots" or "--gallery" or "--check-driver" or "--buttons-probe" or "--keyboard-probe"
        || a.StartsWith("--demo", StringComparison.Ordinal) || a.StartsWith("--settings", StringComparison.Ordinal));
}
