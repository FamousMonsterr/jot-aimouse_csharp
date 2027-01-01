using AiMouseDictation.Core.Dictionary;
using AiMouseDictation.Core.Engines.Deepgram;
using AiMouseDictation.Core.Engines.Gemini;
using AiMouseDictation.Core.Engines.Local;
using AiMouseDictation.Core.Engines.MicLink;
using AiMouseDictation.Core.Formatting;
using AiMouseDictation.Core.Storage;

namespace AiMouseDictation.Core.Engines;

/// <summary>Creates the transcription service chosen in the settings.</summary>
public sealed class EngineFactory
{
    /// <param name="localParts">The files of the local model: the real ones, unless a check puts small ones in their place.</param>
    /// <param name="localHosts">Where the files of the local model are asked for: the real ones, unless a check names a server of its own.</param>
    public EngineFactory(SettingsStore settings, AppPaths paths, LocalModelFile[]? localParts = null, string[]? localHosts = null)
    {
        Settings = settings;
        Keys = new AppKeyStore();
        Gemini = new GeminiService(settings, Keys);
        LocalModel = new LocalModel(paths, localParts, localHosts);
        Local = LocalService.Parakeet(LocalModel);
        TinyAsr = LocalService.TinyAsr(new LocalModel(paths, info: LocalModelInfo.TinyAsr), () => settings.Read(s => s.MicLinkLanguage));
        Switch = new TinyAsrSwitch(settings, TinyAsr);
    }

    public SettingsStore Settings { get; }
    public AppKeyStore Keys { get; }
    public GeminiService Gemini { get; }
    /// <summary>The local model and its files on disk (one for the whole program: the download is shown on the settings page).</summary>
    public LocalModel LocalModel { get; }
    public LocalService Local { get; }
    /// <summary>The default engine and the way to it: its model is installed by the program itself.</summary>
    public LocalService TinyAsr { get; }
    public TinyAsrSwitch Switch { get; }

    /// <summary>The service of an engine that works on this computer; null for a service of the net.</summary>
    public LocalService? LocalOf(TranscriptionProvider provider) => provider switch
    {
        TranscriptionProvider.Local => Local,
        TranscriptionProvider.TinyAsr => TinyAsr,
        _ => null,
    };

    public ITranscriptionService Create() => Settings.Read(s => s.Provider) switch
    {
        TranscriptionProvider.Deepgram => new DeepgramService(Settings, Keys),
        TranscriptionProvider.Gemini => Gemini,
        TranscriptionProvider.Local => Local,
        TranscriptionProvider.TinyAsr => TinyAsr,
        _ => new MicLinkService(new MicLinkOptions(DefaultLanguage: Settings.Read(s => s.MicLinkLanguage))),
    };

    /// <summary>Dictionary rules always; the Gemini cleanup pass only on the Gemini engine with the switch on.</summary>
    public FormattingPipeline CreateFormatter(DictionaryStore dictionary) =>
        new(Settings, dictionary, () => Settings.Read(s => s.Provider) == TranscriptionProvider.Gemini ? Gemini : null, Keys);
}
