using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AiMouseDictation.App.Design;
using System.IO;
using System.Text;
using AiMouseDictation.Core.Dictionary;
using AiMouseDictation.Core.Engines.Deepgram;
using AiMouseDictation.Core.Engines.MicLink;
using AiMouseDictation.Core.History;
using AiMouseDictation.Core.Input;
using AiMouseDictation.Core.Mouse;
using AiMouseDictation.Core.Platform;
using AiMouseDictation.App.Updates;
using AiMouseDictation.Core.Sessions;
using AiMouseDictation.Core.Updates;
using AiMouseDictation.Core.Storage;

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
        "dictation" => Dictation(ctx),
        "general" => General(ctx),
        "privacy" => Privacy(ctx),
        "keys" => Keys(ctx),
        _ => About(ctx),
    };

    // ---------------------------------------------------------------- history

    private static string Chip(SessionMeta m) => m.Status switch
    {
        SessionStatus.AwaitingChip => "Готово к вставке",
        SessionStatus.Cancelled => "Отменено",
        SessionStatus.Failed => "Ошибка: " + (m.ErrorCode ?? "?"),
        SessionStatus.QueuedForRetry => "В очереди на распознавание",
        SessionStatus.Recovered => "Восстановлено",
        SessionStatus.CopiedToClipboard => "Скопировано",
        SessionStatus.Inserted => "Вставлено",
        _ => "",
    };

    private static string StatusName(SessionStatus status) => status switch
    {
        SessionStatus.Inserted => "Вставлено в окно",
        SessionStatus.CopiedToClipboard => "Скопировано в буфер обмена",
        SessionStatus.AwaitingChip => "Готово к вставке",
        SessionStatus.Recovered => "Восстановлено — скопируйте текст",
        SessionStatus.QueuedForRetry => "В очереди — повторится автоматически",
        SessionStatus.Cancelled => "Отменено",
        SessionStatus.Failed => "Ошибка",
        SessionStatus.Silent => "Речь не обнаружена",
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
        statLine.Children.Add(Ui.Text($"  {stats.TotalWords} слов · {stats.Dictations} диктовок · {(stats.AvgWordsPerMinute > 0 ? $"{stats.AvgWordsPerMinute:0} слов в минуту" : "—")}", JotUI.Label));
        statLine.VerticalAlignment = VerticalAlignment.Center;

        var search = Ui.TextBox("", _ => { }, 340);
        search.ToolTip = "Поиск по тексту и приложениям";
        search.HorizontalAlignment = HorizontalAlignment.Left;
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
            Text = "Выберите запись, чтобы увидеть её целиком.",
        };
        SessionMeta? selected = null;
        var audioPath = "";
        var player = new MediaPlayer();
        var playButton = Ui.Button("Воспроизвести звук", () =>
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
                lines.Add("Исходный текст: " + m.RawTranscript);
            }
            lines.Add("");
            lines.Add("Куда: " + (m.TargetAppId ?? "?") + " — " + (m.TargetAppName ?? ""));
            if (m.AudioDurationSeconds is { } d)
                lines.Add($"Длительность: {d:0.0} с");
            if (m.PipelineSeconds is { } p)
                lines.Add($"Обработка: {p:0.00} с");
            lines.Add("Статус: " + StatusName(m.Status));
            if (m.ErrorMessage is not null)
                lines.Add("Подробности: " + (m.ErrorMessage.Length > 160 ? m.ErrorMessage[..160] : m.ErrorMessage));
            if (m.ModelId is not null)
                lines.Add("Модель: " + m.ModelId);
            lines.Add(audioPath.Length > 0 && File.Exists(audioPath) ? "Звук записи сохранён." : "Звук записи удалён по сроку хранения или не записывался.");
            playButton.IsEnabled = audioPath.Length > 0 && File.Exists(audioPath);
            detail.Text = string.Join(Environment.NewLine, lines);
        }
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is ListBoxItem { Tag: SessionMeta m })
                Show(m);
        };
        var buttons = Ui.Horizontal(
            Ui.Button("Вставить снова", () => { if (selected is not null) ctx.Insertion.InsertIntoForeground(selected.DisplayText); }),
            Ui.Button("Копировать", () => { if (selected is not null) System.Windows.Clipboard.SetText(selected.DisplayText); }),
            playButton,
            Ui.Button("Стоп", () => player.Stop()),
            Ui.Button("Повторить распознавание", () =>
            {
                if (selected is not null)
                    _ = ctx.Retry.RetryAsync(selected, CancellationToken.None);
            }),
            Ui.Button("Удалить", () => { if (selected is not null) ctx.History.Discard(selected.Id); }),
            Ui.Button("Удалить всю историю", () => ctx.History.DeleteAll()));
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
                    meta += seconds.ToString("0") + " с · ";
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
                list.Items.Add(new ListBoxItem { Content = Ui.Text("Пока ничего нет — зажмите голосовую кнопку и скажите что-нибудь.", JotUI.Body), IsEnabled = false });
        }
        search.TextChanged += (_, _) => Refresh();
        // The coordinator writes history from its own thread: the page refreshes on the UI thread.
        void RefreshOnUi() => Application.Current.Dispatcher.BeginInvoke(Refresh);
        ctx.History.Changed += RefreshOnUi;
        stack.Unloaded += (_, _) => ctx.History.Changed -= RefreshOnUi;
        Refresh();
        return Ui.Page("История", stack);
    }

    // ---------------------------------------------------------------- dictionary

    private static UIElement Dictionary(AppContext ctx)
    {
        var store = ctx.Dictionary;
        var search = Ui.TextBox("", _ => { }, 320);
        search.ToolTip = "Поиск по термину или написанию";
        search.HorizontalAlignment = HorizontalAlignment.Left;
        var list = Ui.List(300);
        var term = Ui.TextBox("", _ => { }, 280);
        var misspelling = Ui.TextBox("", _ => { }, 280);
        var status = Ui.Text("", JotUI.Label, wrap: true);
        DictionaryEntry? selected = null;
        list.SelectionChanged += (_, _) => selected = (list.SelectedItem as ListBoxItem)?.Tag as DictionaryEntry;
        var add = Ui.Button("Добавить", () =>
        {
            var entry = store.Add(term.Text, misspelling.Text);
            status.Text = entry is null ? "Не добавлено: термин пустой, длиннее 60 знаков или уже есть в словаре." : "Добавлено: " + entry.Term;
            if (entry is not null)
            {
                term.Text = "";
                misspelling.Text = "";
            }
        }, primary: true);
        var buttons = Ui.Horizontal(
            Ui.Button("Звёздочный: вкл/выкл", () => { if (selected is not null) store.SetStarred(selected.Id, !selected.Starred); }),
            Ui.Button("Удалить", () => { if (selected is not null) store.Remove(selected.Id); }),
            Ui.Button("Экспорт CSV", () =>
            {
                var dialog = new Microsoft.Win32.SaveFileDialog { FileName = "dictionary.csv", Filter = "CSV|*.csv" };
                if (dialog.ShowDialog() == true)
                {
                    File.WriteAllText(dialog.FileName, store.ExportCsv(), Encoding.UTF8);
                    status.Text = "Экспортировано: " + dialog.FileName;
                }
            }),
            Ui.Button("Импорт CSV", () =>
            {
                var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "CSV|*.csv" };
                if (dialog.ShowDialog() == true)
                {
                    var added = store.ImportCsv(File.ReadAllText(dialog.FileName, Encoding.UTF8));
                    status.Text = "Импортировано записей: " + added;
                }
            }));
        var stack = Ui.Stack(
            Ui.Card("Что это",
                Ui.Text("Термин — как писать правильно. «Слышит как» — как распознаватель часто искажает этот термин; после каждой диктовки такое написание исправляется автоматически.", JotUI.Body, wrap: true),
                Ui.Text("Подсказки уходят Deepgram (до 40 терминов) и Gemini (до 100). Облако MicLink подсказок не принимает, но правила «слышит как» работают и с ним.", JotUI.Body, wrap: true)),
            Ui.Card("Новая запись", Ui.Horizontal(Ui.Text("Термин"), term, Ui.Text("Слышит как"), misspelling, add)),
            Ui.Card("Записи", search, list, buttons, Ui.Subtitle("Звёздочные термины уходят распознавателю первыми."), status));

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
                    var heard = Ui.Text("   слышит как «" + entry.Misspelling + "»", JotUI.Label);
                    heard.SetResourceReference(TextBlock.ForegroundProperty, "Brush.OnSurfaceVariant");
                    panel.Children.Add(heard);
                }
                list.Items.Add(new ListBoxItem { Content = panel, Tag = entry });
            }
            if (entries.Count == 0)
                list.Items.Add(new ListBoxItem { Content = Ui.Text("Словарь пуст. Добавьте имена, термины и сокращения, которые должны писаться точно.", JotUI.Body), IsEnabled = false });
        }
        search.TextChanged += (_, _) => Refresh();
        void RefreshOnUi() => Application.Current.Dispatcher.BeginInvoke(Refresh);
        store.Changed += RefreshOnUi;
        stack.Unloaded += (_, _) => store.Changed -= RefreshOnUi;
        Refresh();
        return Ui.Page("Словарь", stack, Ui.Subtitle("Имена и термины, которые должны писаться точно."));
    }

    // ---------------------------------------------------------------- mouse

    private static UIElement Mouse(AppContext ctx)
    {
        var status = Ui.Text("", JotUI.Body);
        var sub = Ui.Text("", JotUI.Label, wrap: true);
        var mouseCard = Ui.Card("Мышь", status, sub);
        string TransportName(MouseTransport t) => t switch { MouseTransport.Dongle => "USB-приёмник", MouseTransport.Bluetooth => "Bluetooth", _ => "" };
        void RefreshMouse()
        {
            var hub = ctx.Mouse;
            if (hub.IsConnected && hub.Device is { } d)
            {
                status.Text = $"AiMouse M108L подключена ({TransportName(hub.Transport)})";
                sub.Text = $"VID 0x{d.VendorId:X4} · PID 0x{d.ProductId:X4} · HID 0x{d.UsagePage:X4} · в {d.InputReportLength} Б · из {d.OutputReportLength} Б" +
                           (hub.BatteryGuess is { } b && b is > 0 and <= 100 ? $" · заряд (по статусному кадру): {b}%" : "");
            }
            else
            {
                status.Text = "Слушаю мышь (USB-приёмник или Bluetooth)…";
                sub.Text = "Подключите USB-приёмник и включите мышь.";
            }
        }
        void OnConnectionChanged() => Application.Current.Dispatcher.BeginInvoke(RefreshMouse);
        void OnStatus(byte a, byte b, byte c) => Application.Current.Dispatcher.BeginInvoke(RefreshMouse);
        ctx.Mouse.ConnectionChanged += OnConnectionChanged;
        ctx.Mouse.StatusReceived += OnStatus;
        mouseCard.Loaded += (_, _) => RefreshMouse();
        mouseCard.Unloaded += (_, _) => { ctx.Mouse.ConnectionChanged -= OnConnectionChanged; ctx.Mouse.StatusReceived -= OnStatus; };

        var source = Ui.Combo(new[] { "Микрофон мыши", "Микрофон компьютера" }, S(ctx, s => s.AudioSource) == AudioSource.SystemMic ? "Микрофон компьютера" : "Микрофон мыши",
            v => Set(ctx, s => s.AudioSource = v == "Микрофон компьютера" ? AudioSource.SystemMic : AudioSource.MouseMic, nameof(AppSettings.AudioSource)));
        var toggles = Ui.Card(null,
            Ui.Row(Ui.Text("Кнопки мыши"), Ui.Toggle("", S(ctx, s => s.AiMouseEnabled), v => Set(ctx, s => s.AiMouseEnabled = v, nameof(AppSettings.AiMouseEnabled)))),
            Ui.Row(Ui.Text("Светодиод мыши горит во время записи"), Ui.Toggle("", S(ctx, s => s.AiMouseLedSync), v => Set(ctx, s => s.AiMouseLedSync = v, nameof(AppSettings.AiMouseLedSync)))),
            Ui.Row(Ui.Text("Источник звука"), source));

        var last = Ui.Text("Нажмите любую кнопку мыши (щелчок, двойной щелчок или удержание).", JotUI.Body, wrap: true);
        var pills = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, JotUI.Xs, 0, JotUI.Xs) };
        var pillClick = Pill("Щелчок"); var pillDouble = Pill("Двойной щелчок"); var pillHold = Pill("Удержание");
        foreach (var p in new[] { pillClick, pillDouble, pillHold })
            pills.Children.Add(p);
        ctx.Router.AnyButton += ev => Application.Current.Dispatcher.BeginInvoke(() =>
        {
            last.Text = $"{MouseProtocol.KeyName(ev.Key)} · {MouseProtocol.GestureName(ev.Gesture)} · 0x{ev.Code:X2} · {(ctx.Mouse.IsConnected ? TransportName(ctx.Mouse.Transport) : "?")}";
            pillClick.Background = ev.Gesture == MouseGesture.Click ? SystemColors.HighlightBrush : SystemColors.ControlBrush;
            pillDouble.Background = ev.Gesture == MouseGesture.DoubleClick ? SystemColors.HighlightBrush : SystemColors.ControlBrush;
            pillHold.Background = ev.Gesture is MouseGesture.HoldDown or MouseGesture.HoldUp ? SystemColors.HighlightBrush : SystemColors.ControlBrush;
        });
        var test = Ui.Toggle("Проверять кнопки здесь (диктовка на время проверки приостанавливается)", S(ctx, s => s.ButtonTestMode), v =>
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
            Ui.Row(Ui.Text(title), Ui.Combo(Enum.GetValues<MouseAction>(), get(bindings), a => Set(ctx, s => set(s, a), name), a => a.Description()));
        var mapping = Ui.Card("Назначения кнопок",
            Ui.Subtitle("Короткий щелчок голосовой кнопки переключает режим «без рук»; удержание всегда работает как «нажал — говорю, отпустил — вставилось». Двойной щелчок распознаётся по двум щелчкам подряд."),
            Map("Голосовая кнопка — щелчок", b => b.PrimaryClick, (s, a) => s.Buttons.PrimaryClick = a, "Buttons"),
            Map("Голосовая кнопка — двойной щелчок", b => b.PrimaryDoubleClick, (s, a) => s.Buttons.PrimaryDoubleClick = a, "Buttons"),
            Map("Голосовая кнопка — удержание", b => b.PrimaryHold, (s, a) => s.Buttons.PrimaryHold = a, "Buttons"),
            Map("Кнопка «Поиск» — щелчок", b => b.SecondaryClick, (s, a) => s.Buttons.SecondaryClick = a, "Buttons"),
            Map("Кнопка «Поиск» — двойной щелчок", b => b.SecondaryDoubleClick, (s, a) => s.Buttons.SecondaryDoubleClick = a, "Buttons"),
            Map("Кнопка «Поиск» — удержание", b => b.SecondaryHold, (s, a) => s.Buttons.SecondaryHold = a, "Buttons"),
            Ui.Subtitle("Удержание кнопки «Поиск» открывает меню последних фраз: номер, клик или выбор мышью вставляет фразу в окно, где вы работали. Язык распознавания переключается из меню значка в трее — облако не определяет его сам."));

        RefreshMouse();
        var body = Ui.Stack(mouseCard, toggles, mapping, Ui.Card("Проверка кнопок", test, pills, last), Ui.Card("Монитор пакетов", monitor));
        return Ui.Page("Мышь и кнопки", body, Ui.Subtitle("AiMouse M108L: USB-приёмник или Bluetooth."));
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

    private static UIElement Dictation(AppContext ctx)
    {
        var providers = new[] { "Облако MicLink (модель 61)", "Deepgram Nova-3", "Google Gemini" };
        var providerNames = new[] { TranscriptionProvider.MicLink, TranscriptionProvider.Deepgram, TranscriptionProvider.Gemini };
        string NameOf(TranscriptionProvider p) => providers[Array.IndexOf(providerNames, p)];
        var provider = Ui.Combo(providers, NameOf(S(ctx, s => s.Provider)), v => Set(ctx, s => s.Provider = providerNames[Array.IndexOf(providers, v)], nameof(AppSettings.Provider)));
        var providerCard = Ui.Card("Движок распознавания",
            Ui.Row(Ui.Text("Движок"), provider),
            Ui.Subtitle("Облако MicLink работает без ключа и понимает русский и английский (модель 61). Deepgram и Gemini подключаются со своим ключом на странице «Ключи API»."),
            Ui.Row(Ui.Text("Язык для облака MicLink"), Ui.Combo(MicLinkOptions.Languages.ToArray(), S(ctx, s => s.MicLinkLanguage), v => Set(ctx, s => s.MicLinkLanguage = v, nameof(AppSettings.MicLinkLanguage)))),
            Ui.Subtitle("Язык для MicLink задаётся явно: облако не определяет его само, с неверным языком получается пустота или бессмыслица."));

        var deepgram = Ui.Card("Deepgram Nova-3",
            Ui.Row(Ui.Text("Модель"), Ui.Combo(new[] { "nova-3", "nova-2" }, S(ctx, s => s.DeepgramModel), v => Set(ctx, s => s.DeepgramModel = v, nameof(AppSettings.DeepgramModel)))),
            Ui.Row(Ui.Text("Язык по умолчанию"), Ui.Combo(DeepgramLanguages, S(ctx, s => s.DeepgramLanguage), v => Set(ctx, s => s.DeepgramLanguage = v, nameof(AppSettings.DeepgramLanguage)))),
            Ui.Row(Ui.Text("Умное форматирование и пунктуация"), Ui.Toggle("", S(ctx, s => s.DeepgramSmartFormat), v => Set(ctx, s => s.DeepgramSmartFormat = v, nameof(AppSettings.DeepgramSmartFormat)))),
            Ui.Row(Ui.Text("Убирать слова-паразиты («ээ», «ну», «um»)"), Ui.Toggle("", S(ctx, s => s.DeepgramRemoveFillers), v => Set(ctx, s => s.DeepgramRemoveFillers = v, nameof(AppSettings.DeepgramRemoveFillers)))),
            Ui.Row(Ui.Text("Разбивать длинные диктовки на абзацы"), Ui.Toggle("", S(ctx, s => s.DeepgramParagraphs), v => Set(ctx, s => s.DeepgramParagraphs = v, nameof(AppSettings.DeepgramParagraphs)))),
            Ui.Row(Ui.Text("Голосовые команды пунктуации («запятая», «с новой строки»)"), Ui.Toggle("", S(ctx, s => s.DeepgramDictationCommands), v => Set(ctx, s => s.DeepgramDictationCommands = v, nameof(AppSettings.DeepgramDictationCommands)))),
            Ui.Row(Ui.Text("Распознавать вживую по WebSocket (текст по мере речи)"), Ui.Toggle("", S(ctx, s => s.DeepgramLiveStreaming), v => Set(ctx, s => s.DeepgramLiveStreaming = v, nameof(AppSettings.DeepgramLiveStreaming)))));

        var gemini = Ui.Card("Gemini",
            Ui.Row(Ui.Text("Умное распознавание (исправляет речь на лету)"), Ui.Toggle("", S(ctx, s => s.SmartTranscription), v => Set(ctx, s => s.SmartTranscription = v, nameof(AppSettings.SmartTranscription)))),
            Ui.Row(Ui.Text("Подстраивать тон под приложение (второй проход)"), Ui.Toggle("", S(ctx, s => s.SmartCleanupPass), v => Set(ctx, s => s.SmartCleanupPass = v, nameof(AppSettings.SmartCleanupPass)))),
            Ui.Row(Ui.Text("Лучше слышать в шумной комнате"), Ui.Toggle("", S(ctx, s => s.ExperimentalNoiseHandling), v => Set(ctx, s => s.ExperimentalNoiseHandling = v, nameof(AppSettings.ExperimentalNoiseHandling)))),
            Ui.Row(Ui.Text("Живое распознавание Gemini"), Ui.Toggle("", S(ctx, s => s.LiveTranscription), v => Set(ctx, s => s.LiveTranscription = v, nameof(AppSettings.LiveTranscription)))),
            Ui.Row(Ui.Text("Старый эндпоинт распознавания"), Ui.Toggle("", S(ctx, s => s.LegacyTranscribeEndpoint), v => Set(ctx, s => s.LegacyTranscribeEndpoint = v, nameof(AppSettings.LegacyTranscribeEndpoint)))),
            Ui.Subtitle("Исправление текста (чистка) — отдельный проход через Gemini: убирает паразиты и самопоправки, ставит пунктуацию. Он включается здесь и требует ключа Gemini."));

        var body = Ui.Stack(providerCard, deepgram, gemini);
        return Ui.Page("Диктовка", body, Ui.Subtitle("Какая модель слушает и что делает с текстом."));
    }

    // ---------------------------------------------------------------- general

    private static readonly string[] HotkeyNames = ["Правый Ctrl", "Правый Alt", "Caps Lock", "Scroll Lock", "F8", "F9", "Pause"];

    private static UIElement General(AppContext ctx)
    {
        var hotkeyKey = (int)S(ctx, s => s.HotkeyKey);
        var keyboard = Ui.Card("Клавиатурная горячая клавиша (необязательно)",
            Ui.Row(Ui.Text("Включить горячую клавишу"), Ui.Toggle("", S(ctx, s => s.KeyboardHotkeyEnabled), v => Set(ctx, s => s.KeyboardHotkeyEnabled = v, nameof(AppSettings.KeyboardHotkeyEnabled)))),
            Ui.Row(Ui.Text("Клавиша диктовки"), Ui.Combo(HotkeyNames, HotkeyNames[Math.Clamp(hotkeyKey, 0, HotkeyNames.Length - 1)], v => Set(ctx, s => s.HotkeyKey = (HotkeyKey)Array.IndexOf(HotkeyNames, v), nameof(AppSettings.HotkeyKey)))),
            Ui.Row(Ui.Text("Двойное нажатие — режим без рук"), Ui.Toggle("", S(ctx, s => s.DoubleTapLock), v => Set(ctx, s => s.DoubleTapLock = v, nameof(AppSettings.DoubleTapLock)))),
            Ui.Subtitle("Выключено по умолчанию: приложение построено вокруг кнопок мыши. Клавиша fn в Windows не видна, поэтому выбирается другая клавиша. Удерживайте её, чтобы говорить; пробел во время удержания — режим без рук; Esc — отмена."));

        var general = Ui.Card("Общие",
            Ui.Row(Ui.Text("Звуки"), Ui.Toggle("", S(ctx, s => s.SoundsEnabled), v => Set(ctx, s => s.SoundsEnabled = v, nameof(AppSettings.SoundsEnabled)))),
            Ui.Row(Ui.Text("Индикатор покоя"), Ui.Combo(new[] { "Вверху по центру", "Внизу по центру (как в Jot)", "Скрыть" },
                S(ctx, s => s.ShowIdleIndicator) ? (S(ctx, s => s.IdleIndicatorAtTop) ? "Вверху по центру" : "Внизу по центру (как в Jot)") : "Скрыть",
                v => Set(ctx, s =>
                {
                    s.ShowIdleIndicator = v != "Скрыть";
                    s.IdleIndicatorAtTop = v == "Вверху по центру";
                }, "IdleIndicator"))),
            Ui.Row(Ui.Text("Положение плашки"), Ui.Button("Вернуть на место", () => Set(ctx, s =>
            {
                s.PillRestingOffsetX = 0; s.PillRestingOffsetY = 0;
                s.PillWorkingOffsetX = 0; s.PillWorkingOffsetY = 0;
            }, nameof(AppSettings.PillRestingOffsetX)))),
            Ui.Subtitle("Индикатор покоя и плашку записи можно перетащить: зажмите левую кнопку мыши на индикаторе или на плашке режима «без рук» и переместите. Новое место запоминается."),
            Ui.Row(Ui.Text("Вставка текста"), Ui.Combo(new[] { "Через буфер обмена (Ctrl+V)", "Посимвольный набор (без буфера)" }, S(ctx, s => s.Insertion) == InsertionMode.Type ? "Посимвольный набор (без буфера)" : "Через буфер обмена (Ctrl+V)",
                v => Set(ctx, s => s.Insertion = v.StartsWith("Посимвольно") ? InsertionMode.Type : InsertionMode.Paste, nameof(AppSettings.Insertion)))),
            Ui.Row(Ui.Text("Запускать вместе с Windows"), Ui.Toggle("", S(ctx, s => s.LaunchAtStartup), v => { Autostart.Set(v); Set(ctx, s => s.LaunchAtStartup = v, nameof(AppSettings.LaunchAtStartup)); })),
            Ui.Button("Запустить мастер настройки…", ctx.ShowOnboarding));

        var body = Ui.Stack(general, keyboard);
        return Ui.Page("Общие", body, Ui.Subtitle("Звуки, индикатор, вставка текста, запуск."));
    }

    // ---------------------------------------------------------------- privacy

    private static UIElement Privacy(AppContext ctx)
    {
        var retentionLabels = new[] { "Не хранить звук", "1 день", "7 дней", "30 дней", "Всегда" };
        var retentionValues = new[] { -1, 1, 7, 30, 0 };
        var days = S(ctx, s => s.AudioRetentionDays);
        var retention = Ui.Combo(retentionLabels, retentionLabels[Math.Max(0, Array.IndexOf(retentionValues, days))], v =>
        {
            var value = retentionValues[Array.IndexOf(retentionLabels, v)];
            Set(ctx, s => s.AudioRetentionDays = value, nameof(AppSettings.AudioRetentionDays));
            ctx.History.PurgeAudio(value);
        });
        var body = Ui.Stack(
            Ui.Card("Хранение",
                Ui.Row(Ui.Text("Сохранять историю диктовок"), Ui.Toggle("", S(ctx, s => s.HistoryEnabled), v => Set(ctx, s => s.HistoryEnabled = v, nameof(AppSettings.HistoryEnabled)))),
                Ui.Row(Ui.Text("Хранить записи звука"), retention),
                Ui.Subtitle("Тексты остаются в истории, пока вы их не удалите. Звук удаляется по истечении срока, как только текст получен."),
                Ui.Button("Удалить всю историю", () => ctx.History.DeleteAll())),
            Ui.Card("Что покидает этот компьютер",
                Ui.Text("Звук с микрофона мыши → облако MicLink (live.miclink.net, Китай), нешифрованный канал. Это неофициальное использование сервиса: он может перестать работать в любой момент.", JotUI.Body, wrap: true),
                Ui.Text("С ключами Deepgram / Gemini звук уходит только соответствующему сервису. Термины словаря отправляются туда же как подсказки.", JotUI.Body, wrap: true),
                Ui.Text("История, настройки и ключи (диспетчер учётных данных Windows) остаются на этом компьютере. Без аналитики, без скриншотов, без записи клавиш.", JotUI.Body, wrap: true)));
        return Ui.Page("Конфиденциальность и хранение", body);
    }

    // ---------------------------------------------------------------- keys

    private static UIElement Keys(AppContext ctx)
    {
        var deepgramStatus = Ui.Text("", JotUI.Label, wrap: true);
        var geminiStatus = Ui.Text("", JotUI.Label, wrap: true);
        var deepgramKey = Ui.Password("Ключ Deepgram из консоли");
        var geminiKey = Ui.Password("Ключ Gemini (Google AI Studio)");
        var deepgramKeyCard = Ui.Card("Ключ Deepgram API",
            Ui.Subtitle("Хранится в диспетчере учётных данных Windows и отправляется только Deepgram."),
            Ui.Horizontal(deepgramKey, Ui.Button("Сохранить", () =>
            {
                CredentialStore.Set(CredentialStore.DeepgramTarget, deepgramKey.Password);
                ctx.Engines.Keys.Refresh();
                deepgramStatus.Text = "Сохранено.";
            }, primary: true),
            Ui.Button("Проверить", async () => deepgramStatus.Text = await new DeepgramService(ctx.Settings, ctx.Engines.Keys).ValidateKeyAsync(CancellationToken.None) ? "Ключ работает." : "Ключ не подходит или нет сети."),
            Ui.Button("Удалить", () => { CredentialStore.Delete(CredentialStore.DeepgramTarget); ctx.Engines.Keys.Refresh(); deepgramStatus.Text = "Ключ удалён."; })),
            deepgramStatus);
        var geminiKeyCard = Ui.Card("Ключ Gemini API",
            Ui.Subtitle("Хранится в диспетчере учётных данных Windows и отправляется только Google."),
            Ui.Horizontal(geminiKey, Ui.Button("Сохранить", () =>
            {
                CredentialStore.Set(CredentialStore.GeminiTarget, geminiKey.Password);
                ctx.Engines.Keys.Refresh();
                geminiStatus.Text = "Сохранено.";
            }, primary: true),
            Ui.Button("Проверить", async () => geminiStatus.Text = await ctx.Engines.Gemini.ValidateKeyAsync(CancellationToken.None) ? "Ключ работает." : "Ключ не подходит или нет сети."),
            Ui.Button("Удалить", () => { CredentialStore.Delete(CredentialStore.GeminiTarget); ctx.Engines.Keys.Refresh(); geminiStatus.Text = "Ключ удалён."; })),
            geminiStatus);
        deepgramStatus.Text = CredentialStore.Get(CredentialStore.DeepgramTarget) is { } dk ? $"Сохранён ключ ({dk.Length} символов)." : "Ключа нет.";
        geminiStatus.Text = CredentialStore.Get(CredentialStore.GeminiTarget) is { } gk ? $"Сохранён ключ ({gk.Length} символов)." : "Ключа нет.";

        var advanced = Ui.Card("Дополнительно",
            Ui.Row(Ui.Text("Адрес Deepgram (пусто — по умолчанию)"), Ui.TextBox(S(ctx, s => s.DeepgramEndpoint), v => Set(ctx, s => s.DeepgramEndpoint = v.Trim(), nameof(AppSettings.DeepgramEndpoint)), 300)),
            Ui.Row(Ui.Text("Адрес Gemini (пусто — по умолчанию)"), Ui.TextBox(S(ctx, s => s.GeminiEndpoint), v => Set(ctx, s => s.GeminiEndpoint = v.Trim(), nameof(AppSettings.GeminiEndpoint)), 300)),
            Ui.Row(Ui.Text("Модель Gemini для распознавания"), Ui.TextBox(S(ctx, s => s.GeminiTranscribeModel), v => Set(ctx, s => s.GeminiTranscribeModel = v.Trim(), nameof(AppSettings.GeminiTranscribeModel)), 300)),
            Ui.Row(Ui.Text("Модель Gemini для чистки текста"), Ui.TextBox(S(ctx, s => s.GeminiCleanupModel), v => Set(ctx, s => s.GeminiCleanupModel = v.Trim(), nameof(AppSettings.GeminiCleanupModel)), 300)));
        var body = Ui.Stack(deepgramKeyCard, geminiKeyCard, advanced);
        return Ui.Page("Ключи API и дополнительно", body, Ui.Subtitle("Нужны только для Deepgram и Gemini; облако MicLink работает без ключа."));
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
        var check = Ui.Button("Проверить обновления", () => _ = updates.CheckAsync(automatic: false));
        var download = Ui.Button("Скачать и обновить", () => _ = updates.DownloadAsync(), primary: true);
        var install = Ui.Button("Перезапустить и обновить", () => updates.InstallAndRestart(), primary: true);
        var page = Ui.Button("Открыть страницу релиза", () =>
        {
            if (updates.Release is { PageUrl.Length: > 0 } release)
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(release.PageUrl) { UseShellExecute = true });
        });
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var button in new[] { check, download, install, page })
            buttons.Children.Add(button);
        var updateCard = Ui.Card("Обновления", Ui.Stack(version, status, progress, notes, buttons),
            Ui.Subtitle("Программа сама проверяет обновления при запуске и каждые 6 часов. Скачивает и устанавливает только по вашей команде: файл с GitHub заменяет запущенную программу и перезапускает её."));

        void Refresh()
        {
            version.Text = "Версия " + updates.CurrentVersion + (updates.IsDeveloperBuild ? " · сборка разработчика · " : " · ") + UpdateService.Describe(UpdateService.DetectInstallMode());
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
                    status.Text = "Последняя проверка: не проводилась.";
                    break;
                case UpdateStatus.Checking:
                    status.Text = "Проверяю…";
                    check.IsEnabled = false;
                    break;
                case UpdateStatus.UpToDate:
                    status.Text = updates.Message;
                    break;
                case UpdateStatus.Available:
                    status.Text = $"Доступна версия {updates.Release!.Version} · выпущена {updates.Release.Published.ToLocalTime():d MMMM}" +
                                  (updates.LastCheck is { } checkedAt ? $" (проверено в {checkedAt:HH:mm})" : "");
                    notes.Text = PlainNotes(updates.Release.Notes);
                    notes.Visibility = Visibility.Visible;
                    download.Visibility = Visibility.Visible;
                    page.Visibility = Visibility.Visible;
                    break;
                case UpdateStatus.Downloading:
                    status.Text = $"Скачиваю… {updates.Progress:P0}";
                    progress.Value = updates.Progress;
                    progress.Visibility = Visibility.Visible;
                    check.Visibility = Visibility.Collapsed;
                    break;
                case UpdateStatus.ReadyToInstall:
                    status.Text = "Скачано и проверено. Программа перезапустится с новой версией.";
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
            Ui.Card("Диктовка AiMouse",
                Ui.Text("Версия " + updates.CurrentVersion, JotUI.Body),
                Ui.Text("Полный перенос Jot AI Mouse (форк Jot, Apache License 2.0) под Windows — для мыши AiMouse M108L и диктовки по-русски и по-английски.", JotUI.Body, wrap: true),
                Ui.Text("Звуки интерфейса: Kenney «Interface Sounds», CC0. Папка sounds\\ — файлы можно заменить своими.", JotUI.Body, wrap: true),
                Ui.Button("Страница проекта на GitHub", () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://github.com/" + Core.Updates.UpdateService.Repository) { UseShellExecute = true }))),
            Ui.Card("Данные",
                Ui.Text($"Настройки, история и журнал: {ctx.Paths.Root}", JotUI.Body, wrap: true),
                Ui.Button("Открыть папку", () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", ctx.Paths.Root) { UseShellExecute = true }))));
        return Ui.Page("О программе", body);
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
