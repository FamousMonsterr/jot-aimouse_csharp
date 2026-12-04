namespace AiMouseDictation.Core.Input;

/// <summary>
/// The space in front of dictated text when the caret stands after other text: «Привет» + «как дела» must read
/// «Привет как дела», not «Приветкак дела». A pure decision — the app supplies what stands before the caret.
/// </summary>
public static class LeadingSpace
{
    /// <summary>After these the new text begins at once: an opening bracket or quote, the hyphen of a compound word, a slash.</summary>
    private const string JoinedAfter = "([{«„“\"'‘`-/";

    /// <summary>Before these no space is wanted: the dictated text goes on with punctuation.</summary>
    private const string JoinedBefore = ".,;:!?)]}»”\"'’…";

    /// <summary>True when a space has to go in front of <paramref name="text"/>. Null or empty <paramref name="before"/>: the caret
    /// is at the very start of the field, or it could not be told — nothing is added.</summary>
    public static bool Needed(string? text, string? before)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(before))
            return false;
        var first = text[0];
        var last = before[^1];
        if (char.IsWhiteSpace(first) || char.IsWhiteSpace(last))
            return false;                           // the text begins with a space of its own; the field already has one (a line break too)
        return JoinedAfter.IndexOf(last) < 0 && JoinedBefore.IndexOf(first) < 0;
    }

    public static string Apply(string text, string? before) => Needed(text, before) ? " " + text : text;
}
