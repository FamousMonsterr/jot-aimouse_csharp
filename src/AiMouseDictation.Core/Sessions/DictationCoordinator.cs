using System.Threading.Channels;
using AiMouseDictation.Core.Audio;
using AiMouseDictation.Core.Engines;
using AiMouseDictation.Core.History;
using AiMouseDictation.Core.Input;
using AiMouseDictation.Core.Mouse;
using AiMouseDictation.Core.Storage;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.Core.Sessions;

/// <summary>Cleans a raw transcript (fillers, self-corrections, dictionary). Implemented by the formatting pipeline.</summary>
public interface ITextFormatter
{
    Task<(string Cleaned, bool Changed)> FormatAsync(string raw, string? targetProcessName, CancellationToken ct);
}

public sealed record CoordinatorServices(
    SettingsStore Settings,
    MouseHub Mouse,
    Func<ITranscriptionService> Engine,
    IInsertionCoordinator Insertion,
    IForegroundTracker Foreground,
    AppPaths Paths,
    HistoryStore History,
    Func<IAudioCapture>? SystemMicrophoneFactory = null,
    Func<IReadOnlyList<string>>? Vocabulary = null,
    ITextFormatter? Formatter = null);

/// <summary>Runs dictation sessions: captures audio, streams it to the recognizer, inserts the
/// text and writes History. All session work happens on one loop so events keep their order.</summary>
public sealed class DictationCoordinator : IAsyncDisposable
{
    public const double SilencePeakThreshold = 0.06;
    public const double MinimumSendableDuration = 0.4;
    public const double BlipHoldThreshold = 0.8;
    public const double TrailingSpeechThreshold = 0.08;
    public static readonly TimeSpan TrailingQuietToStop = TimeSpan.FromSeconds(0.25);
    public static readonly TimeSpan TrailingCaptureCap = TimeSpan.FromSeconds(1.5);
    public static readonly TimeSpan MouseTrailingCaptureCap = TimeSpan.FromSeconds(0.45);
    public const double EmptyTranscriptSNRThreshold = 8;
    public const double DiscardSNRThreshold = 6;
    public const int RecordingWarnSeconds = 540;
    public const int RecordingCapSeconds = 600;
    public const int CancelKeepThresholdSeconds = 10;

    private enum WorkKind { Intent, Pcm, Tag }

    private readonly record struct Work(WorkKind Kind, HotkeyIntent Intent = default, SessionLanguage? Language = null, ReadOnlyMemory<byte>? Pcm = null, string? Tag = null);

    private sealed class Session
    {
        public Guid Id = Guid.NewGuid();
        public DateTimeOffset PressedAt = DateTimeOffset.Now;
        public DateTimeOffset? ReleasedAt;
        public DateTimeOffset? FinalizeStartedAt;
        public SessionLanguage Language = SessionLanguage.Default;
        public nint TargetWindow;
        public string? TargetProcess;
        public string? Folder;
        public SessionMeta Meta = new();
        public IAudioCapture? Capture;
        public ILiveTranscriber? Live;
        public Task LiveBegin = Task.CompletedTask;
        public volatile bool LiveActive;
        public WavWriter? Writer;
        public long FramesWritten;
        public float Peak;
        public volatile float LatestLevel;
        public NoiseFloorEstimator Noise = new();
        public bool PendingLockIn;
        public bool IsMouseMic;
        public System.Threading.Timer? WarnTimer, CapTimer;
        /// <summary>When the button was pressed and when the sound really began.</summary>
        public SoundWait Start = new();
        public bool SoundLogged;
    }

    private readonly CoordinatorServices _services;
    private readonly Channel<Work> _queue = Channel.CreateUnbounded<Work>();
    private readonly CancellationTokenSource _cts = new();
    private Task _loop;
    private long _lastActivityTicks = DateTime.UtcNow.Ticks;
    private readonly System.Threading.Timer _watchdog;
    private static readonly TimeSpan StallLimit = TimeSpan.FromSeconds(12);
    private Session? _session;
    private volatile DictationState _state = DictationState.Idle;
    private string? _lastResult;
    private string? _lastLanguage;
    private int _consecutiveSilent;
    /// <summary>Set by ToggleHandsFree so the very first moment of the session already opens the mouse mic.</summary>
    private int _lockNext;

