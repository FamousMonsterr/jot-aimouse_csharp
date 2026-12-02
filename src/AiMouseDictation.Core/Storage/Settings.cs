using AiMouseDictation.Core.Engines.MicLink;
using AiMouseDictation.Core.Mouse;
using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace AiMouseDictation.Core.Storage;

public enum TranscriptionProvider { MicLink, Deepgram, Gemini }
public enum AudioSource { MouseMic, SystemMic }
public enum InsertionMode { Paste, Type }
public enum HotkeyKey { RightCtrl, RightAlt, CapsLock, ScrollLock, F8, F9, Pause }

/// <summary>What a mouse button gesture does (ported from Jot's action enum).</summary>
public enum MouseAction
{
    [System.ComponentModel.Description("Ничего")] Disabled,
    [System.ComponentModel.Description("Диктовка (удерживать)")] DictateHold,
    [System.ComponentModel.Description("Диктовка без рук (пуск/стоп)")] ToggleHandsFree,
    [System.ComponentModel.Description("Диктовка — русский")] DictateRussian,
    [System.ComponentModel.Description("Диктовка — английский")] DictateEnglish,
    [System.ComponentModel.Description("Нажать Enter")] PressEnter,
    [System.ComponentModel.Description("Вставить последнюю фразу")] PasteLast,
    [System.ComponentModel.Description("Копировать выделение (Ctrl+C)")] CopySelection,
    [System.ComponentModel.Description("Отменить диктовку")] Cancel,
    [System.ComponentModel.Description("Меню последних фраз (вставка)")] QuickPaste,
}

public static class MouseActionExtensions
{
    public static bool IsDictation(this MouseAction a) =>
        a is MouseAction.DictateHold or MouseAction.ToggleHandsFree or MouseAction.DictateRussian or MouseAction.DictateEnglish;

    /// <summary>The text of the member's Description attribute (the enum converter gives the member name, not this text).</summary>
    public static string Description(this MouseAction a) =>
        typeof(MouseAction).GetField(a.ToString())?.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>()?.Description ?? a.ToString();
}

/// <summary>Button → action matrix. The M108L has two special buttons; the rest are kept for mice that have them.</summary>
public sealed class ButtonBindings
{
    public MouseAction PrimaryClick { get; set; } = MouseAction.ToggleHandsFree;
    public MouseAction PrimaryDoubleClick { get; set; } = MouseAction.PressEnter;
    public MouseAction PrimaryHold { get; set; } = MouseAction.DictateHold;
    public MouseAction SecondaryClick { get; set; } = MouseAction.Disabled;
    public MouseAction SecondaryDoubleClick { get; set; } = MouseAction.Disabled;
    public MouseAction SecondaryHold { get; set; } = MouseAction.QuickPaste;
    public MouseAction Ai { get; set; } = MouseAction.PressEnter;
    public MouseAction Side1 { get; set; } = MouseAction.PasteLast;
    public MouseAction Side2 { get; set; } = MouseAction.PasteLast;

    public MouseAction Resolve(MouseKey key, MouseGesture gesture) => (key, gesture) switch
    {
        (MouseKey.Cancel, _) => MouseAction.Cancel,
        (MouseKey.Primary, MouseGesture.Click) => PrimaryClick,
        (MouseKey.Primary, MouseGesture.DoubleClick) => PrimaryDoubleClick,
        (MouseKey.Primary, _) => PrimaryHold,
        (MouseKey.Secondary, MouseGesture.Click) => SecondaryClick,
        (MouseKey.Secondary, MouseGesture.DoubleClick) => SecondaryDoubleClick,
        (MouseKey.Secondary, _) => SecondaryHold,
        // As in Jot: double clicks on the AI / side buttons are hard-wired.
        (MouseKey.Ai, MouseGesture.DoubleClick) => MouseAction.PasteLast,
        (MouseKey.Ai, MouseGesture.Click) => Ai,
        (MouseKey.Ai, MouseGesture.HoldDown) => Ai.IsDictation() ? Ai : MouseAction.DictateRussian,
        (MouseKey.Ai, MouseGesture.HoldUp) => MouseAction.DictateRussian,
        (MouseKey.Side1 or MouseKey.Side2, MouseGesture.DoubleClick) => MouseAction.PressEnter,
        (MouseKey.Side1, MouseGesture.Click) => Side1,
        (MouseKey.Side2, MouseGesture.Click) => Side2,
        (MouseKey.Side1 or MouseKey.Side2, MouseGesture.HoldDown) => (key == MouseKey.Side1 ? Side1 : Side2).IsDictation() ? (key == MouseKey.Side1 ? Side1 : Side2) : MouseAction.Disabled,
        (MouseKey.Side1 or MouseKey.Side2, MouseGesture.HoldUp) => (key == MouseKey.Side1 ? Side1 : Side2).IsDictation() ? (key == MouseKey.Side1 ? Side1 : Side2) : MouseAction.Disabled,
        _ => MouseAction.Disabled,
    };
}

