using System.Diagnostics;

namespace AiMouseDictation.Core.Engines.MicLink;

/// <summary>The end of a stream to the MicLink cloud: the wait for its final message and the text the stream leaves.</summary>
internal static class MicLinkFinish
{
    /// <summary>What is waited for the final message once nothing is left to finalize.</summary>
    public static readonly TimeSpan SettledGrace = TimeSpan.FromSeconds(0.6);

    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Waits for the cloud's reader (it is done when the final message has come, or the connection has ended).
    /// The final message holds the words after the last pause. When the cloud has already sent those words as a finished
    /// part, the message is empty — and at times it never comes at all (7 of 160 dictations of one user waited the whole
    /// deadline for it): while <paramref name="settled"/> is true only <paramref name="grace"/> is waited.
    /// </summary>
    /// <returns>How long was waited.</returns>
    public static async Task<TimeSpan> WaitAsync(Task reader, Func<bool> settled, TimeSpan deadline, TimeSpan grace, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        while (!reader.IsCompleted && clock.Elapsed < deadline)
        {
            if (!settled())
            {
                // the last stretch of the deadline is waited to the end, not one poll longer
                var remaining = deadline - clock.Elapsed;
                await Task.WhenAny(reader, Task.Delay(remaining < Poll ? remaining : Poll, ct));
                continue;
            }
            try
            {
                await reader.WaitAsync(grace, ct);
            }
            catch (TimeoutException)
            {
            }
            break;
        }
        return clock.Elapsed;
    }

    /// <summary>
    /// True when the cloud has already sent the last words as a finished part and no running guess came after it:
    /// nothing is left to finalize, its final message can only be empty.
    /// </summary>
    public static bool Settled(int parts, bool guessAfterLastPart) => parts > 0 && !guessAfterLastPart;

    /// <summary>
    /// The text of the stream: the finished parts + the final message. When the cloud went silent instead of the final
    /// message while a running guess was still waiting for it (<paramref name="cloudQuiet"/>), those words go in as the
    /// guess showed them — that is what the user saw on the pill, and it is better than losing them. A stream that broke
    /// is not completed from the guess: its text would be only a part of the dictation, so the recording goes to the
    /// retry queue instead.
    /// </summary>
    public static (string Text, bool FromGuess) Compose(IReadOnlyList<string> parts, string last, string guess, bool guessAfterLastPart, bool cloudQuiet)
    {
        var fromGuess = cloudQuiet && last.Length == 0 && guess.Length > 0 && !Settled(parts.Count, guessAfterLastPart);
        return (TranscriptAssembly.Assemble(fromGuess ? [.. parts, guess] : [.. parts, last]), fromGuess);
    }
}
