namespace AiMouseDictation.Core.Engines.Local;

/// <summary>The language of one dictation as a local model is told it.</summary>
/// <param name="Code">"ru", "en", "uk"; empty for a model that finds the language itself.</param>
/// <param name="Fixed">The user pressed the button of this very language: the sound is not asked.</param>
internal readonly record struct LocalLanguage(string Code, bool Fixed)
{
    public static readonly LocalLanguage Any = new("", false);
}

/// <summary>A model in memory. It is asked from one thread at a time (<see cref="LocalRecognizer"/> sees to it).</summary>
internal interface ILoadedModel : IDisposable
{
    /// <summary>The language to recognize this recording in; empty when the model needs none.</summary>
    string LanguageOf(float[] samples, LocalLanguage wanted);

    /// <summary>The text of 16 kHz mono sound.</summary>
    string Decode(float[] samples, string language);
}
