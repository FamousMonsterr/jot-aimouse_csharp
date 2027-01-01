using AiMouseDictation.Core.Input;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using AiMouseDictation.App.Design;
using AiMouseDictation.Core;
using AiMouseDictation.Core.Dictionary;
using AiMouseDictation.Core.Localization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AiMouseDictation.App.Pill;
using AiMouseDictation.App.Platform;
using AiMouseDictation.App.QuickMenu;
using AiMouseDictation.App.Sound;
using AiMouseDictation.App.Tray;
using AiMouseDictation.App.Updates;
using AiMouseDictation.Core.Updates;
using AiMouseDictation.App.Windows;
using AiMouseDictation.Core.Audio;
using AiMouseDictation.Core.Engines;
using AiMouseDictation.Core.Engines.MicLink;
using AiMouseDictation.Core.History;
using AiMouseDictation.Core.Input;
using AiMouseDictation.Core.Mouse;
using AiMouseDictation.Core.Platform;
using AiMouseDictation.Core.Sessions;
using AiMouseDictation.Core.Storage;
using Hardcodet.Wpf.TaskbarNotification;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.App;

/// <summary>Composition root: builds the services, the tray icon, the pill and the windows.</summary>
public partial class App : Application
{
    private AppContext _ctx = null!;
    private MainWindow? _main;
    private OnboardingWindow? _onboarding;
    private KeyboardHook? _keyboardHook;
    private SystemMicrophoneCapture.DefaultDeviceWatcher? _microphoneWatcher;
    private QuickMenuController? _quickMenu;
    /// <summary>What the router does with a button (the checks of the quick menu drive it without the mouse).</summary>
    private Action<MouseKey, MouseAction, MouseGesture>? _route;
    /// <summary>The list over the cells of the quick menu stands for this cell (0-based) and either offers a new cell (the «＋»
    /// was clicked) or another work for that cell.</summary>
    private int _popupFor = -1;
    private bool _popupAdds;
    private MenuItem _statusItem = null!;
    private MenuItem _handsFreeItem = null!;
    private MenuItem _mouseMicItem = null!;
    private MenuItem _installMicItem = null!;
    private readonly Dictionary<string, MenuItem> _languageItems = [];
    private MenuItem _autostartItem = null!;
    private bool _allowExit;
    private byte[]? _demoPcm;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;
        TaskScheduler.UnobservedTaskException += (_, args) => AppLog.Error("unobserved task", args.Exception);
        var args = Environment.GetCommandLineArgs();

        // A freshly downloaded exe runs with --apply-update: replace the old file and start the new version.
        if (args.Length > 1 && args[1] == "--apply-update")
        {
            Environment.ExitCode = UpdateService.ApplySelfUpdate(args);
            Shutdown();
            return;
        }

