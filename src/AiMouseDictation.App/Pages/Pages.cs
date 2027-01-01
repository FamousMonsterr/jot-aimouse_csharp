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
                lines.Add(T("Модель: ") + (model == LocalService.Id ? T("Parakeet v3 — на этом компьютере") : model == LocalService.TinyAsrId ? T("TinyASR — на этом компьютере") : model));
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
        // A screenshot session may show the page with sample content (`--buttons-sample`): a key of the keyboard and a
        // command of every kind, so that the picture shows what the page is for. The session keeps its settings in a
        // throwaway data folder; the sample is put in once, into an empty list.
        if (ButtonsSample && ctx.Tray.TestMode && S(ctx, s => (s.Commands?.Count ?? 0) == 0 && (s.KeyboardButtons?.Count ?? 0) == 0))
            Set(ctx, s =>
            {
                s.Commands = SampleData.Commands();
                s.MenuCells = [.. QuickCells.StandardCells(), new QuickCell { Item = QuickCells.OfCommand(s.Commands[0].Id) }];
                s.KeyboardButtons =
                [
                    new KeyboardButton { Keys = "printscreen", Action = MouseAction.Screenshot },                                         // Print Screen: the work «Screenshot» — a key of the on-screen keyboard that takes the screen
                    new KeyboardButton { Keys = "f9", Action = MouseAction.Command, CommandId = s.Commands[2].Id },
                ];
            }, nameof(AppSettings.Commands));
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
        // The keys of the keyboard in the same form (0.1.28): the last key, what becomes of it, and three marks — a button,
        // not a button, sent by a program (the on-screen keyboard of Windows).
        var lastKey = Ui.Text(T("Нажмите любую клавишу — на обычной или на экранной клавиатуре."), JotUI.Body, wrap: true);
        var keyPills = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, JotUI.Xs, 0, JotUI.Xs) };
        var pillKey = Pill(T("Кнопка")); var pillNoKey = Pill(T("Не кнопка")); var pillScreen = Pill(T("Экранная клавиатура"));
        foreach (var p in new[] { pillKey, pillNoKey, pillScreen })
            keyPills.Children.Add(p);
        void OnKeySeen(AiMouseDictation.Core.Input.KeySeen key)
        {
            var name = KeyTrigger.Describe(key.Button?.Keys ?? KeyTrigger.Format(key.Vk, 0));
            lastKey.Text = name + " · " + (key.Button is null ? T("не кнопка — идёт в программу") : T("кнопка: {0}", T(key.Button.Action.Description())))
                + (key.Test ? T(" · проверка: не выполняется") : "");
            pillKey.Background = key.Button is not null ? SystemColors.HighlightBrush : SystemColors.ControlBrush;
            pillNoKey.Background = key.Button is null ? SystemColors.HighlightBrush : SystemColors.ControlBrush;
            pillScreen.Background = key.Injected ? SystemColors.HighlightBrush : SystemColors.ControlBrush;
        }
        void KeysSeen(AiMouseDictation.Core.Input.KeySeen key) => Application.Current.Dispatcher.BeginInvoke(new Action(() => OnKeySeen(key)));
        if (ctx.Keyboard is { } keysOfThePage)
            keysOfThePage.Seen += KeysSeen;
        var test = Ui.Toggle(T("Проверять кнопки здесь (диктовка на время проверки приостанавливается)"), S(ctx, s => s.ButtonTestMode), v =>
        {
            ctx.Router.TestMode = v;
            if (ctx.Keyboard is { } keysNow)
                keysNow.TestMode = v;             // the same box: the keys of the buttons are told of here and not done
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

        // ---- the buttons: of the mouse and of the keyboard, one list — every one can be changed
        var slotList = new (string Title, MouseKey Key, MouseGesture Gesture, Func<ButtonBindings, MouseAction> Get, Action<ButtonBindings, MouseAction> Set)[]
        {
            (T("Голосовая кнопка — щелчок"), MouseKey.Primary, MouseGesture.Click, b => b.PrimaryClick, (b, a) => b.PrimaryClick = a),
            (T("Голосовая кнопка — двойной щелчок"), MouseKey.Primary, MouseGesture.DoubleClick, b => b.PrimaryDoubleClick, (b, a) => b.PrimaryDoubleClick = a),
            (T("Голосовая кнопка — удержание"), MouseKey.Primary, MouseGesture.HoldDown, b => b.PrimaryHold, (b, a) => b.PrimaryHold = a),
            (T("Кнопка «Поиск» — щелчок"), MouseKey.Secondary, MouseGesture.Click, b => b.SecondaryClick, (b, a) => b.SecondaryClick = a),
            (T("Кнопка «Поиск» — двойной щелчок"), MouseKey.Secondary, MouseGesture.DoubleClick, b => b.SecondaryDoubleClick, (b, a) => b.SecondaryDoubleClick = a),
            (T("Кнопка «Поиск» — удержание"), MouseKey.Secondary, MouseGesture.HoldDown, b => b.SecondaryHold, (b, a) => b.SecondaryHold = a),
        };
        string CommandName(QuickCommand command) => QuickCells.CommandName(command);
        // What a button does when its action is «Своя команда»: «Не выбрана» and the commands of the list.
        UIElement CommandPicker(string? current, Action<AppSettings, string?> set)
        {
            var list = S(ctx, s => (s.Commands ?? []).ToList());
            var ids = new List<string> { "" };
            ids.AddRange(list.Select(c => c.Id));
            return Ui.ComboFit(ids, current ?? "", id => Set(ctx, s => set(s, id.Length == 0 ? null : id), nameof(AppSettings.ButtonCommands)),
                id => id.Length == 0 ? T("Не выбрана") : list.Where(c => c.Id == id).Select(CommandName).FirstOrDefault() ?? T("Своя команда"));
        }
        var buttonRows = new StackPanel();
        void AddMouseRow((string Title, MouseKey Key, MouseGesture Gesture, Func<ButtonBindings, MouseAction> Get, Action<ButtonBindings, MouseAction> Set) slot)
        {
            var action = slot.Get(S(ctx, s => s.Buttons));
            var slotName = SettingsStore.Slot(slot.Key, slot.Gesture);
            var work = Ui.ComboFit(Enum.GetValues<MouseAction>(), action, a =>
            {
                Set(ctx, s => slot.Set(s.Buttons, a), "Buttons");
                RebuildButtons();
            }, a => T(a.Description()));
            work.ToolTip = T("«Своя команда» берётся из списка команд ниже. Кнопку клавиатуры убирает крестик рядом с её клавишей; кнопке мыши назначается «Ничего».");
            buttonRows.Children.Add(Ui.Row(Ui.Text(slot.Title, wrap: true), work));     // in a narrow window the label wraps, it is never cut
            if (action != MouseAction.Command)
                return;
            var current = S(ctx, s => s.ButtonCommands.TryGetValue(slotName, out var id) ? id : null);
            buttonRows.Children.Add(Ui.Row(Ui.Text("      " + T("Команда")), CommandPicker(current, (s, id) =>
            {
                if (id is null)
                    s.ButtonCommands.Remove(slotName);
                else
                    s.ButtonCommands[slotName] = id;
            })));
        }
        var keyWaiting = Ui.Text("", JotUI.Label, wrap: true);
        var keyButtons = new Dictionary<string, Button>();       // the key buttons of the list by the id of their button: to show the one that was made
        UIElement? keySectionRow = null;             // the row «Keyboard» with the button that adds a key
        var addKeyButton = Ui.Button(T("Добавить кнопку с клавиатуры"), () => { });
        addKeyButton.ToolTip = T("Кнопка клавиатуры — любая клавиша или клавиша с Ctrl (можно с Shift). Экранная клавиатура Windows тоже годится. Пока клавиша назначена, программа в окне её не получает: Print Screen делает не снимок экрана, а то, что выбрано. «Диктовка (удерживать)»: удерживайте клавишу, говорите, отпустите — текст вставится.");
        addKeyButton.Click += (_, _) => CaptureKey(null);       // apart from the creation: the waiting itself changes the button
        void AddKeyRow(KeyboardButton button)
        {
            // The key is written on the button; a click on it waits for a new key.
            var keyButton = Ui.Button(button.Keys.Length > 0 ? KeyTrigger.Describe(button.Keys) : T("Клавиша не задана"), () => CaptureKey(button));
            keyButton.ToolTip = T("Нажмите, чтобы назначить кнопке другую клавишу.");
            keyButtons[button.Id] = keyButton;
            var remove = Ui.Button("×", () =>
            {
                Set(ctx, s => (s.KeyboardButtons ?? []).RemoveAll(b => b.Id == button.Id), nameof(AppSettings.KeyboardButtons));
                AiMouseDictation.Core.AppLog.Info($"keyboard button removed ({KeyTrigger.Describe(button.Keys)})");
                RebuildButtons();
            });
            remove.ToolTip = T("Убрать кнопку");
            // One row for a key, as for a button of the mouse: the key itself (a press on it gives it another key) with its cross, and what it does.
            var work = Ui.ComboFit(Enum.GetValues<MouseAction>(), button.Action, a =>
            {
                Set(ctx, s => (s.KeyboardButtons ?? []).First(b => b.Id == button.Id).Action = a, nameof(AppSettings.KeyboardButtons));
                RebuildButtons();
            }, a => T(a.Description()));
            work.ToolTip = T("«Своя команда» берётся из списка команд ниже. Кнопку клавиатуры убирает крестик рядом с её клавишей; кнопке мыши назначается «Ничего».");
            buttonRows.Children.Add(Ui.Row(Ui.Horizontal(keyButton, remove), work));
            if (button.Action != MouseAction.Command)
                return;
            buttonRows.Children.Add(Ui.Row(Ui.Text("      " + T("Команда")), CommandPicker(button.CommandId, (s, id) => (s.KeyboardButtons ?? []).First(b => b.Id == button.Id).CommandId = id)));
        }
        // What is said under the buttons when a key is taken: the key, the work of the button and how to use it — for a key
        // of the on-screen keyboard (it is tapped, not held) in so many words.
        string SaidAbout(string keys, MouseAction work, bool fromScreen) =>
            T("Готово: {0} — {1}.", KeyTrigger.Describe(keys), T(work.Description()))
                + (work == MouseAction.DictateHold ? T(" Удерживайте клавишу, говорите, отпустите — текст вставится.") : "")
                + (fromScreen ? T(" Клавиша пришла с экранной клавиатуры: её нажимают, а не удерживают — нажатие начинает диктовку «без рук», ещё одно нажатие заканчивает и вставляет текст. Другую работу выберите в строке кнопки.") : "");
        void CaptureKey(KeyboardButton? button)
        {
            if (ctx.Keyboard is not { } hook)
                return;
            void Wait(string words)
            {
                addKeyButton.IsEnabled = false;
                // The wait is seen at once: the line takes the colour of the app, grows bold and says what to press.
                keyWaiting.Text = words;
                keyWaiting.FontWeight = FontWeights.SemiBold;
                keyWaiting.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Primary");
                // The hook gives the next key to this page and swallows it: the window in front does not get it.
                hook.Captured = (vk, modifiers, injected) =>
                {
                    Application.Current.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        hook.Captured = null;
                        addKeyButton.IsEnabled = true;
                        keyWaiting.FontWeight = FontWeights.Normal;
                        keyWaiting.SetResourceReference(TextBlock.ForegroundProperty, "Brush.OnSurface");
                        if (vk == 0x1B)
                        {
                            keyWaiting.Text = "";
                            return;
                        }
                        // Alt or Win in the combination is not taken. The hook swallows the key of the button alone; Alt and
                        // Win go on to the system, and for it they are let go without another key: a classic program puts the
                        // focus into its menu (and the letters typed after pull its commands), and Windows opens «Start».
                        // The page says so and goes on waiting.
                        if ((modifiers & (KeyTrigger.Alt | KeyTrigger.Win)) != 0)
                            Wait(T("С Alt или Win клавиша не подходит: Windows открывает своё меню, когда их отпускают без другой клавиши. Нажмите клавишу отдельно или с Ctrl (можно с Shift). Esc — отмена."));
                        else
                            Taken(vk, modifiers, injected);
                    }));
                    return true;
                };
            }
            void Taken(ushort vk, ushort modifiers, bool injected)
            {
                var keys = KeyTrigger.Format(vk, modifiers);
                string madeId = "", made = "changed";
                var work = MouseAction.Disabled;
                var madeForScreen = injected && button is null;
                Set(ctx, s =>
                {
                    var buttons = s.KeyboardButtons ??= [];
                    // One key is one button: a button that had this key loses it.
                    foreach (var other in buttons.Where(b => b.Id != button?.Id && b.Keys == keys))
                        other.Keys = "";
                    var mine = button is null ? null : buttons.FirstOrDefault(b => b.Id == button.Id);
                    if (mine is null)
                    {
                        // A key that a program sent — the on-screen keyboard of Windows — is tapped, not held: such a button is
                        // hands-free dictation from the start (a press begins it, the next press ends it and inserts). A key of
                        // a real keyboard is held.
                        mine = new KeyboardButton { Action = injected ? MouseAction.ToggleHandsFree : MouseAction.DictateHold };
                        buttons.Add(mine);
                        made = "added";
                    }
                    mine.Keys = keys;
                    madeId = mine.Id;
                    work = mine.Action;
                }, nameof(AppSettings.KeyboardButtons));
                AiMouseDictation.Core.AppLog.Info($"keyboard button {KeyTrigger.Describe(keys)}: {made}" + (injected ? " (sent by a program — the on-screen keyboard)" : ""));
                RebuildButtons();
                // What became of it is said, and stays said: the work of the button and how to use it.
                keyWaiting.Text = SaidAbout(keys, work, madeForScreen);
                if (keyButtons.TryGetValue(madeId, out var shown))
                {
                    // The page comes to the button, and the button flashes: the eye finds the row.
                    shown.BringIntoView();
                    var border = shown.BorderThickness;
                    var brush = shown.BorderBrush;
                    shown.BorderThickness = new Thickness(2);
                    shown.BorderBrush = SystemColors.HighlightBrush;
                    var back = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
                    back.Tick += (_, _) => { back.Stop(); shown.BorderThickness = border; shown.BorderBrush = brush; };
                    back.Start();
                }
            }
            Wait(T("Жду клавишу: нажмите Print Screen или любую другую — на обычной или на экранной клавиатуре. С Ctrl (можно с Shift), если нужно. Esc — отмена."));
        }

        void RebuildButtons()
        {
            buttonRows.Children.Clear();
            keyButtons.Clear();
            foreach (var slot in slotList)
                AddMouseRow(slot);
            buttonRows.Children.Add(Ui.Line());
            keySectionRow ??= Ui.Row(Ui.Text(T("Клавиатура")), Ui.Horizontal(addKeyButton));     // made once: the button may not get a second parent
            buttonRows.Children.Add(keySectionRow);
            foreach (var button in S(ctx, s => (s.KeyboardButtons ?? []).ToList()))
                AddKeyRow(button);
        }
        RebuildButtons();
        // As in Jot: rows of a label and a compact list, the long explanations in the hints, one sentence under the card.
        var buttonsCard = Ui.Card(T("Кнопки"),
            buttonRows,
            keyWaiting,
            Ui.Row(Ui.Text(T("Двойное нажатие — режим без рук")), Ui.Toggle("", S(ctx, s => s.DoubleTapLock), v => Set(ctx, s => s.DoubleTapLock = v, nameof(AppSettings.DoubleTapLock)))),
            Ui.Subtitle(T("Короткий щелчок голосовой кнопки переключает режим «без рук»; удержание всегда работает как «нажал — говорю, отпустил — вставилось». Двойной щелчок распознаётся по двум щелчкам подряд.")));

        // ---- the commands of the user's own list
        var commandRows = new StackPanel();
        void AddCommandRow(QuickCommand command)
        {
            var name = Ui.TextBox(command.Label, v => Set(ctx, s => (s.Commands ?? []).First(c => c.Id == command.Id).Label = v, nameof(AppSettings.Commands)), 200);
            var value = Ui.TextBox(command.Value, v => Set(ctx, s => (s.Commands ?? []).First(c => c.Id == command.Id).Value = v, nameof(AppSettings.Commands)), double.NaN);      // as wide as the row is
            if (command.Kind == QuickCommandKind.Macro)
            {
                value.AcceptsReturn = true;
                value.Height = 96;
                value.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            }
            var remove = Ui.Button("×", () => RemoveCommand(command));
            remove.ToolTip = T("Убрать команду");
            var kind = Ui.ComboFit(new[] { QuickCommandKind.Text, QuickCommandKind.Keys, QuickCommandKind.Open, QuickCommandKind.Macro }, command.Kind, k =>
            {
                Set(ctx, s => (s.Commands ?? []).First(c => c.Id == command.Id).Kind = k, nameof(AppSettings.Commands));
                RebuildCommands();
            }, k => T(k.Description()));
            commandRows.Children.Add(Ui.Row(name, Ui.Horizontal(kind, remove)));
            value.ToolTip = T("Текст, клавиши или адрес");
            if (command.Kind == QuickCommandKind.Keys)
            {
                // The keys are pressed, not typed: the user types on the on-screen keyboard, and its Print Screen takes a
                // picture instead of writing «printscreen» (2026-12-19). The button takes the keys pressed — as for a button of the keyboard.
                value.Width = double.NaN;
                var record = Ui.Button(T("Нажать клавиши…"), () => RecordKeys(command));
                record.ToolTip = T("Нажмите кнопку, затем — клавиши: они запишутся в команду (Print Screen с экранной клавиатуры тоже). Esc — отмена.");
                commandRows.Children.Add(Ui.FieldAndButton(value, record));
            }
            else
                commandRows.Children.Add(Ui.Fill(Ui.Text(command.Kind == QuickCommandKind.Macro ? T("Шаги макроса") : T("Текст, клавиши или адрес")), value));
            if (command.Kind == QuickCommandKind.Macro)
                commandRows.Children.Add(Ui.Subtitle(T("Строка — шаг: клавиши (ctrl+shift+m, enter), sleep 500 (пауза в миллисекундах), text Привет (напечатать), open notepad (открыть программу или адрес).")));
        }
        // The keys of a command are pressed, not typed: the page waits for them as it does for the key of a button, and
        // swallows them — Print Screen of the on-screen keyboard writes «printscreen» and takes no picture (0.1.29).
        var commandWaiting = Ui.Text("", JotUI.Label, wrap: true);
        void RecordKeys(QuickCommand command)
        {
            if (ctx.Keyboard is not { } hook)
                return;
            hook.Captured = (vk, modifiers, injected) =>
            {
                Application.Current.Dispatcher.BeginInvoke(new Action(() =>
                {
                    hook.Captured = null;
                    if (vk == 0x1B)
                    {
                        commandWaiting.Text = "";
                        return;
                    }
                    var keys = KeyTrigger.Format(vk, modifiers);
                    Set(ctx, s => (s.Commands ?? []).First(c => c.Id == command.Id).Value = keys, nameof(AppSettings.Commands));
                    AiMouseDictation.Core.AppLog.Info($"command keys {KeyTrigger.Describe(keys)} taken" + (injected ? " (sent by a program — the on-screen keyboard)" : ""));
                    RebuildCommands();
                    commandWaiting.Text = T("Готово: {0}. Ячейка команды — в быстром меню; чтобы заменить клавиши, нажмите «Нажать клавиши…» ещё раз.", KeyTrigger.Describe(keys));
                }));
                return true;
            };
            commandWaiting.Text = T("Нажмите клавиши — Print Screen тоже годится, на обычной или на экранной клавиатуре. Esc — отмена.");
        }
        void RebuildCommands()
        {
            commandRows.Children.Clear();
            foreach (var command in S(ctx, s => (s.Commands ?? []).ToList()))
                AddCommandRow(command);
            if (commandRows.Children.Count == 0)
                commandRows.Children.Add(Ui.Subtitle(T("Команд пока нет. «Добавить команду» — и она появится в меню, а любой кнопке её можно назначить.")));
        }
        void AddCommand()
        {
            Set(ctx, s =>
            {
                var command = new QuickCommand { Kind = QuickCommandKind.Keys };
                (s.Commands ??= []).Add(command);
                // A new command is a cell of the quick menu at once.
                (s.MenuCells ??= QuickCells.StandardCells()).Add(new QuickCell { Item = QuickCells.OfCommand(command.Id) });
            }, nameof(AppSettings.Commands));
            RebuildCommands();
            RebuildButtons();             // the lists of commands of the buttons show the new command at once
        }
        void RemoveCommand(QuickCommand command)
        {
            Set(ctx, s =>
            {
                (s.Commands ?? []).RemoveAll(c => c.Id == command.Id);
                s.MenuCells?.RemoveAll(c => QuickCells.IsCommand(c.Item) && QuickCells.CommandId(c.Item) == command.Id);
                foreach (var gone in s.ButtonCommands.Where(pair => pair.Value == command.Id).Select(pair => pair.Key).ToList())
                {
                    s.ButtonCommands.Remove(gone);
                    // A button of the mouse that did this command does nothing from now on.
                    var slot = Array.Find(slotList, item => SettingsStore.Slot(item.Key, item.Gesture) == gone);
                    if (slot.Title is not null)
                        slot.Set(s.Buttons, MouseAction.Disabled);
                }
                foreach (var button in s.KeyboardButtons ?? [])
                    if (button.CommandId == command.Id)
                        button.Action = MouseAction.Disabled;
            }, nameof(AppSettings.Commands));
            RebuildCommands();
            RebuildButtons();
        }
        RebuildCommands();
        var commandsCard = Ui.Card(T("Свои команды"),
            Ui.Subtitle(T("Команда — то, что может сделать любая кнопка или ячейка меню: вставить текст, нажать клавиши (комбинация вроде ctrl+shift+m), открыть ссылку или программу или выполнить макрос из шагов.")),
            commandRows,
            commandWaiting,
            Ui.Horizontal(Ui.Button(T("Добавить команду"), AddCommand)));

        // ---- the quick menu: its cells are widgets
        // What the cells are and how they change is said by the hints of the two buttons, not by a paragraph over them.
        var openMenu = Ui.Button(T("Открыть меню сейчас"), ctx.OpenQuickMenu);
        openMenu.ToolTip = T("Меню открывается удержанием кнопки «Поиск». Его ячейки — как виджеты на сетке: правый клик по ячейке — что она делает, шире или уже, выше или ниже, убрать; «＋» в конце — добавить ячейку (стандартную или команду из списка).");
        var standardCells = Ui.Button(T("Вернуть стандартные ячейки"), () =>
            Set(ctx, s => s.MenuCells = QuickCells.StandardCells(), nameof(AppSettings.MenuCells)));
        standardCells.ToolTip = T("Меню открывается удержанием кнопки «Поиск». Его ячейки — как виджеты на сетке: правый клик по ячейке — что она делает, шире или уже, выше или ниже, убрать; «＋» в конце — добавить ячейку (стандартную или команду из списка).");
        var menuCard = Ui.Card(T("Быстрое меню"),
            Ui.Subtitle(T("Меню открывается удержанием кнопки «Поиск». Ячейки — как виджеты на сетке: правый клик по ячейке меняет её, «＋» в конце добавляет.")),
            Ui.Horizontal(openMenu, standardCells));

        Parts["buttons"] = (buttonsCard, menuCard);       // `--render-part buttons`: the picture of these cards
        var checkCard = Ui.Card(T("Проверка кнопок"), test, pills, last, keyPills, lastKey);
        Parts["check"] = (checkCard, checkCard);          // `--render-part check`: the card of the check of the buttons

        RefreshMouse();
        var page = Ui.Page(T("Мышь и кнопки"), Ui.Stack(mouseCard, toggles, buttonsCard, commandsCard, menuCard,
                checkCard, Ui.Card(T("Монитор пакетов"), monitor)),
            Ui.Subtitle(T("AiMouse M108L: USB-приёмник или Bluetooth.")));
        // The sample of a screenshot session shows the page as it is after Print Screen came from the on-screen keyboard:
        // what became of the key is said under the buttons, and the card «Проверка кнопок» shows the key and what it is.
        if (ButtonsSample && ctx.Tray.TestMode && S(ctx, s => s.KeyboardButtons?.FirstOrDefault(b => b.Keys == "printscreen")) is { } printScreen)
        {
            OnKeySeen(new AiMouseDictation.Core.Input.KeySeen(0x2C, true, printScreen, true, false));
        }
        page.Unloaded += (_, _) => ctx.Keyboard?.Captured = null;      // the page is gone: no key is caught for it any more
        page.Unloaded += (_, _) => { if (ctx.Keyboard is { } keysGone) keysGone.Seen -= KeysSeen; };      // and no key is told to it
        return page;
    }

    // ---------------------------------------------------------------- microphone for programs

    private enum InstallWord { Info, Error, Success }

    /// <summary>What a screenshot session shows of the installation on the page «Microphone for programs»: "failed"
    /// or "waiting" — the words the user sees in those cases; otherwise everything as if it were installed.</summary>
    public static string? InstallSample { get; set; }

    /// <summary>A screenshot session shows the page «Mouse & buttons» with a key of the keyboard and a command of every
    /// kind (`--buttons-sample`); without it the page of a fresh data folder has nothing of the user's own to show.</summary>
    public static bool ButtonsSample { get; set; }

    /// <summary>The parts of a page a picture can be cut to (`--render-part &lt;name&gt;`): the first and the last card.</summary>
    public static readonly Dictionary<string, (UIElement First, UIElement Last)> Parts = [];

    public static (UIElement First, UIElement Last)? Part(string name) => Parts.TryGetValue(name, out var span) ? span : null;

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
            TranscriptionProvider.TinyAsr => T("На этом компьютере (TinyASR)"),
            _ => T("На этом компьютере (Parakeet v3)"),
        };
        var engines = EngineOrder;
        // What works now, in one line under the list: the choice works at once, and with the local engine the line says whether
        // its model is there and what to press. Until 0.1.24 nothing on the page told whether the engine had switched: on
        // 2026-12-09 the user chose the local engine and dictated — and took the silence of the model being loaded (seven
        // seconds without a word) for a switch that had not happened.
        var engineStatus = Ui.Text("", JotUI.Body, FontWeights.SemiBold, wrap: true);
        Action refreshCard = () => { };
        System.Windows.Controls.ComboBox provider = null!;
        var following = false;
        void RefreshEngine()
        {
            // The engine may change by itself while the page is open (TinyASR): the list follows, and that is no choice.
            if (provider is not null && LocalSample is null)
            {
                following = true;
                provider.SelectedIndex = Array.IndexOf(engines, ShownEngine(ctx));
                following = false;
            }
            if (TinyAsrStatus(ctx) is { } tiny)
            {
                (engineStatus.Text, engineStatus.Foreground) = tiny;
                return;
            }
            var look = LocalLook.Of(ctx, TranscriptionProvider.Local);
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
        void Choose(TranscriptionProvider engine)
        {
            // The list is turned as when the user chooses in it: the page hears of it and follows.
            var index = Array.IndexOf(engines, engine);
            if (provider.SelectedIndex != index)
                provider.SelectedIndex = index;
        }
        provider = Ui.Combo(engines, ShownEngine(ctx), v =>
        {
            if (following)
                return;
            // The engine works from this moment. The installation of Parakeet is not begun here — only by the button of its
            // card (0.1.25). TinyASR downloads its model by itself and comes on when it works.
            ctx.Engines.Switch.Choose(v);
            RefreshEngine();
            refreshCard();
        }, NameOf);
        var providerCard = Ui.Card(T("Движок распознавания"),
            Ui.Row(Ui.Text(T("Движок")), provider),
            engineStatus,
            Ui.Subtitle(T("Выбранный движок начинает работать сразу — ничего сохранять не нужно. TinyASR включается, когда скачается его модель: до этого диктует прежний движок. Облако MicLink работает без ключа: модель 61 понимает 32 языка, от русского и английского до японского и иврита. Deepgram и Gemini подключаются со своим ключом на странице «Ключи API».")),
            Ui.Row(Ui.Text(T("Язык для TinyASR и MicLink")), Ui.Combo(MicLinkOptions.LanguagesInUserOrder.ToArray(), S(ctx, s => s.MicLinkLanguage), v =>
            {
                Set(ctx, s => s.MicLinkLanguage = v, nameof(AppSettings.MicLinkLanguage));
                RefreshEngine();                     // TinyASR has three of these languages: the line says so for the others
            }, LanguageName)),
            Ui.Subtitle(T("TinyASR понимает русский, английский и украинский и обычно сам замечает, что вы заговорили по-английски. Облако MicLink язык не определяет: с неверным получается пустота или бессмыслица.")));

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

        var (tinyCard, refreshTiny, _) = LocalCard(ctx, TranscriptionProvider.TinyAsr, RefreshEngine, Choose, engineStatus, provider);
        var (localCard, refreshLocal, controls) = LocalCard(ctx, TranscriptionProvider.Local, RefreshEngine, Choose, engineStatus, provider);
        if (ctx.Tray.TestMode)
            LastLocalControls = controls;
        refreshCard = () =>
        {
            refreshTiny();
            refreshLocal();
        };
        // A screenshot session with the engine of the sample chosen: the list shows it chosen too.
        if (ctx.Tray.TestMode && LocalLook.Of(ctx, TranscriptionProvider.Local).Chosen)
            provider.SelectedIndex = Array.IndexOf(engines, TranscriptionProvider.Local);
        var body = Ui.Stack(providerCard, tinyCard, localCard, deepgram, gemini);
        return Ui.Page(T("Диктовка"), body, Ui.Subtitle(T("Какая модель слушает и что делает с текстом.")));
    }

    // ---------------------------------------------------------------- local model

    /// <summary>The engines as the list shows them: those of this computer first, the default one at the head.</summary>
    private static readonly TranscriptionProvider[] EngineOrder =
        [TranscriptionProvider.TinyAsr, TranscriptionProvider.Local, TranscriptionProvider.MicLink, TranscriptionProvider.Deepgram, TranscriptionProvider.Gemini];

    /// <summary>The engine the list shows: TinyASR from the moment it is to come on, whoever dictates until then.</summary>
    private static TranscriptionProvider ShownEngine(AppContext ctx) => S(ctx, s => s.SwitchToTinyAsr ? TranscriptionProvider.TinyAsr : s.Provider);

    /// <summary>The line of the engine while it is TinyASR or TinyASR is on its way: who dictates now and what is awaited. Null
    /// when TinyASR has nothing to do with it.</summary>
    private static (string Text, Brush Color)? TinyAsrStatus(AppContext ctx)
    {
        var model = ctx.Engines.TinyAsr.Model;
        if (ctx.Engines.Switch.Pending)
        {
            var now = S(ctx, s => s.Provider) switch
            {
                TranscriptionProvider.Local => T("Сейчас диктует: Parakeet v3 на этом компьютере."),
                TranscriptionProvider.Deepgram => T("Сейчас диктует: Deepgram Nova-3 — нужен ключ на странице «Ключи API»."),
                TranscriptionProvider.Gemini => T("Сейчас диктует: Google Gemini — нужен ключ на странице «Ключи API»."),
                _ => T("Сейчас диктует: облако MicLink (модель 61)."),
            } + " ";
            return ctx.Engines.Switch.LoadError is { } error ? (now + T("TinyASR скачан, но не запустился: {0}", error), Theme.Error)
                : model.State switch
                {
                    LocalModelState.Ready => (now + T("TinyASR скачан и сейчас включится."), Theme.OnSurface),
                    LocalModelState.Downloading => (now + T("TinyASR скачивается ({0:P0}) и включится сам.", model.Progress), Theme.OnSurface),
                    _ => (now + T("TinyASR включится сам, когда скачается его модель: программа повторяет попытку каждые 10 минут и когда появляется сеть."), Theme.OnSurface),
                };
        }
        if (S(ctx, s => s.Provider) != TranscriptionProvider.TinyAsr)
            return null;
        return model.State switch
        {
            LocalModelState.Ready when TinyAsrLanguages.Of(S(ctx, s => s.MicLinkLanguage)) is null =>
                (T("Сейчас диктует: TinyASR на этом компьютере. Он понимает только русский, английский и украинский — для другого языка выберите другой движок."), Theme.Error),
            LocalModelState.Ready => (T("Сейчас диктует: TinyASR на этом компьютере — звук не покидает компьютер, интернет не нужен."), Theme.Success),
            LocalModelState.Downloading => (T("Движок TinyASR включён, но его модель ещё скачивается ({0:P0}): пока диктовки сохраняются в историю и распознаются после установки.", model.Progress), Theme.OnSurface),
            _ => (T("Движок TinyASR включён, но его модели нет на диске: нажмите «Установить модель» ниже — пока диктовки сохраняются в историю и распознаются после установки."), Theme.Error),
        };
    }

    /// <summary>What a screenshot session shows of the engine of Parakeet on the page «Dictation»: the state of its model — "missing",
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
        public static LocalLook Of(AppContext ctx, TranscriptionProvider engine)
        {
            var service = ctx.Engines.LocalOf(engine)!;
            var model = service.Model;
            var look = new LocalLook(ShownEngine(ctx) == engine, model.State, model.Progress, service.InMemory, model.Error);
            if (engine != TranscriptionProvider.Local || !ctx.Tray.TestMode || LocalSample is not { } sample)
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

    /// <summary>The card of a local engine: whether its model is installed, the installation with its progress (that of Parakeet
    /// is begun only by the button, that of TinyASR by the program too; the button next to it stops it), the press that
    /// turns the engine on once the model is there, and what the model is. It follows the model while the page is open, and
    /// <paramref name="refreshEngine"/> draws the line of the engine over it anew every time. Returns the card, its refresh and
    /// its controls (for a check).</summary>
    private static (UIElement Card, Action Refresh, LocalControls Controls) LocalCard(AppContext ctx, TranscriptionProvider engine, Action refreshEngine, Action<TranscriptionProvider> choose,
        TextBlock refreshEngineStatus, ComboBox comboProvider)
    {
        var local = ctx.Engines.LocalOf(engine)!;
        var model = local.Model;
        var tiny = engine == TranscriptionProvider.TinyAsr;
        var status = Ui.Text("", JotUI.Body, wrap: true);
        var progress = new ProgressBar { Minimum = 0, Maximum = 1, Height = 8, Margin = new Thickness(0, JotUI.Xs, 0, JotUI.Xs), Visibility = Visibility.Collapsed };
        Button install = null!, stop = null!, enable = null!;

        void Refresh()
        {
            var look = LocalLook.Of(ctx, engine);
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
                LocalModelState.Ready when tiny => (T("Модель установлена ({0:0} МБ). В память она загружается перед диктовкой меньше чем за секунду; после 30 минут без диктовок память освобождается.", size) + off, Theme.Success),
                LocalModelState.Ready => (T("Модель установлена ({0:0} МБ). В память она загружается перед диктовкой — несколько секунд — и занимает около 800 МБ; после 30 минут без диктовок память освобождается.", size) + off, Theme.Success),
                _ when look.Part > 0 => (T("Установка прервана — скачано {0:P0} из {1:0} МБ. «Продолжить установку» докачает остальное с того же места.", look.Part, size), Theme.Error),
                _ => (T("Модель не установлена: один раз нужно скачать {0:0} МБ с Hugging Face — кнопкой «Установить модель». Скачивание можно прервать: оно продолжится с того же места.", size), Theme.OnSurface),
            };
            refreshEngine();
        }

        install = Ui.Button(T("Установить модель"), () =>
        {
            if (!tiny)
            {
                model.DownloadInBackground();
                return;
            }
            // Its model is installed to dictate with it: the engine comes on by itself when the files are there.
            ctx.Engines.Switch.Choose(TranscriptionProvider.TinyAsr);
            Refresh();
        }, primary: true);
        stop = Ui.Button(T("Остановить"), () =>
        {
            if (tiny)
                ctx.Engines.Switch.Stop();
            else
                model.Stop();
        });
        enable = Ui.Button(tiny ? T("Включить движок TinyASR") : T("Включить движок «На этом компьютере»"), () => choose(engine), primary: true);
        void Changed() => Application.Current.Dispatcher.BeginInvoke(new Action(Refresh));
        void SettingChanged(string name)
        {
            if (name is nameof(AppSettings.Provider) or nameof(AppSettings.SwitchToTinyAsr))
                Changed();
        }
        void Loaded(object? sender, RoutedEventArgs e)
        {
            model.Changed += Changed;
            local.MemoryChanged += Changed;
            ctx.Settings.Changed += SettingChanged;
            Refresh();
        }
        void Unloaded(object sender, RoutedEventArgs e)
        {
            model.Changed -= Changed;
            local.MemoryChanged -= Changed;
            ctx.Settings.Changed -= SettingChanged;
        }
        var body = Ui.Stack(status, progress, Ui.Horizontal(install, stop), enable,
            Ui.Subtitle(tiny
                ? T("TinyASR (Telegram), лицензия Apache-2.0. Русский, английский и украинский; запятые, точки и заглавные буквы расставляет сама. Отвечает быстрее Parakeet v3 и занимает во много раз меньше памяти. Короткие команды с именами и названиями и английскую речь Parakeet v3 распознаёт точнее.")
                : T("NVIDIA Parakeet TDT 0.6B v3, лицензия CC-BY-4.0. 25 европейских языков — русский, английский, украинский и другие; язык модель определяет сама, поэтому язык кнопок и облака на неё не действует. Запятые, точки и заглавные буквы расставляет тоже она. Если первые слова фразы не попали в запись, текст может выйти без запятых.")),
            Ui.Button(T("Страница модели"), () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(model.Info.Page) { UseShellExecute = true })));
        body.Loaded += Loaded;
        body.Unloaded += Unloaded;
        Refresh();
        return (Ui.Card(tiny ? T("На этом компьютере (TinyASR)") : T("На этом компьютере (Parakeet v3)"), body), Refresh, new LocalControls(refreshEngineStatus, comboProvider, status, progress, install, stop, enable, body));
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
            var engines = EngineOrder;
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

    // ---------------------------------------------------------------- the page of the buttons (a check)

    /// <summary>
    /// The page «Мышь и кнопки» through its real controls, in a copy whose window is never shown (a check): a keyboard
    /// button is added from the page's wait for a key — Print Screen — and given another work; a command is added, made a
    /// macro and given to that button and to a button of the mouse, then taken away from everything; one key is one button;
    /// leaving the page ends the wait. Every step says what the settings hold. Nothing is pressed on the keyboard (the page
    /// is given the key the hook would bring), and no window is shown.
    /// </summary>
    public static async System.Threading.Tasks.Task<string> ButtonsProbe(AppContext ctx)
    {
        var page = Build("mouse", ctx);
        page.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        var lines = new List<string>();
        var failed = 0;
        void Check(bool held, string what, string detail = "")
        {
            if (!held)
                failed++;
            lines.Add((held ? "ok   " : "FAIL ") + what + (held || detail.Length == 0 ? "" : " — " + detail));
        }
        void Press(System.Windows.Controls.Primitives.ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        List<T> All<T>() where T : DependencyObject
        {
            var found = new List<T>();
            void Walk(DependencyObject node)
            {
                if (node is T match)
                    found.Add(match);
                foreach (var child in LogicalTreeHelper.GetChildren(node))
                    if (child is DependencyObject childObject)
                        Walk(childObject);
            }
            Walk(page);
            return found;
        }
        Button ButtonTitled(string title) => All<Button>().First(b => b.Content as string == title);
        string Held() => string.Join(" ; ", ctx.Settings.Read(s => (s.KeyboardButtons ?? []).Select(b => b.Id + ":" + b.Keys + ":" + b.Action + ":" + (b.CommandId ?? "-"))))
            + " | commands " + string.Join(" ; ", ctx.Settings.Read(s => (s.Commands ?? []).Select(c => c.Id + ":" + c.Kind)))
            + " | pickers " + string.Join(" ; ", Commands().Select(c => c.SelectedIndex + " of " + c.Items.Count));
        // The lists of what a button does (ten works) and of what a command is (four kinds); the lists of commands begin with the empty choice.
        var command = Array.IndexOf(Enum.GetValues<MouseAction>(), MouseAction.Command);
        List<ComboBox> Works() => All<ComboBox>().Where(c => c.Items.Count == Enum.GetValues<MouseAction>().Length).ToList();      // every list of the works, whatever is last
        List<ComboBox> Kinds() => All<ComboBox>().Where(c => c.Items.Count == 4).ToList();
        string Line(object item) => item.GetType().GetProperty("Description")?.GetValue(item)?.ToString() ?? item.ToString() ?? "";
        List<ComboBox> Commands() => All<ComboBox>().Where(c => c.Items.Count > 0 && Line(c.Items[0]!) == T("Не выбрана")).ToList();
        async System.Threading.Tasks.Task Take(ushort key, ushort modifiers, bool injected = false)
        {
            if (ctx.Keyboard?.Captured is not { } capture)
                throw new InvalidOperationException("the page does not wait for a key");
            capture(key, modifiers, injected);
            await System.Threading.Tasks.Task.Delay(250);          // the page takes the key in an operation of the interface
        }
        try
        {
            Check(ctx.Settings.Read(s => (s.KeyboardButtons ?? []).Count) == 0 && ctx.Settings.Read(s => (s.MenuCells ?? []).Count) == 7 && ctx.Settings.Read(s => (s.Commands ?? []).Count) == 0,
                "a fresh copy: no keyboard button, seven standard cells, no command");
            var addKey = ButtonTitled(T("Добавить кнопку с клавиатуры"));
            Press(addKey);
            Check(ctx.Keyboard?.Captured is not null && !addKey.IsEnabled, "the button «Add a keyboard button» makes the page wait for a key");
            await Take(0x2C, 0);
            Check(ctx.Settings.Read(s => (s.KeyboardButtons ?? []).Select(b => b.Keys + ":" + b.Action).ToList()) is ["printscreen:DictateHold"] && ctx.Keyboard?.Captured is null
                && ButtonTitled("Print Screen") is { IsEnabled: true }, "Print Screen given to the page: a button of dictation is written and the wait is over");
            Works()[^1].SelectedIndex = command;                  // «Своя команда» is the last of the works
            var seenCombos = string.Join(" ", All<ComboBox>().Select(c => c.Items.Count + ":" + (c.Items.Count > 0 ? c.Items[0]?.GetType().Name : "-")));
            Check(ctx.Settings.Read(s => s.KeyboardButtons![0].Action) == MouseAction.Command && Commands().Count == 1 && Commands()[0].SelectedIndex == 0,
                "another work chosen for the key: «Own command», and the page asks which command",
                $"work={ctx.Settings.Read(s => s.KeyboardButtons![0].Action)}; lists of commands {Commands().Count}; lists {seenCombos}");
            Press(ButtonTitled(T("Добавить команду")));
            var id = ctx.Settings.Read(s => s.Commands ?? []).Select(c => c.Id).FirstOrDefault() ?? "";
            Check(id.Length > 0 && ctx.Settings.Read(s => (s.Commands ?? []).Count) == 1 && ctx.Settings.Read(s => s.Commands![0].Kind) == QuickCommandKind.Keys
                && ctx.Settings.Read(s => (s.MenuCells ?? []).Count) == 8 && ctx.Settings.Read(s => s.MenuCells![7].Item) == "cmd:" + id, "«Add a command»: a command of keys, and a cell of it in the menu at once");
            var boxes = All<TextBox>();
            boxes[0].Text = "Mine";
            boxes[1].Text = "ctrl+shift+m";
            Check(ctx.Settings.Read(s => s.Commands![0].Label) == "Mine" && ctx.Settings.Read(s => s.Commands![0].Value) == "ctrl+shift+m", "the name and the keys of the command are written as they are typed");
            Commands()[0].SelectedIndex = 1;
            Check(ctx.Settings.Read(s => s.KeyboardButtons![0].CommandId) == id, "the command is given to the keyboard button", Held() + " | wanted " + id);
            Kinds()[0].SelectedIndex = 3;                         // the macro is the last of the kinds
            Check(ctx.Settings.Read(s => s.Commands![0].Kind) == QuickCommandKind.Macro && All<TextBox>().Any(t => t.AcceptsReturn), "the command made a macro: its steps are written in a box of many lines");
            All<TextBox>().First(t => t.AcceptsReturn).Text = "enter\nsleep 100\ntext Hello";
            Check(ctx.Settings.Read(s => s.Commands![0].Value) == "enter\nsleep 100\ntext Hello" && AiMouseDictation.Core.Mouse.Macro.Parse(ctx.Settings.Read(s => s.Commands![0].Value)).Steps is { Count: 3 },
                "the steps of the macro are kept line by line and read as three steps");
            Works()[0].SelectedIndex = command;                   // the short click of the voice button
            Check(ctx.Settings.Read(s => s.Buttons.PrimaryClick) == MouseAction.Command && Commands().Count == 2, "a button of the mouse gets «Own command» too, and asks which");
            Commands()[0].SelectedIndex = 1;
            Check(ctx.Settings.Read(s => s.ButtonCommands.TryGetValue("PrimaryClick", out var ofClick) && ofClick == id), "the command is given to the button of the mouse by the name of its place");
            Press(All<Button>().First(b => b.ToolTip as string == T("Убрать команду")));
            Check(ctx.Settings.Read(s => (s.Commands ?? []).Count) == 0 && ctx.Settings.Read(s => (s.MenuCells ?? []).Count) == 7
                && ctx.Settings.Read(s => s.KeyboardButtons![0].Action) == MouseAction.Disabled && ctx.Settings.Read(s => s.Buttons.PrimaryClick) == MouseAction.Disabled
                && ctx.Settings.Read(s => s.ButtonCommands.ContainsKey("PrimaryClick")) is false, "the command taken away: its cell, and both buttons that did it have «Nothing»");
            Press(All<Button>().First(b => b.ToolTip as string == T("Убрать кнопку")));
            Check(ctx.Settings.Read(s => (s.KeyboardButtons ?? []).Count) == 0, "the keyboard button is taken away by its cross");
            Press(ButtonTitled(T("Добавить кнопку с клавиатуры")));
            page.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
            Check(ctx.Keyboard?.Captured is null, "the page left while it waited for a key: nothing is caught any more");
            page.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            Press(ButtonTitled(T("Добавить кнопку с клавиатуры")));
            await Take(0x50, AiMouseDictation.Core.Mouse.KeyTrigger.Alt);
            Check(ctx.Settings.Read(s => (s.KeyboardButtons ?? []).Count) == 0 && ctx.Keyboard?.Captured is not null
                && All<TextBlock>().Any(t => t.Text == T("С Alt или Win клавиша не подходит: Windows открывает своё меню, когда их отпускают без другой клавиши. Нажмите клавишу отдельно или с Ctrl (можно с Shift). Esc — отмена.")),
                "Alt held while a key is given: the key is not taken, the page says why and goes on waiting", Held());
            await Take(0x5A, AiMouseDictation.Core.Mouse.KeyTrigger.Win | AiMouseDictation.Core.Mouse.KeyTrigger.Ctrl);
            Check(ctx.Settings.Read(s => (s.KeyboardButtons ?? []).Count) == 0 && ctx.Keyboard?.Captured is not null
                && All<TextBlock>().Any(t => t.Text == T("С Alt или Win клавиша не подходит: Windows открывает своё меню, когда их отпускают без другой клавиши. Нажмите клавишу отдельно или с Ctrl (можно с Shift). Esc — отмена.")),
                "Win held while a key is given: the same — not taken, the wait goes on", Held());
            Press(ButtonTitled(T("Добавить кнопку с клавиатуры")));
            await Take(0x2C, 0);
            Press(ButtonTitled(T("Добавить кнопку с клавиатуры")));
            await Take(0x50, AiMouseDictation.Core.Mouse.KeyTrigger.Ctrl | AiMouseDictation.Core.Mouse.KeyTrigger.Shift);
            Check(ctx.Settings.Read(s => (s.KeyboardButtons ?? []).Select(b => b.Keys).ToList()) is ["printscreen", "ctrl+shift+p"]
                && ButtonTitled("Ctrl + Shift + P") is not null && ButtonTitled("Print Screen") is not null,
                "after the two that were not taken: Print Screen, then a key with Ctrl and Shift — two buttons, each named by its key", Held());
            Press(ButtonTitled(T("Добавить кнопку с клавиатуры")));
            await Take(0x2C, 0);
            Check(ctx.Settings.Read(s => (s.KeyboardButtons ?? []).Select(b => b.Keys).ToList()) is ["", "ctrl+shift+p", "printscreen"]
                && All<Button>().Any(b => b.Content as string == T("Клавиша не задана")), "the same key once more: the button that had it loses it — one key is one button", Held());
            Press(ButtonTitled(T("Добавить кнопку с клавиатуры")));
            await Take(0xA3, 0);
            Check(ctx.Settings.Read(s => (s.KeyboardButtons ?? []).Select(b => b.Keys).ToList()) is ["", "ctrl+shift+p", "printscreen", "rctrl"]
                && All<Button>().Any(b => b.Content as string == T("Правый Ctrl")), "the right Ctrl pressed alone is the key of a button too");
            Press(ButtonTitled(T("Добавить кнопку с клавиатуры")));
            Check(All<TextBlock>().Any(t => t.Text == T("Жду клавишу: нажмите Print Screen или любую другую — на обычной или на экранной клавиатуре. С Ctrl (можно с Shift), если нужно. Esc — отмена.")),
                "the wait for a key is said on the page, in so many words");
            await Take(0x21, 0, injected: true);                 // Page Up, sent by a program — the way the on-screen keyboard sends it
            Check(ctx.Settings.Read(s => (s.KeyboardButtons ?? []).Select(b => b.Keys + ":" + b.Action).ToList()) is [":DictateHold", "ctrl+shift+p:DictateHold", "printscreen:DictateHold", "rctrl:DictateHold", "pageup:ToggleHandsFree"],
                "a key sent by a program (the on-screen keyboard of Windows) is taken too, and such a button is hands-free dictation from the start", Held());
            var saidOfKey = All<TextBlock>().Select(t => t.Text).FirstOrDefault(text => text.StartsWith(T("Готово: {0} — {1}.").Split('{')[0])) ?? "";
            Check(saidOfKey == T("Готово: {0} — {1}.", "Page Up", T(MouseAction.ToggleHandsFree.Description())) + T(" Клавиша пришла с экранной клавиатуры: её нажимают, а не удерживают — нажатие начинает диктовку «без рук», ещё одно нажатие заканчивает и вставляет текст. Другую работу выберите в строке кнопки."),
                "the page says it is done — the key, the work of the button and how a key of the on-screen keyboard is used", saidOfKey);
            Check(ButtonTitled("Page Up") is { IsEnabled: true } && ButtonTitled(T("Добавить кнопку с клавиатуры")) is { IsEnabled: true }, "the new button «Page Up» is in the list, and the page takes the next key again");
            // The keys of a command are taken by a press, as the key of a button is: Print Screen sent by a program writes «printscreen».
            Press(ButtonTitled(T("Добавить команду")));
            Check(All<Button>().Any(b => b.Content as string == T("Нажать клавиши…") && b.IsEnabled) && ctx.Settings.Read(s => (s.Commands ?? []).Any(c => c.Kind == QuickCommandKind.Keys)),
                "a new command presses keys, and its row has the button that takes them", Held());
            Press(All<Button>().Last(b => b.Content as string == T("Нажать клавиши…")));
            Check(All<TextBlock>().Any(t => t.Text == T("Нажмите клавиши — Print Screen тоже годится, на обычной или на экранной клавиатуре. Esc — отмена.")), "the page says it waits for the keys of the command");
            await Take(0x2C, 0, injected: true);             // Print Screen, sent by a program — the on-screen keyboard
            var noted = ctx.Settings.Read(s => (s.Commands ?? []).ToList())[^1];
            Check(noted.Kind == QuickCommandKind.Keys && noted.Value == "printscreen" && ctx.Settings.Read(s => (s.KeyboardButtons ?? []).Count) == 5
                && All<TextBlock>().Any(t => t.Text == T("Готово: {0}. Ячейка команды — в быстром меню; чтобы заменить клавиши, нажмите «Нажать клавиши…» ещё раз.", "Print Screen")),
                "Print Screen sent by a program is written into the command as its keys — no picture is taken, no button of the keyboard is made — and the page says it is done", Held() + " | " + noted.Value);
        }
        catch (Exception e)
        {
            Check(false, "the probe stopped: " + e.GetType().Name + ": " + e.Message);
        }
        lines.Insert(0, $"buttons page probe: {lines.Count(line => line.StartsWith("ok"))} held, {failed} failed");
        return string.Join(Environment.NewLine, lines);
    }

    // ---------------------------------------------------------------- general

    private enum IdleIndicatorPlace { Top, Bottom, Hidden }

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
        var buttons = Ui.Card(T("Клавиши и кнопки"),
            Ui.Button(T("Настроить кнопки…"), () => ctx.OpenPage("mouse")));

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

        var body = Ui.Stack(general, buttons);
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
                Ui.Text(T("С движками «На этом компьютере» звук не покидает компьютер: модель TinyASR (Telegram) или Parakeet v3 (NVIDIA) распознаёт его здесь. Файлы модели скачиваются один раз с Hugging Face: TinyASR ({0:0} МБ) — сами, когда выбран этот движок, Parakeet ({1:0} МБ) — по кнопке.", ctx.Engines.TinyAsr.Model.TotalBytes / 1048576.0, LocalModel.Parts.Sum(part => part.Size) / 1048576.0), JotUI.Body, wrap: true),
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
                Ui.Text(T("Локальное распознавание: TinyASR (Apache-2.0) — библиотека dkaraush/tinyasr и модели Telegram; определение речи — Silero VAD (MIT)."), JotUI.Body, wrap: true),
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
