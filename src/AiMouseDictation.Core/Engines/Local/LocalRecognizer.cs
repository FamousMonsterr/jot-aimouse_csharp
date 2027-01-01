using System.Diagnostics;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.Core.Engines.Local;

/// <summary>
/// The model in memory, shared by every dictation: loaded the first time it is needed (Parakeet takes about 5 s from a warm
/// disk) and kept for the next dictations; after <see cref="IdleUnload"/> without one it is let go — Parakeet holds about 800 MB.
/// The model is asked from one thread at a time: decodes wait for each other.
/// </summary>
internal sealed class LocalRecognizer(LocalModel model, Func<LocalModel, ILoadedModel> load) : IDisposable
{
    public static readonly TimeSpan IdleUnload = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan IdlePoll = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Trial = TimeSpan.FromSeconds(1);

    /// <summary>Half the processors, at least two: measured the best trade between a quick answer and a live computer.</summary>
    public static int Threads => Math.Max(2, Environment.ProcessorCount / 2);

    private readonly SemaphoreSlim _one = new(1, 1);
    private ILoadedModel? _loaded;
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
            await Task.Run(() =>
            {
                var silence = new float[(int)Trial.TotalSeconds * LocalAudio.Rate];
                recognizer.Decode(silence, recognizer.LanguageOf(silence, LocalLanguage.Any));
            }, ct);
            AppLog.Info($"local model {model.Info.Name}: in memory in {ready.TotalSeconds:0.0} s, ready to hear {clock.Elapsed.TotalSeconds:0.0} s after the start ({Threads} threads, {WorkingSet():0} MB)");
        }
        finally
        {
            Volatile.Write(ref _usedAt, Environment.TickCount64);
            _one.Release();
        }
    }

    /// <summary>The pieces of one recording as one text; the marks of the model are taken out.</summary>
    public async Task<string> DecodeAsync(IReadOnlyList<float[]> pieces, LocalLanguage language, CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            return await Task.Run(() => Decode(pieces, language, Get()), ct);
        }
        finally
        {
            Volatile.Write(ref _usedAt, Environment.TickCount64);
            _one.Release();
        }
    }

    private static string Decode(IReadOnlyList<float[]> pieces, LocalLanguage language, ILoadedModel recognizer)
    {
        if (pieces.Count == 0)
            return "";
        var code = recognizer.LanguageOf(pieces[0], language);
        if (pieces.Count == 1)
            return LocalAudio.Clean(recognizer.Decode(pieces[0], code));
        var texts = new List<string>(pieces.Count);
        foreach (var piece in pieces)
        {
            var text = LocalAudio.Clean(recognizer.Decode(piece, code));
            if (text.Length > 0)
                texts.Add(text);
        }
        return string.Join(' ', texts);
    }

    /// <summary>The model, loaded now if it was not. Throws a <see cref="TranscribeException"/> when it cannot be.</summary>
    private ILoadedModel Get()
    {
        if (_loaded is not null)
            return _loaded;
        var clock = Stopwatch.StartNew();
        AppLog.Info($"local model {model.Info.Name}: loading");
        try
        {
            _loaded = load(model);
        }
        catch (Exception e)
        {
            throw new TranscribeException(TranscribeErrorKind.ModelUnavailable, T("локальная модель не загрузилась: {0}", e.Message));
        }
        AppLog.Info($"local model {model.Info.Name}: loaded in {clock.Elapsed.TotalSeconds:0.0} s ({Threads} threads, {WorkingSet():0} MB)");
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
                AppLog.Info($"local model {model.Info.Name}: let go after {IdleUnload.TotalMinutes:0} minutes without a dictation ({WorkingSet():0} MB left)");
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
