using SherpaOnnx;

namespace AiMouseDictation.Core.Engines.Local;

/// <summary>Parakeet TDT 0.6B v3 in memory, through sherpa-onnx. It finds the language itself.</summary>
internal sealed class ParakeetModel : ILoadedModel
{
    private readonly OfflineRecognizer _recognizer;

    public ParakeetModel(LocalModel model)
    {
        var folder = model.Folder;
        _recognizer = new OfflineRecognizer(new OfflineRecognizerConfig
        {
            FeatConfig = new FeatureConfig { SampleRate = LocalAudio.Rate, FeatureDim = 80 },
            ModelConfig = new OfflineModelConfig
            {
                Transducer = new OfflineTransducerModelConfig
                {
                    Encoder = Path.Combine(folder, "encoder.int8.onnx"),
                    Decoder = Path.Combine(folder, "decoder.onnx"),
                    Joiner = Path.Combine(folder, "joiner.onnx"),
                },
                Tokens = Path.Combine(folder, "tokens.txt"),
                NumThreads = LocalRecognizer.Threads,
                Provider = "cpu",
                Debug = 0,
            },
        });
        try
        {
            // The constructor of the wrapper does not fail on a bad model: it leaves nothing behind, and the first use does.
            using var probe = _recognizer.CreateStream();
        }
        catch
        {
            _recognizer.Dispose();
            throw;
        }
    }

    public string LanguageOf(float[] samples, LocalLanguage wanted) => "";

    public string Decode(float[] samples, string language)
    {
        using var stream = _recognizer.CreateStream();
        stream.AcceptWaveform(LocalAudio.Rate, samples);
        _recognizer.Decode(stream);
        return stream.Result.Text;
    }

    public void Dispose() => _recognizer.Dispose();
}
