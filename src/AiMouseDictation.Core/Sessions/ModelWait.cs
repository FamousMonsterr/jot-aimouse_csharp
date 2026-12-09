namespace AiMouseDictation.Core.Sessions;

/// <summary>
/// When the pill says that the model is being loaded, in place of the seconds (0.1.25): the microphone has already heard
/// the user, the dictation is a recording, no word has come yet, and the model of the local engine is not in memory — for
/// at most <see cref="Longest"/>: a model that is not in memory after that is not coming, and the seconds come back. On the
/// first dictation after the user had chosen that engine (0.1.24) the pill stood seven seconds without a word, and the user
/// took it for an engine that had not switched (2026-12-09).
/// </summary>
public static class ModelWait
{
    /// <summary>How long at the most the pill says so: the load takes five to ten seconds on the user's computer.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromSeconds(20);

    public static bool Said(bool sound, int wordsArrived, bool recording, bool modelNotInMemory, double secondsSinceSound) =>
        sound && wordsArrived == 0 && recording && modelNotInMemory && secondsSinceSound < Longest.TotalSeconds;
}
