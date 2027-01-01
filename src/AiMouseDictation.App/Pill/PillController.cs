using System.Windows;
using System.Windows.Threading;
using AiMouseDictation.App.Design;
using AiMouseDictation.App.Sound;
using AiMouseDictation.Core.Platform;
using AiMouseDictation.Core.Sessions;
using AiMouseDictation.Core.Storage;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.App.Pill;

public enum TrayVisual { Idle, Listening, Processing, Attention }

/// <summary>User-facing texts of the pill and tray (Jot's strings, in Russian).</summary>
public static class PillTexts
{
    public static string Error(FailureKind kind) => kind switch
    {
        FailureKind.NoAudio => T("Микрофон мыши не прислал звук — попробуйте ещё раз"),
        FailureKind.NoMicrophone => T("Микрофон не найден — смените источник звука в настройках"),
        FailureKind.Audio => T("Микрофон не запустился — попробуйте ещё раз"),
        FailureKind.Network => T("Нет связи с облаком распознавания — сохранено в истории"),
        FailureKind.Auth => T("Ключ API не подходит — проверьте настройки"),
        FailureKind.ModelAccess => T("Модель недоступна для вашего ключа — проверьте настройки"),
        FailureKind.BadRequest => T("Сервис отклонил запрос — сохранено в истории"),
        FailureKind.RateLimited => T("Слишком много запросов — повторим позже"),
        FailureKind.QuotaExhausted => T("Исчерпана квота по ключу — сохранено в истории"),
        FailureKind.Timeout => T("Время ожидания истекло — сохранено в истории"),
        FailureKind.Validation => T("Не удалось распознать"),
        FailureKind.SafetyBlocked => T("Сервис отказался обработать эту фразу"),
        FailureKind.Storage => T("Не удалось сохранить звук на диск"),
        FailureKind.Offline => T("Нет сети — запись сохранена в истории"),
        FailureKind.LocalModel => T("Локальная модель не загрузилась — запись сохранена в истории"),
        _ => T("Что-то пошло не так"),
    };

    public static string CopiedToClipboard => T("Скопировано — щёлкните в поле ввода и нажмите Ctrl+V");
    public static string SwitchedApps => T("Вы переключили окно — нажмите Ctrl+V");
    /// <summary>The model of TinyASR is in place and the engine has changed by itself. One line of the pill.</summary>
    public static string SwitchedToTinyAsr => T("Теперь диктует TinyASR — на этом компьютере");
    /// <summary>The text went into a page that showed UI Automation nothing, without a check: it is where the keyboard focus of
    /// that page was, and on the clipboard. A notice is one line of the pill: the check of the pop measures it.</summary>
    public static string InsertedBlind => T("Вставлено без проверки — нет текста? Он в буфере обмена");
    /// <summary>Why the dictation went to the retry queue. With the cloud the network was gone; with the local model the words
    /// are its own — what is the matter with the model and where it is installed (<paramref name="reason"/>). A notice is one
    /// line of the pill: the check of the pop measures every one of them.</summary>
    public static string Queued(bool localModel, string? reason = null) => !localModel
        ? T("Нет сети — запись сохранена в истории и будет распознана позже")
        : reason ?? T("Модель ещё не готова — запись в истории");
}

/// <summary>Maps coordinator state to the pill, the tray icon and the earcons (Jot's DictationController).</summary>
public sealed class PillController(DictationCoordinator coordinator, SettingsStore settings, EarconPlayer sounds)
{
    private readonly PillModel _model = new();
    private readonly DispatcherTimer _elapsedTimer = new() { Interval = TimeSpan.FromSeconds(0.5) };
    private readonly DispatcherTimer _dismissTimer = new();
    private readonly DispatcherTimer _fullScreenTimer = new() { Interval = TimeSpan.FromMilliseconds(700) };
    /// <summary>One shot after the press: no sound frame by then — the pill asks to wait until the microphone hears.</summary>
    private readonly DispatcherTimer _soundTimer = new() { Interval = AiMouseDictation.Core.Sessions.SoundWait.Grace };
    private DateTimeOffset _sessionStartedAt;
    private DateTimeOffset _processingAt;
    private bool _slow;
    private bool _sound;                         // the first sound frame of the dictation has come
    private bool _hiddenByFullScreen;
    private Notice? _queuedNotice;
    private bool _modelLoading;
    /// <summary>True while the engine «On this computer» is chosen and its model is not in memory: the first words of a
    /// dictation wait for its loading, and the pill says so in place of the seconds.</summary>
    public Func<bool>? ModelLoading { get; set; }

    public PillModel Model => _model;
    public TrayVisual Tray { get; private set; }
    public event Action<TrayVisual>? TrayChanged;

