using System.Diagnostics;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.Core.Engines.Local;

/// <summary>
/// Recognition on this computer with Parakeet TDT 0.6B v3: no cloud, no key, the sound never leaves the machine.
/// A dictation is recognized whole; the pill shows guesses that are the same recognition of the sound so far, made
/// again and again while the user speaks. The model finds the language itself (25 European languages), so the language
/// of the buttons and of the settings does not apply to this engine; the rules of the dictionary are applied after it
/// as after any other.
/// </summary>
public sealed class LocalService(LocalModel model) : ITranscriptionService
{
    public string Provider => "local";
    public bool SupportsBatchFallback => true;
    public string ModelId => LocalModel.Name + "/auto";
    public LocalModel Model => model;
    internal LocalRecognizer Recognizer { get; } = new(model);

    /// <summary>The model is in memory now; it is let go after a long time without dictations.</summary>
    public bool InMemory => Recognizer.IsLoaded;

    /// <summary>The model came into memory or was let go (on a worker thread).</summary>
    public event Action? MemoryChanged
    {
        add => Recognizer.Changed += value;
        remove => Recognizer.Changed -= value;
    }

    /// <summary>Brings the model into memory before the first dictation; a failure is said in the journal.</summary>
    public void WarmInBackground() => _ = Recognizer.WarmAsync(CancellationToken.None).ContinueWith(
        task => AppLog.Warn("local model: it could not be loaded — " + task.Exception?.GetBaseException().Message),
        TaskContinuationOptions.OnlyOnFaulted);

    /// <summary>Null while the model is not in place: the dictation is recognized from its recording then, and that says why.</summary>
    public ILiveTranscriber? CreateLive(SessionLanguage language, IReadOnlyList<string> vocabulary)
    {
        if (!model.IsReady)
        {
            AppLog.Warn($"local model: not in place ({model.State}{(model.IsDownloading ? $" {model.Progress:P0}" : "")}) — the dictation goes to the retry queue");
            return null;
        }
        return new LocalLiveSession(this);
    }

    public async Task<TranscriptionResult> TranscribeAsync(ReadOnlyMemory<byte> wavBytes, double durationSeconds, SessionLanguage language,
        IReadOnlyList<string> vocabulary, CancellationToken ct)
    {
        ThrowWhenNotReady();
        var samples = LocalAudio.FromWav(wavBytes);
        if (samples.Length < LocalAudio.Rate / 10)
            return new TranscriptionResult("", ModelId);
        var clock = Stopwatch.StartNew();
        var text = await Recognizer.DecodeAsync(LocalAudio.Pieces(LocalAudio.Lead(samples)), ct);
        AppLog.Info($"local: {samples.Length / (double)LocalAudio.Rate:0.0} s of a recording recognized in {clock.Elapsed.TotalSeconds:0.00} s");
        return new TranscriptionResult(text, ModelId);
    }

    /// <summary>The model is not in place. The kind is «offline»: the recording goes to the retry queue and is recognized
    /// when the model is there.</summary>
    internal void ThrowWhenNotReady()
    {
        if (model.IsReady)
            return;
        throw model.State switch
        {
            LocalModelState.Downloading => new TranscribeException(TranscribeErrorKind.Offline, T("локальная модель скачивается ({0:P0})", model.Progress)),
            LocalModelState.Failed => new TranscribeException(TranscribeErrorKind.Offline, T("локальная модель не скачалась: {0}", model.Error ?? T("ошибка"))),
            _ => new TranscribeException(TranscribeErrorKind.Offline, T("локальная модель не скачана — страница «Диктовка»")),
        };
    }
}

/// <summary>
/// One dictation with the local model. The sound is kept from the first frame — nothing is lost while the model loads —
/// and a worker recognizes it again and again for the pill; the end is one recognition of the whole.
/// </summary>
internal sealed class LocalLiveSession(LocalService service) : ILiveTranscriber
{
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(100);
    private readonly LocalPcmBuffer _buffer = new();
    private readonly CancellationTokenSource _stop = new();
    private Task _worker = Task.CompletedTask;
    private (int Samples, string Text)? _lastGuess;
    private TranscribeException? _error;

    public long AcceptedBytes => _buffer.AcceptedBytes;

    public event Action<string>? Partial;

    public Task BeginAsync(CancellationToken ct)
    {
        service.ThrowWhenNotReady();
        _worker = Task.Run(LoopAsync);
        return Task.CompletedTask;
    }

    public ValueTask FeedAsync(ReadOnlyMemory<byte> pcm16Le, CancellationToken ct)
    {
        _buffer.Add(pcm16Le.Span);
        return ValueTask.CompletedTask;
    }

    private async Task LoopAsync()
    {
        var token = _stop.Token;
        try
        {
            // The model comes into memory while the first words are spoken; the sound is kept for it.
            await service.Recognizer.WarmAsync(token);
            while (!token.IsCancellationRequested)
            {
                await Task.Delay(Poll, token);
                var guess = _buffer.TakeGuess();
                if (guess is null)
                    continue;
                string text;
                try
                {
                    // Not stopped on purpose: a decode once begun ends, and its answer is kept — it may be the whole dictation.
                    text = await service.Recognizer.DecodeAsync([guess], CancellationToken.None);
                }
                finally
                {
                    _buffer.GuessDone();
                }
                _lastGuess = (guess.Length, text);
                try { Partial?.Invoke(text); }
                catch (Exception e) { AppLog.Warn($"local: a listener of the guesses — {e.Message}"); }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            _error = e as TranscribeException ?? new TranscribeException(TranscribeErrorKind.Unknown, e.Message);
            _buffer.GuessDone();
            AppLog.Warn("local: the guesses stopped — " + e.Message);
        }
    }

    public async Task<TranscriptionResult?> FinishAsync(TimeSpan deadline, long framesWritten, CancellationToken ct)
    {
        // No more guesses; the one being made ends first (the model answers one question at a time).
        _stop.Cancel();
        await _worker;
        if (_error is not null)
            throw _error;
        var samples = _buffer.TakeAll();
        if (samples.Length == 0)
            return null;                                   // nothing to recognize: the recording says the same
        if (_lastGuess is { } guess && guess.Samples == samples.Length)
        {
            // The last guess began after the last sound had come: it already is the whole dictation.
            AppLog.Info($"local: the last guess already holds the whole dictation ({samples.Length / (double)LocalAudio.Rate:0.0} s)");
            return new TranscriptionResult(guess.Text, service.ModelId);
        }
        // The deadline is the one the cloud is given; the processor is asked once and its answer is the dictation, so it is
        // waited for whatever the clock says.
        var clock = Stopwatch.StartNew();
        var text = await service.Recognizer.DecodeAsync(LocalAudio.Pieces(samples), ct);
        AppLog.Info($"local: {samples.Length / (double)LocalAudio.Rate:0.0} s of sound recognized in {clock.Elapsed.TotalSeconds:0.00} s");
        return new TranscriptionResult(text, service.ModelId);
    }

    public void Abort()
    {
        try { _stop.Cancel(); } catch { }
    }

    public async ValueTask DisposeAsync()
    {
        try { _stop.Cancel(); } catch { }
        try { await _worker; } catch { }
        _stop.Dispose();
    }
}