        // `--shots` (the README screenshots): a throwaway data folder, so the sample history never reaches the user's own.
        // `--check-driver` (the package of the virtual microphone prepared the way the program does it), `--pill-pop-probe`
        // (the pop of the check mark under late frames) and `--pill-window-probe` (the same in the real window, beyond every
        // screen) need no data folder either: they get the same throwaway one, so nothing is written into the journal of the
        // user's copy.
        var shots = args.Contains("--shots") || args.Contains("--check-driver") || args.Contains("--pill-pop-probe") || args.Contains("--pill-window-probe");
        var paths = new AppPaths(shots ? Path.Combine(Path.GetTempPath(), "AiMouseDictation-shots") : null);
        if (shots && Directory.Exists(paths.Root))
            Directory.Delete(paths.Root, true);
        // A new installation is known by its data folder before the first line is written there. The setup runs the new program
        // with `--quit` before the first start: on a computer without the program that must leave nothing behind.
        var unused = paths.IsUnused;
        var quit = args.Contains("--quit");
        if (unused && !quit)
        {
            try { SettingsStore.StartNew(paths.SettingsFile); }
            catch (Exception error) { AppLog.Warn("the settings of a new installation could not be written: " + error.Message); }
        }
        if (!unused || !quit)
            AppLog.Init(paths.LogFile);
        AppLog.Info($"start {Environment.ProcessPath} ({string.Join(' ', args)})");
        // The interface language: `--lang en|ru` wins; otherwise the setting, once it is loaded; otherwise the Windows language.
        var forcedLanguage = ArgValue(args, "--lang");
        Text.Initialize(forcedLanguage);
        if (ArgValue(args, "--check-driver") is { } driverOut)
        {
            // The vendor's package of the virtual microphone, prepared exactly as before an installation — unpacked,
            // its hash and the author's signature checked — into the throwaway folder, and the report into a file.
            // Nothing is installed, no window appears, the mouse is not touched.
            string report;
            try
            {
                report = VirtualMicDriver.Check(paths.Root);
            }
            catch (Exception error)
            {
                report = "FAILED " + error.GetType().Name + ": " + error.Message;
            }
            File.WriteAllText(driverOut, report);
            Shutdown();
            return;
        }
        if (ArgValue(args, "--focus-check") is { } focusOut)
        {
            // The paste check against the window in front, three times with timings, into a file (tests).
            var lines = new List<string> { FocusedInput.Describe() };
            for (var i = 0; i < 3; i++)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var verdict = FocusedInput.CanTakeText();
                lines.Add($"{clock.ElapsedMilliseconds,5} ms -> {verdict?.ToString() ?? "null"}");
            }
            File.WriteAllLines(focusOut, lines);
            Shutdown();
            return;
        }
        paths.SoundsDir = ResolveSoundsDir();
        if (!unused || !quit)
            UnpackSounds(paths.SoundsDir);

        // `--quit` (the setup, scripts): ask the running copy to exit and wait for it. Exit code 0 when it listened.
        if (quit)
        {
            var signalled = SingleInstance.QuitRunning();
            var name = Path.GetFileNameWithoutExtension(Environment.ProcessPath);
            for (var i = 0; signalled && i < 50 && Process.GetProcessesByName(name).Any(p => p.Id != Environment.ProcessId); i++)   // only copies that listen are waited for
                Thread.Sleep(200);
            AppLog.Info($"quit requested: {(signalled ? "the running copy was asked to exit" : "no running copy that listens (older than 0.1.9)")}");
            Environment.Exit(signalled ? 0 : 1);           // nothing has been created yet at this point
        }

        var demoRun = args.Any(a => a.StartsWith("--demo", StringComparison.Ordinal) || a == "--gallery" || a == "--shots" || a.StartsWith("--settings", StringComparison.Ordinal));
        if (!SingleInstance.TryAcquire(demoRun ? $@"Local\AiMouseDictation.Tray.Test.{Environment.ProcessId}" : null))
        {
            // Started again while already running: open the window of the running copy instead of adding a second icon.
            if (!SingleInstance.ActivateRunning())
                MessageBox.Show(T("Диктовка AiMouse уже запущена — её значок есть в трее."), T("Диктовка AiMouse"), MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        Theme.Initialize();
        var settings = new SettingsStore(paths.SettingsFile);
        Text.Initialize(forcedLanguage ?? settings.Read(s => s.UiLanguage));
        var history = new HistoryStore(paths);
        history.Load();
        if (shots)
            foreach (var sample in SampleData.History())
                history.Upsert(sample);
        var purged = history.PurgeAudio(settings.Read(s => s.AudioRetentionDays));
        if (purged > 0)
            AppLog.Info($"retention: removed {purged} audio files");

        var tracker = new ForegroundTracker();
        tracker.Install();
        // Before a paste: is an input field focused in the window in front? (Installed by the app: UI Automation
        // lives in the WPF framework.)
        InsertionCoordinator.FocusCheck = FocusedInput.CanTakeText;
        // The field the user last worked in, per window: the focus goes back there before a paste when nothing text-capable has it.
        FocusedInput.StartTracking();
        InsertionCoordinator.FocusRestore = FocusedInput.TryFocusInputField;
        // A Chromium page that shows UI Automation nothing at all gets the text without a check when dictations were inserted into
        // that program before — in this run of the program or by the records of History, which name the program of every record.
        FocusedInput.ProgramOf = tracker.ProcessName;
        // Records of pastes without a check count as well: such a program was known before the first of them, and the records of
        // ordinary pastes go by their term of storage — a program every launch of which shows nothing would be forgotten in a month.
        FocusedInput.DictationsInsertedInto = program => history.All().Any(m =>
            (m.Status == AiMouseDictation.Core.History.SessionStatus.Inserted || m.Status == AiMouseDictation.Core.History.SessionStatus.InsertedBlind)
            && string.Equals(m.TargetAppId, program, StringComparison.OrdinalIgnoreCase));
        InsertionCoordinator.BlindPasteAllowed = FocusedInput.BlindPasteAllowed;
        InsertionCoordinator.PastedIntoField = FocusedInput.NotePastedIntoField;
        // The space in front of dictated text when the caret stands after other text (the setting is read at every insertion).
        InsertionCoordinator.TextBeforeCaret = () => settings.Read(s => s.InsertLeadingSpace) ? FocusedInput.TextBeforeCaret() : null;
        var insertion = new InsertionCoordinator(() => settings.Read(s => s.Insertion));
        var hub = new MouseHub();
        // A check may put small files of the local model in place of the real ones, given by a server on this computer.
        var testModel = shots ? TestModel(ArgValue(args, "--local-test-model")) : null;
        var engines = new EngineFactory(settings, paths, testModel?.Parts, testModel?.Hosts);
        var dictionary = new DictionaryStore(paths.DictionaryFile);
        var formatter = engines.CreateFormatter(dictionary);
        var coordinator = new DictationCoordinator(new CoordinatorServices(
            settings, hub, engines.Create, insertion, tracker, paths, history,
            SystemMicrophoneFactory: () => _demoPcm is { } demo
                ? new WavPcmCapture(demo)
                : new SystemMicrophoneCapture(settings.Read(s => s.SystemMicrophoneId)),
            Vocabulary: () => dictionary.SanitizedVocabulary(),
            Formatter: formatter));
        // The mouse as a microphone for other programs: its sound goes into a virtual audio cable; a dictation mutes it.
        var mouseMic = new MouseMicrophoneBridge(hub, settings, () => coordinator.State.IsActive);
        // Long press on the Search button: the quick menu with the quick commands and the latest phrases.
        var handler = new MouseActionHandler(coordinator, insertion, () => Dispatcher.BeginInvoke(new Action(OpenQuickMenu)), TakeScreenshot);
        QuickMenuController? menu = null;
        void Route(MouseKey key, MouseAction action, MouseGesture gesture)
        {
            // The menu is open. The release of the very press that opened it changes nothing. A new press of the
            // Search button closes it (a second hold never opens a second menu), and a click of it closes it instead
            // of pressing Enter in the window the user works in. Any other press closes it and goes on (a dictation).
            if (menu is { IsOpen: true })
            {
                if (action is MouseAction.QuickPaste or MouseAction.PressEnter)
                {
                    if (gesture == MouseGesture.HoldUp)
                        return;
                    menu.Close();
                    return;
                }
                if (gesture == MouseGesture.HoldDown)
                    menu.Close();
            }
            if (action == MouseAction.Command)
            {
                // A command of the user's list — the same for every button of the mouse.
                if (gesture != MouseGesture.HoldUp)
                    _ = RunButtonCommandAsync(key, gesture);
                return;
            }
            handler.Handle(key, action, gesture);
        }
        // A button of the keyboard was pressed (one of dictation goes through the grammar, not here). As the router of the
        // mouse acts: on a thread of the pool, never on the thread of the hook.
        void PressKeyboard(KeyboardButton button)
        {
            AppLog.Info($"action keyboard · {KeyTrigger.Describe(button.Keys)} -> {button.Action}");
            _ = Task.Run(() =>
            {
                try
                {
                    if (button.Action == MouseAction.Command)
                        _ = RunCommandByIdAsync(button.CommandId);
                    else
                        Route(MouseKey.Keyboard, button.Action, MouseGesture.Click);
                }
                catch (Exception e)
                {
                    AppLog.Error($"button action keyboard {button.Action}", e);
                }
            });
        }
        _route = Route;
        var router = new MouseActionRouter((key, gesture) => settings.Read(s => s.Buttons).Resolve(key, gesture), Route)
        {
            DoubleClickMs = settings.Read(s => s.DoubleClickMs),
            TestMode = settings.Read(s => s.ButtonTestMode),
        };
        hub.ButtonReceived += router.OnButton;
        if (demoRun)
            router.TestMode = true;        // a demo/test instance shares the mouse with the real app: report buttons, never act

        // The buttons of the keyboard (none by default): their keys go through the router and the grammar to the same
        // coordinator as the mouse buttons; every other key passes on to the program in front.
        var hotkey = new HotkeyProcessor(() => DateTimeOffset.Now, (action, delay) => Task.Delay(delay).ContinueWith(_ => action(), TaskScheduler.Default),
            () => settings.Read(s => s.DoubleTapLock));
        hotkey.Intent += intent =>
        {
            if (intent == HotkeyIntent.Begin && !coordinator.Handle(intent))
                hotkey.Reset();
            else
                coordinator.Handle(intent);
        };
        var keyboardHook = new KeyboardHook(new KeyboardRouter(hotkey,
            () => settings.Read(s => s.KeyboardButtons ?? []),
            KeyboardHook.HeldModifiers,
            PressKeyboard,
            () => coordinator.State,
            _ => coordinator.Handle(HotkeyIntent.Cancel)));
        keyboardHook.Passive = demoRun;          // a demo / screenshot / probe copy never swallows a key of the user
        keyboardHook.TestMode = settings.Read(s => s.ButtonTestMode);        // the box «Проверять кнопки здесь» is for the keys too
        if (demoRun)
            keyboardHook.NeverAct = true;       // a demo / screenshot / probe copy never does a key either, whatever its settings say
        keyboardHook.Install();
        _keyboardHook = keyboardHook;

        // Computer microphone: the default device may change while recording (the session keeps going).
        var microphoneWatcher = new SystemMicrophoneCapture.DefaultDeviceWatcher();
        microphoneWatcher.DefaultChanged += name => coordinator.RaiseNotice(T("Микрофон сменился — запись продолжается"), TimeSpan.FromSeconds(3));
        _microphoneWatcher = microphoneWatcher;
        var sounds = new EarconPlayer(paths.SoundsDir, () => settings.Read(s => s.SoundsEnabled));
        var pill = new PillController(coordinator, settings, sounds);
        // With the local engine chosen and its model not in memory the first words of a dictation wait for its loading: the
        // pill says so in place of the seconds (in 0.1.24 nothing said it — seven seconds of silence at the first dictation).
        pill.ModelLoading = () => settings.Read(s => s.Provider) == TranscriptionProvider.Local && !engines.Local.InMemory;
        var pillWindow = new PillWindow(pill.Model);
        pill.Attach(pillWindow);
        pillWindow.TargetWindow = () => tracker.LastUserWindow;
        var tray = new TrayIconService(noIcon: shots) { TestMode = demoRun };     // a screenshot or probe copy is not in the tray
        var retry = new RetryQueue(history, paths, engines.Create, () => dictionary.SanitizedVocabulary());
        retry.DrainFinished += report => CoordinatorNotice(report);
        var updates = new UpdateCoordinator(new UpdateService(UpdateService.Repository, UpdateService.RunningVersion), () =>
        {
            // finish a dictation in flight before the process goes away
            try { coordinator.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(4)); } catch { }
        }, () => tray.Dispose());     // a forced exit must still take its tray icon along
        updates.Changed += () => OnUpdatesChanged(updates);
        var quickMenu = new QuickMenuController(() => tracker.LastUserWindow, (text, target) => insertion.InsertText(text, target), coordinator.RaiseNotice);
        _quickMenu = quickMenu;
        quickMenu.TileMenuRequested += OnTileMenu;
        quickMenu.AddRequested += () => ShowCandidates(adds: true, quickMenu.Window?.View.AddIndex ?? -1);
        quickMenu.PopupChosen += OnPopupChosen;
        keyboardHook.MenuOpen = () => quickMenu.IsOpen;
        keyboardHook.MenuKey = quickMenu.HandleKey;
        var ctx = new AppContext(paths, settings, history, hub, router, coordinator, insertion, tracker, pill, tray, sounds, engines, dictionary, retry, updates, mouseMic)
        { Keyboard = keyboardHook };
        ctx.OpenMenuRequested = () => Dispatcher.BeginInvoke(new Action(OpenQuickMenu));
        _ctx = ctx;
        // The local models: while the engine of one is chosen, a model that is in place comes into memory before the first
        // dictation, and the records that waited for it are recognized once it is there.
        foreach (var local in new[] { engines.Local, engines.TinyAsr })
        {
            local.Model.Refresh();
            local.Model.Changed += () => Dispatcher.BeginInvoke(new Action(() => LocalModelChanged(engines, settings, retry)));
        }
        LocalModelChanged(engines, settings, retry);
        // TinyASR, the default engine: its model is downloaded by the program itself, and the engine of before dictates until
        // it works. A demo / screenshot / probe copy downloads nothing.
        engines.Switch.Switched += () => coordinator.RaiseNotice(PillTexts.SwitchedToTinyAsr, TimeSpan.FromSeconds(5));
        if (!demoRun)
            engines.Switch.Start();
        menu = quickMenu;
        mouseMic.Changed += () => Dispatcher.BeginInvoke(new Action(() =>
        {
            RefreshStatus();
            ctx.MicPageChanged?.Invoke();
        }));
        if (!demoRun)
            SingleInstance.ListenForActivation(
                () => Dispatcher.BeginInvoke(new Action(() => ctx.OpenPage("history"))),
                () => Dispatcher.BeginInvoke(new Action(() => { AppLog.Info("quit requested (--quit): exiting"); ExitApp(); })));
        ctx.OpenPageRequested = page => Dispatcher.BeginInvoke(() =>
        {
            if (_main is null)
            {
                _main = new MainWindow(ctx);
                _main.Closed += (_, _) => _main = null;
            }
            _main.Show(page);
            _main.Show();
            _main.Activate();
        });
        ctx.OnboardingRequested = () => Dispatcher.BeginInvoke(() =>
        {
            if (_onboarding is not null)
            {
                _onboarding.Activate();
                return;
            }
            _onboarding = new OnboardingWindow(ctx, _onboardingStartStep);
            _onboarding.Closed += (_, _) => _onboarding = null;
            _onboarding.Show();
            _onboarding.Activate();
        });

        BuildTrayMenu(ctx);
        if (ctx.Tray.Icon is { } trayIcon)
            trayIcon.TrayBalloonTipClicked += (_, _) => ctx.OpenPage("about");
        formatter.AutoDegraded += () => coordinator.RaiseNotice(T("Подстройка тона выключена — вторая модель стала ошибаться. Умное распознавание продолжает работать."), TimeSpan.FromSeconds(5));
        pill.TrayChanged += visual =>
        {
            tray.SetVisual(visual);
            if (visual is TrayVisual.Listening or TrayVisual.Processing)
                tray.StartAnimation();
            else
                tray.StopAnimation();
            RefreshStatus();
        };
        hub.ConnectionChanged += () => Dispatcher.BeginInvoke(RefreshStatus);
        settings.Changed += name => Application.Current.Dispatcher.BeginInvoke(() =>
        {
            engines.Keys.Refresh();
            router.DoubleClickMs = settings.Read(s => s.DoubleClickMs);
            if (!demoRun)
                router.TestMode = settings.Read(s => s.ButtonTestMode);
            _keyboardHook.TestMode = settings.Read(s => s.ButtonTestMode);
            pill.SettingsChanged(name);
            // The engine chosen in the window: the local one brings its model into memory and recognizes what waited for it.
            if (name == nameof(AppSettings.Provider))
                LocalModelChanged(engines, settings, retry);
            if (name == nameof(AppSettings.UiLanguage))
                ApplyLanguage();               // the open windows are rebuilt in the new language
            RefreshStatus();
        });
        coordinator.StateChanged += (_, state) => Dispatcher.BeginInvoke(() =>
        {
            if (state.Kind == DictationStateKind.Warming)
            {
                quickMenu.Close();               // a new dictation dismisses the menu
                Task.Run(FocusedInput.WarmForeground);     // ...and asks the window in front for its input field while the user speaks
            }
            RefreshStatus();
        });

        if (args.Contains("--gallery"))
        {
            _ = new Gallery(ctx).RunAsync();
            return;
        }
        if (ArgValue(args, "--render") is { } renderDir && ArgValue(args, "--settings") is null && !args.Contains("--onboarding"))
        {
            // The images of the README that need no window chrome: the pill in every state, the quick menu.
            // (With `--settings` or `--onboarding`, `--render` draws that window instead: below, in the screenshot session.)
            // Whatever goes wrong while drawing, this copy ends: it has no window and no icon, and on 2026-12-19 one that
            // could not draw stood hidden for ten minutes.
            try
            {
                Screenshots.Render(renderDir);
            }
            catch (Exception error)
            {
                AppLog.Error("screenshots: drawing", error);
                Environment.ExitCode = 1;
            }
            Shutdown();
            return;
        }
        if (args.Contains("--demo-wav"))
        {
            StartDemo(args);
            return;
        }
        if (args.Contains("--demo-hover"))
        {
            // The resting pill through the real app path; stays up so the pointer can be moved onto it.
            _ctx.Settings.Update(s => s.HasCompletedOnboarding = true, save: false);
            pill.Start();
            Dispatcher.BeginInvoke(new Action(async () =>
            {
                await Task.Delay(args.Contains("--hold") ? 120000 : 8000);
                Shutdown();
            }), DispatcherPriority.ApplicationIdle);
            return;
        }
        if (args.Contains("--demo-quickmenu"))
        {
            if (args.Contains("--router-test"))
                StartQuickMenuRouterTest(args);
            else
                StartQuickMenuDemo(args);
            return;
        }
        if (args.Contains("--demo-vmic"))
        {
            // The real mouse as a microphone for N seconds: nothing is inserted anywhere, what came out of the mouse
            // and what the cable carried is written to --out.
            StartMicDemo(args);
            return;
        }
        if (args.Contains("--demo-mouse"))
        {
            // Hands-free from the real mouse microphone for N seconds, text captured instead of inserted.
            var seconds = args.Length > Array.IndexOf(args, "--demo-mouse") + 1 && int.TryParse(args[Array.IndexOf(args, "--demo-mouse") + 1], out var n) ? n : 4;
            StartMouseDemo(seconds, args.Contains("--out") ? args[Array.IndexOf(args, "--out") + 1] : "");
            return;
        }

        // Installations from before the menu had «nothing» on the Search button: give them the menu once.
        settings.Update(s =>
        {
            if (s.QuickPasteMenuDefaultApplied)
                return;
            s.QuickPasteMenuDefaultApplied = true;
            if (s.Buttons.SecondaryHold == MouseAction.Disabled)
                s.Buttons.SecondaryHold = MouseAction.QuickPaste;
        }, save: true, nameof(AppSettings.QuickPasteMenuDefaultApplied));
        // Those probes show nothing of their own — only what they were asked for. Until 0.1.25 the last four started the working
        // pill of the copy all the same, and its resting indicator stood on the screen for as long as the copy lived (found on
        // 2026-12-18 by a look at the windows of a copy, by its id: `Checks` watch them from now on).
        string[] showsNothingOfItsOwn = ["--pill-pop-probe", "--pill-window-probe", "--local-flow-probe", "--pill-hint-probe", "--blind-paste-probe", "--pill-blind-probe", "--focus-restore-probe", "--buttons-probe", "--keyboard-probe"];
        // Nor does a session of pictures (`--render`) start the pill: on 2026-12-19 a copy that drew a settings page showed its own
        // pill for a moment at the top of the screen (the path existed since the pages were first drawn without their window).
        if (!showsNothingOfItsOwn.Any(probe => args.Contains(probe)) && !args.Contains("--render"))
            pill.Start();
        // The microphone of the mouse for other programs: it opens by itself when the setting, the mouse and a cable allow it.
        // (A test or screenshot copy shares the mouse with the real program and leaves its microphone alone.)
        if (!demoRun)
        {
            // A restart of Windows may have finished the installation of VB-CABLE: the devices that came give the
            // default speakers (and microphone) their place back.
            try { VirtualMicDriver.RestoreDefaultsAfterRestart(settings); }
            catch (Exception error) { AppLog.Warn($"virtual microphone: the defaults after a restart — {error.Message}"); }
            mouseMic.Start();
        }
        RefreshStatus();
        _ = StartupRecoveryAsync(retry);
        var retention = new DispatcherTimer { Interval = TimeSpan.FromHours(6) };
        retention.Tick += (_, _) => history.PurgeAudio(settings.Read(s => s.AudioRetentionDays));
        retention.Start();
        // Update check: shortly after launch, then every 6 hours. Nothing is downloaded without the user's click.
        var updateTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(6) };
        updateTimer.Tick += (_, _) => _ = updates.CheckAsync(automatic: true);
        updateTimer.Start();
        // The graphics objects of this process (GDI/USER), written to the log every 10 minutes: a program that once ran out
        // of them could neither draw nor open a window, and nothing said why.
        var budgetTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) };
        budgetTimer.Tick += (_, _) => AppLog.Info("resources: " + GuiBudget.Describe());
        budgetTimer.Start();
        AppLog.Info("resources: " + GuiBudget.Describe());
        // Chromium (Electron apps such as the desktop chat one, Edge, Chrome) takes the accessibility tree of a window down
        // after a few minutes without a single ask, and the next dictation then finds no input field. One ask every 3,5
        // minutes keeps it up for the window in front.
        var keepAlive = new DispatcherTimer { Interval = TimeSpan.FromSeconds(210) };
        keepAlive.Tick += (_, _) => _ = Task.Run(FocusedInput.KeepAlive);
        keepAlive.Start();
        _ = Task.Delay(TimeSpan.FromSeconds(20)).ContinueWith(_ => updates.CheckAsync(automatic: true), TaskScheduler.Default);
        if (shots)
        {
            // A screenshot session shows the window the caller asked for and closes by itself after `--hold` milliseconds.
            _ctx.Settings.Update(s =>
            {
                s.HasCompletedOnboarding = true;
                s.MicLinkLanguage = Text.IsEnglish ? "EN_US" : "RU_RU";       // the dictation language of the pictures follows the interface one
                s.SwitchToTinyAsr = false;                                    // this copy downloads nothing: its page waits for no model
            }, save: false);
            if (ArgValue(args, "--probe-search") is { } searchOut)
            {
                // A test asks for it: after `--probe-delay` milliseconds look for the input field of the window
                // `--probe-window <handle in hex>` (which may stay behind everything) and write what was found. Nothing is focused.
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(async () =>
                {
                    await Task.Delay(int.TryParse(ArgValue(args, "--probe-delay"), out var probeDelay) ? probeDelay : 3000);
                    var target = Convert.ToInt64(ArgValue(args, "--probe-window") ?? "0", 16);
                    File.WriteAllText(searchOut, FocusedInput.ProbeSearch((nint)target));
                    Shutdown();
                }));
                return;
            }
            if (ArgValue(args, "--pill-pop-probe") is { } popOut)
            {
                // A test asks for it: the pop of the check mark after an insertion, its frames as long as `--probe-frames`
                // says in milliseconds (the default is the evening of 2026-12-08: two late frames, then ordinary ones).
                // Nothing is shown — the pill is laid out and drawn, and that is what threw the error dialog.
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    var frames = (ArgValue(args, "--probe-frames") ?? "50,100,33,33,33,33,33,33,33,33,33,33")
                        .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(ms => double.Parse(ms, CultureInfo.InvariantCulture) / 1000).ToArray();
                    string report;
                    try
                    {
                        report = string.Join(Environment.NewLine, PillView.PopProbe(frames).Lines());
                    }
                    catch (Exception e)
                    {
                        report = $"{e.GetType().Name}: {e.Message}";
                    }
                    if (ArgValue(args, "--pill-frames-dir") is { } frameDir)
                    {
                        // The same moment as pictures, in both themes: for a look at an animation without showing a window.
                        try
                        {
                            Directory.CreateDirectory(frameDir);
                            var wasDark = Theme.IsDark;
                            foreach (var dark in new[] { false, true })
                            {
                                Theme.Apply(dark);
                                var (pop, exit) = PillView.PopPictures(1 / 60.0, 33);
                                var background = Theme.Pick(JotUI.WindowBackgroundPair);
                                PillPictures.Save(PillPictures.Sheet(pop, 8, background), Path.Combine(frameDir, $"pop-{(dark ? "dark" : "light")}.png"));
                                PillPictures.Save(PillPictures.Sheet(exit, 8, background), Path.Combine(frameDir, $"exit-{(dark ? "dark" : "light")}.png"));
                                // The first quarter of a second three times the size: with the words under the mark and without them.
                                foreach (var (name, wordCount) in new[] { ("words", (int?)33), ("plain", (int?)0) })
                                {
                                    var (close, _) = PillView.PopPictures(1 / 60.0, wordCount, zoom: 3, width: 160, height: 80);
                                    PillPictures.Save(PillPictures.Sheet(close.Take(17).ToList(), 6, background), Path.Combine(frameDir, $"pop-zoom-{name}-{(dark ? "dark" : "light")}.png"));
                                }
                                // Every other change of the state goes the same way (0.1.21): the state before, then half a second of frames.
                                foreach (var change in (PillView.PillChange[])Enum.GetValues(typeof(PillView.PillChange)))
                                {
                                    var changeFrames = PillView.ChangePictures(change, width: change == PillView.PillChange.WordsToCorrection ? 600 : PillPictures.ChangeWidth);
                                    PillPictures.Save(PillPictures.Sheet(changeFrames, 4, background), Path.Combine(frameDir, $"change-{change}-{(dark ? "dark" : "light")}.png"));
                                }
                            }
                            Theme.Apply(wasDark);
                            report += Environment.NewLine + "pictures=" + frameDir;
                        }
                        catch (Exception e)
                        {
                            report += Environment.NewLine + "pictures-failed=" + e.GetType().Name + ": " + e.Message;
                        }
                    }
                    File.WriteAllText(popOut, report);
                    Shutdown();
                }));
                return;
            }
            if (ArgValue(args, "--pill-window-probe") is { } windowOut)
            {
                // A test asks for it: the real window of the pill lives through the check mark, with every frame of the
                // screen — placed as usual, only 30 000 px beyond every screen, so nothing is to be seen of it.
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    string report;
                    try
                    {
                        report = string.Join(Environment.NewLine, PillWindow.WindowProbe());
                    }
                    catch (Exception e)
                    {
                        report = "FAILED " + e.GetType().Name + ": " + e.Message;
                    }
                    File.WriteAllText(windowOut, report);
                    Shutdown();
                }));
                return;
            }
            if (ArgValue(args, "--pill-hint-probe") is { } hintOut)
            {
                // A test asks for it: the pill in its real window (beyond every screen), through its real controller, lives
                // through a dictation with the local engine chosen and its model not in memory — the words of loading, then
                // the notice of the retry queue. A tone stands for the sound; nothing is played and nothing is inserted.
                // The probe waits and measures: it runs in an operation of the usual priority (the continuations of one begun
                // at the idle priority wait there behind every animation of the pill).
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(async () =>
                {
                    string report;
                    try { report = await PillProbes.ControllerHint(ctx); }
                    catch (Exception e) { report = "FAILED " + e.GetType().Name + ": " + e.Message; }
                    File.WriteAllText(hintOut, report);
                    Shutdown();
                }))));
                return;
            }
            if (ArgValue(args, "--blind-paste-probe") is { } blindOut)
            {
                // A test asks for it: whether a paste without a check is allowed — asked of windows of this copy that are never
                // shown. Nothing is pasted and no keystroke is sent: only the answers are written.
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    string report;
                    try { report = BlindPasteProbe.Run(ctx); }
                    catch (Exception e) { report = "FAILED " + e.GetType().Name + ": " + e.Message; }
                    File.WriteAllText(blindOut, report);
                    Shutdown();
                }));
                return;
            }
            if (ArgValue(args, "--pill-blind-probe") is { } blindPillOut)
            {
                // A test asks for it: the pill in its real window (beyond every screen), through its real controller, lives
                // through a dictation that ends with a paste without a check. A tone stands for the sound; nothing is played
                // and nothing is inserted — the insertion of the check only answers as the real one does.
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(async () =>
                {
                    string report;
                    try { report = await PillProbes.ControllerBlind(ctx); }
                    catch (Exception e) { report = "FAILED " + e.GetType().Name + ": " + e.Message; }
                    File.WriteAllText(blindPillOut, report);
                    Shutdown();
                }))));
                return;
            }
            if (ArgValue(args, "--local-flow-probe") is { } flowOut)
            {
                // A test asks for it: the page «Dictation» of a window that is never shown lives through the installation of the
                // local model by its buttons and through the press that turns the engine on; the files come from a server on this
                // computer (`--local-test-model`). What the page said at every step goes to the file. The probe waits: it runs
                // in an operation of the usual priority, as the probe of the pill does.
                var modelServer = TestModel(ArgValue(args, "--local-test-model"))?.Hosts is [var first, ..] ? first : "http://localhost:1/";
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(async () =>
                {
                    string report;
                    try { report = await AiMouseDictation.App.Pages.Pages.LocalFlowProbe(ctx, modelServer); }
                    catch (Exception e) { report = "FAILED " + e.GetType().Name + ": " + e.Message; }
                    File.WriteAllText(flowOut, report);
                    Shutdown();
                }))));
                return;
            }
            if (ArgValue(args, "--keyboard-probe") is { } keysOut)
            {
                // A test asks for it: the hook of the keyboard of the copy answers for a moment and gets keystrokes of
                // F22–F24 — most the way the on-screen keyboard of Windows sends its keys, one with the tag of the program; the
                // router says what came to it. Nothing is done; the report goes to the file (KeyboardProbe).
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(async () =>
                {
                    string report;
                    var failed = 1;
                    try
                    {
                        report = await AiMouseDictation.App.Platform.KeyboardProbe.Run(ctx, _keyboardHook!);
                        failed = report.Contains(", 0 failed") ? 0 : 1;
                    }
                    catch (Exception e)
                    {
                        report = "FAILED " + e.GetType().Name + ": " + e.Message;
                    }
                    File.WriteAllText(keysOut, report);
                    Environment.ExitCode = failed;
                    Shutdown();
                }))));
                return;
            }
            if (ArgValue(args, "--buttons-probe") is { } buttonsOut)
            {
                // A test asks for it: the page «Мышь и кнопки» of a copy whose window is never shown is driven through its real
                // controls (a keyboard button is added from the page's wait for a key, a command is added, given and taken away);
                // the report goes to the file. The wait of the probe runs in an operation of the usual priority, as the others do.
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(async () =>
                {
                    string report;
                    var failed = 1;
                    try
                    {
                        report = await AiMouseDictation.App.Pages.Pages.ButtonsProbe(ctx);
                        failed = report.Contains(" 0 failed") ? 0 : 1;
                    }
                    catch (Exception e)
                    {
                        report = "FAILED " + e.GetType().Name + ": " + e.Message;
                    }
                    File.WriteAllText(buttonsOut, report);
                    Environment.ExitCode = failed;
                    Shutdown();
                }))));
                return;
            }
            if (ArgValue(args, "--focus-restore-probe") is { } probeOut)
            {
                // A test asks for it: after `--probe-delay` milliseconds put the focus back into the last input field of the
                // window in front and write the outcome to the file. Nothing is pasted.
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(async () =>
                {
                    await Task.Delay(int.TryParse(ArgValue(args, "--probe-delay"), out var probeDelay) ? probeDelay : 3000);
                    // With `--probe-known <program>`: the History of this copy holds a dictation inserted into that program — the rule of
                    // the paste without a check knows the program of the window in front then (a check of the whole path, `Checks blind-live`).
                    if (ArgValue(args, "--probe-known") is { } knownProgram)
                        _ctx.History.Upsert(new AiMouseDictation.Core.History.SessionMeta
                        {
                            Status = AiMouseDictation.Core.History.SessionStatus.Inserted, TargetAppId = knownProgram, TargetAppName = "probe",
                            RawTranscript = "inserted", CleanedTranscript = "inserted",
                        });
                    var restored = FocusedInput.TryFocusInputField();
                    // With `--probe-caret`: what stands before the caret in the focused field, read after the focus is where it goes.
                    var caret = args.Contains("--probe-caret") ? FocusedInput.TextBeforeCaret() : null;
                    var outcome = args.Contains("--probe-paste") ? _ctx.Insertion.InsertIntoForeground("Focus restore check 42") : (InsertOutcome?)null;
                    var entered = args.Contains("--probe-enter") ? _ctx.Insertion.PressEnter() : (bool?)null;
                    File.WriteAllLines(probeOut, [restored?.ToString() ?? "null", FocusedInput.Describe(), outcome?.ToString() ?? "", entered?.ToString() ?? "", caret is null ? "unreadable" : "\"" + caret + "\""]);
                    Shutdown();
                }));
                return;
            }
            _onboardingStartStep = int.TryParse(ArgValue(args, "--onboarding"), out var step) ? step : 0;
            // A settings page that is only to be drawn is laid out without its window ever being shown: nothing comes
            // in front of the user's work and the focus stays where it is.
            var drawnPage = ArgValue(args, "--render") is not null && !args.Contains("--onboarding") ? ArgValue(args, "--settings") : null;
            if (args.Contains("--onboarding"))
                ctx.ShowOnboarding();
            else if (ArgValue(args, "--settings") is { } page && drawnPage is null)
                ctx.OpenPage(page);
            if (drawnPage is { } hidden)
            {
                AiMouseDictation.App.Pages.Pages.InstallSample = ArgValue(args, "--install-sample");     // the page «Microphone for programs» as after a failed or unfinished installation
                AiMouseDictation.App.Pages.Pages.LocalSample = ArgValue(args, "--local-sample");             // the local engine: missing, interrupted, downloading, failed or ready, with -chosen / -notchosen
                AiMouseDictation.App.Pages.Pages.ButtonsSample = args.Contains("--buttons-sample");           // the page «Mouse & buttons» with a key of the keyboard and a command of every kind
                var part = ArgValue(args, "--render-part");                                                   // only the cards of that part of the page («buttons»)
                var hiddenWindow = new MainWindow(ctx);
                hiddenWindow.Show(hidden);
                var hiddenFile = Path.Combine(ArgValue(args, "--render")!, hidden + (part is null ? "" : "-" + part) + ".png");
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    try
                    {
                        Screenshots.RenderWindow(hiddenWindow, hiddenFile, fullPage: args.Contains("--render-full"), part: part is null ? null : AiMouseDictation.App.Pages.Pages.Part(part));
                        AppLog.Info($"screenshot: drew {hiddenFile} without showing the window");
                    }
                    catch (Exception e)
                    {
                        AppLog.Error($"screenshot: could not draw {hiddenFile}", e);
                        Environment.ExitCode = 1;           // tools/screenshots.ps1 refuses a picture of a copy that ended so
                    }
                    hiddenWindow.Close();
                    Shutdown();
                }));
                return;
            }
            if (ArgValue(args, "--render") is { } windowDir)
            {
                // The window drawn by WPF itself, then the app closes. The window may stay covered by a maximized app in front the
                // whole time — then the screen (and PrintWindow) never shows its contents, and the picture would be blank.
                var name = args.Contains("--onboarding") ? (_onboardingStartStep == 0 ? "setup-intro" : "setup-mouse") : ArgValue(args, "--settings") ?? "general";
                var file = Path.Combine(windowDir, name + ".png");
                // The window is opened a moment later (the handlers above go through the dispatcher): look for it when they are done.
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    var shot = _onboarding is { } onboarding ? (Window)onboarding : _main;
                    if (shot is null)
                    {
                        AppLog.Warn($"screenshot: no window was opened for {name}");
                        Shutdown();
                        return;
                    }
                    void Draw()
                    {
                        try
                        {
                            Screenshots.RenderWindow(shot, file);
                            AppLog.Info($"screenshot: drew {file}");
                        }
                        catch (Exception e)
                        {
                            AppLog.Error($"screenshot: could not draw {file}", e);
                        }
                        Shutdown();
                    }
                    // `Loaded`, not `ContentRendered`: a window covered by others is laid out at once but may wait long for its first
                    // paint, and the picture comes from WPF's own renderer anyway.
                    if (shot.IsLoaded)
                        Draw();
                    else
                        shot.Loaded += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(Draw));
                }));
                return;
            }
            Dispatcher.BeginInvoke(new Action(async () =>
            {
                await Task.Delay(int.TryParse(ArgValue(args, "--hold"), out var hold) ? hold : 6000);
                Shutdown();
            }), DispatcherPriority.ApplicationIdle);
        }
        else if (!settings.Read(s => s.HasCompletedOnboarding) || args.Contains("--onboarding"))
            ctx.ShowOnboarding();
        else if (args.Contains("--settings"))
        {
            var page = Array.IndexOf(args, "--settings");
            ctx.OpenPage(page + 1 < args.Length && !args[page + 1].StartsWith("--") ? args[page + 1] : "general");
        }
    }

    /// <summary>The value of `--name value` in the command line, or null.</summary>
    private static string? ArgValue(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length && !args[index + 1].StartsWith("--", StringComparison.Ordinal) ? args[index + 1] : null;
    }

    /// <summary>Switches the interface language at once: the tray menu is rebuilt and the main window reopens on its page.</summary>
    private void ApplyLanguage()
    {
        Text.Initialize(_ctx.Settings.Read(s => s.UiLanguage));
        BuildTrayMenu(_ctx);
        if (_main is { } main)
        {
            var page = main.CurrentPage;
            main.Close();                      // Closed sets _main to null
            _ctx.OpenPage(page);
        }
    }

    private static string ResolveSoundsDir() => Path.Combine(new AppPaths().Root, "sounds");


    /// <summary>Unpacks the embedded CC0 sounds once; files already present are never overwritten.</summary>
    public static void UnpackSounds(string soundsDir)
    {
        try
        {
            Directory.CreateDirectory(soundsDir);
            var assembly = System.Reflection.Assembly.GetEntryAssembly() ?? typeof(App).Assembly;
            foreach (var name in new[] { "start.wav", "lock.wav", "stop.wav", "cancel.wav", "success.wav", "error.wav", "LICENSE-Kenney.txt", "README.txt" })
            {
                var target = Path.Combine(soundsDir, name);
                if (File.Exists(target))
                    continue;
                var resource = assembly.GetManifestResourceNames().FirstOrDefault(n => n == "sounds." + name || n.EndsWith(".sounds." + name, StringComparison.Ordinal));
                using var stream = resource is null ? null : assembly.GetManifestResourceStream(resource);
                if (stream is null)
                    continue;
                using var output = File.Create(target);
                stream.CopyTo(output);
            }
        }
        catch (Exception e)
        {
            AppLog.Warn("sounds unpack: " + e.Message);
        }
    }

    /// <summary>Plays a WAV through the real pill and recognizer with nothing inserted anywhere.</summary>
    private void StartDemo(string[] args)
    {
        var index = Array.IndexOf(args, "--demo-wav");
        var wavPath = index >= 0 && index + 1 < args.Length ? args[index + 1] : "";
        var outPath = args.Contains("--out") ? args[Array.IndexOf(args, "--out") + 1] : "";
        if (!File.Exists(wavPath))
        {
            MessageBox.Show("WAV not found: " + wavPath);
            Shutdown();
            return;
        }
        _demoPcm = WavReader.Read(wavPath).Pcm16k;
        var pcm = _demoPcm;
        _ctx.Settings.Update(s => s.AudioSource = AudioSource.SystemMic, save: false);
        _ctx.Settings.Update(s => s.HasCompletedOnboarding = true, save: false);
        var text = new System.Text.StringBuilder();
        _ctx.Coordinator.TextSink = t =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                text.Append(t);
                AppLog.Info("DEMO text: " + t);
            });
            return true;
        };
        _ctx.Pill.Start();
        Dispatcher.BeginInvoke(new Action(async () =>
        {
            await Task.Delay(1500);
            _ctx.Coordinator.ToggleHandsFree();
            await Task.Delay(pcm.Length / 2 * 1000 / 16000 + 2000);
            _ctx.Coordinator.ToggleHandsFree();
            var deadline = DateTime.UtcNow.AddSeconds(40);
            while (_ctx.Coordinator.State.IsActive && DateTime.UtcNow < deadline)
                await Task.Delay(200);
            await Task.Delay(1200);
            if (outPath.Length > 0)
                await File.WriteAllTextAsync(outPath, text.ToString());
            Shutdown();
        }), DispatcherPriority.ApplicationIdle);
    }

    private DateTime _lastErrorBox = DateTime.MinValue;

    private void StartMouseDemo(int seconds, string outPath)
    {
        _ctx.Settings.Update(s => { s.AudioSource = AudioSource.MouseMic; s.HasCompletedOnboarding = true; }, save: false);
        var text = new System.Text.StringBuilder();
        _ctx.Coordinator.TextSink = t =>
        {
            Dispatcher.BeginInvoke(() => text.AppendLine(t));
            return true;
        };
        _ctx.Pill.Start();
        Dispatcher.BeginInvoke(new Action(async () =>
        {
            await Task.Delay(1500);
            _ctx.Coordinator.ToggleHandsFree();
            await Task.Delay(TimeSpan.FromSeconds(seconds));
            _ctx.Coordinator.ToggleHandsFree();
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (_ctx.Coordinator.State.IsActive && DateTime.UtcNow < deadline)
                await Task.Delay(200);
            await Task.Delay(800);
            if (outPath.Length > 0)
                await File.WriteAllTextAsync(outPath, text.ToString());
            Shutdown();
        }), DispatcherPriority.ApplicationIdle);
    }

    private static string Shorten(string text, int max = 90)
    {
        var line = string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= max ? line : line[..max].TrimEnd() + "…";
    }

    private static string RelativeTime(DateTimeOffset moment)
    {
        var ago = DateTimeOffset.Now - moment;
        if (ago.TotalMinutes < 1)
            return T("только что");
        if (ago.TotalMinutes < 60)
            return T("{0} мин", (int)ago.TotalMinutes);
        if (moment.Date == DateTimeOffset.Now.Date)
            return moment.ToString("HH:mm");
        if (moment.Date == DateTimeOffset.Now.Date.AddDays(-1))
            return T("вчера {0}", moment.ToString("HH:mm"));
        return moment.ToString("dd.MM");
    }

    /// <summary>The latest phrases for the quick menu: up to five distinct recent dictations, then the clipboard text.</summary>
    private List<QuickMenuEntry> QuickEntries()
    {
        var list = new List<QuickMenuEntry>();
        string? last = null;
        try
        {
            foreach (var meta in _ctx.History.Query())
            {
                var text = meta.DisplayText.Trim();
                if (text.Length == 0 || text == last)
                    continue;
                last = text;
                var app = string.IsNullOrEmpty(meta.TargetAppId) ? "" : " · " + meta.TargetAppId;
                list.Add(new QuickMenuEntry(Shorten(text), text, RelativeTime(meta.StartedAt) + app));
                if (list.Count == 5)
                    break;
            }
            if (System.Windows.Clipboard.ContainsText() && System.Windows.Clipboard.GetText() is { Length: > 0 } clip && clip.Trim() != last)
                list.Add(new QuickMenuEntry(Shorten(clip), clip, T("буфер обмена")));
        }
        catch (Exception e)
        {
            AppLog.Warn("quick menu entries: " + e.Message);
        }
        return list;
    }

    /// <summary>Print Screen, sent by the program: the screen goes onto the clipboard, as if the key was pressed. A moment
    /// first — the menu or the pill that asked for it must be gone from the screen (0.1.29).</summary>
    private void TakeScreenshot()
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(400));
                var sent = AiMouseDictation.Core.Platform.KeyboardInput.SendCombo([0x2C]);
                AppLog.Info($"screenshot: Print Screen {(sent ? "sent" : "NOT sent")}");
            }
            catch (Exception e)
            {
                AppLog.Error("screenshot", e);
            }
        });
    }

    private void OpenQuickMenu()
    {
        try
        {
            _quickMenu?.Show(QuickEntries(), QuickTiles());
        }
        catch (Exception e)
        {
            AppLog.Error("quick menu", e);
        }
    }

    /// <summary>The cells of the quick menu: the list of the settings, in their order and with their size. Any cell can be
    /// changed — the standard ones too; after them the menu draws its «＋» itself.</summary>
    private List<QuickTile> QuickTiles()
    {
        var commands = _ctx.Settings.Read(s => s.Commands ?? []);
        return _ctx.Settings.Read(s => s.MenuCells ?? []).Take(TileGrid.MaxCells).Select(cell => TileOf(cell, commands)).ToList();
    }

    private QuickTile TileOf(QuickCell cell, IReadOnlyList<QuickCommand> commands)
    {
        var ctx = _ctx;
        var settings = ctx.Settings;
        var mic = ctx.MouseMic;
        var active = ctx.Coordinator.State.IsActive;
        var name = QuickCells.CellName(cell, commands);
        if (QuickCells.IsCommand(cell.Item))
        {
            var command = commands.FirstOrDefault(c => c.Id == QuickCells.CommandId(cell.Item));
            // A cell of a command that is gone says so and leads to the page of the commands.
            return command is null
                ? new QuickTile(name, T("назначить"), () => ctx.OpenPage("mouse"), Width: cell.Width, Height: cell.Height)
                : new QuickTile(name, CommandDetail(command), () => RunCommand(command), Width: cell.Width, Height: cell.Height);
        }
        var language = settings.Read(s => s.MicLinkLanguage);
        var nextLanguage = language == "RU_RU" ? "EN_US" : "RU_RU";
        var source = settings.Read(s => s.AudioSource);
        switch (cell.Item)
        {
            case QuickCells.MouseMic:
                return new(name, mic.ShortText, () => mic.SetEnabled(!mic.Enabled), mic.State == MouseMicState.On, cell.Width, cell.Height);
            case QuickCells.HandsFree:
                return new(name, active ? T("идёт — остановить") : "", () => ctx.Coordinator.ToggleHandsFree(), active, cell.Width, cell.Height);
            case QuickCells.PasteLast:
                return new(name, "", () => _ = ctx.Coordinator.PasteLastAsync(), Width: cell.Width, Height: cell.Height);
            case QuickCells.History:
                return new(name, "", () => ctx.OpenPage("history"), Width: cell.Width, Height: cell.Height);
            case QuickCells.Language:
                return new(name, "→ " + T(MicLinkOptions.LanguageName(nextLanguage)), () => SetLanguage(nextLanguage), Width: cell.Width, Height: cell.Height);
            case QuickCells.Source:
                return new(name, source == AudioSource.MouseMic ? T("мышь") : T("компьютер"),
                    () => settings.Update(s => s.AudioSource = s.AudioSource == AudioSource.MouseMic ? AudioSource.SystemMic : AudioSource.MouseMic, save: true, nameof(AppSettings.AudioSource)),
                    Width: cell.Width, Height: cell.Height);
            case QuickCells.Settings:
                return new(name, "", () => ctx.OpenPage("general"), Width: cell.Width, Height: cell.Height);
            case QuickCells.Screenshot:
                return new(name, "Print Screen", TakeScreenshot, Width: cell.Width, Height: cell.Height);
            default:
                return new(name, T("назначить"), () => ctx.OpenPage("mouse"), Width: cell.Width, Height: cell.Height);
        }
    }

    /// <summary>The line under the name of a cell of a command: what it does.</summary>
    private string CommandDetail(QuickCommand command) => command.Kind switch
    {
        QuickCommandKind.Text => T("вставить текст"),
        QuickCommandKind.Macro => T("макрос"),
        QuickCommandKind.Open => T("открыть"),
        _ => KeyCombo.Describe(command.Value),
    };

    /// <summary>A command of the list was chosen — from a cell of the menu or by a button. Its work goes to the window the
    /// user was in; a macro runs in the background, step after step.</summary>
    private void RunCommand(QuickCommand command)
    {
        try
        {
            if (command.Kind != QuickCommandKind.Macro)
            {
                RunCustom(command);
                return;
            }
            var steps = Macro.Parse(command.Value).Steps;
            if (steps is null)
            {
                var read = Macro.Parse(command.Value);
                _ctx.Coordinator.RaiseNotice(read.Problem == "line" ? T("Макрос: строка {0} не понятна", read.BadLine) : T("Макрос: больше {0} шагов", Macro.MaxSteps), TimeSpan.FromSeconds(4));
                return;
            }
            _ = Macro.RunAsync(steps).ContinueWith(done =>
                AppLog.Info($"macro «{command.Label}»: {(done.IsCompletedSuccessfully ? "done" : "stopped — a keystroke was not sent")}"), TaskScheduler.Default);
        }
        catch (Exception e)
        {
            AppLog.Error("command: " + command.Label, e);
        }
    }

    /// <summary>The command a button of the mouse does («Своя команда»): the table of the buttons knows it by the button's name.</summary>
    private Task RunButtonCommandAsync(MouseKey key, MouseGesture gesture)
    {
        var slot = SettingsStore.Slot(key, gesture);
        var id = slot.Length > 0 ? _ctx.Settings.Read(s => s.ButtonCommands.TryGetValue(slot, out var found) ? found : null) : null;
        if (id is null)
        {
            AppLog.Warn($"button {key} · {gesture}: a command is chosen and none is named");
            _ctx.Coordinator.RaiseNotice(T("У кнопки не выбрана команда — страница «Мышь и кнопки»"), TimeSpan.FromSeconds(4));
            return Task.CompletedTask;
        }
        return RunCommandByIdAsync(id);
    }

    /// <summary>The command of the list with this id; a notice when there is none.</summary>
    private Task RunCommandByIdAsync(string? commandId)
    {
        var command = _ctx.Settings.Read(s => s.Commands ?? []).FirstOrDefault(c => c.Id == commandId);
        if (command is null)
        {
            AppLog.Warn($"button: the command {commandId ?? "(none)"} is not in the list");
            _ctx.Coordinator.RaiseNotice(T("У кнопки не выбрана команда — страница «Мышь и кнопки»"), TimeSpan.FromSeconds(4));
            return Task.CompletedTask;
        }
        RunCommand(command);
        return Task.CompletedTask;
    }

    // The cells of the quick menu as widgets: what a right click on a cell offers, what the «＋» cell adds.

    /// <summary>What a right click on a cell offers: another work for it, its size in squares of the grid, or taking it away.</summary>
    private void OnTileMenu(int index)
    {
        var cell = _ctx.Settings.Read(s => (s.MenuCells ?? []).ElementAtOrDefault(index));
        if (cell is null)
            return;
        _popupFor = index;
        _popupAdds = false;
        var rows = new List<PopupRow> { new(T("Что делает…"), "what") };
        if (cell.Width < TileGrid.MaxWidth)
            rows.Add(new(T("Шире"), "wider"));
        if (cell.Width > TileGrid.MinWidth)
            rows.Add(new(T("Уже"), "narrower"));
        if (cell.Height < TileGrid.MaxHeight)
            rows.Add(new(T("Выше"), "taller"));
        if (cell.Height > TileGrid.MinHeight)
            rows.Add(new(T("Ниже"), "shorter"));
        rows.Add(new(T("Убрать"), "remove"));
        _quickMenu?.ShowPopup(rows, index);
        AppLog.Info($"quick menu: what can be changed in cell {index + 1} ({cell.Item}, {cell.Width}x{cell.Height})");
    }

    /// <summary>What can be the work of a cell: the standard commands, the commands of the list, or a new command (on the
    /// page «Мышь и кнопки»). For the «＋» cell the work is added as a new cell; for a cell it takes the place of its work.</summary>
    private void ShowCandidates(bool adds, int placeIndex)
    {
        _popupAdds = adds;
        var rows = QuickCells.Candidates(_ctx.Settings.Read(s => s.Commands ?? []))
            .Select(candidate => new PopupRow(candidate.Name, "item:" + candidate.Item)).ToList();
        rows.Add(new PopupRow(T("Новая команда…"), "new"));
        _quickMenu?.ShowPopup(rows, placeIndex);
    }

    private void OnPopupChosen(PopupRow row)
    {
        if (row.Tag == "what")
        {
            if (_popupFor >= 0)
                ShowCandidates(adds: false, _popupFor);
            return;
        }
        switch (row.Tag)
        {
            case "wider":
                ChangeCell(_popupFor, cell => cell.Width = TileGrid.ClampWidth(cell.Width * 2));
                break;
            case "narrower":
                ChangeCell(_popupFor, cell => cell.Width = cell.Width > 2 ? cell.Width / 2 : 1);
                break;
            case "taller":
                ChangeCell(_popupFor, cell => cell.Height = TileGrid.ClampHeight(cell.Height + 1));
                break;
            case "shorter":
                ChangeCell(_popupFor, cell => cell.Height = TileGrid.ClampHeight(cell.Height - 1));
                break;
            case "remove":
                RemoveCell(_popupFor);
                break;
            case "new":
                _quickMenu?.Close();
                _ctx.OpenPage("mouse");
                break;
            default:
                if (row.Tag.StartsWith("item:", StringComparison.Ordinal))
                {
                    var item = row.Tag["item:".Length..];
                    if (_popupAdds)
                        AddCell(item);
                    else
                        ChangeCell(_popupFor, cell => { cell.Item = item; cell.Label = ""; });
                }
                break;
        }
    }

    private List<QuickCell> CellsOf(AiMouseDictation.Core.Storage.AppSettings s) => s.MenuCells ??= QuickCells.StandardCells();

    private void ChangeCell(int index, Action<QuickCell> change)
    {
        _ctx.Settings.Update(s =>
        {
            var cells = CellsOf(s);
            if (index >= 0 && index < cells.Count)
                change(cells[index]);
        }, save: true, nameof(AppSettings.MenuCells));
        AppLog.Info($"quick menu: cell {index + 1} changed");
        CellsChanged();
    }

    private void AddCell(string item)
    {
        if (_ctx.Settings.Read(s => (s.MenuCells ?? []).Count) >= TileGrid.MaxCells)
            return;
        _ctx.Settings.Update(s => CellsOf(s).Add(new QuickCell { Item = item }), save: true, nameof(AppSettings.MenuCells));
        AppLog.Info($"quick menu: cell {item} added");
        CellsChanged();
    }

    private void RemoveCell(int index)
    {
        _ctx.Settings.Update(s =>
        {
            var cells = CellsOf(s);
            if (index >= 0 && index < cells.Count)
                cells.RemoveAt(index);
        }, save: true, nameof(AppSettings.MenuCells));
        AppLog.Info($"quick menu: cell {index + 1} removed");
        CellsChanged();
    }

    /// <summary>The menu, open, shows the new cells at once (the list of changes closed with the choice).</summary>
    private void CellsChanged() => _quickMenu?.SetTiles(QuickTiles());

    private void RunCustom(QuickCommand command)
    {
        var value = command.Value.Trim();
        switch (command.Kind)
        {
            case QuickCommandKind.Text:
                var outcome = _ctx.Insertion.InsertText(value, _ctx.Foreground.LastUserWindow);
                if (outcome == InsertOutcome.InsertedBlind)
                    _ctx.Coordinator.RaiseNotice(PillTexts.InsertedBlind, TimeSpan.FromSeconds(5), NoticeSound.Success);
                else if (outcome != InsertOutcome.Inserted)
                    _ctx.Coordinator.RaiseNotice(PillTexts.CopiedToClipboard, TimeSpan.FromSeconds(4), NoticeSound.Success);
                break;
            case QuickCommandKind.Keys:
                var keys = KeyCombo.Parse(value);
                if (keys is null || !KeyboardInput.SendCombo(keys))
                    _ctx.Coordinator.RaiseNotice(T("Не понял, какие клавиши нажать: ") + value, TimeSpan.FromSeconds(4));
                break;
            case QuickCommandKind.Open:
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(value) { UseShellExecute = true });
                }
                catch (Exception e)
                {
                    AppLog.Warn("quick command: open — " + e.Message);
                    _ctx.Coordinator.RaiseNotice(T("Не удалось открыть: ") + value, TimeSpan.FromSeconds(4));
                }
                break;
        }
    }

    /// <summary>Shows the quick menu with sample cells and phrases (never the user's own history or clipboard); with
    /// --pick N chooses a phrase and with --pick-tile N a cell, and writes what was chosen to --out. Nothing is
    /// inserted into real windows and no command runs.</summary>
    private void StartQuickMenuDemo(string[] args)
    {
        _ctx.Settings.Update(s => s.HasCompletedOnboarding = true, save: false);
        _keyboardHook.MenuOpen = () => false;      // a demo copy shares the keyboard with the user: their keys never close its menu
        var written = new TaskCompletionSource<string>();
        _quickMenu!.InsertOverride = (text, _) =>
        {
            written.TrySetResult(text);
            return InsertOutcome.Inserted;
        };
        var picking = args.Contains("--pick-tile");
        _quickMenu.TileOverride = index =>
        {
            written.TrySetResult($"cell {index + 1}");
            return true;
        };
        Dispatcher.BeginInvoke(new Action(async () =>
        {
            _quickMenu.Show(SampleData.QuickMenu(), picking ? QuickTiles() : SampleData.QuickTiles());
            if (args.Contains("--pick") || picking)
            {
                var flag = picking ? "--pick-tile" : "--pick";
                var pick = int.TryParse(args[Array.IndexOf(args, flag) + 1], out var n) ? Math.Max(1, n) : 1;
                await Task.Delay(1500);
                if (picking)
                    _quickMenu.ChooseTile(pick - 1);
                else
                    _quickMenu.HandleKey((ushort)(0x30 + pick));
                var done = await Task.WhenAny(written.Task, Task.Delay(5000));
                if (done == written.Task)
                {
                    var text = written.Task.Result;
                    if (args.Contains("--out"))
                        await File.WriteAllTextAsync(args[Array.IndexOf(args, "--out") + 1], text);
                }
                else
                {
                    AppLog.Warn("quick menu demo: nothing was chosen");
                }
                Shutdown();
                return;
            }
            await Task.Delay(6000);
            Shutdown();
        }), DispatcherPriority.ApplicationIdle);
    }

    /// <summary>The quick menu the way the buttons drive it, without the mouse: Search is held and released from a
    /// thread of the pool (as the router does it) — the menu must stay after the release, and a second hold must
    /// close it; clicks are posted to the menu's own window (a cell, the «×», the header of the phrases, a phrase);
    /// a click elsewhere and the timeout close it; no menu window may be left on the screen. The menu is shown in a
    /// corner of the screen for some ten seconds and takes the focus from nobody; nothing is inserted anywhere and
    /// no command runs. The report goes to --out; the exit code tells whether everything held.</summary>
    private void StartQuickMenuRouterTest(string[] args)
    {
        var menu = _quickMenu!;
        var taken = "";
        menu.InsertOverride = (text, _) =>
        {
            taken = text;
            return InsertOutcome.Inserted;
        };
        menu.TileOverride = index =>
        {
            taken = $"cell {index + 1}";
            return true;
        };
        _keyboardHook.MenuOpen = () => false;      // the user's keys must not close the menu being checked
        // `--off-screen`: the window is beyond every screen (the user is at the computer and must not be disturbed);
        // otherwise a corner of the screen, where a real click would be checked to reach the window.
        var area = Screens.ForCursor();
        menu.OffScreen = args.Contains("--off-screen");
        var realPointer = args.Contains("--real-pointer");
        menu.WatchClicks = false;        // the user's own clicks must not close the menu being checked
        menu.Placement = menu.OffScreen ? (30000, 30000) : (area.Right - 8 - (int)(QuickMenuView.Width * area.Scale), area.Bottom - 8 - (int)(270 * area.Scale));
        Dispatcher.BeginInvoke(new Action(async () =>
        {
            var report = new List<string>();
            var failed = 0;
            void Check(bool held, string what, string detail = "")
            {
                if (!held)
                    failed++;
                report.Add((held ? "ok   " : "FAIL ") + what + (held || detail.Length == 0 ? "" : " — " + detail));
            }
            async Task Press(MouseGesture gesture, int wait = 600)
            {
                await Task.Run(() => _route!(MouseKey.Secondary, MouseAction.QuickPaste, gesture));     // a thread of the pool, as the router acts
                await Task.Delay(wait);
            }
            // A click posted to the menu's own window at this point of it; tells whether a real click there would reach it.
            // A click on the menu at this point of it. With --real-pointer it is a true click of the pointer (the
            // pointer is put back afterwards; only when the user is away); otherwise the menu is pressed the way its
            // click handler does it — WPF ignores mouse messages of a window the pointer is not over. Tells whether a
            // real click there would reach the menu: the drawn menu must be hit at that point, and nothing above it.
            async Task<bool> Click(Point where)
            {
                if (menu.Window is not { View: { } view } window)
                {
                    Check(false, "the menu is open for a click", $"open={menu.IsOpen}");
                    return false;
                }
                var drawn = VisualTreeHelper.HitTest(view, where)?.VisualHit == view;
                if (!drawn)
                    Check(false, "the drawn menu is hit at the point of the click", $"{where}");
                if (realPointer)
                {
                    var (moves, downs) = (view.DebugMoves, view.DebugDowns);
                    var what = "the point is not on the drawn menu";
                    var clicked = false;
                    if (drawn)
                        (clicked, what) = await MenuProbe.RealClickAsync(window.Handle, where);
                    report.Add($"     click: {what}; the menu got {view.DebugMoves - moves} moves, {view.DebugDowns - downs} presses");
                    return clicked;
                }
                var reaches = menu.OffScreen || MenuProbe.WindowIsOnTopAt(window.Handle, where);
                view.Press(where);
                return drawn && reaches;
            }

            await Press(MouseGesture.HoldDown);
            Check(menu.IsOpen, "Search held: the menu opens", $"open={menu.IsOpen}");
            await Press(MouseGesture.HoldUp, 500);
            Check(menu.IsOpen, "Search released: the menu stays");
            Check(MenuProbe.WindowsOnScreen() == 1, "one menu window on the screen", $"{MenuProbe.WindowsOnScreen()}");
            await Press(MouseGesture.HoldDown, 500);
            Check(!menu.IsOpen, "Search held again: the menu closes");
            Check(MenuProbe.WindowsOnScreen() == 0, "no menu window left on the screen", $"{MenuProbe.WindowsOnScreen()}");

            await Press(MouseGesture.HoldDown);
            var reaches = await Click(menu.Window?.View.CenterOfTile(2) ?? default);
            Check(reaches, menu.OffScreen ? "a click on a cell is posted to the menu's own window" : "nothing is above the menu: a real click on a cell would reach it");
            await Task.Delay(500);
            Check(taken == "cell 3" && !menu.IsOpen, "a click on a cell runs it and closes the menu", $"got «{taken}»");

            await Press(MouseGesture.HoldDown);
            taken = "";
            await Click(menu.Window?.View.CenterOfClose ?? default);
            await Task.Delay(500);
            Check(taken == "" && !menu.IsOpen, "the «×» closes the menu");

            await Press(MouseGesture.HoldDown);
            var view = menu.Window?.View;
            var folded = WindowInterop.GetRect(menu.WindowHandle)?.Height ?? 0;
            if (view is null)
            {
                Check(false, "the menu is open for the phrases", $"open={menu.IsOpen}");
                view = new QuickMenuView();
                view.SetItems(SampleData.QuickMenu(), SampleData.QuickTiles());
            }
            Check(!view.PhrasesOpen, "the latest phrases start folded");
            await Click(view.CenterOfHeader);
            await Task.Delay(700);
            var handle = menu.WindowHandle;
            var unfolded = WindowInterop.GetRect(handle)?.Height ?? 0;
            Check(view.PhrasesOpen && unfolded > folded + 100, "a click on the header unfolds the phrases", $"{folded} → {unfolded} px");
            var rect = WindowInterop.GetRect(handle) ?? default;
            var screen = Screens.ForWindow(handle);
            Check(menu.OffScreen || (rect.Top >= screen.Top && rect.Top + rect.Height <= screen.Bottom), "the unfolded menu stays whole on the screen", $"{rect.Top}..{rect.Top + rect.Height} of {screen.Top}..{screen.Bottom}");
            await Click(view.CenterOfRow(0));
            await Task.Delay(500);
            Check(taken.Length > 0 && taken != "cell 3" && !menu.IsOpen, "a click on a phrase takes it and closes the menu", $"got «{taken}»");

            // The cells are widgets on a grid of squares: a right click on a cell offers what can be changed, and the menu
            // shows the change at once. (Pressed the way the click handler does it — a right click of the real pointer is not
            // driven here.)
            int RowOf(string words) => menu.Window?.View.Popup.ToList().FindIndex(row => row.Text == words) ?? -1;
            await Press(MouseGesture.HoldDown);
            var grid = menu.Window?.View;
            if (grid is null)
            {
                Check(false, "the menu is open for the cells");
                grid = new QuickMenuView();
            }
            var stdWidth = QuickMenuView.TileWidth;
            Check(Math.Abs(grid.TileRect(0).Width - stdWidth) < 0.5 && Math.Abs(grid.TileRect(0).Height - TileGrid.Unit) < 0.5 && grid.TileRect(4).Top > grid.TileRect(3).Top,
                "the standard cells are two squares wide and one high, four in a row", $"{grid.TileRect(0).Width}x{grid.TileRect(0).Height}");
            Check(Math.Abs(grid.TileRect(0).Left - (QuickMenuView.Width - (TileGrid.SizeOf(TileGrid.Columns))) / 2) < 0.5, "the cells fill the panel from side to side", $"{grid.TileRect(0).Left}");
            Check(grid.AddRect.Width == TileGrid.Unit && grid.AddRect.Top > grid.TileRect(3).Top, "the «＋» cell stands after the cells, one square", $"{grid.AddRect}");
            grid.RightPress(grid.CenterOfTile(2));
            Check(menu.PopupOpen && RowOf(T("Шире")) >= 0 && RowOf(T("Убрать")) >= 0, "a right click on a cell offers its changes", $"popup={menu.PopupOpen}");
            grid.Press(grid.CenterOfPopupRow(RowOf(T("Шире"))));
            Check(!menu.PopupOpen && Math.Abs(grid.TileRect(2).Width - TileGrid.SizeOf(4)) < 0.5, "wider: the cell takes four squares at once", $"{grid.TileRect(2).Width}");
            grid.RightPress(grid.CenterOfTile(2));
            grid.Press(grid.CenterOfPopupRow(RowOf(T("Выше"))));
            Check(Math.Abs(grid.TileRect(2).Height - TileGrid.SizeOf(2)) < 0.5, "taller: the cell takes two squares in height", $"{grid.TileRect(2).Height}");
            Check(Math.Abs(grid.TileRect(3).Left - grid.TileRect(0).Left) < 0.5 && Math.Abs(grid.TileRect(3).Top - (grid.TileRect(0).Top + TileGrid.Unit + TileGrid.Gap)) < 0.5
                && Math.Abs(grid.TileRect(2).Left - (grid.TileRect(0).Left + 2 * (TileGrid.SizeOf(2) + TileGrid.Gap))) < 0.5,
                "the cells after the big one take the free squares beside it, in order", $"{grid.TileRect(3)} / {grid.TileRect(2)}");
            grid.RightPress(grid.CenterOfTile(2));
            grid.Press(grid.CenterOfPopupRow(RowOf(T("Убрать"))));
            Check(!menu.PopupOpen && grid.TileCount == 6 && _ctx.Settings.Read(s => (s.MenuCells ?? []).Count) == 6, "remove: the cell is gone from the menu and from the settings", $"cells={grid.TileCount}");
            grid.Press(grid.CenterOfAdd);
            Check(menu.PopupOpen && RowOf(T("Новая команда…")) >= 0, "the «＋» cell shows what can be added", $"popup={menu.PopupOpen}");
            grid.Press(grid.CenterOfPopupRow(0));
            Check(grid.TileCount == 7 && Math.Abs(grid.TileRect(6).Width - stdWidth) < 0.5 && grid.TileRect(6).Top >= grid.TileRect(5).Top, "a chosen work is added as a new standard cell", $"{grid.TileRect(6)}");
            grid.RightPress(grid.CenterOfTile(0));
            grid.Press(grid.CenterOfPopupRow(RowOf(T("Что делает…"))));
            Check(menu.PopupOpen && RowOf(T("Настройки")) >= 0, "what it does: the work of a cell can be chosen", $"popup={menu.PopupOpen}");
            grid.Press(grid.CenterOfPopupRow(RowOf(T("Настройки"))));
            Check(!menu.PopupOpen && grid.TileLabel(0) == T("Настройки") && QuickCells.ItemName(_ctx.Settings.Read(s => s.MenuCells ?? [])[0].Item) == T("Настройки"),
                "a standard cell does another work now and is named after it", $"{grid.TileLabel(0)}");
            grid.Press(new Point(5, 5));
            Check(menu.IsOpen && _ctx.Settings.Read(s => (s.MenuCells ?? []).Count) == 7, "a click on the margin of the menu changes nothing and closes nothing", $"cells={grid.TileCount}");

            await Press(MouseGesture.HoldDown);
            menu.ClickElsewhere(0, 0);
            await Task.Delay(500);
            Check(!menu.IsOpen, "a click elsewhere closes the menu");

            menu.Timeout = TimeSpan.FromMilliseconds(1500);
            await Press(MouseGesture.HoldDown, 300);
            Check(menu.IsOpen, "the menu opens once more");
            await Task.Delay(2200);
            Check(!menu.IsOpen, "the timeout closes the menu");
            Check(MenuProbe.WindowsOnScreen() == 0, "at the end no menu window is on the screen", $"{MenuProbe.WindowsOnScreen()}");

            report.Insert(0, $"quick menu router test: {report.Count(line => line.StartsWith("ok"))} held, {failed} failed");
            if (args.Contains("--out"))
                await File.WriteAllTextAsync(args[Array.IndexOf(args, "--out") + 1], string.Join(Environment.NewLine, report));
            AppLog.Info(string.Join(" | ", report));
            Environment.ExitCode = failed == 0 ? 0 : 1;
            Shutdown();
        }), DispatcherPriority.ApplicationIdle);
    }

    /// <summary>The real mouse as a microphone for other programs for a few seconds: the bridge runs with the real
    /// mouse and the real cable, a recorder listens on the cable's microphone, and the numbers go to --out.</summary>
    private void StartMicDemo(string[] args)
    {
        var index = Array.IndexOf(args, "--demo-vmic");
        var seconds = index + 1 < args.Length && int.TryParse(args[index + 1], out var n) ? n : 6;
        var outPath = args.Contains("--out") ? args[Array.IndexOf(args, "--out") + 1] : "";
        _ctx.Settings.Update(s => s.HasCompletedOnboarding = true, save: false);
        _ctx.Settings.Update(s => s.MouseMicForAppsDefault = false, save: false);      // the demo never changes the defaults
        Dispatcher.BeginInvoke(new Action(async () =>
        {
            var bridge = _ctx.MouseMic;
            bridge.Start();
            await Task.Delay(1500);
            var cable = bridge.Cable;
            var lines = new List<string>
            {
                $"mouse connected: {_ctx.Mouse.IsConnected}",
                $"cable: {(cable is null ? "none" : cable.Kind + " / " + cable.MicrophoneName)}",
            };
            var recorded = new MemoryStream();
            WasapiCapture? recorder = null;
            using var enumerator = OperatingSystem.IsWindows() ? new MMDeviceEnumerator() : null;
            MMDevice? microphone = cable is null ? null : enumerator?.GetDevice(cable.Capture.Id);
            if (microphone is not null)
            {
                recorder = new WasapiCapture(microphone);
                recorder.DataAvailable += (_, e) => recorded.Write(e.Buffer, 0, e.BytesRecorded);
                recorder.StartRecording();
            }
            var peakLevel = 0f;
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                peakLevel = Math.Max(peakLevel, bridge.Level);
                await Task.Delay(20);
            }
            recorder?.StopRecording();
            await Task.Delay(300);
            var bytes = recorded.ToArray();
            var format = recorder?.WaveFormat;
            double peak = 0, sum = 0;
            long count = 0;
            if (format is not null)
            {
                var frameSize = Math.Max(1, format.Channels * format.BitsPerSample / 8);
                for (var i = 0; i + frameSize <= bytes.Length; i += frameSize)
                {
                    var v = format.Encoding == WaveFormatEncoding.IeeeFloat ? BitConverter.ToSingle(bytes, i) : BitConverter.ToInt16(bytes, i) / 32768.0;
                    peak = Math.Max(peak, Math.Abs(v));
                    sum += v * v;
                    count++;
                }
            }
            lines.Add($"state: {bridge.State} - {bridge.StateText}");
            lines.Add($"frames from the mouse: {bridge.FramesIn}; peak level {peakLevel:F3}; cable underruns {bridge.Underruns}, dropped {bridge.DroppedBytes} B");
            lines.Add($"recorded from the microphone of the cable: {count} samples in {format}; peak {peak:F3}, rms {(count > 0 ? Math.Sqrt(sum / count) : 0):F4}");
            if (outPath.Length > 0)
                await File.WriteAllTextAsync(outPath, string.Join(Environment.NewLine, lines));
            AppLog.Info("DEMO vmic: " + string.Join(" | ", lines));
            microphone?.Dispose();
            recorder?.Dispose();
            bridge.Dispose();
            Shutdown();
        }), DispatcherPriority.ApplicationIdle);
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLog.Error("unhandled", e.Exception);
        // Never a cascade of boxes: at most one per minute, the rest only goes to the log.
        // And a copy of the checks or of the pictures shows no box at all (ProbeCopy): the user sees every window, and the box
        // stops the copy until somebody presses it — on 2026-12-19 at 15:10 one stood on the user's screen for 38 seconds.
        if (!AiMouseDictation.Core.Storage.ProbeCopy.IsQuiet(Environment.GetCommandLineArgs()) && DateTime.UtcNow - _lastErrorBox > TimeSpan.FromMinutes(1))
        {
            _lastErrorBox = DateTime.UtcNow;
            MessageBox.Show(T("Произошла ошибка: ") + e.Exception.Message + Environment.NewLine + T("Подробности в журнале: ") + _ctx?.Paths.LogFile,
                T("Диктовка AiMouse"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
        e.Handled = true;
    }

    private void BuildTrayMenu(AppContext ctx)
    {
        var menu = new ContextMenu();
        _statusItem = new MenuItem { IsEnabled = false };
        menu.Items.Add(_statusItem);
        _updateItem = new MenuItem
        {
            Header = T("Обновить…"),
            Visibility = Visibility.Collapsed,
            FontWeight = FontWeights.SemiBold,
            Command = new RelayCommand(() => ctx.OpenPage("about")),
        };
        menu.Items.Add(_updateItem);
        menu.Items.Add(new Separator());
        _handsFreeItem = new MenuItem { Header = T("Диктовка без рук"), Command = new RelayCommand(() => ctx.Coordinator.ToggleHandsFree()) };
        menu.Items.Add(_handsFreeItem);
        // The mouse as a microphone for other programs: on/off in one click, the state in the header of the item.
        _mouseMicItem = new MenuItem { IsCheckable = true, Command = new RelayCommand(() => ctx.MouseMic.SetEnabled(!ctx.MouseMic.Enabled)) };
        menu.Items.Add(_mouseMicItem);
        _installMicItem = new MenuItem { Header = T("Установить микрофон VB-CABLE…"), Command = new RelayCommand(() => ctx.OpenPage("mic4apps")) };
        menu.Items.Add(_installMicItem);
        menu.Items.Add(new MenuItem { Header = T("Вставить последнюю фразу"), Command = new RelayCommand(() => _ = ctx.Coordinator.PasteLastAsync()) });
        menu.Items.Add(new MenuItem { Header = T("История…"), Command = new RelayCommand(() => ctx.OpenPage("history")) });
        menu.Items.Add(new MenuItem { Header = T("Последние фразы…"), Command = new RelayCommand(OpenQuickMenu) });
        menu.Items.Add(new Separator());
        var language = new MenuItem { Header = T("Язык") };
        _languageItems.Clear();
        var place = 0;
        foreach (var code in MicLinkOptions.LanguagesInUserOrder)
        {
            if (place++ == 3)
                language.Items.Add(new Separator());             // the three most used, then all the other languages of the model
            var item = new MenuItem { Header = T(MicLinkOptions.LanguageName(code)), IsCheckable = true, Command = new RelayCommand(() => SetLanguage(code)) };
            ToolTipService.SetShowOnDisabled(item, true);
            _languageItems[code] = item;
            language.Items.Add(item);
        }
        menu.Items.Add(language);
        menu.Items.Add(BuildMicrophoneMenu(ctx));
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = T("Мышь и кнопки…"), Command = new RelayCommand(() => ctx.OpenPage("mouse")) });
        menu.Items.Add(new MenuItem { Header = T("Мастер настройки…"), Command = new RelayCommand(ctx.ShowOnboarding) });
        menu.Items.Add(new MenuItem { Header = T("Настройки…"), Command = new RelayCommand(() => ctx.OpenPage("general")) });
        menu.Items.Add(new MenuItem { Header = T("О программе"), Command = new RelayCommand(() => ctx.OpenPage("about")) });
        menu.Items.Add(new Separator());
        _autostartItem = new MenuItem
        {
            Header = T("Запускать с Windows"),
            IsCheckable = true,
            Command = new RelayCommand(() =>
            {
                var enable = !Autostart.IsEnabled;
                Autostart.Set(enable);
                ctx.Settings.Update(s => s.LaunchAtStartup = enable, save: true, nameof(AppSettings.LaunchAtStartup));
                RefreshStatus();
            }),
        };
        menu.Items.Add(_autostartItem);
        menu.Items.Add(new MenuItem { Header = T("Выход"), Command = new RelayCommand(ExitApp) });
        menu.Opened += (_, _) => RefreshStatus();
        if (ctx.Tray.Icon is { } trayIcon)                           // a screenshot or probe copy makes no icon (TrayIconService)
        {
            trayIcon.ContextMenu = menu;
            trayIcon.MenuActivation = PopupActivationMode.All;      // left or right click opens the menu (as Jot's status item)
        }
        RefreshStatus();
    }

    /// <summary>Tray «Микрофон» submenu (rebuilt on every open): one item per computer input device.
    /// Selecting one switches the audio source to the computer microphone and pins the device.</summary>
    private MenuItem BuildMicrophoneMenu(AppContext ctx)
    {
        var microphone = new MenuItem { Header = T("Микрофон") };
        microphone.SubmenuOpened += (_, _) =>
        {
            microphone.Items.Clear();
            List<SystemMicrophoneCapture.DeviceInfo> devices;
            try
            {
                devices = SystemMicrophoneCapture.ListDevices();
            }
            catch (Exception e)
            {
                AppLog.Warn("microphone list: " + e.Message);
                devices = [];
            }
            if (devices.Count == 0)
                microphone.Items.Add(new MenuItem { Header = T("Микрофоны не найдены"), IsEnabled = false });
            var source = ctx.Settings.Read(s => s.AudioSource);
            var pinned = ctx.Settings.Read(s => s.SystemMicrophoneId);
            foreach (var device in devices)
            {
                var current = source == AudioSource.SystemMic && (pinned == device.Id || (pinned is null && device.IsDefault));
                var item = new MenuItem
                {
                    Header = device.Name,
                    IsCheckable = true,
                    IsChecked = current,
                    Command = new RelayCommand(() => ctx.Settings.Update(s =>
                    {
                        s.SystemMicrophoneId = device.Id;
                        s.AudioSource = AudioSource.SystemMic;
                    }, save: true, nameof(AppSettings.SystemMicrophoneId)))
                };
                microphone.Items.Add(item);
            }
            microphone.Items.Add(new Separator());
            microphone.Items.Add(new MenuItem
            {
                Header = T("Микрофон мыши AiMouse"),
                IsCheckable = true,
                IsChecked = source == AudioSource.MouseMic,
                Command = new RelayCommand(() => ctx.Settings.Update(s => s.AudioSource = AudioSource.MouseMic, save: true, nameof(AppSettings.AudioSource))),
            });
            microphone.Items.Add(new MenuItem { Header = T("Выбирает микрофон для приложения"), IsEnabled = false });
        };
        return microphone;
    }

    private MenuItem _updateItem = null!;
    private int _onboardingStartStep;

    /// <summary>A newer release appeared: a balloon once, a tray item, and the About page card.</summary>
    private void OnUpdatesChanged(UpdateCoordinator updates)
    {
        if (_updateItem is not null)
        {
            var available = updates.Status == UpdateStatus.Available && updates.Release is not null;
            _updateItem.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
            if (available)
                _updateItem.Header = T("Обновить до версии {0}…", updates.Release!.Version);
        }
        if (updates.Status == UpdateStatus.Available && updates.Release is not null && !updates.Announced)
        {
            updates.Announced = true;
            try
            {
                _ctx.Tray.Icon?.ShowBalloonTip(T("Диктовка AiMouse — версия {0}", updates.Release.Version),
                    T("Доступно обновление. Скачать и установить: «О программе» → «Скачать и обновить»."), BalloonIcon.Info);
            }
            catch (Exception e)
            {
                AppLog.Warn("balloon: " + e.Message);
            }
        }
    }

    private void CoordinatorNotice(RetryReport report)
    {
        if (report.Ready == 1)
            _ctx.Coordinator.RaiseNotice(T("Записанная диктовка распознана — она в истории"), TimeSpan.FromSeconds(4), NoticeSound.Success);
        else if (report.Ready > 1)
            _ctx.Coordinator.RaiseNotice(T("Распознаны {0} отложенные записи — они в истории", report.Ready), TimeSpan.FromSeconds(4), NoticeSound.Success);
        else if (report.Stopped == RetryStop.Blocked)
            _ctx.Coordinator.RaiseNotice(T("Записи ждут — исправьте ключ API в настройках"), TimeSpan.FromSeconds(5));
    }

    /// <summary>The files and the sources of the local model as a check names them — a file of JSON written by the check: small
    /// files, given by a server on this computer. Null in every other run.</summary>
    private static (AiMouseDictation.Core.Engines.Local.LocalModelFile[] Parts, string[] Hosts)? TestModel(string? manifest)
    {
        if (manifest is null || !File.Exists(manifest))
            return null;
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(manifest));
        var hosts = doc.RootElement.GetProperty("hosts").EnumerateArray().Select(host => host.GetString()!).ToArray();
        var parts = doc.RootElement.GetProperty("files").EnumerateArray().Select(file => new AiMouseDictation.Core.Engines.Local.LocalModelFile(
            file.GetProperty("file").GetString()!, file.GetProperty("size").GetInt64(), file.GetProperty("sha256").GetString()!,
            file.GetProperty("repo").GetString()!, file.GetProperty("revision").GetString()!)).ToArray();
        return (parts, hosts);
    }

    /// <summary>When a local engine is chosen, and at every change of its model while it is: a model that is in place comes
    /// into memory before the first dictation, and the records that waited for it are recognized. The installation is not begun
    /// here: that of Parakeet begins only by the button on the page «Dictation» (0.1.25 — the user asked for a process under
    /// their own control), and the page says what to press when the model is not there; that of TinyASR is the work of
    /// <see cref="AiMouseDictation.Core.Engines.Local.TinyAsrSwitch"/>.</summary>
    private static void LocalModelChanged(EngineFactory engines, SettingsStore settings, RetryQueue retry)
    {
        if (engines.LocalOf(settings.Read(s => s.Provider)) is not { Model.IsReady: true } local)
            return;
        local.WarmInBackground();
        _ = retry.DrainAsync(CancellationToken.None);
    }

    /// <summary>Recovers sessions interrupted by a crash, then starts the retry queue (as Jot does at launch).</summary>
    private async Task StartupRecoveryAsync(RetryQueue retry)
    {
        try
        {
            var recovered = await RecoveryScanner.ScanAsync(_ctx.History, _ctx.Paths, _ctx.Engines.Create, () => _ctx.Dictionary.SanitizedVocabulary());
            if (recovered is not null)
                _ctx.Coordinator.RaiseNotice(T("Ваша последняя диктовка восстановлена — она в истории"), TimeSpan.FromSeconds(4), NoticeSound.Success);
            retry.Start();
        }
        catch (Exception e)
        {
            AppLog.Warn("recovery: " + e.Message);
        }
    }

    private void SetLanguage(string language)
    {
        _ctx.Settings.Update(s => s.MicLinkLanguage = language, save: true, nameof(AppSettings.MicLinkLanguage));
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        if (_statusItem is null)
            return;
        _statusItem.Header = _ctx.StatusLine;
        var recording = _ctx.Coordinator.State.Kind is DictationStateKind.Warming or DictationStateKind.Recording;
        _handsFreeItem.Header = recording ? T("Остановить и вставить текст") : T("Диктовка без рук");
        // The mouse as a microphone for other programs: checked = on; the state in the header.
        var mic = _ctx.MouseMic;
        _mouseMicItem.IsChecked = mic.Enabled;
        _mouseMicItem.Header = mic.Enabled ? T("Мышь — микрофон для программ") + " · " + mic.ShortText : T("Мышь — микрофон для программ");
        _installMicItem.Visibility = mic.Cable?.IsVbCable == true ? Visibility.Collapsed : Visibility.Visible;
        var language = _ctx.Settings.Read(s => s.MicLinkLanguage);
        var provider = _ctx.Settings.Read(s => s.Provider);
        foreach (var (code, item) in _languageItems)
        {
            item.IsChecked = code == language;
            // TinyASR has three languages: the others can be chosen with another engine.
            item.IsEnabled = provider != TranscriptionProvider.TinyAsr || AiMouseDictation.Core.Engines.Local.TinyAsrLanguages.Of(code) is not null;
            item.ToolTip = item.IsEnabled ? null : T("TinyASR понимает русский, английский и украинский");
        }
        _autostartItem.IsChecked = Autostart.IsEnabled;
        // A test copy keeps its label: with the normal text two identical icons sat in the tray (the user's and mine).
        // The engine that works now is in the hint of the tray too: one more place to see that the choice took effect.
        _ctx.Tray.ToolTip = _ctx.Tray.TestMode
            ? T("Диктовка AiMouse {0} — тестовая копия", UpdateService.RunningVersion)
            : T("Диктовка AiMouse {0} — {1}", UpdateService.RunningVersion, provider.IsLocal()
                ? T("на этом компьютере")
                : T(MicLinkOptions.LanguageName(language)));
    }

    private async void ExitApp()
    {
        _allowExit = true;
        try
        {
            await _ctx.Coordinator.DisposeAsync();
        }
        catch (Exception e)
        {
            AppLog.Warn("exit: " + e.Message);
        }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _ctx?.Tray.Dispose();
            _ctx?.MouseMic.Dispose();       // closes the microphone of the mouse and gives the default microphone back
            _ctx?.Mouse.Dispose();
            _keyboardHook?.Dispose();
            _quickMenu?.Close();
            _microphoneWatcher?.Dispose();
            (_ctx?.Foreground as ForegroundTracker)?.Dispose();
            _main?.Close();
        }
        catch (Exception ex)
        {
            AppLog.Error("exit", ex);
        }
        SingleInstance.Release();
        base.OnExit(e);
    }
}
