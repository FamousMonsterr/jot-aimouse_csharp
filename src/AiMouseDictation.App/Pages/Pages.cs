using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AiMouseDictation.App.Design;
using AiMouseDictation.App.Platform;
using AiMouseDictation.Core;
using AiMouseDictation.Core.Audio;
using System.IO;
using System.Text;
using AiMouseDictation.Core.Dictionary;
using AiMouseDictation.Core.Engines.Deepgram;
using AiMouseDictation.Core.Engines.Local;
using AiMouseDictation.Core.Engines.MicLink;
using AiMouseDictation.Core.History;
using AiMouseDictation.Core.Input;
using AiMouseDictation.Core.Mouse;
using AiMouseDictation.Core.Platform;
using AiMouseDictation.App.Updates;
using AiMouseDictation.Core.Sessions;
using AiMouseDictation.Core.Updates;
using AiMouseDictation.Core.Storage;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.App.Pages;

/// <summary>Pages of the main window, built in code with Jot's tokens.</summary>
public static class Pages
{
    private static T S<T>(AppContext ctx, Func<AppSettings, T> getter) => ctx.Settings.Read(getter);

    private static void Set(AppContext ctx, Action<AppSettings> change, string name) => ctx.Settings.Update(change, save: true, name);

    public static UIElement Build(string page, AppContext ctx) => page switch
    {
        "history" => History(ctx),
        "dictionary" => Dictionary(ctx),
        "mouse" => Mouse(ctx),
        "mic4apps" => MicForApps(ctx),
        "dictation" => Dictation(ctx),
        "general" => General(ctx),
        "privacy" => Privacy(ctx),
        "keys" => Keys(ctx),
        _ => About(ctx),
    };

    // ---------------------------------------------------------------- history

    private static string Chip(SessionMeta m) => m.Status switch
    {
        SessionStatus.AwaitingChip => T("Готово к вставке"),
        SessionStatus.Cancelled => T("Отменено"),
        SessionStatus.Failed => T("Ошибка: ") + (m.ErrorCode ?? "?"),
        SessionStatus.QueuedForRetry => T("В очереди на распознавание"),
        SessionStatus.Recovered => T("Восстановлено"),
        SessionStatus.CopiedToClipboard => T("Скопировано"),
        SessionStatus.InsertedBlind => T("Вставлено без проверки"),
        SessionStatus.Inserted => T("Вставлено"),
        _ => "",
    };

    private static string StatusName(SessionStatus status) => status switch
    {
        SessionStatus.Inserted => T("Вставлено в окно"),
        SessionStatus.CopiedToClipboard => T("Скопировано в буфер обмена"),
        SessionStatus.InsertedBlind => T("Вставлено без проверки — текст и в буфере обмена"),
        SessionStatus.AwaitingChip => T("Готово к вставке"),
        SessionStatus.Recovered => T("Восстановлено — скопируйте текст"),
        SessionStatus.QueuedForRetry => T("В очереди — повторится автоматически"),
        SessionStatus.Cancelled => T("Отменено"),
        SessionStatus.Failed => T("Ошибка"),
        SessionStatus.Silent => T("Речь не обнаружена"),
        _ => status.ToString(),
    };