public sealed class AppSettings
{
    public TranscriptionProvider Provider { get; set; } = TranscriptionProvider.MicLink;
    /// <summary>Interface language: "" as in Windows, "ru" or "en".</summary>
    public string UiLanguage { get; set; } = "";
    /// <summary>MicLink cloud language for model 61 (one of MicLinkOptions.Languages). The cloud cannot detect it. A new
    /// installation starts with the Windows interface language when the cloud has it, English elsewhere.</summary>
    public string MicLinkLanguage { get; set; } = MicLinkOptions.DefaultForCulture(CultureInfo.CurrentUICulture);

    // Deepgram
    public string DeepgramEndpoint { get; set; } = "";
    public string DeepgramModel { get; set; } = "nova-3";
    public string DeepgramLanguage { get; set; } = "multi";
    public bool DeepgramSmartFormat { get; set; } = true;
    public bool DeepgramRemoveFillers { get; set; } = true;
    public bool DeepgramParagraphs { get; set; } = false;
    public bool DeepgramDictationCommands { get; set; } = false;
    public bool DeepgramLiveStreaming { get; set; } = true;

    // Gemini
    public string GeminiEndpoint { get; set; } = "";
    public string GeminiTranscribeModel { get; set; } = "";
    public string GeminiCleanupModel { get; set; } = "";
    public bool SmartTranscription { get; set; } = true;
    public bool SmartCleanupPass { get; set; } = false;
    public bool ExperimentalNoiseHandling { get; set; } = false;
    public bool LiveTranscription { get; set; } = false;
    public bool LegacyTranscribeEndpoint { get; set; } = false;

    // Mouse
    public bool AiMouseEnabled { get; set; } = true;
    public bool AiMouseLedSync { get; set; } = true;
    public AudioSource AudioSource { get; set; } = AudioSource.MouseMic;
    public string? SystemMicrophoneId { get; set; }
    public ButtonBindings Buttons { get; set; } = new();
    /// <summary>Window in which a second click of the same button counts as a double click.</summary>
    public int DoubleClickMs { get; set; } = 500;
    /// <summary>Test mode for the Button Checker: buttons are reported but do nothing.</summary>
    public bool ButtonTestMode { get; set; }
    /// <summary>One-time switch of the Search button from «nothing» to the quick menu for installs that predate it.</summary>
    public bool QuickPasteMenuDefaultApplied { get; set; }

    // Keyboard hotkey
    public bool KeyboardHotkeyEnabled { get; set; } = false;
    public HotkeyKey HotkeyKey { get; set; } = HotkeyKey.RightCtrl;
    public bool DoubleTapLock { get; set; } = false;

    // General
    public bool SoundsEnabled { get; set; } = true;
    public bool ShowIdleIndicator { get; set; } = true;
    /// <summary>Resting indicator at the top centre instead of the bottom centre. Bottom is Jot's place, but chat
    /// apps keep their input box there and the expanded «Диктовать» button would cover it.</summary>
    public bool IdleIndicatorAtTop { get; set; } = true;
    /// <summary>Where the user dragged the resting indicator and the working pill with the left mouse button,
    /// in DIPs from their default place (0/0 = default).</summary>
    public double PillRestingOffsetX { get; set; } = 0;
    public double PillRestingOffsetY { get; set; } = 0;
    public double PillWorkingOffsetX { get; set; } = 0;
    public double PillWorkingOffsetY { get; set; } = 0;
    public InsertionMode Insertion { get; set; } = InsertionMode.Paste;
    /// <summary>Keep audio recordings: -1 never, 0 forever, otherwise days.</summary>
    public int AudioRetentionDays { get; set; } = 7;
    public bool HistoryEnabled { get; set; } = true;
    public bool LaunchAtStartup { get; set; }
    public bool HasCompletedOnboarding { get; set; }

    // Live streaming health (as in Jot's LiveStats)
    public int LiveConsecutiveFailures { get; set; }
    public int CleanupGateTrips { get; set; }
    /// <summary>Unix seconds of recent rejected cleanups (24 h window).</summary>
    public List<long>? CleanupGateTripTimes { get; set; }
}

public sealed class SettingsStore
{
    private readonly object _gate = new();
    private readonly string _path;

    public SettingsStore(string path)
    {
        _path = path;
        Value = JsonFile.Load<AppSettings>(path) ?? new AppSettings();
        Value.Buttons ??= new ButtonBindings();
    }

    public AppSettings Value { get; private set; }
    public event Action<string>? Changed;

    private void RaiseChanged(string name)
    {
        foreach (var handler in Changed?.GetInvocationList() ?? [])
        {
            try
            {
                ((Action<string>)handler)(name);
            }
            catch (Exception e)
            {
                AppLog.Warn($"settings listener: {e.Message}");
            }
        }
    }

    /// <summary>Applies a change under the lock, saves and notifies. <paramref name="name"/> names the property for listeners.</summary>
    public void Update(Action<AppSettings> change, bool save = true, string name = "")
    {
        lock (_gate)
        {
            change(Value);
            if (save)
                JsonFile.Save(_path, Value);
        }
        RaiseChanged(name);
    }

    public void Save()
    {
        lock (_gate)
            JsonFile.Save(_path, Value);
    }

    public T Read<T>(Func<AppSettings, T> getter)
    {
        lock (_gate)
            return getter(Value);
    }
}
