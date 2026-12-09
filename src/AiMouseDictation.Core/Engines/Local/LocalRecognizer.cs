using System.Diagnostics;
using SherpaOnnx;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.Core.Engines.Local;

/// <summary>
/// The model in memory, shared by every dictation: loaded the first time it is needed (about 5 s from a warm disk) and
/// kept for the next dictations; after <see cref="IdleUnload"/> without one it is let go — it holds about 800 MB.
/// The model is asked from one thread at a time: decodes wait for each other.
/// </summary>
internal sealed class LocalRecognizer(LocalModel model) : IDisposable
{
    public static readonly TimeSpan IdleUnload = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan IdlePoll = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Trial = TimeSpan.FromSeconds(1);

    /// <summary>Half the processors, at least two: measured the best trade between a quick answer and a live computer.</summary>
    public static int Threads => Math.Max(2, Environment.ProcessorCount / 2);

    private readonly SemaphoreSlim _one = new(1, 1);
    private OfflineRecognizer? _loaded;
    private long _usedAt;                      // TickCount64 of the last decode
    private Timer? _idle;
    private bool _disposed;

    public bool IsLoaded => _loaded is not null;

    /// <summary>The model came into memory or was let go (on a worker thread).</summary>
    public event Action? Changed;

    /// <summary>Loads the model if it is not in memory, and runs one empty decode: the first real one then goes at full speed.</summary>
    public async Task WarmAsync(CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            var clock = Stopwatch.StartNew();
            // Never on the thread of the caller: at the start of the program that is the interface thread, and the load
            // takes five seconds.
            var recognizer = await Task.Run(Get, ct);
            var ready = clock.Elapsed;
            await Task.Run(() => DecodeOne(new float[(int)Trial.TotalSeconds * LocalAudio.Rate], recognizer), ct);
            AppLog.Info($"local model: in memory in {ready.TotalSeconds:0.0} s, ready to hear {clock.Elapsed.TotalSeconds:0.0} s after the start ({Threads} threads, {WorkingSet():0} MB)");
        }
        finally
        {
            Volatile.Write(ref _usedAt, Environment.TickCount64);
            _one.Release();
        }
    }

    /// <summary>The pieces of one recording as one text; the marks of the model are taken out.</summary>
    public async Task<string> DecodeAsync(IReadOnlyList<float[]> pieces, CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            return await Task.Run(() => Decode(pieces, Get()), ct);
        }
        finally
        {
            Volatile.Write(ref _usedAt, Environment.TickCount64);
            _one.Release();
        }
    }

    private static string Decode(IReadOnlyList<float[]> pieces, OfflineRecognizer recognizer)
    {
        if (pieces.Count == 1)
            return LocalAudio.Clean(DecodeOne(pieces[0], recognizer));
        var texts = new List<string>(pieces.Count);
        foreach (var piece in pieces)
        {
            var text = LocalAudio.Clean(DecodeOne(piece, recognizer));
            if (text.Length > 0)
                texts.Add(text);
        }
        return string.Join(' ', texts);
    }

    private static string DecodeOne(float[] samples, OfflineRecognizer recognizer)
    {
        using var stream = recognizer.CreateStream();
        stream.AcceptWaveform(LocalAudio.Rate, samples);
        recognizer.Decode(stream);
        return stream.Result.Text;
    }

    /// <summary>The model, loaded now if it was not. Throws a <see cref="TranscribeException"/> when it cannot be.</summary>
    private OfflineRecognizer Get()
    {
        if (_loaded is not null)
            return _loaded;
        var clock = Stopwatch.StartNew();
        AppLog.Info("local model: loading");
        OfflineRecognizer? created = null;
        try
        {
            var folder = model.Folder;
            created = new OfflineRecognizer(new OfflineRecognizerConfig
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
                    NumThreads = Threads,
                    Provider = "cpu",
                    Debug = 0,
                },
            });
            // The constructor of the wrapper does not fail on a bad model: it leaves nothing behind, and the first use does.
            using var probe = created.CreateStream();
            _loaded = created;
            created = null;
        }
        catch (Exception e)
        {
            throw new TranscribeException(TranscribeErrorKind.ModelUnavailable, T("локальная модель не загрузилась: {0}", e.Message));
        }
        finally
        {
            created?.Dispose();
        }
        AppLog.Info($"local model: loaded in {clock.Elapsed.TotalSeconds:0.0} s ({Threads} threads, {WorkingSet():0} MB)");
        _idle ??= new Timer(_ => LetGoWhenIdle(), null, IdlePoll, IdlePoll);
        Changed?.Invoke();
        return _loaded;
    }

    /// <summary>No dictation for a long time: the memory of the model is given back (the next dictation loads it again).</summary>
    private void LetGoWhenIdle()
    {
        if (_loaded is null || Environment.TickCount64 - Volatile.Read(ref _usedAt) < IdleUnload.TotalMilliseconds)
            return;
        if (!_one.Wait(0))
            return;                                   // a decode is running or waiting: not the moment
        try
        {
            if (_loaded is { } loaded)
            {
                _loaded = null;
                loaded.Dispose();
                AppLog.Info($"local model: let go after {IdleUnload.TotalMinutes:0} minutes without a dictation ({WorkingSet():0} MB left)");
                Changed?.Invoke();
            }
        }
        catch (Exception e)
        {
            AppLog.Warn("local model: letting go — " + e.Message);
        }
        finally
        {
            _one.Release();
        }
    }

    private static long WorkingSet() => Process.GetCurrentProcess().WorkingSet64 / 1048576;

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _idle?.Dispose();
        _loaded?.Dispose();
        _loaded = null;
    }
}
