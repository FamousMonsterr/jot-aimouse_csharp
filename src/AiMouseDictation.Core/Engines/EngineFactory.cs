using AiMouseDictation.Core.Dictionary;
using AiMouseDictation.Core.Engines.Deepgram;
using AiMouseDictation.Core.Engines.Gemini;
using AiMouseDictation.Core.Engines.MicLink;
using AiMouseDictation.Core.Formatting;
using AiMouseDictation.Core.Storage;

namespace AiMouseDictation.Core.Engines;

/// <summary>Creates the transcription service chosen in the settings.</summary>
public sealed class EngineFactory
{
    public EngineFactory(SettingsStore settings, AppPaths paths)
    {
        Settings = settings;
        Keys = new AppKeyStore();
        Gemini = new GeminiService(settings, Keys);
    }

    public SettingsStore Settings { get; }
    public AppKeyStore Keys { get; }
    public GeminiService Gemini { get; }

    public ITranscriptionService Create() => Settings.Read(s => s.Provider) switch
    {
        TranscriptionProvider.Deepgram => new DeepgramService(Settings, Keys),
        TranscriptionProvider.Gemini => Gemini,
        _ => new MicLinkService(new MicLinkOptions(DefaultLanguage: Settings.Read(s => s.MicLinkLanguage))),
    };

    /// <summary>Dictionary rules always; the Gemini cleanup pass only on the Gemini engine with the switch on.</summary>
    public FormattingPipeline CreateFormatter(DictionaryStore dictionary) =>
        new(Settings, dictionary, () => Settings.Read(s => s.Provider) == TranscriptionProvider.Gemini ? Gemini : null, Keys);
}