    public void Attach(PillWindow window)
    {
        Window = window;
        window.View.DotClick += () => coordinator.ToggleHandsFree();
        window.View.StopClick += () => coordinator.Handle(HotkeyIntent.Finalize);
        window.IdleAtTop = settings.Read(s => s.IdleIndicatorAtTop);
        window.RestingOffset = ReadOffset(resting: true);
        window.WorkingOffset = ReadOffset(resting: false);
        window.OffsetChanged += (resting, offset) => settings.Update(s =>
        {
            if (resting)
            {
                s.PillRestingOffsetX = offset.X;
                s.PillRestingOffsetY = offset.Y;
            }
            else
            {
                s.PillWorkingOffsetX = offset.X;
                s.PillWorkingOffsetY = offset.Y;
            }
        }, save: true, resting ? nameof(AppSettings.PillRestingOffsetX) : nameof(AppSettings.PillWorkingOffsetX));
        _elapsedTimer.Tick += (_, _) =>
        {
            _model.Elapsed = (DateTimeOffset.Now - _sessionStartedAt).TotalSeconds;
            FollowModel();
            var slow = _model.State.Kind == PillKind.Processing && (DateTimeOffset.Now - _processingAt).TotalSeconds >= 3;
            if (slow != _slow)
            {
                _slow = slow;
                _model.Slow = slow;
                window.Retarget();
            }
        };
        _soundTimer.Tick += (_, _) =>
        {
            _soundTimer.Stop();
            if (_sound || _model.State.Kind != PillKind.Listening)
                return;
            _model.Waiting = true;
            Window?.View.InvalidateVisual();
        };
        coordinator.SoundStarted += () => Application.Current.Dispatcher.BeginInvoke(new Action(() =>
        {
            // The program is hearing: the words of waiting go, the seconds count from this moment.
            _sound = true;
            _soundTimer.Stop();
            _sessionStartedAt = DateTimeOffset.Now;
            _model.Elapsed = 0;
            if (_model.Waiting)
            {
                _model.Waiting = false;
                Window?.View.InvalidateVisual();
            }
            FollowModel();
        }));
        _dismissTimer.Tick += (_, _) =>
        {
            _dismissTimer.Stop();
            Derive();
        };
        _fullScreenTimer.Tick += (_, _) =>
        {
            // The window in front changes without a word to us: a game starts, a film goes full screen, F11 in a browser.
            if ((_model.State.Kind is PillKind.IdleDot or PillKind.Hidden) && _hiddenByFullScreen != RestingStepsAside())
                SetIdle();
        };
        coordinator.StateChanged += (previous, next) => Application.Current.Dispatcher.BeginInvoke(() => OnState(previous, next));
        coordinator.NoticeRaised += notice => Application.Current.Dispatcher.BeginInvoke(() => ShowNotice(notice));
        coordinator.PartialChanged += partial =>
            Application.Current.Dispatcher.BeginInvoke(() =>
            {
                var changed = (partial.Length == 0) != (_model.Partial.Length == 0);
                _model.Partial = partial;
                if (changed)
                    Window?.Retarget();
                else
                    Window?.View.InvalidateVisual();
            });
        coordinator.LevelChanged += level => _model.Level = level;
        Theme.Changed += () => Window?.View.InvalidateVisual();
    }

    public PillWindow? Window { get; private set; }

    /// <summary>Shows the pill in its resting state.</summary>
    public void Start()
    {
        _model.Language = Badge(coordinator.ActiveLanguage);
        SetIdle();
        Window?.ShowPill();
        SetTray(TrayVisual.Idle);
        _fullScreenTimer.Start();
    }

    private string Badge(string? language) => settings.Read(s => s.Provider) == TranscriptionProvider.Local
        ? "LOCAL"                                   // Parakeet finds the language itself: the badge says which engine listens
        : language?.ToUpperInvariant() switch
    {
        null or "" => "",
        var l when l.StartsWith("RU") => "RU",
        var l when l.StartsWith("EN") => "EN",
        var l => l.Split('_')[0],               // DE_DE -> DE, JA_JP -> JA
    };

    private void SetIdle()
    {
        _elapsedTimer.Stop();
        _soundTimer.Stop();
        _model.Partial = "";
        _model.Elapsed = 0;
        _model.Waiting = false;
        _modelLoading = false;
        _model.ModelLoading = false;
        var shown = settings.Read(s => s.ShowIdleIndicator);
        var fullScreen = shown && RestingStepsAside();
        if (fullScreen != _hiddenByFullScreen)
            AiMouseDictation.Core.AppLog.Info(fullScreen
                ? $"pill: a full-screen program is in front, the resting indicator steps aside: {FullScreen.Describe()}"
                : "pill: no full-screen program in front any more, the resting indicator is back");
        _hiddenByFullScreen = fullScreen;
        _model.State = shown && !fullScreen ? new PillState(PillKind.IdleDot) : new PillState(PillKind.Hidden);
        Window?.Retarget();
        Window?.SetClickThrough(false);
    }