    public DictationCoordinator(CoordinatorServices services)
    {
        _services = services;
        _loop = Task.Run(LoopAsync);
        // If the loop makes no progress for a while during a session (a network call is hanging), abort the live
        // connection: that releases the blocked send and the session finishes with what was captured.
        _watchdog = new System.Threading.Timer(_ =>
        {
            var session = _session;
            if (session is null || session.Live is null || _loop.IsCompleted)
                return;
            var idle = TimeSpan.FromTicks(DateTime.UtcNow.Ticks - Interlocked.Read(ref _lastActivityTicks));
            if (idle <= StallLimit)
                return;
            AppLog.Warn($"session loop stalled for {idle.TotalSeconds:0} s; aborting the live connection");
            session.LiveActive = false;
            session.Live.Abort();
        }, null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
    }

    public DictationState State => _state;
    public string? LastResult => _lastResult;
    /// <summary>Why the last dictation went to the retry queue — the words the pill shows then (null when the last one did not).</summary>
    public string? QueuedReason { get; private set; }
    public DateTimeOffset? SessionStartedAt { get; private set; }
    /// <summary>Window the current session is dictated into (0 when no session).</summary>
    public nint TargetWindow => _session?.TargetWindow ?? 0;
    /// <summary>How long the key was held, known once it was released.</summary>
    public DateTimeOffset? SessionPressedAt => _session?.PressedAt;
    public bool IsRecording => _state.Kind is DictationStateKind.Warming or DictationStateKind.Recording;
    public bool IsHandsFree => _state.Kind == DictationStateKind.Recording && _state.Locked;
    public string ActiveLanguage => _lastLanguage ?? _services.Settings.Value.MicLinkLanguage;

    public event Action<DictationState, DictationState>? StateChanged;
    public event Action<float>? LevelChanged;
    /// <summary>The first sound frame of the dictation came (on the thread of the microphone): the program is hearing.</summary>
    public event Action? SoundStarted;
    public event Action<string>? PartialChanged;
    public event Action<Notice>? NoticeRaised;
    /// <summary>The raw transcript and its cleaned version when they differ (drives the correction view).</summary>
    public event Action<string, string>? TranscriptCorrected;
    /// <summary>Receives finished text before it is inserted (used by the onboarding box).</summary>
    public Func<string, bool>? TextSink { get; set; }

    // ------------------------------------------------------------------ public API

    /// <summary>Queues a key intent. Returns false when a session is already running and the intent is «begin».</summary>
    public bool Handle(HotkeyIntent intent, SessionLanguage? language = null)
    {
        if (_loop.IsCompleted || _loop.IsFaulted)
        {
            // The loop died unexpectedly: forget the stale session and start a fresh loop.
            AppLog.Warn("session loop was dead; restarting it");
            _session = null;
            _state = DictationState.Idle;
            _loop = Task.Run(LoopAsync);
        }
        if (intent == HotkeyIntent.Begin && _state.IsActive)
            return false;
        return _queue.Writer.TryWrite(new Work(WorkKind.Intent, intent, language));
    }

    /// <summary>Starts hands-free dictation, or stops and inserts when one is running.</summary>
    public void ToggleHandsFree(SessionLanguage? language = null)
    {
        if (_state.Kind is DictationStateKind.Warming or DictationStateKind.Recording)
        {
            Handle(HotkeyIntent.Finalize);
            return;
        }
        Interlocked.Exchange(ref _lockNext, 1);
        Handle(HotkeyIntent.Begin, language);
        Handle(HotkeyIntent.LockIn);
    }

    public async Task PasteLastAsync()
    {
        if (_lastResult is null)
        {
            Notice(T("Пока нечего вставлять — сначала продиктуйте что-нибудь"), TimeSpan.FromSeconds(2.5));
            return;
        }
        var outcome = _services.Insertion.InsertIntoForeground(_lastResult);
        if (outcome == InsertOutcome.InsertedBlind)
            Notice(T("Вставлено без проверки — нет текста? Он в буфере обмена"), TimeSpan.FromSeconds(5));
        else if (outcome != InsertOutcome.Inserted)
            Notice(T("Скопировано — щёлкните в поле ввода и нажмите Ctrl+V"), TimeSpan.FromSeconds(3));
    }

    public Task StopAsync()
    {
        if (_state.Kind is DictationStateKind.Warming or DictationStateKind.Recording)
        {
            Handle(HotkeyIntent.Finalize);
            return WaitIdleAsync(TimeSpan.FromSeconds(20));
        }
        return Task.CompletedTask;
    }

    private async Task WaitIdleAsync(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (_state.IsActive && DateTime.UtcNow < deadline)
            await Task.Delay(50);
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _watchdog.Dispose();
        _cts.Cancel();
        _queue.Writer.TryComplete();
        try { await _loop.WaitAsync(TimeSpan.FromSeconds(5)); } catch { }
    }

    // ------------------------------------------------------------------ loop

    private async Task LoopAsync()
    {
        try
        {
            await foreach (var work in _queue.Reader.ReadAllAsync(_cts.Token))
            {
                Interlocked.Exchange(ref _lastActivityTicks, DateTime.UtcNow.Ticks);
                try
                {
                    switch (work.Kind)
                    {
                        case WorkKind.Intent:
                            await HandleIntentAsync(work.Intent, work.Language);
                            break;
                        case WorkKind.Pcm:
                            await HandlePcmAsync(work.Pcm!.Value);
                            break;
                        case WorkKind.Tag when work.Tag == "warn":
                            if (_state.Kind == DictationStateKind.Recording)
                                Notice(T("Осталась минута — лимит 10 минут"), TimeSpan.FromSeconds(3));
                            break;
                        case WorkKind.Tag when work.Tag == "cap":
                            if (Apply(SessionEvent.Finalize))
                                await FinalizeSessionAsync();
                            break;
                    }
                }
                catch (OperationCanceledException) when (_cts.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception e)
                {
                    AppLog.Error("session loop", e);
                    try
                    {
                        await FailSessionAsync(FailureKind.Unknown, e.Message, keepRow: true);
                    }
                    catch (Exception inner)
                    {
                        AppLog.Error("session cleanup failed", inner);
                        _session = null;
                        _state = DictationState.Idle;
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task HandleIntentAsync(HotkeyIntent intent, SessionLanguage? language)
    {
        switch (intent)
        {
            case HotkeyIntent.Begin:
                if (_state.IsActive)
                    return;
                await BeginSessionAsync(locked: false, language ?? SessionLanguage.Default);
                break;
            case HotkeyIntent.LockIn:
                if (_state.Kind == DictationStateKind.Warming)
                {
                    _session!.PendingLockIn = true;
                }
                else if (Apply(SessionEvent.LockIn) && _state.Locked && _session?.Capture is { } capture)
                {
                    // A session that was held by the button is locked later (keyboard double tap, Space):
                    // from now on the mouse must stream without the button.
                    try { await capture.LockAsync(_cts.Token); }
                    catch (Exception e) { AppLog.Warn($"lock: {e.Message}"); }
                }
                break;
            case HotkeyIntent.Finalize:
                if (_session is not null)
                    _session.ReleasedAt = DateTimeOffset.Now;
                if (Apply(SessionEvent.Finalize))
                    await FinalizeSessionAsync();
                break;
            case HotkeyIntent.Cancel:
                if (_state.IsInFlight)
                    return;
                if (Apply(SessionEvent.Cancel))
                    await CancelSessionAsync();
                break;
            case HotkeyIntent.AbortAccidental:
                if (_state is { Kind: DictationStateKind.Recording, Locked: true })
                {
                    if (Apply(SessionEvent.Finalize))
                        await FinalizeSessionAsync();
                }
                else if (_state is { Kind: DictationStateKind.Warming or DictationStateKind.Recording, Locked: false })
                {
                    if (Apply(SessionEvent.Cancel))
                        await CancelSessionAsync();
                }
                break;
            case HotkeyIntent.ShortTapHint:
                if (_state is { Kind: DictationStateKind.Recording, Locked: true })
                {
                    if (Apply(SessionEvent.Finalize))
                        await FinalizeSessionAsync();
                }
                else if (_state is { Kind: DictationStateKind.Warming or DictationStateKind.Recording, Locked: false })
                {
                    if (Apply(SessionEvent.Cancel))
                        await CancelSessionAsync();
                    Notice(HoldToTalkHint, TimeSpan.FromSeconds(3));
                }
                else if (!_state.IsInFlight)
                {
                    Notice(HoldToTalkHint, TimeSpan.FromSeconds(3));
                }
                break;
        }
    }

    private static string HoldToTalkHint => T("Удерживайте кнопку, чтобы говорить · щёлкните для режима без рук");

    private async Task HandlePcmAsync(ReadOnlyMemory<byte> pcm)
    {
        var s = _session;
        if (s is null || _state.Kind is not (DictationStateKind.Warming or DictationStateKind.Recording or DictationStateKind.Finalizing))
            return;
        s.FramesWritten += pcm.Length / 2;
        s.Writer?.Write(pcm.Span);
        if (s.Start.SoundArrived && !s.SoundLogged)
        {
            // One line per dictation: how long the microphone needed after the press (the words said before it are lost).
            s.SoundLogged = true;
            AppLog.Info($"sound from the {(s.IsMouseMic ? "mouse" : "microphone")} {s.Start.Latency.TotalMilliseconds:0} ms after the press");
        }
        await FeedLiveAsync(s, pcm);
    }

    private static async Task FeedLiveAsync(Session s, ReadOnlyMemory<byte> pcm)
    {
        if (s.Live is null || !s.LiveActive)
            return;
        try
        {
            await s.Live.FeedAsync(pcm, CancellationToken.None);
        }
        catch (Exception e)
        {
            AppLog.Warn($"live feed stopped: {e.Message}");
            s.LiveActive = false;
        }
    }

    // ------------------------------------------------------------------ begin

    private async Task BeginSessionAsync(bool locked, SessionLanguage language)
    {
        if (Interlocked.Exchange(ref _lockNext, 0) != 0)
            locked = true;                      // hands-free from the start: the mouse mic must be opened by us
        var settings = _services.Settings.Value;
        var s = new Session { Language = language };
        _session = s;
        s.TargetWindow = _services.Foreground.LastUserWindow;
        s.TargetProcess = _services.Foreground.ProcessName(s.TargetWindow);
        s.Meta = new SessionMeta
        {
            Id = s.Id,
            StartedAt = DateTimeOffset.Now,
            Status = SessionStatus.Recording,
            TargetAppId = s.TargetProcess,
            TargetAppName = CurrentWindowTitle(_services.Foreground),
            // Parakeet finds the language itself: «auto» is what History shows.
            Language = language.Override ?? (settings.Provider switch
            {
                TranscriptionProvider.MicLink or TranscriptionProvider.TinyAsr => settings.MicLinkLanguage,
                TranscriptionProvider.Local => "auto",
                _ => settings.DeepgramLanguage,
            }),
        };
        if (settings.HistoryEnabled)
        {
            s.Folder = _services.Paths.CreateSessionFolder(s.Id, s.Meta.StartedAt);
            s.Meta.Folder = s.Folder;
            if (settings.AudioRetentionDays != -1)
                s.Writer = new WavWriter(_services.Paths.AudioPath(s.Folder));
            _services.History.Upsert(s.Meta);
        }
        _lastLanguage = s.Meta.Language;
        SessionStartedAt = DateTimeOffset.Now;
        SetState(DictationState.Warming);

        var vocabulary = _services.Vocabulary?.Invoke() ?? [];
        try
        {
            s.Live = _services.Engine().CreateLive(language, vocabulary);
        }
        catch (Exception e)
        {
            AppLog.Warn($"live session not created: {e.Message}");
        }
        if (s.Live is not null)
        {
            s.LiveActive = true;
            s.Live.Partial += p => PartialChanged?.Invoke(p);
            s.LiveBegin = BeginLiveSafeAsync(s);
        }

        try
        {
            s.Capture = CreateCapture(settings, locked);
            s.IsMouseMic = settings.AudioSource == AudioSource.MouseMic;
            s.Start.Pressed(s.PressedAt);
            s.Capture.Pcm += pcm =>
            {
                if (s.Start.Sound(DateTimeOffset.Now))
                {
                    try { SoundStarted?.Invoke(); }
                    catch (Exception e) { AppLog.Warn($"sound handler: {e.Message}"); }
                }
                _queue.Writer.TryWrite(new Work(WorkKind.Pcm, Pcm: pcm));
            };
            s.Capture.Level += OnCaptureLevel;
            s.Capture.DeviceChanged += message => Notice(message, TimeSpan.FromSeconds(3));
            s.Capture.EngineDied += message =>
            {
                Notice(T("{0} — распознаю то, что успело записаться", message), TimeSpan.FromSeconds(4));
                _queue.Writer.TryWrite(new Work(WorkKind.Intent, HotkeyIntent.Finalize));
            };
            await s.Capture.StartAsync(_cts.Token);
        }
        catch (CaptureException ex)
        {
            AppLog.Warn($"capture start failed: {ex.Message}");
            Apply(SessionEvent.EngineFailed);
            await FailSessionAsync(ex.Kind, ex.Message, keepRow: false);
            return;
        }
        catch (Exception ex)
        {
            AppLog.Error("capture start failed", ex);
            Apply(SessionEvent.EngineFailed);
            await FailSessionAsync(FailureKind.Audio, ex.Message, keepRow: false);
            return;
        }

        Apply(SessionEvent.EngineStarted);
        if (locked)
            Apply(SessionEvent.LockIn);
        if (s.PendingLockIn)
        {
            s.PendingLockIn = false;
            Apply(SessionEvent.LockIn);
        }
        s.WarnTimer = new System.Threading.Timer(_ => _queue.Writer.TryWrite(new Work(WorkKind.Tag, Tag: "warn")), null, TimeSpan.FromSeconds(RecordingWarnSeconds), Timeout.InfiniteTimeSpan);
        s.CapTimer = new System.Threading.Timer(_ => _queue.Writer.TryWrite(new Work(WorkKind.Tag, Tag: "cap")), null, TimeSpan.FromSeconds(RecordingCapSeconds), Timeout.InfiniteTimeSpan);
    }

    private static string CurrentWindowTitle(IForegroundTracker foreground) => foreground.WindowTitle(foreground.LastUserWindow);

    private IAudioCapture CreateCapture(AppSettings settings, bool locked)
    {
        if (settings.AudioSource == AudioSource.SystemMic)
        {
            if (_services.SystemMicrophoneFactory is { } factory)
                return factory();
            throw new CaptureException(FailureKind.NoMicrophone, T("Микрофон компьютера недоступен"));
        }
        // While the mouse works as a microphone for other programs, the button alone does not start its sound: measured
        // on 2026-12-09, the first frame came 1,0–1,4 s after the press (the first 3–5 words were lost) — unless the
        // program opened the microphone with a command at the very start, as it does for hands-free (0,04 s then).
        return new MouseAudioCapture(_services.Mouse, settings.AiMouseLedSync, openMic: locked || settings.MouseMicForApps);
    }

    private static async Task BeginLiveSafeAsync(Session s)
    {
        try
        {
            await s.Live!.BeginAsync(CancellationToken.None);
        }
        catch (Exception e)
        {
            AppLog.Warn($"live begin failed ({e.Message}); batch will be used");
            s.LiveActive = false;
        }
    }

    private void OnCaptureLevel(float level)
    {
        var s = _session;
        if (s is not null)
        {
            s.LatestLevel = level;
            s.Peak = Math.Max(s.Peak, level);
            s.Noise.Ingest(level);
        }
        LevelChanged?.Invoke(level);
    }

    // ------------------------------------------------------------------ finalize

    private async Task FinalizeSessionAsync()
    {
        var s = _session!;
        s.WarnTimer?.Dispose();
        s.CapTimer?.Dispose();
        s.FinalizeStartedAt = DateTimeOffset.Now;

        // Keep capturing briefly while the user is still speaking at key-up (Jot's trailing capture).
        // The mouse microphone is AGC'd: its level stays high even in a quiet room, so the wait is short for it.
        var cap = DateTime.UtcNow + (s.IsMouseMic ? MouseTrailingCaptureCap : TrailingCaptureCap);
        var quietSince = DateTime.UtcNow;
        while (DateTime.UtcNow < cap)
        {
            await Task.Delay(60);
            if (s.LatestLevel >= TrailingSpeechThreshold)
                quietSince = DateTime.UtcNow;
            else if (DateTime.UtcNow - quietSince >= TrailingQuietToStop)
                break;
            s.LatestLevel = 0;
        }

        CaptureResult result;
        try
        {
            result = await s.Capture!.StopAsync(_cts.Token);
        }
        catch (Exception e)
        {
            AppLog.Warn($"capture stop: {e.Message}");
            result = new CaptureResult(s.FramesWritten, s.Peak, PeakTrustworthy: true);
        }
        await DrainPendingPcmAsync(s);
        s.Writer?.Dispose();
        s.Writer = null;

        var duration = s.FramesWritten / (double)AudioMath.CaptureSampleRate;
        AppLog.Info($"captured {s.FramesWritten} frames ({duration:0.00}s), peak {s.Peak:0.00}, source frames {result.FramesWritten}");
        var held = ((s.ReleasedAt ?? DateTimeOffset.Now) - s.PressedAt).TotalSeconds;
        var snr = s.Noise.FloorDb.HasValue ? s.Noise.MeasuredSNR : 0;

        // Both zero-frame cases end silently; FinishSilentAsync tells a short tap from a dead microphone.
        if (result.FramesWritten == 0)
        {
            await FinishSilentAsync(s, zeroFrames: true, held, duration);
            return;
        }
        if (duration < MinimumSendableDuration || (s.Peak < SilencePeakThreshold && snr < DiscardSNRThreshold))
        {
            await FinishSilentAsync(s, zeroFrames: false, held, duration);
            return;
        }

        if (!Apply(SessionEvent.AudioFinalized))
            return;
        s.Meta.Status = SessionStatus.Recorded;
        s.Meta.AudioDurationSeconds = duration;
        s.Meta.NoiseFloorDbfs = s.Noise.FloorDb;
        s.Meta.SpeechPeakDbfs = AudioMath.DbfsFromLevel(s.Peak);
        SaveMeta(s);

        await s.LiveBegin;
        TranscriptionResult? transcript = null;
        TranscribeException? liveError = null;
        if (s.Live is not null && s.LiveActive)
        {
            try
            {
                transcript = await s.Live.FinishAsync(TimeoutPolicy.LiveFinal, s.FramesWritten, _cts.Token);
            }
            catch (TranscribeException ex)
            {
                liveError = ex;
            }
        }

        var service = _services.Engine();
        if (transcript is null && liveError is null)
        {
            // Live result unusable: transcribe the finished recording instead.
            if (service.SupportsBatchFallback && s.Folder is not null && File.Exists(_services.Paths.AudioPath(s.Folder)))
            {
                var wav = File.ReadAllBytes(_services.Paths.AudioPath(s.Folder));
                var deadline = TimeoutPolicy.OverallDeadline(duration);
                try
                {
                    using var timeout = new CancellationTokenSource(deadline);
                    transcript = await service.TranscribeAsync(wav, duration, s.Language, _services.Vocabulary?.Invoke() ?? [], timeout.Token);
                }
                catch (TranscribeException ex)
                {
                    liveError = ex;
                }
                catch (OperationCanceledException)
                {
                    liveError = new TranscribeException(TranscribeErrorKind.Timeout, T("время ожидания истекло"));
                }
            }
        }

        if (transcript is null)
        {
            var ex = liveError ?? new TranscribeException(TranscribeErrorKind.Network, T("поток распознавания прервался"));
            var recorded = s.Folder is not null && File.Exists(_services.Paths.AudioPath(s.Folder));
            // With the recording on disk a broken live stream is not lost: it goes to the retry queue.
            if (recorded && ex.Kind is TranscribeErrorKind.Network or TranscribeErrorKind.Timeout or TranscribeErrorKind.RateLimitedTransient)
                ex = new TranscribeException(TranscribeErrorKind.Offline, ex.Message);
            if (ex.Kind == TranscribeErrorKind.Offline || ex.Kind == TranscribeErrorKind.Timeout)
            {
                QueuedReason = ex.Notice ?? ex.Message;
                s.Meta.Status = SessionStatus.QueuedForRetry;
                s.Meta.ErrorCode = ex.Kind == TranscribeErrorKind.Offline ? "offline" : "timeout";
                s.Meta.ErrorMessage = ex.Message;
                SaveMeta(s);
                Apply(SessionEvent.QueuedForRetry);
                await FinishAsync(s, discardRow: false);
                return;
            }
            var failure = ex.Kind switch
            {
                TranscribeErrorKind.Auth => FailureKind.Auth,
                // With the local model it is not a question of a key: the files did not load.
                TranscribeErrorKind.ModelUnavailable when service.Provider == "local" => FailureKind.LocalModel,
                TranscribeErrorKind.ModelUnavailable => FailureKind.ModelAccess,
                TranscribeErrorKind.BadRequest => FailureKind.BadRequest,
                TranscribeErrorKind.RateLimitedDaily or TranscribeErrorKind.RateLimitedTransient => FailureKind.RateLimited,
                TranscribeErrorKind.QuotaExhausted => FailureKind.QuotaExhausted,
                TranscribeErrorKind.Timeout => FailureKind.Timeout,
                TranscribeErrorKind.SafetyBlocked => FailureKind.SafetyBlocked,
                TranscribeErrorKind.Validation or TranscribeErrorKind.EmptyTranscript => FailureKind.Validation,
                TranscribeErrorKind.Offline => FailureKind.Offline,
                _ => FailureKind.Network,
            };
            s.Meta.Status = SessionStatus.Failed;
            s.Meta.ErrorCode = ex.Kind.ToString().ToLowerInvariant();
            s.Meta.ErrorMessage = ex.Message;
            SaveMeta(s);
            Apply(SessionEvent.TranscriptFailed);
            SetState(DictationState.FailedWith(failure));
            await FinishAsync(s, discardRow: false);
            return;
        }

        var text = transcript.Text.Trim();
        if (text.Length == 0)
        {
            _consecutiveSilent++;
            await FinishSilentAsync(s, zeroFrames: false, held, duration);
            return;
        }
        _consecutiveSilent = 0;

        var raw = text;
        var cleaned = text;
        if (_services.Formatter is { } formatter)
        {
            try
            {
                (cleaned, _) = await formatter.FormatAsync(raw, s.TargetProcess, _cts.Token);
                if (cleaned != raw)
                    TranscriptCorrected?.Invoke(raw, cleaned);
            }
            catch (Exception e)
            {
                AppLog.Warn($"formatting skipped: {e.Message}");
            }
        }
        s.Meta.RawTranscript = raw;
        s.Meta.CleanedTranscript = cleaned;
        s.Meta.ModelId = transcript.ModelId;

        if (!Apply(SessionEvent.TranscriptReady))
        {
            await FinishAsync(s, discardRow: false);
            return;
        }
        var outcome = InsertText(cleaned);
        _lastResult = cleaned;
        _lastLanguage = s.Language.Override;
        s.Meta.PipelineSeconds = (DateTimeOffset.Now - s.FinalizeStartedAt!.Value).TotalSeconds;
        switch (outcome)
        {
            case InsertOutcome.Inserted:
                s.Meta.Status = SessionStatus.Inserted;
                Apply(SessionEvent.Inserted);
                break;
            case InsertOutcome.InsertedBlind:
                s.Meta.Status = SessionStatus.InsertedBlind;
                Apply(SessionEvent.InsertedBlind);
                break;
            case InsertOutcome.FrontmostChanged:
                s.Meta.Status = SessionStatus.AwaitingChip;
                Apply(SessionEvent.FrontmostChangedAwaitingChip);
                break;
            case InsertOutcome.FellBackToClipboard:
                s.Meta.Status = SessionStatus.CopiedToClipboard;
                Apply(SessionEvent.InsertionFellBackToClipboard);
                break;
            default:
                s.Meta.Status = SessionStatus.CopiedToClipboard;
                Apply(SessionEvent.InsertionBlockedSecure);
                break;
        }
        s.Meta.AudioDurationSeconds = duration;
        SaveMeta(s);                     // the transcript and the outcome belong to the record from now on
        await FinishAsync(s, discardRow: false);
    }

    private InsertOutcome InsertText(string text)
    {
        if (TextSink is { } sink)
        {
            try
            {
                return sink(text) ? InsertOutcome.Inserted : InsertOutcome.FellBackToClipboard;
            }
            catch (Exception e)
            {
                AppLog.Warn($"text sink failed: {e.Message}");
                return InsertOutcome.FellBackToClipboard;
            }
        }
        try
        {
            return _services.Insertion.InsertText(text, _session?.TargetWindow ?? 0);
        }
        catch (Exception e)
        {
            AppLog.Error("insert failed", e);
            return InsertOutcome.FellBackToClipboard;
        }
    }

    /// <summary>Audio that arrived while the loop was busy finalizing still belongs to the utterance.</summary>
    private async Task DrainPendingPcmAsync(Session s)
    {
        var held = new List<Work>();
        while (_queue.Reader.TryRead(out var work))
        {
            if (work.Kind == WorkKind.Pcm)
            {
                s.FramesWritten += work.Pcm!.Value.Length / 2;
                await FeedLiveAsync(s, work.Pcm.Value);
            }
            else
            {
                held.Add(work);
            }
        }
        foreach (var work in held)
            _queue.Writer.TryWrite(work);
    }

    /// <summary>Nothing recognizable was said. Never an error: a short notice, no sound.</summary>
    private async Task FinishSilentAsync(Session s, bool zeroFrames, double heldSeconds, double duration)
    {
        if (zeroFrames && heldSeconds >= BlipHoldThreshold)
            _consecutiveSilent++;
        Apply(SessionEvent.SilenceOnly);
        s.Meta.Status = SessionStatus.Silent;
        s.Meta.AudioDurationSeconds = duration;
        var text = T("Речь не расслышана");
        var seconds = 2.0;
        if (zeroFrames)
        {
            if (heldSeconds < BlipHoldThreshold)
            {
                text = T("Удерживайте кнопку, чтобы говорить");
                seconds = 2.5;
            }
            else
            {
                text = T("Мышь не передала звук — проверьте, что приёмник подключён");
                seconds = 4.5;
            }
        }
        else if (s.Peak < SilencePeakThreshold)
        {
            text = _consecutiveSilent >= 2 ? T("Речь не расслышана — говорите ближе к микрофону") : T("Речь не расслышана");
            seconds = _consecutiveSilent >= 2 ? 5 : 2;
        }
        else
        {
            // Audio was there but nothing came back: softer than Jot's error chip.
            text = T("Не удалось распознать речь");
            seconds = 3;
        }
        await FinishAsync(s, discardRow: true, new Notice(text, TimeSpan.FromSeconds(seconds)));
    }

    private async Task CancelSessionAsync()
    {
        var s = _session;
        if (s is null)
            return;
        s.WarnTimer?.Dispose();
        s.CapTimer?.Dispose();
        s.Live?.Abort();
        s.LiveActive = false;
        try { await s.Capture!.StopAsync(_cts.Token); } catch (Exception e) { AppLog.Warn($"cancel stop: {e.Message}"); }
        s.Writer?.Dispose();
        s.Writer = null;
        var duration = s.FramesWritten / (double)AudioMath.CaptureSampleRate;
        if (!string.IsNullOrEmpty(s.Meta.RawTranscript) || duration >= CancelKeepThresholdSeconds)
        {
            s.Meta.Status = SessionStatus.Cancelled;
            s.Meta.AudioDurationSeconds = duration;
            SaveMeta(s);
        }
        else
        {
            DiscardRow(s);
        }
        await FinishAsync(s, discardRow: false);
    }

    private async Task FailSessionAsync(FailureKind kind, string message, bool keepRow = true)
    {
        var s = _session;
        if (s is not null)
        {
            s.WarnTimer?.Dispose();
            s.CapTimer?.Dispose();
            s.Live?.Abort();
            s.LiveActive = false;
            if (s.Capture is not null)
            {
                try { await s.Capture.StopAsync(_cts.Token); } catch { }
            }
            s.Writer?.Dispose();
            s.Writer = null;
            if (keepRow)
            {
                s.Meta.Status = SessionStatus.Failed;
                s.Meta.ErrorCode = kind.ToString().ToLowerInvariant();
                s.Meta.ErrorMessage = message;
                SaveMeta(s);
            }
        }
        SetState(DictationState.FailedWith(kind));
        await FinishAsync(s, discardRow: !keepRow);
    }

    private async Task FinishAsync(Session? s, bool discardRow, Notice? notice = null)
    {
        if (s is not null)
        {
            if (discardRow)
                DiscardRow(s);
            if (s.Live is not null)
            {
                try { await s.Live.DisposeAsync(); } catch { }
            }
            if (s.Capture is not null)
            {
                try { await s.Capture.DisposeAsync(); } catch { }
            }
        }
        _session = null;
        SessionStartedAt = null;
        if (notice is not null)
            Notice(notice.Text, notice.Duration, notice.Sound);
    }

    private void DiscardRow(Session s)
    {
        _services.History.Discard(s.Id);
    }

    private void SaveMeta(Session s)
    {
        if (s.Folder is null)
            return;
        _services.History.Upsert(s.Meta);
    }

    // ------------------------------------------------------------------ state

    private bool Apply(SessionEvent ev)
    {
        var next = DictationStateMachine.Reduce(_state, ev);
        if (next is null)
            return false;
        SetState(next);
        return true;
    }

    private void SetState(DictationState next)
    {
        var previous = _state;
        _state = next;
        AppLog.Info($"state {previous.Kind}{(previous.Locked ? "(locked)" : "")} -> {next.Kind}{(next.Locked ? "(locked)" : "")}{(next.Outcome is { } o ? $" [{o}]" : "")}{(next.Failure is { } f ? $" [{f}]" : "")}");
        StateChanged?.Invoke(previous, next);
    }

    private void Notice(string text, TimeSpan duration, NoticeSound sound = NoticeSound.None) =>
        NoticeRaised?.Invoke(new Notice(text, duration, sound));

    /// <summary>Shows a message in the pill from outside a session.</summary>
    public void RaiseNotice(string text, TimeSpan duration, NoticeSound sound = NoticeSound.None) => Notice(text, duration, sound);
}
