using AiMouseDictation.Core.Input;
using System.Diagnostics;
using System.IO;
using AiMouseDictation.App.Design;
using AiMouseDictation.Core;
using AiMouseDictation.Core.Dictionary;
using System.Windows;
using System.Windows.Controls;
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
using AiMouseDictation.Core.History;
using AiMouseDictation.Core.Input;
using AiMouseDictation.Core.Mouse;
using AiMouseDictation.Core.Platform;
using AiMouseDictation.Core.Sessions;
using AiMouseDictation.Core.Storage;
using Hardcodet.Wpf.TaskbarNotification;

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
    private MenuItem _statusItem = null!;
    private MenuItem _handsFreeItem = null!;
    private MenuItem _ruItem = null!;
    private MenuItem _enItem = null!;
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

        var paths = new AppPaths();
        AppLog.Init(paths.LogFile);
        AppLog.Info($"start {Environment.ProcessPath} ({string.Join(' ', args)})");
        paths.SoundsDir = ResolveSoundsDir();
        UnpackSounds(paths.SoundsDir);

        // `--quit` (the setup, scripts): ask the running copy to exit and wait for it. Exit code 0 when it listened.
        if (args.Contains("--quit"))
        {
            var signalled = SingleInstance.QuitRunning();
            var name = Path.GetFileNameWithoutExtension(Environment.ProcessPath);
            for (var i = 0; signalled && i < 50 && Process.GetProcessesByName(name).Any(p => p.Id != Environment.ProcessId); i++)   // only copies that listen are waited for
                Thread.Sleep(200);
            AppLog.Info($"quit requested: {(signalled ? "the running copy was asked to exit" : "no running copy that listens (older than 0.1.9)")}");
            Environment.Exit(signalled ? 0 : 1);           // nothing has been created yet at this point
        }

        var demoRun = args.Any(a => a.StartsWith("--demo", StringComparison.Ordinal) || a == "--gallery" || a.StartsWith("--settings", StringComparison.Ordinal));
        if (!SingleInstance.TryAcquire(demoRun ? $@"Local\AiMouseDictation.Tray.Test.{Environment.ProcessId}" : null))
        {
            // Started again while already running: open the window of the running copy instead of adding a second icon.
            if (!SingleInstance.ActivateRunning())
                MessageBox.Show("Диктовка AiMouse уже запущена — её значок есть в трее.", "Диктовка AiMouse", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        Theme.Initialize();
        var settings = new SettingsStore(paths.SettingsFile);
        var history = new HistoryStore(paths);
        history.Load();
        var purged = history.PurgeAudio(settings.Read(s => s.AudioRetentionDays));
        if (purged > 0)
            AppLog.Info($"retention: removed {purged} audio files");

        var tracker = new ForegroundTracker();
        tracker.Install();
        var insertion = new InsertionCoordinator(() => settings.Read(s => s.Insertion));
        var hub = new MouseHub();
        var engines = new EngineFactory(settings, paths);
        var dictionary = new DictionaryStore(paths.DictionaryFile);
        var formatter = engines.CreateFormatter(dictionary);
        var coordinator = new DictationCoordinator(new CoordinatorServices(
            settings, hub, engines.Create, insertion, tracker, paths, history,
            SystemMicrophoneFactory: () => _demoPcm is { } demo
                ? new WavPcmCapture(demo)
                : new SystemMicrophoneCapture(settings.Read(s => s.SystemMicrophoneId)),
            Vocabulary: () => dictionary.SanitizedVocabulary(),
            Formatter: formatter));
        // Long press on the Search button: the quick menu with the latest phrases.
        var handler = new MouseActionHandler(coordinator, insertion, () => Dispatcher.BeginInvoke(new Action(OpenQuickMenu)));
        var router = new MouseActionRouter((key, gesture) => settings.Read(s => s.Buttons).Resolve(key, gesture), handler.Handle)
        {
            DoubleClickMs = settings.Read(s => s.DoubleClickMs),
            TestMode = settings.Read(s => s.ButtonTestMode),
        };
        hub.ButtonReceived += router.OnButton;
        if (demoRun)
            router.TestMode = true;        // a demo/test instance shares the mouse with the real app: report buttons, never act

        // Keyboard hotkey (off by default): the grammar feeds the same coordinator as the mouse buttons.
        var hotkey = new HotkeyProcessor(() => DateTimeOffset.Now, (action, delay) => Task.Delay(delay).ContinueWith(_ => action(), TaskScheduler.Default),
            () => settings.Read(s => s.DoubleTapLock));
        hotkey.Intent += intent =>
        {
            if (intent == HotkeyIntent.Begin && !coordinator.Handle(intent))
                hotkey.Reset();
            else
                coordinator.Handle(intent);
        };
        var keyboardHook = new KeyboardHook(hotkey,
            () => settings.Read(s => s.KeyboardHotkeyEnabled) ? HotkeyKeys.VirtualKey(settings.Read(s => s.HotkeyKey)) : (ushort)0,
            () => coordinator.State,
            _ => coordinator.Handle(HotkeyIntent.Cancel));
        keyboardHook.Install();
        _keyboardHook = keyboardHook;

        // Computer microphone: the default device may change while recording (the session keeps going).
        var microphoneWatcher = new SystemMicrophoneCapture.DefaultDeviceWatcher();
        microphoneWatcher.DefaultChanged += name => coordinator.RaiseNotice("Микрофон сменился — запись продолжается", TimeSpan.FromSeconds(3));
        _microphoneWatcher = microphoneWatcher;
        var sounds = new EarconPlayer(paths.SoundsDir, () => settings.Read(s => s.SoundsEnabled));
        var pill = new PillController(coordinator, settings, sounds);
        var pillWindow = new PillWindow(pill.Model);
        pill.Attach(pillWindow);
        pillWindow.TargetWindow = () => tracker.LastUserWindow;
        var tray = new TrayIconService { TestMode = demoRun };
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
        keyboardHook.MenuOpen = () => quickMenu.IsOpen;
        keyboardHook.MenuKey = quickMenu.HandleKey;
        var ctx = new AppContext(paths, settings, history, hub, router, coordinator, insertion, tracker, pill, tray, sounds, engines, dictionary, retry, updates);
        _ctx = ctx;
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
            _onboarding = new OnboardingWindow(ctx);
            _onboarding.Closed += (_, _) => _onboarding = null;
            _onboarding.Show();
            _onboarding.Activate();
        });

        BuildTrayMenu(ctx);
        formatter.AutoDegraded += () => coordinator.RaiseNotice("Подстройка тона выключена — вторая модель стала ошибаться. Умное распознавание продолжает работать.", TimeSpan.FromSeconds(5));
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
            pill.SettingsChanged(name);
            RefreshStatus();
        });
        coordinator.StateChanged += (_, state) => Dispatcher.BeginInvoke(() =>
        {
            if (state.Kind == DictationStateKind.Warming)
                quickMenu.Close();               // a new dictation dismisses the menu
            RefreshStatus();
        });

        if (args.Contains("--gallery"))
        {
            _ = new Gallery(ctx).RunAsync();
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
            StartQuickMenuDemo(args);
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
        pill.Start();
        RefreshStatus();
        _ = StartupRecoveryAsync(retry);
        var retention = new DispatcherTimer { Interval = TimeSpan.FromHours(6) };
        retention.Tick += (_, _) => history.PurgeAudio(settings.Read(s => s.AudioRetentionDays));
        retention.Start();
        // Update check: shortly after launch, then every 6 hours. Nothing is downloaded without the user's click.
        var updateTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(6) };
        updateTimer.Tick += (_, _) => _ = updates.CheckAsync(automatic: true);
        updateTimer.Start();
        _ = Task.Delay(TimeSpan.FromSeconds(20)).ContinueWith(_ => updates.CheckAsync(automatic: true), TaskScheduler.Default);
        if (!settings.Read(s => s.HasCompletedOnboarding) || args.Contains("--onboarding"))
            ctx.ShowOnboarding();
        else if (args.Contains("--settings"))
        {
            var page = Array.IndexOf(args, "--settings");
            ctx.OpenPage(page + 1 < args.Length && !args[page + 1].StartsWith("--") ? args[page + 1] : "general");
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
            return "только что";
        if (ago.TotalMinutes < 60)
            return $"{(int)ago.TotalMinutes} мин";
        if (moment.Date == DateTimeOffset.Now.Date)
            return moment.ToString("HH:mm");
        if (moment.Date == DateTimeOffset.Now.Date.AddDays(-1))
            return "вчера " + moment.ToString("HH:mm");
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
                list.Add(new QuickMenuEntry(Shorten(clip), clip, "буфер обмена"));
        }
        catch (Exception e)
        {
            AppLog.Warn("quick menu entries: " + e.Message);
        }
        return list;
    }

    private void OpenQuickMenu()
    {
        try
        {
            _quickMenu?.Show(QuickEntries());
        }
        catch (Exception e)
        {
            AppLog.Error("quick menu", e);
        }
    }

    /// <summary>Shows the quick menu with the real history (sample lines when there is none); with --pick N chooses an entry
    /// and writes the inserted text to --out. Nothing is inserted into real windows.</summary>
    private void StartQuickMenuDemo(string[] args)
    {
        _ctx.Settings.Update(s => s.HasCompletedOnboarding = true, save: false);
        var written = new TaskCompletionSource<string>();
        _quickMenu!.InsertOverride = (text, _) =>
        {
            written.TrySetResult(text);
            return InsertOutcome.Inserted;
        };
        Dispatcher.BeginInvoke(new Action(async () =>
        {
            // Sample lines only: the demo must not read the user's real history or clipboard.
            var entries = new List<QuickMenuEntry>
            {
                new("Во-первых, нарисованное сообщение почему-то не попало в строку", "Во-первых, нарисованное сообщение почему-то не попало в строку", "только что · ZCode"),
                new("Давай добавим функцию открыть красиво, там, где история запросов", "Давай добавим функцию открыть красиво, там, где история запросов", "3 мин · ZCode"),
                new("Создай на основе этого репозиторий в гитхабе. Сделай его, как форк изначального Jot", "Создай на основе этого репозиторий в гитхабе. Сделай его, как форк изначального Jot", "вчера 17:45 · msedge"),
                new("Проверь, пожалуйста, журнал", "Проверь, пожалуйста, журнал", "вчера 16:20 · Notepad"),
            };
            _quickMenu.Show(entries);
            if (args.Contains("--pick"))
            {
                var pick = int.TryParse(args[Array.IndexOf(args, "--pick") + 1], out var n) ? Math.Clamp(n, 1, entries.Count) : 1;
                await Task.Delay(1500);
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

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLog.Error("unhandled", e.Exception);
        // Never a cascade of boxes: at most one per minute, the rest only goes to the log.
        if (DateTime.UtcNow - _lastErrorBox > TimeSpan.FromMinutes(1))
        {
            _lastErrorBox = DateTime.UtcNow;
            MessageBox.Show("Произошла ошибка: " + e.Exception.Message + Environment.NewLine + "Подробности в журнале: " + _ctx?.Paths.LogFile,
                "Диктовка AiMouse", MessageBoxButton.OK, MessageBoxImage.Error);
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
            Header = "Обновить…",
            Visibility = Visibility.Collapsed,
            FontWeight = FontWeights.SemiBold,
            Command = new RelayCommand(() => ctx.OpenPage("about")),
        };
        menu.Items.Add(_updateItem);
        menu.Items.Add(new Separator());
        _handsFreeItem = new MenuItem { Header = "Диктовка без рук", Command = new RelayCommand(() => ctx.Coordinator.ToggleHandsFree()) };
        menu.Items.Add(_handsFreeItem);
        menu.Items.Add(new MenuItem { Header = "Вставить последнюю фразу", Command = new RelayCommand(() => _ = ctx.Coordinator.PasteLastAsync()) });
        menu.Items.Add(new MenuItem { Header = "История…", Command = new RelayCommand(() => ctx.OpenPage("history")) });
        menu.Items.Add(new MenuItem { Header = "Последние фразы…", Command = new RelayCommand(OpenQuickMenu) });
        menu.Items.Add(new Separator());
        var language = new MenuItem { Header = "Язык" };
        _ruItem = new MenuItem { Header = "Русский", IsCheckable = true, Command = new RelayCommand(() => SetLanguage("RU_RU")) };
        _enItem = new MenuItem { Header = "English", IsCheckable = true, Command = new RelayCommand(() => SetLanguage("EN_US")) };
        language.Items.Add(_ruItem);
        language.Items.Add(_enItem);
        menu.Items.Add(language);
        menu.Items.Add(BuildMicrophoneMenu(ctx));
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Мышь и кнопки…", Command = new RelayCommand(() => ctx.OpenPage("mouse")) });
        menu.Items.Add(new MenuItem { Header = "Мастер настройки…", Command = new RelayCommand(ctx.ShowOnboarding) });
        menu.Items.Add(new MenuItem { Header = "Настройки…", Command = new RelayCommand(() => ctx.OpenPage("general")) });
        menu.Items.Add(new MenuItem { Header = "О программе", Command = new RelayCommand(() => ctx.OpenPage("about")) });
        menu.Items.Add(new Separator());
        _autostartItem = new MenuItem
        {
            Header = "Запускать с Windows",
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
        menu.Items.Add(new MenuItem { Header = "Выход", Command = new RelayCommand(ExitApp) });
        menu.Opened += (_, _) => RefreshStatus();
        ctx.Tray.Icon.TrayBalloonTipClicked += (_, _) => ctx.OpenPage("about");
        ctx.Tray.Icon.ContextMenu = menu;
        ctx.Tray.Icon.MenuActivation = PopupActivationMode.All;      // left or right click opens the menu (as Jot's status item)
        RefreshStatus();
    }

    /// <summary>Tray «Микрофон» submenu (rebuilt on every open): one item per computer input device.
    /// Selecting one switches the audio source to the computer microphone and pins the device.</summary>
    private MenuItem BuildMicrophoneMenu(AppContext ctx)
    {
        var microphone = new MenuItem { Header = "Микрофон" };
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
                microphone.Items.Add(new MenuItem { Header = "Микрофоны не найдены", IsEnabled = false });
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
                Header = "Микрофон мыши AiMouse",
                IsCheckable = true,
                IsChecked = source == AudioSource.MouseMic,
                Command = new RelayCommand(() => ctx.Settings.Update(s => s.AudioSource = AudioSource.MouseMic, save: true, nameof(AppSettings.AudioSource))),
            });
            microphone.Items.Add(new MenuItem { Header = "Выбирает микрофон для приложения", IsEnabled = false });
        };
        return microphone;
    }

    private MenuItem _updateItem = null!;

    /// <summary>A newer release appeared: a balloon once, a tray item, and the About page card.</summary>
    private void OnUpdatesChanged(UpdateCoordinator updates)
    {
        if (_updateItem is not null)
        {
            var available = updates.Status == UpdateStatus.Available && updates.Release is not null;
            _updateItem.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
            if (available)
                _updateItem.Header = $"Обновить до версии {updates.Release!.Version}…";
        }
        if (updates.Status == UpdateStatus.Available && updates.Release is not null && !updates.Announced)
        {
            updates.Announced = true;
            try
            {
                _ctx.Tray.Icon.ShowBalloonTip($"Диктовка AiMouse — версия {updates.Release.Version}",
                    "Доступно обновление. Скачать и установить: «О программе» → «Скачать и обновить».", BalloonIcon.Info);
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
            _ctx.Coordinator.RaiseNotice("Записанная диктовка распознана — она в истории", TimeSpan.FromSeconds(4), NoticeSound.Success);
        else if (report.Ready > 1)
            _ctx.Coordinator.RaiseNotice($"Распознаны {report.Ready} отложенные записи — они в истории", TimeSpan.FromSeconds(4), NoticeSound.Success);
        else if (report.Stopped == RetryStop.Blocked)
            _ctx.Coordinator.RaiseNotice("Записи ждут — исправьте ключ API в настройках", TimeSpan.FromSeconds(5));
    }

    /// <summary>Recovers sessions interrupted by a crash, then starts the retry queue (as Jot does at launch).</summary>
    private async Task StartupRecoveryAsync(RetryQueue retry)
    {
        try
        {
            var recovered = await RecoveryScanner.ScanAsync(_ctx.History, _ctx.Paths, _ctx.Engines.Create, () => _ctx.Dictionary.SanitizedVocabulary());
            if (recovered is not null)
                _ctx.Coordinator.RaiseNotice("Ваша последняя диктовка восстановлена — она в истории", TimeSpan.FromSeconds(4), NoticeSound.Success);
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
        _handsFreeItem.Header = recording ? "Остановить и вставить текст" : "Диктовка без рук";
        var language = _ctx.Settings.Read(s => s.MicLinkLanguage);
        _ruItem.IsChecked = language == "RU_RU";
        _enItem.IsChecked = language == "EN_US";
        _autostartItem.IsChecked = Autostart.IsEnabled;
        // A test copy keeps its label: with the normal text two identical icons sat in the tray (the user's and mine).
        _ctx.Tray.ToolTip = _ctx.Tray.TestMode
            ? $"Диктовка AiMouse {UpdateService.RunningVersion} — тестовая копия"
            : $"Диктовка AiMouse {UpdateService.RunningVersion} — " + (language == "RU_RU" ? "русский" : language == "EN_US" ? "English" : "");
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
