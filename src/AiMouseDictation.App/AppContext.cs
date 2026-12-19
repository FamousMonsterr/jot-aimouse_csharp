using AiMouseDictation.App.Pill;
using AiMouseDictation.App.Sound;
using AiMouseDictation.App.Tray;
using AiMouseDictation.Core.Engines;
using AiMouseDictation.Core.Input;
using AiMouseDictation.Core.History;
using AiMouseDictation.Core.Mouse;
using AiMouseDictation.Core.Sessions;
using AiMouseDictation.Core.Storage;
using AiMouseDictation.Core;
using System.Windows;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.App;

/// <summary>Everything the windows need, in one place.</summary>
public sealed class AppContext(
    AiMouseDictation.Core.Storage.AppPaths paths,
    AiMouseDictation.Core.Storage.SettingsStore settings,
    AiMouseDictation.Core.History.HistoryStore history,
    AiMouseDictation.Core.Mouse.MouseHub mouse,
    AiMouseDictation.Core.Mouse.MouseActionRouter router,
    AiMouseDictation.Core.Sessions.DictationCoordinator coordinator,
    AiMouseDictation.Core.Input.IInsertionCoordinator insertion,
    AiMouseDictation.Core.Input.IForegroundTracker foreground,
    AiMouseDictation.App.Pill.PillController pill,
    AiMouseDictation.App.Tray.TrayIconService tray,
    AiMouseDictation.App.Sound.EarconPlayer sounds,
    AiMouseDictation.Core.Engines.EngineFactory engines,
    AiMouseDictation.Core.Dictionary.DictionaryStore dictionary,
    AiMouseDictation.Core.History.RetryQueue retry,
    AiMouseDictation.App.Updates.UpdateCoordinator updates,
    AiMouseDictation.Core.Audio.MouseMicrophoneBridge mouseMic)
{
    public AppPaths Paths { get; } = paths;
    public SettingsStore Settings { get; } = settings;
    public HistoryStore History { get; } = history;
    public MouseHub Mouse { get; } = mouse;
    public MouseActionRouter Router { get; } = router;
    public DictationCoordinator Coordinator { get; } = coordinator;
    public IInsertionCoordinator Insertion { get; } = insertion;
    public IForegroundTracker Foreground { get; } = foreground;
    public PillController Pill { get; } = pill;
    public TrayIconService Tray { get; } = tray;
    public EarconPlayer Sounds { get; } = sounds;
    public EngineFactory Engines { get; } = engines;
    public AiMouseDictation.Core.Dictionary.DictionaryStore Dictionary { get; } = dictionary;
    public AiMouseDictation.Core.History.RetryQueue Retry { get; } = retry;
    public AiMouseDictation.App.Updates.UpdateCoordinator Updates { get; } = updates;
    /// <summary>The mouse as a microphone for other programs (the sound of the mouse goes into a virtual audio cable).</summary>
    public AiMouseDictation.Core.Audio.MouseMicrophoneBridge MouseMic { get; } = mouseMic;
    /// <summary>The keyboard hook: a page asks it for the key of a new button (<see cref="Platform.KeyboardHook.Captured"/>).</summary>
    public Platform.KeyboardHook? Keyboard { get; set; }

    public Action<string>? OpenPageRequested { get; set; }
    public Action? OnboardingRequested { get; set; }
    /// <summary>Shows the quick menu now (the page of the menu has a button for it).</summary>
    public Action? OpenMenuRequested { get; set; }

    public void OpenQuickMenu() => OpenMenuRequested?.Invoke();
    /// <summary>The state of the mouse microphone changed (the «Микрофон для программ» page refreshes its status).</summary>
    public Action? MicPageChanged { get; set; }

    /// <summary>Opens the main window on a page: history, dictionary, mouse, mic4apps, dictation, general, privacy, keys, about.</summary>
    public void OpenPage(string page)
    {
        AppLog.Info($"open page {page}{(OpenPageRequested is null ? " (no handler!)" : "")}");
        OpenPageRequested?.Invoke(page);
    }

    public void ShowOnboarding() => OnboardingRequested?.Invoke();

    public string StatusLine
    {
        get
        {
            var coordinator = Coordinator;
            var mouse = Mouse;
            if (coordinator.State.Kind == DictationStateKind.Recording && coordinator.State.Locked)
                return T("Идёт диктовка без рук — щёлкните кнопку ещё раз, чтобы вставить текст");
            if (!mouse.IsConnected)
                return T("Готово — подключите мышь (USB-приёмник), чтобы диктовать");
            var click = settings.Read(s => s.Buttons.PrimaryClick);
            var hold = click == MouseAction.ToggleHandsFree ? T("щёлкните") : T("удерживайте");
            var battery = mouse.BatteryGuess is { } b && b is > 0 and <= 100 ? $" ({b}%)" : "";
            return T("Готово — {0} голосовую кнопку{1}", hold, battery);
        }
    }
}