    /// <summary>A game, a film, a video in the browser: while the user is not dictating, nothing of ours lies over the picture.
    /// The pill of a dictation itself is shown whatever is in front.</summary>
    private bool RestingStepsAside() => settings.Read(s => s.HideIndicatorFullScreen) && FullScreen.InFront();

    /// <summary>The user already speaks and the words wait for the model of the local engine: said in place of the seconds —
    /// from the moment the microphone hears until the model is in memory or the first words have come.</summary>
    private void FollowModel()
    {
        var loading = ModelWait.Said(_sound, _model.Partial.Length, _model.State.Kind == PillKind.Listening, ModelLoading?.Invoke() == true,
            (DateTimeOffset.Now - _sessionStartedAt).TotalSeconds);
        if (loading == _modelLoading)
            return;
        _modelLoading = loading;
        _model.ModelLoading = loading;
        Window?.Retarget();                         // the capsule widens to hold the words, or takes its width back
    }

    private void ApplyState(PillState state, bool clickThrough)
    {
        _model.State = state;
        Window?.Retarget();
        Window?.SetClickThrough(clickThrough);
    }

    private void ShowNotice(Notice notice)
    {
        _dismissTimer.Stop();
        if (notice.Sound == NoticeSound.Success)
            sounds.Play(Earcon.Success);
        if (_model.State.Kind is PillKind.Listening && _model.State.Locked)
        {
            // Jot: during a locked session a short notice shows and then the pill returns to listening
            ApplyState(new PillState(PillKind.Notice, Locked: true, Text: notice.Text), true);
            ScheduleDismiss(notice.Duration, returnTo: new PillState(PillKind.Listening, Locked: true));
            return;
        }
        ApplyState(new PillState(PillKind.Notice, Text: notice.Text), true);
        ScheduleDismiss(notice.Duration, null);
    }

    private void ScheduleDismiss(TimeSpan delay, PillState? returnTo)
    {
        _returnTo = returnTo;
        _dismissTimer.Interval = delay <= TimeSpan.Zero ? TimeSpan.FromMilliseconds(50) : delay;
        _dismissTimer.Start();
    }

    private PillState? _returnTo;

    private void Derive()
    {
        if (_returnTo is { } back)
        {
            _returnTo = null;
            if (coordinator.State.Kind == DictationStateKind.Recording)
            {
                ApplyState(back, true);
                return;
            }
        }
        if (_queuedNotice is { } queued)
        {
            _queuedNotice = null;
            ShowNotice(queued);
            return;
        }
        if (coordinator.State.IsTerminal || coordinator.State.Kind == DictationStateKind.Idle)
            SetIdle();
    }

    private void OnState(DictationState previous, DictationState next)
    {
        _dismissTimer.Stop();
        _returnTo = null;
        switch (next.Kind)
        {
            case DictationStateKind.Idle:
                SetIdle();
                SetTray(TrayVisual.Idle);
                break;
            case DictationStateKind.Warming:
                _model.Language = Badge(coordinator.ActiveLanguage);
                _model.Partial = "";
                _model.Slow = false;
                _slow = false;
                _modelLoading = false;
                _model.ModelLoading = false;
                ApplyState(new PillState(PillKind.Listening), true);
                sounds.Play(Earcon.Start);
                _sessionStartedAt = DateTimeOffset.Now;
                _model.Elapsed = 0;
                _model.Waiting = false;
                _sound = false;
                _elapsedTimer.Start();
                _soundTimer.Start();
                Window?.RepositionTo(coordinator.TargetWindow);
                SetTray(TrayVisual.Listening);
                break;
            case DictationStateKind.Recording:
                if (next.Locked && !(previous.Kind == DictationStateKind.Recording && previous.Locked))
                    sounds.Play(Earcon.Lock);
                ApplyState(new PillState(PillKind.Listening, Locked: next.Locked), !next.Locked);
                break;
            case DictationStateKind.Finalizing:
                _elapsedTimer.Stop();
                _soundTimer.Stop();
                _model.Waiting = false;
                _modelLoading = false;
                _model.ModelLoading = false;
                _processingAt = DateTimeOffset.Now;
                _model.Slow = false;
                _slow = false;
                ApplyState(new PillState(PillKind.Processing, Locked: next.Locked, Text: _model.Partial), true);
                sounds.Play(Earcon.Stop);
                SetTray(TrayVisual.Processing);
                break;
            case DictationStateKind.Transcribing or DictationStateKind.Inserting:
                if (_model.State.Kind != PillKind.Processing)
                    ApplyState(new PillState(PillKind.Processing, Text: _model.Partial), true);
                break;
            case DictationStateKind.Done:
                SetTray(TrayVisual.Idle);
                if (next.Outcome == Outcome.Silent)
                    SetIdle();                 // the coordinator raises the notice right after
                else
                    HandleOutcome(next.Outcome);
                break;
            case DictationStateKind.Cancelled:
                if (coordinator.SessionPressedAt is { } pressed && (DateTimeOffset.Now - pressed).TotalSeconds > 0.5)
                    sounds.Play(Earcon.Cancel);
                SetIdle();
                SetTray(TrayVisual.Idle);
                break;
            case DictationStateKind.Failed:
                if (next.Failure is FailureKind.Auth or FailureKind.ModelAccess)
                    SetTray(TrayVisual.Attention);
                else
                    SetTray(TrayVisual.Idle);
                _elapsedTimer.Stop();
                ApplyState(new PillState(PillKind.Error, Text: PillTexts.Error(next.Failure ?? FailureKind.Unknown)), true);
                sounds.Play(Earcon.Error);
                ScheduleDismiss(TimeSpan.FromSeconds(6), null);
                break;
        }
    }

