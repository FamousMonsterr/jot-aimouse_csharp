using AiMouseDictation.Core.Engines.Local;
using AiMouseDictation.Core.Engines.MicLink;
using AiMouseDictation.Core.Input;
using AiMouseDictation.Core.Mouse;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.Core.Storage;

/// <summary>Who recognizes. The order is the one of the menu; the setting keeps the number, so new engines go to the end.</summary>
public enum TranscriptionProvider { MicLink, Deepgram, Gemini, Local, TinyAsr }

public static class TranscriptionProviderExtensions
{
    /// <summary>The sound is recognized on this computer.</summary>
    public static bool IsLocal(this TranscriptionProvider provider) => provider is TranscriptionProvider.Local or TranscriptionProvider.TinyAsr;
}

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
    [System.ComponentModel.Description("Своя команда")] Command,
    [System.ComponentModel.Description("Снимок экрана (Print Screen)")] Screenshot,
}

public static class MouseActionExtensions
{
    public static bool IsDictation(this MouseAction a) =>
        a is MouseAction.DictateHold or MouseAction.ToggleHandsFree or MouseAction.DictateRussian or MouseAction.DictateEnglish;

    /// <summary>The text of the member's Description attribute (the enum converter gives the member name, not this text).</summary>
    public static string Description(this MouseAction a) =>
        typeof(MouseAction).GetField(a.ToString())?.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>()?.Description ?? a.ToString();
}

public static class QuickCommandKindExtensions
{
    public static string Description(this QuickCommandKind kind) =>
        typeof(QuickCommandKind).GetField(kind.ToString())?.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>()?.Description ?? kind.ToString();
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

/// <summary>What a command of the list does. A command of the list can be a cell of the quick menu and what any button does.</summary>
public enum QuickCommandKind
{
    [System.ComponentModel.Description("Не задана")] Disabled,
    [System.ComponentModel.Description("Вставить текст")] Text,
    [System.ComponentModel.Description("Нажать клавиши")] Keys,
    [System.ComponentModel.Description("Открыть ссылку или программу")] Open,
    [System.ComponentModel.Description("Макрос — шаги по строкам")] Macro,
}

public sealed class QuickCommand
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public QuickCommandKind Kind { get; set; } = QuickCommandKind.Disabled;
    /// <summary>The name on the cell; empty = the name of what it does.</summary>
    public string Label { get; set; } = "";
    /// <summary>The text to insert, the keys («ctrl+shift+m»), the address / program to open, or the lines of a macro.</summary>
    public string Value { get; set; } = "";
}

/// <summary>A key of the keyboard — or a key with the modifiers held with it — that works as a button: what it does is chosen
/// from the same actions as for the buttons of the mouse.</summary>
public sealed class KeyboardButton
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    /// <summary>The key as it is kept: «printscreen», «f9», «rctrl», «ctrl+alt+p».</summary>
    public string Keys { get; set; } = "";
    public MouseAction Action { get; set; } = MouseAction.DictateHold;
    /// <summary>The command of the list when the action is «Своя команда».</summary>
    public string? CommandId { get; set; }
}

/// <summary>A cell of the quick menu: what it does and how many squares of the grid it takes. Any cell can be changed — the
/// standard ones too — and the cells of the list are the menu, in its order.</summary>
public sealed class QuickCell
{
    /// <summary>What the cell does: the name of a standard command (<see cref="QuickCells"/>) or «cmd:» + the id of a command of the list.</summary>
    public string Item { get; set; } = QuickCells.PasteLast;
    /// <summary>The name on the cell; empty = the name of what it does.</summary>
    public string Label { get; set; } = "";
    /// <summary>The size in squares of the grid: from 1×1 to 8×3 (a standard cell is 2×1).</summary>
    public int Width { get; set; } = 2;
    public int Height { get; set; } = 1;
}

/// <summary>The standard cells of the quick menu.</summary>
public static class QuickCells
{
    public const string MouseMic = "mic", HandsFree = "handsfree", PasteLast = "pastelast", History = "history", Language = "language",
        Source = "source", Settings = "settings";
    /// <summary>A cell the menu does not have at first but can be given: Print Screen — the screen goes onto the clipboard (0.1.29).</summary>
    public const string Screenshot = "screenshot";
    /// <summary>The standard cells that are not in the menu at first.</summary>
    public static readonly string[] Optional = [Screenshot];
    public const string CommandPrefix = "cmd:";
    public static readonly string[] Standard = [MouseMic, HandsFree, PasteLast, History, Language, Source, Settings];

    /// <summary>The menu as it is before anything is changed: the seven standard cells, two squares wide.</summary>
    public static List<QuickCell> StandardCells() => [.. Standard.Select(item => new QuickCell { Item = item })];

    public static bool IsCommand(string item) => item.StartsWith(CommandPrefix, StringComparison.Ordinal);
    public static string CommandId(string item) => IsCommand(item) ? item[CommandPrefix.Length..] : "";
    public static string OfCommand(string commandId) => CommandPrefix + commandId;

