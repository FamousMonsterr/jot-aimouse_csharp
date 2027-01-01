using System.Diagnostics;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.Core.Engines.Local;

/// <summary>
/// What is true of the local engine at a moment, said in one word: the page and the pill choose their words by it.
/// </summary>
public enum LocalEngineWord
{
    /// <summary>The engine is not chosen and its model is not installed: the cloud works, nothing is to be done.</summary>
    Off,
    /// <summary>The model is installed and the engine is not chosen: one press turns this engine on.</summary>
    InstalledNotChosen,
    /// <summary>The engine is on and its model is in memory: the words come at once.</summary>
    On,
    /// <summary>The engine is on, its model installed but not in memory: it is loaded at the next dictation — several seconds.</summary>
    OnCold,
    /// <summary>The engine is chosen and its model is not installed: a dictation waits for the installation.</summary>
    NotInstalled,
    /// <summary>The engine is chosen and an installation was interrupted: it goes on from the same place.</summary>
    Interrupted,
    /// <summary>The engine is chosen and the installation is going on: a dictation waits for its end.</summary>
    Installing,
    /// <summary>The engine is chosen and the installation failed: a dictation waits for a new attempt.</summary>
    Failed,
}

public static class LocalEngineWords
{
    /// <summary>The one word for the facts of the moment (a check goes over every combination).</summary>
    public static LocalEngineWord Of(bool chosen, LocalModelState state, double part, bool inMemory) => !chosen
        ? state == LocalModelState.Ready ? LocalEngineWord.InstalledNotChosen : LocalEngineWord.Off
        : state switch
        {
            LocalModelState.Ready => inMemory ? LocalEngineWord.On : LocalEngineWord.OnCold,
            LocalModelState.Downloading => LocalEngineWord.Installing,
            LocalModelState.Failed => LocalEngineWord.Failed,
            _ => part > 0 ? LocalEngineWord.Interrupted : LocalEngineWord.NotInstalled,
        };
}

/// <summary>
/// Recognition on this computer: no cloud, no key, the sound never leaves the machine. One service holds one model — Parakeet
/// TDT 0.6B v3 (<see cref="Parakeet"/>) or TinyASR (<see cref="TinyAsr"/>).
/// A dictation is recognized whole; the pill shows guesses that are the same recognition of the sound so far, made
/// again and again while the user speaks. Parakeet finds the language itself (25 European languages), so the language
/// of the buttons and of the settings does not apply to it; TinyASR is told one. The rules of the dictionary are applied
/// after them as after any other.
/// </summary>
public sealed class LocalService : ITranscriptionService
{
    private readonly LocalModel model;
    private readonly Func<SessionLanguage, LocalLanguage> _language;

    internal LocalService(LocalModel model, Func<LocalModel, ILoadedModel> load, Func<SessionLanguage, LocalLanguage> language)
    {
        this.model = model;
        _language = language;
        Recognizer = new LocalRecognizer(model, load);
    }

    public LocalService(LocalModel model) : this(model, files => new ParakeetModel(files), _ => LocalLanguage.Any) { }

    public static LocalService Parakeet(LocalModel model) => new(model);

    /// <param name="language">The dictation language of the settings at the moment of a dictation («RU_RU»).</param>
    public static LocalService TinyAsr(LocalModel model, Func<string> language) =>
        new(model, files => new TinyAsrModel(files), session => TinyAsrLanguages.Choose(session.Override, language(), IsEnglish));

    internal LocalLanguage LanguageOf(SessionLanguage session) => _language(session);

    public string Provider => "local";
    public bool SupportsBatchFallback => true;
    /// <summary>What History keeps as the model of a record made with this engine.</summary>
    public const string Id = LocalModel.Name + "/auto";
    public static readonly string TinyAsrId = LocalModelInfo.TinyAsr.Name + "/auto";
    public string ModelId => model.Info.Name + "/auto";
    public LocalModel Model => model;
    internal LocalRecognizer Recognizer { get; }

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
        return new LocalLiveSession(this, LanguageOf(language));
    }

    public async Task<TranscriptionResult> TranscribeAsync(ReadOnlyMemory<byte> wavBytes, double durationSeconds, SessionLanguage language,
        IReadOnlyList<string> vocabulary, CancellationToken ct)
    {
        ThrowWhenNotReady();
        var samples = LocalAudio.FromWav(wavBytes);
        if (samples.Length < LocalAudio.Rate / 10)
            return new TranscriptionResult("", ModelId);
        var clock = Stopwatch.StartNew();
        string text;
        try
        {
            text = await Recognizer.DecodeAsync(LocalAudio.Pieces(LocalAudio.Lead(samples)), LanguageOf(language), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The clock of the coordinator ran out before the processor answered: the recording goes to the retry queue, as
            // with a model that is not in place — and the pill gets whole words, not those of the timeout.
            throw TooSlow();
        }
        AppLog.Info($"local: {samples.Length / (double)LocalAudio.Rate:0.0} s of a recording recognized in {clock.Elapsed.TotalSeconds:0.00} s");
        return new TranscriptionResult(text, ModelId);
    }

    /// <summary>The exception of a dictation that cannot be recognized now. Its message is what History keeps as the details
    /// of the record; <see cref="TranscribeException.Notice"/> is what the pill shows — whole words that fit one line of it
    /// (the check of the pop measures them).</summary>
    public static TranscribeException NotReady(LocalModelState state, double part, string? error) => state switch
    {
        LocalModelState.Downloading => new TranscribeException(TranscribeErrorKind.Offline, T("Модель устанавливается ({0:P0}) — запись в истории", part)),
        LocalModelState.Failed => new TranscribeException(TranscribeErrorKind.Offline, T("Модель не установилась: {0} — запись сохранена в истории. Повторите установку на странице «Диктовка».", error ?? T("ошибка")),
            notice: T("Модель не установилась — запись в истории. Повторите: «Диктовка»")),
        _ => new TranscribeException(TranscribeErrorKind.Offline, T("Модель не установлена — запись в истории. Установка: «Диктовка»")),
    };

    /// <summary>The processor did not answer before the clock of the coordinator ran out.</summary>
    public static TranscribeException TooSlow() => new(TranscribeErrorKind.Offline, T("Модель не успела распознать запись за отведённое время — запись сохранена в истории и будет распознана позже"),
        notice: T("Модель не успела — запись в истории"));

    /// <summary>The model is not in place. The kind is «offline»: the recording goes to the retry queue and is recognized
    /// when the model is there.</summary>
    internal void ThrowWhenNotReady()
    {
        if (model.IsReady)
            return;
        throw NotReady(model.State, model.Progress, model.Error);
    }
}

/// <summary>
/// One dictation with the local model. The sound is kept from the first frame — nothing is lost while the model loads —
/// and a worker recognizes it again and again for the pill; the end is one recognition of the whole.
/// </summary>
internal sealed class LocalLiveSession(LocalService service, LocalLanguage language) : ILiveTranscriber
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
                    text = await service.Recognizer.DecodeAsync([guess], language, CancellationToken.None);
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
        var text = await service.Recognizer.DecodeAsync(LocalAudio.Pieces(samples), language, ct);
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