    private void HandleOutcome(Outcome? outcome)
    {
        switch (outcome)
        {
            case Outcome.Inserted:
                var words = coordinator.LastResult?.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length ?? 0;
                ApplyState(new PillState(PillKind.Success, Words: words), true);
                sounds.Play(Earcon.Success);
                ScheduleDismiss(TimeSpan.FromSeconds(0.7), null);
                break;
            case Outcome.CopiedToClipboard:
                ApplyState(new PillState(PillKind.Notice, Text: PillTexts.CopiedToClipboard), true);
                sounds.Play(Earcon.Success);
                ScheduleDismiss(TimeSpan.FromSeconds(4), null);
                break;
            case Outcome.InsertedBlind:
                ApplyState(new PillState(PillKind.Notice, Text: PillTexts.InsertedBlind), true);
                sounds.Play(Earcon.Success);
                ScheduleDismiss(TimeSpan.FromSeconds(5), null);
                break;
            case Outcome.AwaitingChip:
                ApplyState(new PillState(PillKind.Notice, Text: PillTexts.SwitchedApps), true);
                ScheduleDismiss(TimeSpan.FromSeconds(5), null);
                break;
            case Outcome.QueuedForRetry:
                ApplyState(new PillState(PillKind.Notice, Text: PillTexts.Queued(settings.Read(s => s.Provider).IsLocal(), coordinator.QueuedReason)), true);
                ScheduleDismiss(TimeSpan.FromSeconds(4), null);
                break;
            case Outcome.HeldForSecureField:
                ApplyState(new PillState(PillKind.Notice, Text: T("Здесь нельзя вставить — сохранено в истории")), true);
                ScheduleDismiss(TimeSpan.FromSeconds(4), null);
                break;
            default:
                SetIdle();
                break;
        }
    }

    private void SetTray(TrayVisual visual)
    {
        if (Tray == visual)
            return;
        Tray = visual;
        TrayChanged?.Invoke(visual);
    }

    private Point ReadOffset(bool resting) => resting
        ? new Point(settings.Read(s => s.PillRestingOffsetX), settings.Read(s => s.PillRestingOffsetY))
        : new Point(settings.Read(s => s.PillWorkingOffsetX), settings.Read(s => s.PillWorkingOffsetY));

    /// <summary>Re-reads the settings that affect the resting state.</summary>
    public void SettingsChanged(string name)
    {
        if (name is nameof(AppSettings.PillRestingOffsetX) or nameof(AppSettings.PillWorkingOffsetX))
        {
            if (Window is null)
                return;
            Window.RestingOffset = ReadOffset(resting: true);
            Window.WorkingOffset = ReadOffset(resting: false);
            Window.Reposition();
            return;
        }
        if (name is nameof(AppSettings.ShowIdleIndicator) or nameof(AppSettings.IdleIndicatorAtTop) or nameof(AppSettings.HideIndicatorFullScreen) or "IdleIndicator")
        {
            if (Window is not null)
                Window.IdleAtTop = settings.Read(s => s.IdleIndicatorAtTop);
            if (_model.State.Kind is PillKind.IdleDot or PillKind.Hidden)
                SetIdle();
        }
    }
}