    /// <summary>The name of what a standard cell does, in the language of the interface.</summary>
    public static string ItemName(string item) => item switch
    {
        MouseMic => T("Мышь-микрофон"),
        HandsFree => T("Диктовка без рук"),
        PasteLast => T("Вставить фразу"),
        History => T("История"),
        Language => T("Язык"),
        Source => T("Откуда звук"),
        Settings => T("Настройки"),
        Screenshot => T("Снимок экрана"),
        _ => IsCommand(item) ? T("Своя команда") : T("Пустая ячейка"),
    };

    /// <summary>What can be chosen for a cell: the standard commands and the commands of the list (their ids, named).</summary>
    public static List<(string Item, string Name)> Candidates(IReadOnlyList<QuickCommand> commands)
    {
        var list = Standard.Concat(Optional).Select(item => (item, ItemName(item))).ToList();
        list.AddRange(commands.Select(c => (OfCommand(c.Id), CommandName(c))));
        return list;
    }

    /// <summary>The name of a command of the list: its own name, else what it does.</summary>
    public static string CommandName(QuickCommand command) =>
        command.Label.Trim().Length > 0 ? command.Label.Trim() : T(command.Kind.Description());

    /// <summary>The name on a cell: its own name, else the name of what it does.</summary>
    public static string CellName(QuickCell cell, IReadOnlyList<QuickCommand> commands)
    {
        if (cell.Label.Trim().Length > 0)
            return cell.Label.Trim();
        return IsCommand(cell.Item)
            ? commands.Where(c => c.Id == CommandId(cell.Item)).Select(CommandName).FirstOrDefault() ?? T("Своя команда")
            : ItemName(cell.Item);
    }
}

public sealed class AppSettings
{
    /// <summary>Who recognizes now. TinyASR is the default since 0.1.30, but it comes here only when its model works
    /// (<see cref="SwitchToTinyAsr"/>): a new installation begins with the cloud, which needs nothing.</summary>
    public TranscriptionProvider Provider { get; set; } = TranscriptionProvider.MicLink;
    /// <summary>TinyASR takes the place of <see cref="Provider"/> as soon as its model is downloaded, checked and loaded.</summary>
    public bool SwitchToTinyAsr { get; set; }
    /// <summary>Whether this installation goes to TinyASR, the default since 0.1.30, has been decided (once).</summary>
    public bool TinyAsrDefaultApplied { get; set; }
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

    // The mouse as a microphone for other programs
    /// <summary>The microphone of the mouse is open all the time and goes into a virtual audio cable, where other
    /// programs record it as from an ordinary microphone. Off by default: an experimental mode — while it is on, the
    /// mouse sends nothing after a second or three of silence until it is opened again, and the voice button does
    /// not start it by itself (measured on the M108L), so a dictation may go unheard.</summary>
    public bool MouseMicForApps { get; set; } = false;
    /// <summary>While the mode is on, the virtual microphone is the default microphone of Windows («Speak» in a chat
    /// takes it without asking); switched off, the previous microphone gets its place back.</summary>
    public bool MouseMicForAppsDefault { get; set; } = true;
    /// <summary>Without a movement of the mouse or a key for five minutes the microphone closes (the battery of the
    /// mouse); the first movement opens it again.</summary>
    public bool MouseMicForAppsPauseIdle { get; set; } = true;
    /// <summary>The microphone that was the default before the mode made the virtual one the default.</summary>
    public string? MouseMicPreviousCapture { get; set; }
    /// <summary>The speakers and the microphone that were the default when the installation of VB-CABLE began: a new
    /// device likes to take their place, so they are put back when the devices of the cable come — even after a
    /// restart of Windows that finished the installation. Null when nothing is pending.</summary>
    public string? CableInstallSpeakers { get; set; }
    public string? CableInstallMicrophone { get; set; }

    // The commands of the user's own list — cells of the quick menu and the work of any button
    /// <summary>The one cell of the versions before 0.1.27. Kept to read their settings; the list below is what works now.</summary>
    public QuickCommand CustomCommand { get; set; } = new();
    /// <summary>Null in the settings of the versions before 0.1.27: made once from their one cell.</summary>
    public List<QuickCommand>? Commands { get; set; }

    /// <summary>The cells of the quick menu in their order. Null in the settings of the versions before 0.1.27: made once
    /// from their eight cells (an empty list is the user's doing and stays).</summary>
    public List<QuickCell>? MenuCells { get; set; }