    private static UIElement History(AppContext ctx)
    {
        var stats = ctx.History.Stats();
        var statLine = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var brush in new[] { "Brush.Quad0", "Brush.Quad1", "Brush.Quad2", "Brush.Quad3" })
        {
            var swatch = new System.Windows.Shapes.Rectangle { Width = 12, Height = 4, RadiusX = 2, RadiusY = 2, Margin = new Thickness(0, 0, JotUI.Xxs, 0) };
            swatch.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, brush);
            statLine.Children.Add(swatch);
        }
        var perMinute = stats.AvgWordsPerMinute > 0 ? T("{0:0} слов в минуту", stats.AvgWordsPerMinute) : "—";
        statLine.Children.Add(Ui.Text($"  {Count(stats.TotalWords, "слово", "слова", "слов", "word", "words")} · {Count(stats.Dictations, "диктовка", "диктовки", "диктовок", "dictation", "dictations")} · {perMinute}", JotUI.Label));
        statLine.VerticalAlignment = VerticalAlignment.Center;
        statLine.Margin = new Thickness(0, 0, 0, JotUI.S);

        var search = Ui.TextBox("", _ => { }, 340);
        search.ToolTip = T("Поиск по тексту и приложениям");
        search.HorizontalAlignment = HorizontalAlignment.Left;
        search.Margin = new Thickness(0, 0, 0, JotUI.Xs);
        var list = Ui.List(300);
        list.SelectionMode = SelectionMode.Single;
        var detail = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Height = 150,
            FontSize = JotUI.BodyLarge,
            Padding = new Thickness(JotUI.S),
            Margin = new Thickness(0, JotUI.M, 0, JotUI.Xs),
            Text = T("Выберите запись, чтобы увидеть её целиком."),
        };
        SessionMeta? selected = null;
        var audioPath = "";
        var player = new MediaPlayer();
        var playButton = Ui.Button(T("Воспроизвести звук"), () =>
        {
            if (audioPath.Length == 0 || !File.Exists(audioPath))
                return;
            try
            {
                player.Open(new Uri(audioPath));
                player.Play();
            }
            catch (Exception e)
            {
                AiMouseDictation.Core.AppLog.Warn("play: " + e.Message);
            }
        });
        void Show(SessionMeta m)
        {
            selected = m;
            player.Stop();
            audioPath = m.Folder is null ? "" : ctx.Paths.AudioPath(m.Folder);
            var lines = new List<string> { m.DisplayText };
            if (m.CleanedTranscript is not null && m.RawTranscript is not null && m.CleanedTranscript != m.RawTranscript)
            {
                lines.Add("");
                lines.Add(T("Исходный текст: ") + m.RawTranscript);
            }
            lines.Add("");
            lines.Add(T("Куда: ") + (m.TargetAppId ?? "?") + " — " + (m.TargetAppName ?? ""));
            if (m.AudioDurationSeconds is { } d)
                lines.Add(T("Длительность: {0:0.0} с", d));
            if (m.PipelineSeconds is { } p)
                lines.Add(T("Обработка: {0:0.00} с", p));
            lines.Add(T("Статус: ") + StatusName(m.Status));
            if (m.ErrorMessage is not null)
                lines.Add(T("Подробности: ") + (m.ErrorMessage.Length > 160 ? m.ErrorMessage[..160] : m.ErrorMessage));
            if (m.ModelId is { } model)
                lines.Add(T("Модель: ") + (model == LocalService.Id ? T("Parakeet v3 — на этом компьютере") : model));
            lines.Add(audioPath.Length > 0 && File.Exists(audioPath) ? T("Звук записи сохранён.") : T("Звук записи удалён по сроку хранения или не записывался."));
            playButton.IsEnabled = audioPath.Length > 0 && File.Exists(audioPath);
            detail.Text = string.Join(Environment.NewLine, lines);
        }
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is ListBoxItem { Tag: SessionMeta m })
                Show(m);
        };
        var buttons = Ui.Horizontal(
            Ui.Button(T("Вставить снова"), () => { if (selected is not null) ctx.Insertion.InsertIntoForeground(selected.DisplayText); }),
            Ui.Button(T("Копировать"), () => { if (selected is not null) System.Windows.Clipboard.SetText(selected.DisplayText); }),
            playButton,
            Ui.Button(T("Стоп"), () => player.Stop()),
            Ui.Button(T("Повторить распознавание"), () =>
            {
                if (selected is not null)
                    _ = ctx.Retry.RetryAsync(selected, CancellationToken.None);
            }),
            Ui.Button(T("Удалить"), () => { if (selected is not null) ctx.History.Discard(selected.Id); }),
            Ui.Button(T("Удалить всю историю"), () => ctx.History.DeleteAll()));
        var stack = Ui.Stack(statLine, search, list, detail, buttons);
        stack.Unloaded += (_, _) => player.Stop();
        void Refresh()
        {
            var query = search.Text;
            var rows = ctx.History.Query(query);
            list.Items.Clear();
            foreach (var m in rows)
            {
                var text = m.DisplayText;
                if (text.Length > 110)
                    text = text[..110] + "…";
                var app = string.IsNullOrEmpty(m.TargetAppId) ? "—" : m.TargetAppId;
                var meta = app + " · ";
                if (m.AudioDurationSeconds is { } seconds)
                    meta += seconds.ToString("0") + T(" с · ");
                meta += m.StartedAt.ToString("HH:mm");
                var chip = Chip(m);
                if (chip.Length > 0)
                    meta += " · " + chip;
                var panel = new StackPanel { Margin = new Thickness(2) };
                panel.Children.Add(Ui.Text(text.Length > 0 ? text : Chip(m), JotUI.Body));
                var second = Ui.Text(meta, JotUI.Label);
                second.SetResourceReference(TextBlock.ForegroundProperty, "Brush.OnSurfaceVariant");
                panel.Children.Add(second);
                list.Items.Add(new ListBoxItem { Content = panel, Tag = m });
            }
            if (rows.Count == 0)
                list.Items.Add(new ListBoxItem { Content = Ui.Text(T("Пока ничего нет — зажмите голосовую кнопку и скажите что-нибудь."), JotUI.Body), IsEnabled = false });
        }
        search.TextChanged += (_, _) => Refresh();
        // The coordinator writes history from its own thread: the page refreshes on the UI thread.
        void RefreshOnUi() => Application.Current.Dispatcher.BeginInvoke(Refresh);
        ctx.History.Changed += RefreshOnUi;
        stack.Unloaded += (_, _) => ctx.History.Changed -= RefreshOnUi;
        Refresh();
        return Ui.Page(T("История"), stack);
    }

    // ---------------------------------------------------------------- dictionary

    private static UIElement Dictionary(AppContext ctx)
    {
        var store = ctx.Dictionary;
        var search = Ui.TextBox("", _ => { }, 320);
        search.ToolTip = T("Поиск по термину или написанию");
        search.HorizontalAlignment = HorizontalAlignment.Left;
        var list = Ui.List(300);
        var term = Ui.TextBox("", _ => { }, 280);
        var misspelling = Ui.TextBox("", _ => { }, 280);
        var status = Ui.Text("", JotUI.Label, wrap: true);
        DictionaryEntry? selected = null;
        list.SelectionChanged += (_, _) => selected = (list.SelectedItem as ListBoxItem)?.Tag as DictionaryEntry;
        var add = Ui.Button(T("Добавить"), () =>
        {
            var entry = store.Add(term.Text, misspelling.Text);
            status.Text = entry is null ? T("Не добавлено: термин пустой, длиннее 60 знаков или уже есть в словаре.") : T("Добавлено: ") + entry.Term;
            if (entry is not null)
            {
                term.Text = "";
                misspelling.Text = "";
            }
        }, primary: true);
        var buttons = Ui.Horizontal(
            Ui.Button(T("Звёздочный: вкл/выкл"), () => { if (selected is not null) store.SetStarred(selected.Id, !selected.Starred); }),
            Ui.Button(T("Удалить"), () => { if (selected is not null) store.Remove(selected.Id); }),
            Ui.Button(T("Экспорт CSV"), () =>
            {
                var dialog = new Microsoft.Win32.SaveFileDialog { FileName = "dictionary.csv", Filter = "CSV|*.csv" };
                if (dialog.ShowDialog() == true)
                {
                    File.WriteAllText(dialog.FileName, store.ExportCsv(), Encoding.UTF8);
                    status.Text = T("Экспортировано: ") + dialog.FileName;
                }
            }),
            Ui.Button(T("Импорт CSV"), () =>
            {
                var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "CSV|*.csv" };
                if (dialog.ShowDialog() == true)
                {
                    var added = store.ImportCsv(File.ReadAllText(dialog.FileName, Encoding.UTF8));
                    status.Text = T("Импортировано записей: ") + added;
                }
            }));
        var stack = Ui.Stack(
            Ui.Card(T("Что это"),
                Ui.Text(T("Термин — как писать правильно. «Слышит как» — как распознаватель часто искажает этот термин; после каждой диктовки такое написание исправляется автоматически."), JotUI.Body, wrap: true),
                Ui.Text(T("Подсказки уходят Deepgram (до 40 терминов) и Gemini (до 100). Облако MicLink подсказок не принимает, но правила «слышит как» работают и с ним."), JotUI.Body, wrap: true)),
            Ui.Card(T("Новая запись"), Ui.Horizontal(Ui.Text(T("Термин")), term, Ui.Text(T("Слышит как")), misspelling, add)),
            Ui.Card(T("Записи"), search, list, buttons, Ui.Subtitle(T("Звёздочные термины уходят распознавателю первыми.")), status));

        void Refresh()
        {
            var query = search.Text.Trim();
            list.Items.Clear();
            var entries = store.All.Where(e => query.Length == 0 ||
                e.Term.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (e.Misspelling?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();
            foreach (var entry in entries)
            {
                var panel = new StackPanel { Orientation = Orientation.Horizontal };
                panel.Children.Add(Ui.Text(entry.Starred ? "★ " : "☆  ", JotUI.Body, FontWeights.Bold));
                panel.Children.Add(Ui.Text(entry.Term, JotUI.Body, FontWeights.Medium));
                if (!string.IsNullOrWhiteSpace(entry.Misspelling))
                {
                    var heard = Ui.Text(T("   слышит как «{0}»", entry.Misspelling), JotUI.Label);
                    heard.SetResourceReference(TextBlock.ForegroundProperty, "Brush.OnSurfaceVariant");
                    panel.Children.Add(heard);
                }
                list.Items.Add(new ListBoxItem { Content = panel, Tag = entry });
            }
            if (entries.Count == 0)
                list.Items.Add(new ListBoxItem { Content = Ui.Text(T("Словарь пуст. Добавьте имена, термины и сокращения, которые должны писаться точно."), JotUI.Body), IsEnabled = false });
        }
        search.TextChanged += (_, _) => Refresh();
        void RefreshOnUi() => Application.Current.Dispatcher.BeginInvoke(Refresh);
        store.Changed += RefreshOnUi;
        stack.Unloaded += (_, _) => store.Changed -= RefreshOnUi;
        Refresh();
        return Ui.Page(T("Словарь"), stack, Ui.Subtitle(T("Имена и термины, которые должны писаться точно.")));
    }

    // ---------------------------------------------------------------- mouse

    private static UIElement Mouse(AppContext ctx)
    {
        var status = Ui.Text("", JotUI.Body);
        var sub = Ui.Text("", JotUI.Label, wrap: true);
        var mouseCard = Ui.Card(T("Мышь"), status, sub);
        string TransportName(MouseTransport t) => t switch { MouseTransport.Dongle => T("USB-приёмник"), MouseTransport.Bluetooth => "Bluetooth", _ => "" };
        string SourceName(AudioSource source) => source == AudioSource.SystemMic ? T("Микрофон компьютера") : T("Микрофон мыши");
        void RefreshMouse()
        {
            var hub = ctx.Mouse;
            if (hub.IsConnected && hub.Device is { } d)
            {
                status.Text = T("AiMouse M108L подключена ({0})", TransportName(hub.Transport));
                sub.Text = T("VID 0x{0:X4} · PID 0x{1:X4} · HID 0x{2:X4} · в {3} Б · из {4} Б", d.VendorId, d.ProductId, d.UsagePage, d.InputReportLength, d.OutputReportLength) +
                           (hub.BatteryGuess is { } b && b is > 0 and <= 100 ? T(" · заряд (по статусному кадру): {0}%", b) : "");
            }
            else
            {
                status.Text = T("Слушаю мышь (USB-приёмник или Bluetooth)…");
                sub.Text = T("Подключите USB-приёмник и включите мышь.");
            }
        }
        void OnConnectionChanged() => Application.Current.Dispatcher.BeginInvoke(RefreshMouse);
        void OnStatus(byte a, byte b, byte c) => Application.Current.Dispatcher.BeginInvoke(RefreshMouse);
        ctx.Mouse.ConnectionChanged += OnConnectionChanged;
        ctx.Mouse.StatusReceived += OnStatus;
        mouseCard.Loaded += (_, _) => RefreshMouse();
        mouseCard.Unloaded += (_, _) => { ctx.Mouse.ConnectionChanged -= OnConnectionChanged; ctx.Mouse.StatusReceived -= OnStatus; };

        var source = Ui.Combo(new[] { AudioSource.MouseMic, AudioSource.SystemMic }, S(ctx, s => s.AudioSource),
            v => Set(ctx, s => s.AudioSource = v, nameof(AppSettings.AudioSource)), SourceName);
        var toggles = Ui.Card(null,
            Ui.Row(Ui.Text(T("Кнопки мыши")), Ui.Toggle("", S(ctx, s => s.AiMouseEnabled), v => Set(ctx, s => s.AiMouseEnabled = v, nameof(AppSettings.AiMouseEnabled)))),
            Ui.Row(Ui.Text(T("Светодиод мыши горит во время записи")), Ui.Toggle("", S(ctx, s => s.AiMouseLedSync), v => Set(ctx, s => s.AiMouseLedSync = v, nameof(AppSettings.AiMouseLedSync)))),
            Ui.Row(Ui.Text(T("Источник звука")), source));

        var last = Ui.Text(T("Нажмите любую кнопку мыши (щелчок, двойной щелчок или удержание)."), JotUI.Body, wrap: true);
        var pills = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, JotUI.Xs, 0, JotUI.Xs) };
        var pillClick = Pill(T("Щелчок")); var pillDouble = Pill(T("Двойной щелчок")); var pillHold = Pill(T("Удержание"));
        foreach (var p in new[] { pillClick, pillDouble, pillHold })
            pills.Children.Add(p);
        ctx.Router.AnyButton += ev => Application.Current.Dispatcher.BeginInvoke(() =>
        {
            last.Text = $"{MouseProtocol.KeyName(ev.Key)} · {MouseProtocol.GestureName(ev.Gesture)} · 0x{ev.Code:X2} · {(ctx.Mouse.IsConnected ? TransportName(ctx.Mouse.Transport) : "?")}";
            pillClick.Background = ev.Gesture == MouseGesture.Click ? SystemColors.HighlightBrush : SystemColors.ControlBrush;
            pillDouble.Background = ev.Gesture == MouseGesture.DoubleClick ? SystemColors.HighlightBrush : SystemColors.ControlBrush;
            pillHold.Background = ev.Gesture is MouseGesture.HoldDown or MouseGesture.HoldUp ? SystemColors.HighlightBrush : SystemColors.ControlBrush;
        });
        var test = Ui.Toggle(T("Проверять кнопки здесь (диктовка на время проверки приостанавливается)"), S(ctx, s => s.ButtonTestMode), v =>
        {
            ctx.Router.TestMode = v;
            Set(ctx, s => s.ButtonTestMode = v, nameof(AppSettings.ButtonTestMode));
        });
        var monitor = Ui.List(170);
        monitor.FontFamily = new FontFamily("Consolas");
        monitor.FontSize = 12;
        var packets = new Queue<string>();
        void OnRaw(ReadOnlyMemory<byte> rep)
        {
            if (MouseProtocol.IsAudio(rep.Span))
                return;
            string line;
            lock (packets)
            {
                packets.Enqueue($"{DateTime.Now:HH:mm:ss.fff}  {Convert.ToHexString(rep.Span[..Math.Min(16, rep.Length)])}");
                while (packets.Count > 25)
                    packets.Dequeue();
                line = string.Join(Environment.NewLine, packets.Reverse().Take(10));
            }
            Application.Current.Dispatcher.BeginInvoke(() =>
            {
                monitor.Items.Clear();
                monitor.Items.Add(line);
            });
        }
        ctx.Mouse.RawReport += OnRaw;
        monitor.Unloaded += (_, _) => ctx.Mouse.RawReport -= OnRaw;

        var bindings = S(ctx, s => s.Buttons);
        UIElement Map(string title, Func<ButtonBindings, MouseAction> get, Action<AppSettings, MouseAction> set, string name) =>
            Ui.Row(Ui.Text(title), Ui.Combo(Enum.GetValues<MouseAction>(), get(bindings), a => Set(ctx, s => set(s, a), name), a => T(a.Description())));
        var mapping = Ui.Card(T("Назначения кнопок"),
            Ui.Subtitle(T("Короткий щелчок голосовой кнопки переключает режим «без рук»; удержание всегда работает как «нажал — говорю, отпустил — вставилось». Двойной щелчок распознаётся по двум щелчкам подряд.")),
            Map(T("Голосовая кнопка — щелчок"), b => b.PrimaryClick, (s, a) => s.Buttons.PrimaryClick = a, "Buttons"),
            Map(T("Голосовая кнопка — двойной щелчок"), b => b.PrimaryDoubleClick, (s, a) => s.Buttons.PrimaryDoubleClick = a, "Buttons"),
            Map(T("Голосовая кнопка — удержание"), b => b.PrimaryHold, (s, a) => s.Buttons.PrimaryHold = a, "Buttons"),
            Map(T("Кнопка «Поиск» — щелчок"), b => b.SecondaryClick, (s, a) => s.Buttons.SecondaryClick = a, "Buttons"),
            Map(T("Кнопка «Поиск» — двойной щелчок"), b => b.SecondaryDoubleClick, (s, a) => s.Buttons.SecondaryDoubleClick = a, "Buttons"),
            Map(T("Кнопка «Поиск» — удержание"), b => b.SecondaryHold, (s, a) => s.Buttons.SecondaryHold = a, "Buttons"),
            Ui.Subtitle(T("Удержание кнопки «Поиск» открывает меню быстрых команд: ячейки команд (мышь — микрофон для программ, диктовка без рук, последняя фраза, язык…) и последние фразы под ними. Клик по ячейке выполняет команду; клик или номер вставляет фразу в окно, где вы работали.")));

        var command = S(ctx, s => s.CustomCommand);
        string CommandKindName(QuickCommandKind kind) => T(kind.Description());
        var custom = Ui.Card(T("Своя ячейка в меню"),
            Ui.Subtitle(T("Последняя ячейка меню — ваша собственная. «Вставить текст» печатает текст в окне, где вы работали; «Нажать клавиши» — комбинация вроде ctrl+shift+m; «Открыть» — ссылка или программа.")),
            Ui.Row(Ui.Text(T("Что делает")), Ui.Combo(Enum.GetValues<QuickCommandKind>(), command.Kind, v => Set(ctx, s => s.CustomCommand.Kind = v, nameof(AppSettings.CustomCommand)), CommandKindName)),
            Ui.Row(Ui.Text(T("Название ячейки")), Ui.TextBox(command.Label, v => Set(ctx, s => s.CustomCommand.Label = v, nameof(AppSettings.CustomCommand)), 220)),
            Ui.Row(Ui.Text(T("Текст, клавиши или адрес")), Ui.TextBox(command.Value, v => Set(ctx, s => s.CustomCommand.Value = v, nameof(AppSettings.CustomCommand)), 440)));

        RefreshMouse();
        var body = Ui.Stack(mouseCard, toggles, mapping, custom, Ui.Card(T("Проверка кнопок"), test, pills, last), Ui.Card(T("Монитор пакетов"), monitor));
        return Ui.Page(T("Мышь и кнопки"), body, Ui.Subtitle(T("AiMouse M108L: USB-приёмник или Bluetooth.")));
    }

    // ---------------------------------------------------------------- microphone for programs

    private enum InstallWord { Info, Error, Success }

    /// <summary>What a screenshot session shows of the installation on the page «Microphone for programs»: "failed"
    /// or "waiting" — the words the user sees in those cases; otherwise everything as if it were installed.</summary>
    public static string? InstallSample { get; set; }

    /// <summary>The mouse as a microphone for other programs: the switches, the state with a level meter, and the
    /// virtual microphone the sound goes into (installed from here when there is none).</summary>
    private static UIElement MicForApps(AppContext ctx)
    {
        var bridge = ctx.MouseMic;
        var status = Ui.Text(bridge.StateText, JotUI.Body, wrap: true);
        var meter = new ProgressBar { Minimum = 0, Maximum = 1, Height = 6, Margin = new Thickness(0, JotUI.Xs, 0, JotUI.Xs) };
        var cable = Ui.Text("", JotUI.Label, wrap: true);
        // The words of the installation stay until the next one (an error in red, success in green): the hints below never replace them.
        var installStatus = Ui.Text("", JotUI.Body, FontWeights.SemiBold, wrap: true);
        installStatus.Margin = new Thickness(0, JotUI.M, 0, JotUI.Xxs);
        Button install = null!, openFolder = null!;
        var busy = false;
        string? message = null, messageFolder = null;
        var messageWaits = false;

        void Say(string text, InstallWord kind = InstallWord.Info, string? folder = null, bool waits = false)
        {
            message = text;
            messageFolder = folder;
            messageWaits = waits;
            installStatus.Text = text;
            installStatus.Foreground = kind switch { InstallWord.Error => Theme.Error, InstallWord.Success => Theme.Success, _ => Theme.OnSurface };
        }

        async Task InstallAsync()
        {
            if (busy)
                return;
            busy = true;
            Refresh();
            try
            {
                var result = await VirtualMicDriver.InstallAsync(ctx.Settings, ctx.Paths.Root, text => Application.Current.Dispatcher.BeginInvoke(() => { if (busy) Say(text); }));
                busy = false;
                var success = result.Outcome == DriverInstallOutcome.Installed;
                Say(result.Detail,
                    success ? InstallWord.Success : result.Outcome is DriverInstallOutcome.Failed or DriverInstallOutcome.NoPackage ? InstallWord.Error : InstallWord.Info,
                    success ? null : result.Folder,
                    waits: result.Outcome == DriverInstallOutcome.InstalledWaiting);
                bridge.Refresh();
            }
            catch (Exception e)
            {
                AppLog.Error("virtual microphone: the installation — an unexpected error", e);
                busy = false;
                Say(T("Не удалось установить микрофон: {0}", e.Message), InstallWord.Error);
            }
            Refresh();
        }

        void Refresh()
        {
            var cableNow = bridge.Cable;
            var installed = VirtualMicDriver.IsInstalled();
            var waiting = false;
            var sampleFolder = Path.Combine(ctx.Paths.Root, "driver", "VBCABLE_Driver_Pack46");
            if (ctx.Tray.TestMode)
            {
                // A screenshot session: nothing runs, the page shows what it looks like when everything is in place —
                // or the given state of the installation (no cable yet, so the mode has nothing to work with).
                cableNow = InstallSample is null
                    ? new VirtualCable(VirtualCable.VbCable, new("render", "CABLE Input (VB-Audio Virtual Cable)"), new("capture", "CABLE Output (VB-Audio Virtual Cable)"))
                    : null;
                installed = InstallSample is null;
                waiting = InstallSample == "waiting";
                status.Text = cableNow is { } sampleCable
                    ? T("Мышь работает как микрофон для программ — {0}", sampleCable.MicrophoneName)
                    : T("Микрофон для программ: виртуальный микрофон не установлен");
                if (message is null)
                {
                    if (InstallSample == "failed")
                        Say(T("Установщик закончился с кодом {0}, микрофон не установлен. Можно поставить вручную: откройте папку установщика и запустите VBCABLE_Setup_x64.exe от имени администратора.", 1603), InstallWord.Error, sampleFolder);
                    else if (waiting)
                        Say(T("Драйвер VB-CABLE установлен. Микрофон «CABLE Output» появится через минуту-две; если его нет — перезагрузите Windows."), folder: sampleFolder, waits: true);
                }
            }
            else
            {
                status.Text = bridge.StateText;
                waiting = VirtualMicDriver.IsWaiting();
                // The devices of the cable came after the installation had said they were not there yet.
                if (installed && messageWaits)
                    Say(T("VB-CABLE установлен — микрофон «{0}».", VirtualMicDriver.Find()?.MicrophoneName ?? "CABLE Output (VB-Audio Virtual Cable)"), InstallWord.Success);
            }
            cable.Text = cableNow is { } c
                ? T("Звук мыши идёт в «{0}»; программы слышат его как микрофон «{1}».", c.Render.Name, c.Capture.Name)
                : T("Виртуальный микрофон не найден.");
            install.IsEnabled = !busy;
            install.Content = busy ? T("Установка…") : T("Установить VB-CABLE…");
            install.Visibility = installed || waiting ? Visibility.Collapsed : Visibility.Visible;
            openFolder.Visibility = messageFolder is null ? Visibility.Collapsed : Visibility.Visible;
            if (!busy && message is null)
            {
                installStatus.Foreground = Theme.OnSurface;
                installStatus.Text = installed
                    ? T("VB-CABLE установлен.")
                    : waiting
                        ? T("Драйвер VB-CABLE установлен; микрофон появится через минуту-две или после перезагрузки Windows.")
                        : cableNow is null
                            ? T("Без виртуального микрофона другие программы мышь не услышат.")
                            : T("Сейчас используется кабель Steam. VB-CABLE — надёжнее: он не зависит от Steam.");
            }
        }
        install = Ui.Button(T("Установить VB-CABLE…"), () => _ = InstallAsync(), primary: true);
        openFolder = Ui.Button(T("Открыть папку установщика"), () =>
        {
            if (messageFolder is { } folder && Directory.Exists(folder))
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true });
        });

        var level = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        var ticks = 0;
        var seenInstalled = false;
        var seenWaiting = false;
        level.Tick += (_, _) =>
        {
            meter.Value = bridge.Level;
            // Every two seconds: the microphone of the cable can appear a minute or a restart after the installation.
            if (ctx.Tray.TestMode || ++ticks % 25 != 0)
                return;
            var nowInstalled = VirtualMicDriver.IsInstalled();
            var nowWaiting = VirtualMicDriver.IsWaiting();
            if (nowInstalled == seenInstalled && nowWaiting == seenWaiting)
                return;
            seenInstalled = nowInstalled;
            seenWaiting = nowWaiting;
            Refresh();
        };
        void OnMicChanged() => Application.Current.Dispatcher.BeginInvoke(Refresh);
        void Loaded(object? sender, RoutedEventArgs e)
        {
            Refresh();
            if (!ctx.Tray.TestMode)
            {
                seenInstalled = VirtualMicDriver.IsInstalled();
                seenWaiting = VirtualMicDriver.IsWaiting();
            }
            level.Start();
            bridge.Changed += OnMicChanged;
        }
        void Unloaded(object sender, RoutedEventArgs e)
        {
            level.Stop();
            bridge.Changed -= OnMicChanged;
        }

        var mode = Ui.Card(T("Мышь — микрофон для программ"),
            Ui.Subtitle(T("Экспериментальный режим, выключен по умолчанию. Пока он включён, диктовка зажатием кнопки может не услышать речь: мышь перестаёт посылать звук после пары секунд тишины, и кнопка сама её не запускает. Если так вышло — выключите режим здесь или ячейкой «Мышь-микрофон» в меню.")),
            Ui.Subtitle(T("Микрофон мыши открыт всё время и звучит в виртуальном микрофоне Windows: нажмите «Говорить» в браузере или в другом приложении — оно услышит мышь. Диктовка не меняется: пока зажата голосовая кнопка, текст распознаётся как раньше, а другим программам идёт тишина. Звук не покидает компьютер: он идёт из мыши в виртуальное устройство.")),
            Ui.Row(Ui.Text(T("Мышь — микрофон для программ")), Ui.Toggle("", S(ctx, s => s.MouseMicForApps), v => bridge.SetEnabled(v))),
            Ui.Row(Ui.Text(T("Микрофон Windows по умолчанию, пока режим включён")), Ui.Toggle("", S(ctx, s => s.MouseMicForAppsDefault), v => Set(ctx, s => s.MouseMicForAppsDefault = v, nameof(AppSettings.MouseMicForAppsDefault)))),
            Ui.Subtitle(T("Программы, которые спрашивают «микрофон по умолчанию», получают мышь без лишних вопросов. При выключении режима прежний микрофон возвращается на место.")),
            Ui.Row(Ui.Text(T("Закрывать микрофон, когда компьютер не используется")), Ui.Toggle("", S(ctx, s => s.MouseMicForAppsPauseIdle), v => Set(ctx, s => s.MouseMicForAppsPauseIdle = v, nameof(AppSettings.MouseMicForAppsPauseIdle)))),
            Ui.Subtitle(T("Без движения мыши и клавиш пять минут микрофон закрывается — заряд мыши тянется дольше; первое же движение открывает его снова. Выключите, чтобы мышь слушала всегда.")),
            status, meter);
        var device = Ui.Card(T("Виртуальный микрофон"),
            Ui.Subtitle(T("Чтобы программа услышала мышь, в Windows нужен виртуальный аудиокабель: всё, что в него проигрывается, выходит из него как из микрофона. Программа ставит VB-CABLE — бесплатный драйвер VB-Audio; он уже внутри программы, скачивать ничего не нужно. Установка один раз спросит разрешение Windows.")),
            cable, install, openFolder, installStatus,
            Ui.Subtitle(T("VB-CABLE — VB-Audio Software, www.vb-cable.com. Это donationware: поддержать автора можно на его странице.")),
            Ui.Button(T("Страница VB-CABLE"), () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(VirtualMicDriver.Site) { UseShellExecute = true })));
        var body = Ui.Stack(mode, device);
        body.Loaded += Loaded;
        body.Unloaded += Unloaded;
        Refresh();
        return Ui.Page(T("Микрофон для программ"), body, Ui.Subtitle(T("Мышь слышна другим программам: браузеру, чату, голосовому вводу Windows.")));
    }

    private static Border Pill(string text)
    {
        var border = new Border
        {
            Child = Ui.Text(text, JotUI.Label),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(JotUI.S, JotUI.Xxs, JotUI.S, JotUI.Xxs),
            Margin = new Thickness(0, 0, JotUI.Xs, 0),
            Background = SystemColors.ControlBrush,
        };
        return border;
    }

    // ---------------------------------------------------------------- dictation

    private static readonly string[] DeepgramLanguages = ["multi", "ru", "en", "uk", "de", "fr", "es", "it", "pt", "pl", "tr", "ja", "ko", "zh", "ar", "hi"];

    /// <summary>The MicLink languages as the user reads them (the setting keeps the cloud's codes).</summary>
    private static string LanguageName(string code) => T(MicLinkOptions.LanguageName(code));

    private static UIElement Dictation(AppContext ctx)
    {
        static string NameOf(TranscriptionProvider provider) => provider switch
        {
            TranscriptionProvider.MicLink => T("Облако MicLink (модель 61)"),
            TranscriptionProvider.Deepgram => "Deepgram Nova-3",
            TranscriptionProvider.Gemini => "Google Gemini",
            _ => T("На этом компьютере (Parakeet v3)"),
        };
        var engines = Enum.GetValues<TranscriptionProvider>();
        // What works now, in one line under the list: the choice works at once, and with the local engine the line says whether
        // its model is there and what to press. Until 0.1.24 nothing on the page told whether the engine had switched: on
        // 2026-12-09 the user chose the local engine and dictated — and took the silence of the model being loaded (seven
        // seconds without a word) for a switch that had not happened.
        var engineStatus = Ui.Text("", JotUI.Body, FontWeights.SemiBold, wrap: true);
        Action refreshCard = () => { };
        void RefreshEngine()
        {
            var look = LocalLook.Of(ctx);
            if (!look.Chosen)
            {
                // The cloud and the other services work whatever is on the disk.
                var chosen = S(ctx, s => s.Provider);
                engineStatus.Foreground = Theme.OnSurface;
                engineStatus.Text = chosen switch
                {
                    TranscriptionProvider.Deepgram => T("Сейчас диктует: Deepgram Nova-3 — нужен ключ на странице «Ключи API»."),
                    TranscriptionProvider.Gemini => T("Сейчас диктует: Google Gemini — нужен ключ на странице «Ключи API»."),
                    _ => T("Сейчас диктует: облако MicLink (модель 61)."),
                };
                return;
            }
            var size = ctx.Engines.LocalModel.TotalBytes / 1048576.0;
            (engineStatus.Text, engineStatus.Foreground) = LocalEngineWords.Of(look.Chosen, look.State, look.Part, look.InMemory) switch
            {
                LocalEngineWord.On => (T("Движок «На этом компьютере» включён: текст распознаёт модель на этом компьютере — звук не покидает компьютер, интернет не нужен. Модель в памяти: слова появляются на плашке сразу."), Theme.Success),
                LocalEngineWord.OnCold => (T("Движок «На этом компьютере» включён: текст распознаёт модель на этом компьютере — звук не покидает компьютер, интернет не нужен. Модель установлена, но не в памяти: она загрузится при следующем нажатии, и первые слова появятся через несколько секунд."), Theme.Success),
                LocalEngineWord.Installing => (T("Движок «На этом компьютере» выбран, но модель ещё устанавливается ({0:P0}): пока диктовки сохраняются в историю и распознаются после установки.", look.Part), Theme.OnSurface),
                LocalEngineWord.Interrupted => (T("Движок «На этом компьютере» выбран, но установка модели не закончена ({0:P0}): нажмите «Продолжить установку» ниже — без модели диктовки сохраняются в историю и распознаются после установки.", look.Part), Theme.Error),
                LocalEngineWord.Failed => (T("Движок «На этом компьютере» выбран, но модель не установилась: {0} Нажмите «Повторить установку» ниже — без модели диктовки сохраняются в историю и распознаются после установки.", look.Error ?? T("ошибка")), Theme.Error),
                _ => (T("Движок «На этом компьютере» выбран, но модель не установлена: нажмите «Установить модель» ниже ({0:0} МБ, один раз) — без модели диктовки сохраняются в историю и распознаются после установки.", size), Theme.Error),
            };
        }
        System.Windows.Controls.ComboBox provider = null!;
        void Choose(TranscriptionProvider engine)
        {
            // The list is turned as when the user chooses in it: the page hears of it and follows.
            var index = Array.IndexOf(engines, engine);
            if (provider.SelectedIndex != index)
                provider.SelectedIndex = index;
        }
        provider = Ui.Combo(engines, S(ctx, s => s.Provider), v =>
        {
            // The engine works from this moment. The installation of the model of the local one is not begun here — only by
            // the button of its card (0.1.25).
            Set(ctx, s => s.Provider = v, nameof(AppSettings.Provider));
            RefreshEngine();
            refreshCard();
        }, NameOf);
        var providerCard = Ui.Card(T("Движок распознавания"),
            Ui.Row(Ui.Text(T("Движок")), provider),
            engineStatus,
            Ui.Subtitle(T("Выбранный движок начинает работать сразу — ничего сохранять не нужно. Облако MicLink работает без ключа: модель 61 понимает 32 языка, от русского и английского до японского и иврита. Deepgram и Gemini подключаются со своим ключом на странице «Ключи API».")),
            Ui.Row(Ui.Text(T("Язык для облака MicLink")), Ui.Combo(MicLinkOptions.LanguagesInUserOrder.ToArray(), S(ctx, s => s.MicLinkLanguage), v => Set(ctx, s => s.MicLinkLanguage = v, nameof(AppSettings.MicLinkLanguage)), LanguageName)),
            Ui.Subtitle(T("Язык для MicLink задаётся явно: облако не определяет его само, с неверным языком получается пустота или бессмыслица.")));

        var deepgram = Ui.Card("Deepgram Nova-3",
            Ui.Row(Ui.Text(T("Модель")), Ui.Combo(new[] { "nova-3", "nova-2" }, S(ctx, s => s.DeepgramModel), v => Set(ctx, s => s.DeepgramModel = v, nameof(AppSettings.DeepgramModel)))),
            Ui.Row(Ui.Text(T("Язык по умолчанию")), Ui.Combo(DeepgramLanguages, S(ctx, s => s.DeepgramLanguage), v => Set(ctx, s => s.DeepgramLanguage = v, nameof(AppSettings.DeepgramLanguage)))),
            Ui.Row(Ui.Text(T("Умное форматирование и пунктуация")), Ui.Toggle("", S(ctx, s => s.DeepgramSmartFormat), v => Set(ctx, s => s.DeepgramSmartFormat = v, nameof(AppSettings.DeepgramSmartFormat)))),
            Ui.Row(Ui.Text(T("Убирать слова-паразиты («ээ», «ну», «um»)")), Ui.Toggle("", S(ctx, s => s.DeepgramRemoveFillers), v => Set(ctx, s => s.DeepgramRemoveFillers = v, nameof(AppSettings.DeepgramRemoveFillers)))),
            Ui.Row(Ui.Text(T("Разбивать длинные диктовки на абзацы")), Ui.Toggle("", S(ctx, s => s.DeepgramParagraphs), v => Set(ctx, s => s.DeepgramParagraphs = v, nameof(AppSettings.DeepgramParagraphs)))),
            Ui.Row(Ui.Text(T("Голосовые команды пунктуации («запятая», «с новой строки»)")), Ui.Toggle("", S(ctx, s => s.DeepgramDictationCommands), v => Set(ctx, s => s.DeepgramDictationCommands = v, nameof(AppSettings.DeepgramDictationCommands)))),
            Ui.Row(Ui.Text(T("Распознавать вживую по WebSocket (текст по мере речи)")), Ui.Toggle("", S(ctx, s => s.DeepgramLiveStreaming), v => Set(ctx, s => s.DeepgramLiveStreaming = v, nameof(AppSettings.DeepgramLiveStreaming)))));

        var gemini = Ui.Card("Gemini",
            Ui.Row(Ui.Text(T("Умное распознавание (исправляет речь на лету)")), Ui.Toggle("", S(ctx, s => s.SmartTranscription), v => Set(ctx, s => s.SmartTranscription = v, nameof(AppSettings.SmartTranscription)))),
            Ui.Row(Ui.Text(T("Подстраивать тон под приложение (второй проход)")), Ui.Toggle("", S(ctx, s => s.SmartCleanupPass), v => Set(ctx, s => s.SmartCleanupPass = v, nameof(AppSettings.SmartCleanupPass)))),
            Ui.Row(Ui.Text(T("Лучше слышать в шумной комнате")), Ui.Toggle("", S(ctx, s => s.ExperimentalNoiseHandling), v => Set(ctx, s => s.ExperimentalNoiseHandling = v, nameof(AppSettings.ExperimentalNoiseHandling)))),
            Ui.Row(Ui.Text(T("Живое распознавание Gemini")), Ui.Toggle("", S(ctx, s => s.LiveTranscription), v => Set(ctx, s => s.LiveTranscription = v, nameof(AppSettings.LiveTranscription)))),
            Ui.Row(Ui.Text(T("Старый эндпоинт распознавания")), Ui.Toggle("", S(ctx, s => s.LegacyTranscribeEndpoint), v => Set(ctx, s => s.LegacyTranscribeEndpoint = v, nameof(AppSettings.LegacyTranscribeEndpoint)))),
            Ui.Subtitle(T("Исправление текста (чистка) — отдельный проход через Gemini: убирает паразиты и самопоправки, ставит пунктуацию. Он включается здесь и требует ключа Gemini.")));

        var (localCard, refresh, controls) = LocalCard(ctx, RefreshEngine, Choose, engineStatus, provider);
        if (ctx.Tray.TestMode)
            LastLocalControls = controls;
        refreshCard = refresh;
        // A screenshot session with the engine of the sample chosen: the list shows it chosen too.
        if (ctx.Tray.TestMode && LocalLook.Of(ctx).Chosen)
            provider.SelectedIndex = Array.IndexOf(engines, TranscriptionProvider.Local);
        var body = Ui.Stack(providerCard, localCard, deepgram, gemini);
        return Ui.Page(T("Диктовка"), body, Ui.Subtitle(T("Какая модель слушает и что делает с текстом.")));
    }

    // ---------------------------------------------------------------- local model

    /// <summary>What a screenshot session shows of the local engine on the page «Dictation»: the state of its model — "missing",
    /// "interrupted", "downloading", "failed" or "ready" — with "-chosen" or "-notchosen" for the engine ("ready-cold":
    /// installed, not in memory); otherwise the real state of its files and the real choice of the engine.</summary>
    public static string? LocalSample { get; set; }

    /// <summary>The controls of the line of the engine and of the card of the local engine, for a check that presses their
    /// buttons in a page that is never shown.</summary>
    public sealed record LocalControls(TextBlock EngineStatus, ComboBox Provider, TextBlock Status, ProgressBar Progress, Button Install, Button Stop, Button Enable,
        FrameworkElement Body);

    /// <summary>The controls of the page «Dictation» built last — set only in a screenshot session, for <see cref="LocalFlowProbe"/>.</summary>
    public static LocalControls? LastLocalControls { get; private set; }

    /// <summary>The facts of the local engine the page speaks of: whether the engine is chosen, the state of its files, the
    /// part of them that is on the disk, whether the model is in memory, the error of the last installation.</summary>
    private sealed record LocalLook(bool Chosen, LocalModelState State, double Part, bool InMemory, string? Error)
    {
        /// <summary>The real facts — or, in a screenshot session, those <see cref="LocalSample"/> names.</summary>
        public static LocalLook Of(AppContext ctx)
        {
            var model = ctx.Engines.LocalModel;
            var look = new LocalLook(S(ctx, s => s.Provider) == TranscriptionProvider.Local, model.State, model.Progress, ctx.Engines.Local.InMemory, model.Error);
            if (!ctx.Tray.TestMode || LocalSample is not { } sample)
                return look;
            var words = sample.Split('-');
            var state = words[0] switch
            {
                "downloading" => LocalModelState.Downloading,
                "failed" => LocalModelState.Failed,
                "ready" => LocalModelState.Ready,
                _ => LocalModelState.Missing,
            };
            var ending = words.Length > 1 ? words[1] : "";
            return look with
            {
                // Without an ending of its own the engine is chosen when its model is being installed or is there.
                Chosen = ending == "chosen" ? true : ending == "notchosen" ? false : state != LocalModelState.Missing,
                State = state,
                Part = state == LocalModelState.Ready ? 1 : words[0] == "missing" ? 0 : 0.43,
                InMemory = state == LocalModelState.Ready && ending != "cold",
                Error = state == LocalModelState.Failed ? "HTTP 503" : null,
            };
        }
    }

    /// <summary>The card of the local engine: whether its model is installed, the installation with its progress (begun only
    /// by the button and stopped by the one next to it — as the driver of the virtual microphone is installed), the press that
    /// turns the engine on once the model is there, and what the model is. It follows the model while the page is open, and
    /// <paramref name="refreshEngine"/> draws the line of the engine over it anew every time. Returns the card, its refresh and
    /// its controls (for a check).</summary>
    private static (UIElement Card, Action Refresh, LocalControls Controls) LocalCard(AppContext ctx, Action refreshEngine, Action<TranscriptionProvider> choose,
        TextBlock refreshEngineStatus, ComboBox comboProvider)
    {
        var model = ctx.Engines.LocalModel;
        var local = ctx.Engines.Local;
        var status = Ui.Text("", JotUI.Body, wrap: true);
        var progress = new ProgressBar { Minimum = 0, Maximum = 1, Height = 8, Margin = new Thickness(0, JotUI.Xs, 0, JotUI.Xs), Visibility = Visibility.Collapsed };
        Button install = null!, stop = null!, enable = null!;

        void Refresh()
        {
            var look = LocalLook.Of(ctx);
            var size = model.TotalBytes / 1048576.0;
            // The model is there and the engine is not chosen: the words under it say so, the button below turns it on.
            var off = look.State == LocalModelState.Ready && !look.Chosen ? " " + T("Движок пока не выбран.") : "";
            progress.Visibility = look.State == LocalModelState.Downloading ? Visibility.Visible : Visibility.Collapsed;
            progress.Value = look.Part;
            // While it goes on the button is away: a disabled primary button is all but unreadable (seen on a picture).
            install.Visibility = look.State is LocalModelState.Ready or LocalModelState.Downloading ? Visibility.Collapsed : Visibility.Visible;
            install.Content = look.State switch
            {
                LocalModelState.Failed => T("Повторить установку"),
                _ when look.Part > 0 => T("Продолжить установку"),
                _ => T("Установить модель"),
            };
            stop.Visibility = look.State == LocalModelState.Downloading ? Visibility.Visible : Visibility.Collapsed;
            enable.Visibility = LocalEngineWords.Of(look.Chosen, look.State, look.Part, look.InMemory) == LocalEngineWord.InstalledNotChosen ? Visibility.Visible : Visibility.Collapsed;
            (status.Text, status.Foreground) = look.State switch
            {
                LocalModelState.Downloading => (T("Устанавливаю модель… {0:P0} из {1:0} МБ", look.Part, size), Theme.OnSurface),
                LocalModelState.Failed => (T("Не удалось установить модель: {0}", look.Error ?? T("ошибка")), Theme.Error),
                LocalModelState.Ready when look.InMemory => (T("Модель установлена и в памяти ({0:0} МБ).", size) + off, Theme.Success),
                LocalModelState.Ready => (T("Модель установлена ({0:0} МБ). В память она загружается перед диктовкой — несколько секунд — и занимает около 800 МБ; после 30 минут без диктовок память освобождается.", size) + off, Theme.Success),
                _ when look.Part > 0 => (T("Установка прервана — скачано {0:P0} из {1:0} МБ. «Продолжить установку» докачает остальное с того же места.", look.Part, size), Theme.Error),
                _ => (T("Модель не установлена: один раз нужно скачать {0:0} МБ с Hugging Face — кнопкой «Установить модель». Скачивание можно прервать: оно продолжится с того же места.", size), Theme.OnSurface),
            };
            refreshEngine();
        }

        install = Ui.Button(T("Установить модель"), () => model.DownloadInBackground(), primary: true);
        stop = Ui.Button(T("Остановить"), () => model.Stop());
        enable = Ui.Button(T("Включить движок «На этом компьютере»"), () => choose(TranscriptionProvider.Local), primary: true);
        void Changed() => Application.Current.Dispatcher.BeginInvoke(new Action(Refresh));
        void Loaded(object? sender, RoutedEventArgs e)
        {
            model.Changed += Changed;
            local.MemoryChanged += Changed;
            Refresh();
        }
        void Unloaded(object sender, RoutedEventArgs e)
        {
            model.Changed -= Changed;
            local.MemoryChanged -= Changed;
        }
        var body = Ui.Stack(status, progress, Ui.Horizontal(install, stop), enable,
            Ui.Subtitle(T("NVIDIA Parakeet TDT 0.6B v3, лицензия CC-BY-4.0. 25 европейских языков — русский, английский, украинский и другие; язык модель определяет сама, поэтому язык кнопок и облака на неё не действует. Запятые, точки и заглавные буквы расставляет тоже она. Если первые слова фразы не попали в запись, текст может выйти без запятых.")),
            Ui.Button(T("Страница модели"), () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(LocalModel.Page) { UseShellExecute = true })));
        body.Loaded += Loaded;
        body.Unloaded += Unloaded;
        Refresh();
        return (Ui.Card(T("На этом компьютере"), body), Refresh, new LocalControls(refreshEngineStatus, comboProvider, status, progress, install, stop, enable, body));
    }

    /// <summary>
    /// For a check, in a page that is never shown: the installation of the local model by the buttons of its card and the press
    /// that turns the engine on. The events of loading are raised by hand — the page hears of the model as it does when it is
    /// shown. The files come from <paramref name="server"/>, a server on this computer: slowly at first, so that the installation
    /// can be stopped in the middle; then it is asked to go at full speed. Returns what the page showed at every step, as lines
    /// «step-what=words».
    /// </summary>
    public static async System.Threading.Tasks.Task<string> LocalFlowProbe(AppContext ctx, string server)
    {
        Build("dictation", ctx);
        var controls = LastLocalControls ?? throw new InvalidOperationException("the page «Dictation» has no controls of the local engine");
        var model = ctx.Engines.LocalModel;
        var lines = new List<string>();
        void Say(string step)
        {
            lines.Add($"{step}-engine={controls.EngineStatus.Text}");
            lines.Add($"{step}-card={controls.Status.Text}");
            lines.Add($"{step}-install={controls.Install.Content}|{controls.Install.Visibility}");
            lines.Add($"{step}-stop={controls.Stop.Visibility}");
            lines.Add($"{step}-enable={controls.Enable.Visibility}");
            lines.Add(FormattableString.Invariant($"{step}-progress={controls.Progress.Value:0.000}"));
            lines.Add($"{step}-provider={(int)ctx.Settings.Read(s => s.Provider)}");
        }
        void Press(System.Windows.Controls.Primitives.ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        controls.Body.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        try
        {
            Say("start");
            // The engine is chosen while its model is not installed: the line says what to press — and nothing is begun by itself.
            var engines = Enum.GetValues<TranscriptionProvider>();
            controls.Provider.SelectedIndex = Array.IndexOf(engines, TranscriptionProvider.Local);
            await System.Threading.Tasks.Task.Delay(1500);
            Say("chosen");
            lines.Add(FormattableString.Invariant($"chosen-downloading={model.IsDownloading}"));
            // The installation begins while the engine is chosen: the line under the list follows it.
            Press(controls.Install);
            await System.Threading.Tasks.Task.Delay(900);
            Say("pressed");
            Press(controls.Stop);
            for (var i = 0; i < 100 && model.IsDownloading; i++)
                await System.Threading.Tasks.Task.Delay(100);
            await System.Threading.Tasks.Task.Delay(400);
            Say("stopped");
            controls.Provider.SelectedIndex = Array.IndexOf(engines, TranscriptionProvider.MicLink);
            await System.Threading.Tasks.Task.Delay(400);
            Say("unchosen");
            await new System.Net.Http.HttpClient().GetStringAsync(server + "control");
            Press(controls.Install);
            for (var i = 0; i < 600 && !model.IsReady; i++)
                await System.Threading.Tasks.Task.Delay(100);
            await System.Threading.Tasks.Task.Delay(500);
            Say("installed");
            Press(controls.Enable);
            await System.Threading.Tasks.Task.Delay(900);
            Say("enabled");
        }
        finally
        {
            controls.Body.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
        }
        lines.Add(FormattableString.Invariant($"state={model.State}"));
        return string.Join(Environment.NewLine, lines);
    }

    // ---------------------------------------------------------------- general

    private enum IdleIndicatorPlace { Top, Bottom, Hidden }

    private static string HotkeyName(HotkeyKey key) => key switch
    {
        HotkeyKey.RightCtrl => T("Правый Ctrl"),
        HotkeyKey.RightAlt => T("Правый Alt"),
        HotkeyKey.CapsLock => "Caps Lock",
        HotkeyKey.ScrollLock => "Scroll Lock",
        HotkeyKey.F8 => "F8",
        HotkeyKey.F9 => "F9",
        _ => "Pause",
    };

    private static IdleIndicatorPlace IdlePlace(bool shown, bool atTop) =>
        !shown ? IdleIndicatorPlace.Hidden : atTop ? IdleIndicatorPlace.Top : IdleIndicatorPlace.Bottom;

    private static string IdlePlaceName(IdleIndicatorPlace place) => place switch
    {
        IdleIndicatorPlace.Top => T("Вверху по центру"),
        IdleIndicatorPlace.Bottom => T("Внизу по центру (как в Jot)"),
        _ => T("Скрыть"),
    };

    /// <summary>The interface language as the user reads it ("": as in Windows).</summary>
    private static string InterfaceLanguageName(string language) => language switch
    {
        "ru" => T("Русский"),
        "en" => "English",
        _ => T("Как в Windows"),
    };

    private static UIElement General(AppContext ctx)
    {
        var keyboard = Ui.Card(T("Клавиатурная горячая клавиша (необязательно)"),
            Ui.Row(Ui.Text(T("Включить горячую клавишу")), Ui.Toggle("", S(ctx, s => s.KeyboardHotkeyEnabled), v => Set(ctx, s => s.KeyboardHotkeyEnabled = v, nameof(AppSettings.KeyboardHotkeyEnabled)))),
            Ui.Row(Ui.Text(T("Клавиша диктовки")), Ui.Combo(Enum.GetValues<HotkeyKey>(), S(ctx, s => s.HotkeyKey), v => Set(ctx, s => s.HotkeyKey = v, nameof(AppSettings.HotkeyKey)), HotkeyName)),
            Ui.Row(Ui.Text(T("Двойное нажатие — режим без рук")), Ui.Toggle("", S(ctx, s => s.DoubleTapLock), v => Set(ctx, s => s.DoubleTapLock = v, nameof(AppSettings.DoubleTapLock)))),
            Ui.Subtitle(T("Выключено по умолчанию: приложение построено вокруг кнопок мыши. Клавиша fn в Windows не видна, поэтому выбирается другая клавиша. Удерживайте её, чтобы говорить; пробел во время удержания — режим без рук; Esc — отмена.")));

        var general = Ui.Card(T("Общие"),
            Ui.Row(Ui.Text(T("Звуки")), Ui.Toggle("", S(ctx, s => s.SoundsEnabled), v => Set(ctx, s => s.SoundsEnabled = v, nameof(AppSettings.SoundsEnabled)))),
            Ui.Row(Ui.Text(T("Язык интерфейса")), Ui.Combo(new[] { "", "ru", "en" }, S(ctx, s => s.UiLanguage), v => Set(ctx, s => s.UiLanguage = v, nameof(AppSettings.UiLanguage)), InterfaceLanguageName)),
            Ui.Row(Ui.Text(T("Индикатор покоя")), Ui.Combo(Enum.GetValues<IdleIndicatorPlace>(), IdlePlace(S(ctx, s => s.ShowIdleIndicator), S(ctx, s => s.IdleIndicatorAtTop)), v => Set(ctx, s =>
            {
                s.ShowIdleIndicator = v != IdleIndicatorPlace.Hidden;
                s.IdleIndicatorAtTop = v == IdleIndicatorPlace.Top;
            }, "IdleIndicator"), IdlePlaceName)),
            Ui.Row(Ui.Text(T("Прятать индикатор в полноэкранном режиме")), Ui.Toggle("", S(ctx, s => s.HideIndicatorFullScreen), v => Set(ctx, s => s.HideIndicatorFullScreen = v, nameof(AppSettings.HideIndicatorFullScreen)))),
            Ui.Subtitle(T("В игре, фильме или видео во весь экран индикатор покоя не показывается. Плашка записи появляется, когда нажата голосовая кнопка, и уходит, когда диктовка закончена.")),
            Ui.Row(Ui.Text(T("Положение плашки")), Ui.Button(T("Вернуть на место"), () => Set(ctx, s =>
            {
                s.PillRestingOffsetX = 0; s.PillRestingOffsetY = 0;
                s.PillWorkingOffsetX = 0; s.PillWorkingOffsetY = 0;
            }, nameof(AppSettings.PillRestingOffsetX)))),
            Ui.Subtitle(T("Индикатор покоя и плашку записи можно перетащить: зажмите левую кнопку мыши на индикаторе или на плашке режима «без рук» и переместите. Новое место запоминается.")),
            Ui.Row(Ui.Text(T("Вставка текста")), Ui.Combo(Enum.GetValues<InsertionMode>(), S(ctx, s => s.Insertion), v => Set(ctx, s => s.Insertion = v, nameof(AppSettings.Insertion)),
                v => v == InsertionMode.Type ? T("Посимвольный набор (без буфера)") : T("Через буфер обмена (Ctrl+V)"))),
            Ui.Row(Ui.Text(T("Отделять пробелом от уже написанного")), Ui.Toggle("", S(ctx, s => s.InsertLeadingSpace), v => Set(ctx, s => s.InsertLeadingSpace = v, nameof(AppSettings.InsertLeadingSpace)))),
            Ui.Subtitle(T("Если курсор стоит после других слов, перед продиктованным текстом ставится пробел — новое не прилипает к старому. В начале поля, после пробела, перевода строки или скобки пробел не ставится.")),
            Ui.Row(Ui.Text(T("Запускать вместе с Windows")), Ui.Toggle("", S(ctx, s => s.LaunchAtStartup), v => { Autostart.Set(v); Set(ctx, s => s.LaunchAtStartup = v, nameof(AppSettings.LaunchAtStartup)); })),
            Ui.Button(T("Запустить мастер настройки…"), ctx.ShowOnboarding));

        var body = Ui.Stack(general, keyboard);
        return Ui.Page(T("Общие"), body, Ui.Subtitle(T("Звуки, индикатор, вставка текста, запуск.")));
    }

    // ---------------------------------------------------------------- privacy

    /// <summary>Days to keep audio: never, 1, 7, 30, forever.</summary>
    private static readonly int[] RetentionValues = [-1, 1, 7, 30, 0];

    private static string RetentionName(int days) => days switch
    {
        -1 => T("Не хранить звук"),
        1 => T("1 день"),
        7 => T("7 дней"),
        30 => T("30 дней"),
        _ => T("Всегда"),
    };

    private static UIElement Privacy(AppContext ctx)
    {
        var retention = Ui.Combo(RetentionValues, S(ctx, s => s.AudioRetentionDays), value =>
        {
            Set(ctx, s => s.AudioRetentionDays = value, nameof(AppSettings.AudioRetentionDays));
            ctx.History.PurgeAudio(value);
        }, RetentionName);
        var body = Ui.Stack(
            Ui.Card(T("Хранение"),
                Ui.Row(Ui.Text(T("Сохранять историю диктовок")), Ui.Toggle("", S(ctx, s => s.HistoryEnabled), v => Set(ctx, s => s.HistoryEnabled = v, nameof(AppSettings.HistoryEnabled)))),
                Ui.Row(Ui.Text(T("Хранить записи звука")), retention),
                Ui.Subtitle(T("Тексты остаются в истории, пока вы их не удалите. Звук удаляется по истечении срока, как только текст получен.")),
                Ui.Button(T("Удалить всю историю"), () => ctx.History.DeleteAll())),
            Ui.Card(T("Что покидает этот компьютер"),
                Ui.Text(T("С движком «На этом компьютере» звук не покидает компьютер: модель Parakeet v3 (NVIDIA) распознаёт его здесь. Один раз скачиваются её файлы ({0:0} МБ) с Hugging Face.", LocalModel.Parts.Sum(part => part.Size) / 1048576.0), JotUI.Body, wrap: true),
                Ui.Text(T("Звук с микрофона мыши → облако MicLink (live.miclink.net, Китай), нешифрованный канал. Это неофициальное использование сервиса: он может перестать работать в любой момент."), JotUI.Body, wrap: true),
                Ui.Text(T("С ключами Deepgram / Gemini звук уходит только соответствующему сервису. Термины словаря отправляются туда же как подсказки."), JotUI.Body, wrap: true),
                Ui.Text(T("История, настройки и ключи (диспетчер учётных данных Windows) остаются на этом компьютере. Без аналитики, без скриншотов, без записи клавиш."), JotUI.Body, wrap: true)));
        return Ui.Page(T("Конфиденциальность и хранение"), body);
    }

    // ---------------------------------------------------------------- keys

    /// <summary>«Сохранить» for an API key: the key goes to the Credential Manager. An empty field does not replace a saved
    /// key, and a refusal is said in the status line of the card — not as an error over the whole window (the first save
    /// attempt of a user ended in such a dialog and nothing told what to do).</summary>
    private static void SaveKey(AppContext ctx, string target, PasswordBox field, TextBlock status)
    {
        try
        {
            if (CredentialStore.Normalize(field.Password) is not { } key)
            {
                status.Text = T("Поле пустое: вставьте ключ и нажмите «Сохранить».");
                return;
            }
            CredentialStore.Set(target, key);
            ctx.Engines.Keys.Refresh();
            field.Clear();
            status.Text = T("Сохранено.");
        }
        catch (Exception e)
        {
            AppLog.Error($"key: not saved to the Credential Manager ({target})", e);
            status.Text = T("Не удалось сохранить ключ: {0}", e.Message);
        }
    }

    /// <summary>«Проверить»: what the service says about the key, in the status line; a failed check is said there too.</summary>
    private static async Task CheckKey(TextBlock status, Func<CancellationToken, Task<bool>> check)
    {
        try
        {
            status.Text = await check(CancellationToken.None) ? T("Ключ работает.") : T("Ключ не подходит или нет сети.");
        }
        catch (Exception e)
        {
            AppLog.Error("key: the check failed", e);
            status.Text = T("Проверка не удалась: {0}", e.Message);
        }
    }

    private static UIElement Keys(AppContext ctx)
    {
        var deepgramStatus = Ui.Text("", JotUI.Label, wrap: true);
        var geminiStatus = Ui.Text("", JotUI.Label, wrap: true);
        var deepgramKey = Ui.Password(T("Ключ Deepgram из консоли"));
        var geminiKey = Ui.Password(T("Ключ Gemini (Google AI Studio)"));
        var deepgramKeyCard = Ui.Card(T("Ключ Deepgram API"),
            Ui.Subtitle(T("Хранится в диспетчере учётных данных Windows и отправляется только Deepgram.")),
            Ui.Horizontal(deepgramKey, Ui.Button(T("Сохранить"), () => SaveKey(ctx, CredentialStore.DeepgramTarget, deepgramKey, deepgramStatus), primary: true),
            Ui.Button(T("Проверить"), () => _ = CheckKey(deepgramStatus, token => new DeepgramService(ctx.Settings, ctx.Engines.Keys).ValidateKeyAsync(token))),
            Ui.Button(T("Удалить"), () => { CredentialStore.Delete(CredentialStore.DeepgramTarget); ctx.Engines.Keys.Refresh(); deepgramStatus.Text = T("Ключ удалён."); })),
            deepgramStatus);
        var geminiKeyCard = Ui.Card(T("Ключ Gemini API"),
            Ui.Subtitle(T("Хранится в диспетчере учётных данных Windows и отправляется только Google.")),
            Ui.Horizontal(geminiKey, Ui.Button(T("Сохранить"), () => SaveKey(ctx, CredentialStore.GeminiTarget, geminiKey, geminiStatus), primary: true),
            Ui.Button(T("Проверить"), () => _ = CheckKey(geminiStatus, token => ctx.Engines.Gemini.ValidateKeyAsync(token))),
            Ui.Button(T("Удалить"), () => { CredentialStore.Delete(CredentialStore.GeminiTarget); ctx.Engines.Keys.Refresh(); geminiStatus.Text = T("Ключ удалён."); })),
            geminiStatus);
        deepgramStatus.Text = CredentialStore.Get(CredentialStore.DeepgramTarget) is { } dk ? T("Сохранён ключ ({0} символов).", Count(dk.Length, "символ", "символа", "символов", "character", "characters")) : T("Ключа нет.");
        geminiStatus.Text = CredentialStore.Get(CredentialStore.GeminiTarget) is { } gk ? T("Сохранён ключ ({0} символов).", Count(gk.Length, "символ", "символа", "символов", "character", "characters")) : T("Ключа нет.");

        var advanced = Ui.Card(T("Дополнительно"),
            Ui.Row(Ui.Text(T("Адрес Deepgram (пусто — по умолчанию)")), Ui.TextBox(S(ctx, s => s.DeepgramEndpoint), v => Set(ctx, s => s.DeepgramEndpoint = v.Trim(), nameof(AppSettings.DeepgramEndpoint)), 300)),
            Ui.Row(Ui.Text(T("Адрес Gemini (пусто — по умолчанию)")), Ui.TextBox(S(ctx, s => s.GeminiEndpoint), v => Set(ctx, s => s.GeminiEndpoint = v.Trim(), nameof(AppSettings.GeminiEndpoint)), 300)),
            Ui.Row(Ui.Text(T("Модель Gemini для распознавания")), Ui.TextBox(S(ctx, s => s.GeminiTranscribeModel), v => Set(ctx, s => s.GeminiTranscribeModel = v.Trim(), nameof(AppSettings.GeminiTranscribeModel)), 300)),
            Ui.Row(Ui.Text(T("Модель Gemini для чистки текста")), Ui.TextBox(S(ctx, s => s.GeminiCleanupModel), v => Set(ctx, s => s.GeminiCleanupModel = v.Trim(), nameof(AppSettings.GeminiCleanupModel)), 300)));
        var body = Ui.Stack(deepgramKeyCard, geminiKeyCard, advanced);
        return Ui.Page(T("Ключи API и дополнительно"), body, Ui.Subtitle(T("Нужны только для Deepgram и Gemini; облако MicLink работает без ключа.")));
    }

    // ---------------------------------------------------------------- about

    private static UIElement About(AppContext ctx)
    {
        var updates = ctx.Updates;
        var version = new TextBlock { FontSize = JotUI.Title, FontWeight = FontWeights.Medium, Margin = new Thickness(0, JotUI.Xxs, 0, 0) };
        version.SetResourceReference(TextBlock.ForegroundProperty, "Brush.OnSurface");
        var status = Ui.Text("", JotUI.Body, wrap: true);
        var progress = new ProgressBar { Minimum = 0, Maximum = 1, Height = 8, Margin = new Thickness(0, JotUI.Xs, 0, JotUI.Xs), Visibility = Visibility.Collapsed };
        var notes = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Height = 230,
            FontSize = JotUI.Body,
            Padding = new Thickness(JotUI.S),
            Margin = new Thickness(0, JotUI.Xs, 0, JotUI.Xs),
            Visibility = Visibility.Collapsed,
        };
        var check = Ui.Button(T("Проверить обновления"), () => _ = updates.CheckAsync(automatic: false));
        var download = Ui.Button(T("Скачать и обновить"), () => _ = updates.DownloadAsync(), primary: true);
        var install = Ui.Button(T("Перезапустить и обновить"), () => updates.InstallAndRestart(), primary: true);
        var page = Ui.Button(T("Открыть страницу релиза"), () =>
        {
            if (updates.Release is { PageUrl.Length: > 0 } release)
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(release.PageUrl) { UseShellExecute = true });
        });
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var button in new[] { check, download, install, page })
            buttons.Children.Add(button);
        var updateCard = Ui.Card(T("Обновления"), Ui.Stack(version, status, progress, notes, buttons),
            Ui.Subtitle(T("Программа сама проверяет обновления при запуске и каждые 6 часов. Скачивает и устанавливает только по вашей команде: файл с GitHub заменяет запущенную программу и перезапускает её.")));

        void Refresh()
        {
            version.Text = T("Версия ") + updates.CurrentVersion + (updates.IsDeveloperBuild ? T(" · сборка разработчика · ") : " · ") + UpdateService.Describe(UpdateService.DetectInstallMode());
            progress.Visibility = Visibility.Collapsed;
            notes.Visibility = Visibility.Collapsed;
            check.Visibility = Visibility.Visible;
            download.Visibility = Visibility.Collapsed;
            install.Visibility = Visibility.Collapsed;
            page.Visibility = Visibility.Collapsed;
            check.IsEnabled = true;
            switch (updates.Status)
            {
                case UpdateStatus.Idle:
                    status.Text = T("Последняя проверка: не проводилась.");
                    break;
                case UpdateStatus.Checking:
                    status.Text = T("Проверяю…");
                    check.IsEnabled = false;
                    break;
                case UpdateStatus.UpToDate:
                    status.Text = updates.Message;
                    break;
                case UpdateStatus.Available:
                    status.Text = T("Доступна версия {0} · выпущена {1}", updates.Release!.Version, updates.Release.Published.ToLocalTime().ToString("d MMMM", Culture)) +
                                  (updates.LastCheck is { } checkedAt ? T(" (проверено в {0:HH:mm})", checkedAt) : "");
                    notes.Text = PlainNotes(updates.Release.Notes);
                    notes.Visibility = Visibility.Visible;
                    download.Visibility = Visibility.Visible;
                    page.Visibility = Visibility.Visible;
                    break;
                case UpdateStatus.Downloading:
                    status.Text = T("Скачиваю… {0:P0}", updates.Progress);
                    progress.Value = updates.Progress;
                    progress.Visibility = Visibility.Visible;
                    check.Visibility = Visibility.Collapsed;
                    break;
                case UpdateStatus.ReadyToInstall:
                    status.Text = T("Скачано и проверено. Программа перезапустится с новой версией.");
                    install.Visibility = Visibility.Visible;
                    check.Visibility = Visibility.Collapsed;
                    break;
                case UpdateStatus.Failed:
                    status.Text = updates.Message;
                    break;
            }
        }

        updates.Changed += Refresh;
        updateCard.Loaded += (_, _) => Refresh();
        updateCard.Unloaded += (_, _) => updates.Changed -= Refresh;
        Refresh();

        var body = Ui.Stack(
            updateCard,
            Ui.Card(T("Диктовка AiMouse"),
                Ui.Text(T("Версия ") + updates.CurrentVersion, JotUI.Body),
                Ui.Text(T("Полный перенос Jot AI Mouse (форк Jot, Apache License 2.0) под Windows — для мыши AiMouse M108L и диктовки по-русски и по-английски."), JotUI.Body, wrap: true),
                Ui.Text(T("Звуки интерфейса: Kenney «Interface Sounds», CC0. Папка sounds\\ — файлы можно заменить своими."), JotUI.Body, wrap: true),
                Ui.Text(T("Виртуальный микрофон: VB-CABLE — VB-Audio Software (www.vb-cable.com), donationware, все благодарности приветствуются."), JotUI.Body, wrap: true),
                Ui.Text(T("Локальное распознавание: NVIDIA Parakeet TDT 0.6B v3 (CC-BY-4.0) — через sherpa-onnx (Apache-2.0) и ONNX Runtime (MIT)."), JotUI.Body, wrap: true),
                Ui.Button(T("Страница VB-CABLE"), () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(VirtualMicDriver.Site) { UseShellExecute = true })),
                Ui.Button(T("Страница модели"), () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(LocalModel.Page) { UseShellExecute = true })),
                Ui.Button(T("Страница проекта на GitHub"), () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://github.com/" + Core.Updates.UpdateService.Repository) { UseShellExecute = true }))),
            Ui.Card(T("Данные"),
                Ui.Text(T("Настройки, история и журнал: {0}", ctx.Paths.Root), JotUI.Body, wrap: true),
                Ui.Button(T("Открыть папку"), () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", ctx.Paths.Root) { UseShellExecute = true }))));
        return Ui.Page(T("О программе"), body);
    }

    /// <summary>Release notes for display: Markdown markup reduced to readable plain text.</summary>
    private static string PlainNotes(string markdown)
    {
        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        var output = new List<string>();
        foreach (var raw in lines)
        {
            var line = raw.TrimEnd();
            if (line.StartsWith("```", StringComparison.Ordinal))
                continue;
            if (line.StartsWith('#'))
                line = line.TrimStart('#').Trim();
            line = System.Text.RegularExpressions.Regex.Replace(line, @"\*\*(?<t>[^*]+)\*\*", "${t}");
            line = System.Text.RegularExpressions.Regex.Replace(line, @"`(?<t>[^`]+)`", "${t}");
            line = System.Text.RegularExpressions.Regex.Replace(line, @"\[(?<t>[^\]]+)\]\((?<u>[^)]+)\)", "${t} (${u})");
            output.Add(line);
        }
        var text = string.Join(Environment.NewLine, output);
        return text.Length > 6000 ? text[..6000] + "…" : text;
    }
}
