using System.Diagnostics;
using AiMouseDictation.Core.Platform;

namespace AiMouseDictation.Core.Mouse;

/// <summary>What one step of a macro does.</summary>
public enum MacroStepKind { Keys, Pause, Text, Open }

/// <summary>One step of a macro: the keys pressed, the milliseconds waited, or the text typed / the program or address opened.</summary>
public sealed record MacroStep(MacroStepKind Kind, ushort[]? Keys = null, int Milliseconds = 0, string? Text = null);

/// <summary>A macro as it was read: the steps, or — with no steps — the line that is not understood («line») or the fact that
/// there are too many of them («many»).</summary>
public sealed record MacroRead(IReadOnlyList<MacroStep>? Steps, int BadLine = 0, string? Problem = null);

/// <summary>
/// A macro of the list of commands: one step per line. A line is a key combination («ctrl+shift+m», «enter»), «sleep 500»
/// (a pause in milliseconds), «text …» (typed as from the keyboard — the clipboard is not touched) or «open …» (a program
/// or an address, as from the «Run» window). Empty lines and lines from «#» are ignored.
/// </summary>
public static class Macro
{
    public const int MaxSteps = 50, MaxPauseMs = 60_000;
    /// <summary>After keys, text or a program: the time the program in front needs to take it in.</summary>
    public const int SettleMs = 60;

    /// <summary>Reads a macro. Null in <see cref="MacroRead.Steps"/> when a line is not understood (its number in
    /// <see cref="MacroRead.BadLine"/>) or when there are more than <see cref="MaxSteps"/> steps.</summary>
    public static MacroRead Parse(string text)
    {
        var steps = new List<MacroStep>();
        var lines = text.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith("//", StringComparison.Ordinal))
                continue;
            MacroStep? step;
            if (Rest(line, "sleep") is { } pause)
                step = int.TryParse(pause.Trim(), out var ms) && ms >= 0 && ms <= MaxPauseMs ? new MacroStep(MacroStepKind.Pause, Milliseconds: ms) : null;
            else if (Rest(line, "text") is { } typed)
                step = new MacroStep(MacroStepKind.Text, Text: typed);
            else if (Rest(line, "open") is { } open)
                step = open.Trim().Length > 0 ? new MacroStep(MacroStepKind.Open, Text: open.Trim()) : null;
            else
                step = KeyCombo.Parse(line) is { } keys ? new MacroStep(MacroStepKind.Keys, Keys: keys) : null;
            if (step is null)
                return new MacroRead(null, i + 1, "line");
            steps.Add(step);
            if (steps.Count > MaxSteps)
                return new MacroRead(null, 0, "many");
        }
        return new MacroRead(steps);
    }

    /// <summary>The line behind a word («sleep 500» → «500»; «text: Hello» → «Hello»): the word must end there or go on with a space or a colon.</summary>
    private static string? Rest(string line, string word)
    {
        if (line.Length <= word.Length || !line.StartsWith(word, StringComparison.OrdinalIgnoreCase))
            return null;
        return line[word.Length] is ' ' or ':' ? line[word.Length..].TrimStart(' ', ':') : null;
    }

    /// <summary>The steps of a macro as the program runs them: the keys go through SendInput, the text is typed as Unicode
    /// keystrokes, a program or an address opens as from the «Run» window.</summary>
    public static Task<bool> RunAsync(IReadOnlyList<MacroStep> steps) =>
        RunAsync(steps, keys => KeyboardInput.SendCombo(keys is ushort[] array ? array : [.. keys]), KeyboardInput.TypeText, value =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(value) { UseShellExecute = true });
            }
            catch (Exception e)
            {
                AppLog.Warn("macro: open — " + e.Message);
            }
        }, Task.Delay);

    /// <summary>Runs the steps one after another. False when a keystroke could not be sent — the steps after it do not run.</summary>
    public static async Task<bool> RunAsync(IReadOnlyList<MacroStep> steps, Func<IReadOnlyList<ushort>, bool> sendKeys, Func<string, bool> typeText,
        Action<string> open, Func<int, Task> pause)
    {
        foreach (var step in steps)
        {
            switch (step.Kind)
            {
                case MacroStepKind.Keys:
                    if (step.Keys is not { Length: > 0 } keys || !sendKeys(keys))
                        return false;
                    await pause(SettleMs);
                    break;
                case MacroStepKind.Pause:
                    await pause(step.Milliseconds);
                    break;
                case MacroStepKind.Text:
                    if (!typeText(step.Text ?? ""))
                        return false;
                    await pause(SettleMs);
                    break;
                case MacroStepKind.Open:
                    open(step.Text ?? "");
                    await pause(SettleMs);
                    break;
            }
        }
        return true;
    }
}