    // Keyboard buttons
    /// <summary>The one hot key of the versions before 0.1.27 (its switch and its key). Kept to read their settings: the list
    /// of buttons is what works now.</summary>
    public bool KeyboardHotkeyEnabled { get; set; } = false;
    public HotkeyKey HotkeyKey { get; set; } = HotkeyKey.RightCtrl;
    public bool DoubleTapLock { get; set; } = false;
    /// <summary>Null in the settings of the versions before 0.1.27: made once from their hot key.</summary>
    public List<KeyboardButton>? KeyboardButtons { get; set; }
    /// <summary>The command of the list for the buttons of the mouse whose action is «Своя команда»: the name of the button
    /// («PrimaryHold», «SecondaryClick»…) → the id of the command. The buttons of the keyboard keep theirs in their own record.</summary>
    public Dictionary<string, string> ButtonCommands { get; set; } = new();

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
    /// <summary>The resting indicator (and the expanded «Диктовать» button) steps aside while a full-screen program is in
    /// front — a game, a film, a video in the browser: nothing of ours lies over the picture. The pill comes back the
    /// moment the voice button is pressed and leaves again when the dictation is over. A maximised window keeps its title
    /// bar and is not full screen.</summary>
    public bool HideIndicatorFullScreen { get; set; } = true;
    public InsertionMode Insertion { get; set; } = InsertionMode.Paste;
    /// <summary>A space is put before the dictated text when the caret stands after other text, so that the new words do
    /// not stick to the old ones («Привет» + «как дела» → «Привет как дела»). Nothing is added at the start of the field,
    /// after a space or a line break, after an opening bracket or quote, or when the text begins with punctuation.</summary>
    public bool InsertLeadingSpace { get; set; } = true;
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
        Value.CustomCommand ??= new QuickCommand();
        Value.ButtonCommands ??= [];
        Upgrade();
    }

    /// <summary>What the settings of the versions before 0.1.27 kept in other places becomes the lists of buttons, commands and
    /// cells. It is done in memory every time an old file is read (nothing depends on the moment); the file is rewritten with
    /// the lists at the first change.</summary>
    private void Upgrade()
    {
        var value = Value;
        if (value.Commands is null)
        {
            value.Commands = [];
            if (value.CustomCommand is { Kind: not QuickCommandKind.Disabled } command && command.Value.Trim().Length > 0)
            {
                command.Id = "custom";
                value.Commands.Add(command);
            }
        }
        if (value.MenuCells is null)
        {
            value.MenuCells = QuickCells.StandardCells();
            if (value.Commands.Count > 0)
                value.MenuCells.Add(new QuickCell { Item = QuickCells.OfCommand(value.Commands[0].Id) });
        }
        if (value.KeyboardButtons is null)
        {
            value.KeyboardButtons = [];
            var key = HotkeyKeys.VirtualKey(value.HotkeyKey);
            if (value.KeyboardHotkeyEnabled && key != 0)
                value.KeyboardButtons.Add(new KeyboardButton { Id = "hotkey", Keys = KeyTrigger.Format(key, 0), Action = MouseAction.DictateHold });
        }
        if (!value.TinyAsrDefaultApplied)
        {
            // An update moves only the users of Parakeet. The cloud stays whether it was chosen or never touched: settings
            // without an engine, or none that can be read, are those of a user of the cloud — a new installation has been
            // through StartNew. So does everyone whose dictation language the pack of TinyASR does not have.
            value.TinyAsrDefaultApplied = true;
            value.SwitchToTinyAsr = value.Provider == TranscriptionProvider.Local && TinyAsrLanguages.Of(value.MicLinkLanguage) is not null;
        }
    }

    /// <summary>The settings of a new installation, written at once: TinyASR is its engine as soon as the model works. Later
    /// starts find the file, so a first start that was broken off is still a new installation.</summary>
    public static void StartNew(string path)
    {
        var value = new AppSettings { TinyAsrDefaultApplied = true };
        value.SwitchToTinyAsr = TinyAsrLanguages.Of(value.MicLinkLanguage) is not null;
        JsonFile.Save(path, value);
    }

    /// <summary>The name of the slot of a button of the mouse, as <see cref="AppSettings.ButtonCommands"/> knows it.</summary>
    public static string Slot(MouseKey key, MouseGesture gesture) => (key, gesture) switch
    {
        (MouseKey.Primary, MouseGesture.Click) => nameof(ButtonBindings.PrimaryClick),
        (MouseKey.Primary, MouseGesture.DoubleClick) => nameof(ButtonBindings.PrimaryDoubleClick),
        (MouseKey.Primary, _) => nameof(ButtonBindings.PrimaryHold),
        (MouseKey.Secondary, MouseGesture.Click) => nameof(ButtonBindings.SecondaryClick),
        (MouseKey.Secondary, MouseGesture.DoubleClick) => nameof(ButtonBindings.SecondaryDoubleClick),
        (MouseKey.Secondary, _) => nameof(ButtonBindings.SecondaryHold),
        (MouseKey.Ai, MouseGesture.Click) => nameof(ButtonBindings.Ai),
        (MouseKey.Side1, _) => nameof(ButtonBindings.Side1),
        (MouseKey.Side2, _) => nameof(ButtonBindings.Side2),
        _ => "",
    };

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
