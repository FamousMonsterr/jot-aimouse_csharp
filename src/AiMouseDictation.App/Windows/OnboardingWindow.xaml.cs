using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AiMouseDictation.App.Design;
using AiMouseDictation.Core;
using AiMouseDictation.Core.Audio;
using AiMouseDictation.Core.Mouse;
using AiMouseDictation.Core.Platform;
using AiMouseDictation.Core.Sessions;
using AiMouseDictation.Core.Storage;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.App.Windows;

/// <summary>Setup wizard (Jot's onboarding, adapted): intro, optional keys, mouse, microphone,
/// buttons, try it, done.</summary>
public partial class OnboardingWindow : Window
{
    private static readonly string[] Titles =
    [
        T("Говорите с мышью."),
        T("Можно без ключей."),
        T("Подключите мышь."),
        T("Скажите что-нибудь."),
        T("Ваша мышь — с диктовкой."),
        T("Попробуйте."),
        T("Всё готово."),
    ];

    private readonly AppContext _ctx;
    private int _step;
    private IAudioCapture? _meter;
    private bool _heard;
    private bool _mouseVerified;

    public OnboardingWindow(AppContext ctx, int startStep = 0)
    {
        _ctx = ctx;
        InitializeComponent();
        Title = T("Настройка диктовки");
        BackButton.Content = T("Назад");
        BackButton.Click += (_, _) => Move(-1);
        NextButton.Click += (_, _) => Move(1);
        Closed += (_, _) => CleanupStep();
        Show(Math.Clamp(startStep, 0, Titles.Length - 1));
    }

    private void Move(int delta)
    {
        var next = _step + delta;
        if (next >= Titles.Length)
        {
            Finish();
            return;
        }
        if (next >= 0)
            Show(next);
    }

    private void Show(int step)
    {
        CleanupStep();
        _step = step;
        TitleText.Text = Titles[step];
        DotsPanel.Children.Clear();
        for (var i = 0; i < Titles.Length; i++)
        {
            var dot = new System.Windows.Shapes.Ellipse
            {
                Width = 8,
                Height = 8,
                Margin = new Thickness(0, 0, 8, 0),
                Fill = new SolidColorBrush(i == step ? Theme.Pick(JotUI.PrimaryPair) : Theme.Pick(JotUI.OutlineVariantPair)),
            };
            DotsPanel.Children.Add(dot);
        }
        BackButton.IsEnabled = step > 0;
        NextButton.IsEnabled = true;
        NextButton.Content = step == Titles.Length - 1 ? T("Начать диктовать") : step == 0 ? T("Настроить") : T("Далее");
        SubText.Text = step switch
        {
            0 => T("Зажмите голосовую кнопку мыши и говорите — готовый текст появится там, где курсор. Языки: русский, английский и ещё 30 — в меню значка в трее."),
            1 when _ctx.Settings.Read(s => s.SwitchToTinyAsr || s.Provider == TranscriptionProvider.TinyAsr) =>
                T("По умолчанию речь распознаёт TinyASR на этом компьютере: ключ не нужен, звук никуда не уходит. Его модель ({0:0} МБ) скачивается сама, а до этого работает облако MicLink. Другие движки — на странице «Диктовка».", _ctx.Engines.TinyAsr.Model.TotalBytes / 1048576.0),
            1 => T("По умолчанию работает облако MicLink (модель 61): ключ не нужен. Deepgram и Gemini добавляют живой текст, десятки языков и исправление речи — по желанию."),
            2 => T("Вставьте USB-приёмник и включите мышь. Затем нажмите любую кнопку, чтобы проверить её."),
            3 => T("Зажмите голосовую кнопку и скажите что-нибудь обычным голосом."),
            4 => T("Так реагируют кнопки по умолчанию. Всё можно поменять в разделе «Мышь и кнопки»."),
            5 => T("Скажите фразу, зажав голосовую кнопку. Текст появится в этом поле — никуда другого он не попадёт."),
            _ => T("Приложение живёт в трее. Диктовка всегда под рукой."),
        };
        Body.Content = step switch
        {
            0 => Intro(),
            1 => Keys(),
            2 => MouseStep(),
            3 => HelloStep(),
            4 => ButtonsStep(),
            5 => TryStep(),
            _ => DoneStep(),
        };
        if (step == 2)
            NextButton.Content = _ctx.Mouse.IsConnected ? T("Далее") : T("Пропустить");
        if (step == 3)
            NextButton.Content = T("Продолжить");
        if (step == 5)
        {
            NextButton.Content = _heard ? T("Далее") : T("Пропустить");
            NextButton.IsDefault = false;
        }
    }

    private void Finish()
    {
        _ctx.Settings.Update(s => s.HasCompletedOnboarding = true, save: true, nameof(AppSettings.HasCompletedOnboarding));
        Close();
    }

    private void CleanupStep()
    {
        if (_meter is not null)
        {
            _ = _meter.DisposeAsync();
            _meter = null;
        }
        _ctx.Router.TestMode = _ctx.Settings.Read(s => s.ButtonTestMode);
        _ctx.Coordinator.TextSink = null;
        _heard = false;
    }

    // ---------------------------------------------------------------- steps

    private UIElement Intro()
    {
        var panel = Ui.Stack(
            Ui.Card(null,
                Ui.Text(T("• Удерживайте голосовую кнопку, чтобы говорить; отпустите — текст вставится."), JotUI.BodyLarge, wrap: true),
                Ui.Text(T("• Щёлкните её же — режим «без рук»: говорите, не удерживая; второй щелчок вставит текст."), JotUI.BodyLarge, wrap: true),
                Ui.Text(T("• Внизу экрана появляется плашка: индикатор, волна звука и текст по мере речи."), JotUI.BodyLarge, wrap: true)),
            Ui.Card(T("Проверка кнопок"),
                Ui.Text(T("Мышь не обнаружит себя сама — на следующем шаге вы нажмёте каждую кнопку, и приложение запомнит её коды."), JotUI.Body, wrap: true)));
        return panel;
    }

    private UIElement Keys()
    {
        var deepgram = Ui.Password(T("Ключ Deepgram (необязательно)"));
        var gemini = Ui.Password(T("Ключ Gemini (необязательно)"));
        var status = Ui.Text("", JotUI.Label, wrap: true);
        var card = Ui.Card(T("Ключи (необязательно)"),
            Ui.Subtitle(T("Диктовка уже работает без ключа. Ключи нужны только для движков Deepgram и Gemini; сохранить можно и позже в настройках.")),
            Ui.Horizontal(deepgram, Ui.Button(T("Сохранить Deepgram"), () => Save(CredentialStore.DeepgramTarget, deepgram, T("Ключ Deepgram сохранён.")))),
            Ui.Horizontal(gemini, Ui.Button(T("Сохранить Gemini"), () => Save(CredentialStore.GeminiTarget, gemini, T("Ключ Gemini сохранён.")))),
            status);
        return Ui.Stack(card);

        void Save(string target, PasswordBox field, string saved)
        {
            try
            {
                if (CredentialStore.Normalize(field.Password) is not { } key)
                {
                    status.Text = T("Поле пустое: вставьте ключ и нажмите «Сохранить».");
                    return;
                }
                CredentialStore.Set(target, key);
                field.Clear();
                status.Text = saved;
            }
            catch (Exception e)
            {
                AppLog.Error($"key: not saved to the Credential Manager ({target})", e);
                status.Text = T("Не удалось сохранить ключ: {0}", e.Message);
            }
        }
    }

    private UIElement MouseStep()
    {
        _ctx.Router.TestMode = true;
        var status = Ui.Text("", JotUI.Body, weight: FontWeights.Medium);
        var sub = Ui.Text("", JotUI.Label, wrap: true);
        var last = Ui.Text(T("Нажмите любую кнопку мыши (щелчок, двойной щелчок или удержание)."), JotUI.Body, wrap: true);
        var pills = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, JotUI.Xs, 0, JotUI.Xs) };
        var click = Pill(T("Щелчок")); var dbl = Pill(T("Двойной щелчок")); var hold = Pill(T("Удержание"));
        foreach (var p in new[] { click, dbl, hold })
            pills.Children.Add(p);
        void Refresh()
        {
            var hub = _ctx.Mouse;
            if (hub.IsConnected && hub.Device is { } d)
            {
                status.Text = _mouseVerified ? T("Кнопка проверена!") : T("Мышь найдена: AiMouse M108L");
                sub.Text = T("VID 0x{0:X4} · PID 0x{1:X4} · {2}", d.VendorId, d.ProductId, hub.Transport == MouseTransport.Bluetooth ? "Bluetooth" : T("USB-приёмник"));
                NextButton.Content = T("Далее");
            }
            else
            {
                status.Text = T("Мышь не найдена");
                sub.Text = T("Вставьте USB-приёмник в порт и включите мышь. Приложение подключится само.");
                NextButton.Content = T("Пропустить");
            }
        }
        void OnButton(ButtonEvent ev)
        {
            Dispatcher.BeginInvoke(() =>
            {
                _mouseVerified = true;
                last.Text = $"{MouseProtocol.KeyName(ev.Key)} · {MouseProtocol.GestureName(ev.Gesture)} · 0x{ev.Code:X2}";
                click.Background = ev.Gesture == MouseGesture.Click ? SystemColors.HighlightBrush : SystemColors.ControlBrush;
                dbl.Background = ev.Gesture == MouseGesture.DoubleClick ? SystemColors.HighlightBrush : SystemColors.ControlBrush;
                hold.Background = ev.Gesture is MouseGesture.HoldDown or MouseGesture.HoldUp ? SystemColors.HighlightBrush : SystemColors.ControlBrush;
                Refresh();
            });
        }
        _ctx.Router.AnyButton += OnButton;
        _ctx.Mouse.ConnectionChanged += Refresh;
        Closed += (_, _) => { _ctx.Router.AnyButton -= OnButton; _ctx.Mouse.ConnectionChanged -= Refresh; };
        Refresh();
        return Ui.Stack(Ui.Card(null, status, sub, pills, last));
    }

    private UIElement HelloStep()
    {
        var bar = new ProgressBar { Minimum = 0, Maximum = 1, Height = 14, Margin = new Thickness(0, JotUI.S, 0, JotUI.S) };
        var status = Ui.Text(T("Зажмите голосовую кнопку и говорите."), JotUI.Body, wrap: true);
        var packetsText = Ui.Text("", JotUI.Label);
        long packets = 0; var consecutive = 0; var started = DateTime.UtcNow;
        var levelText = Ui.Text("", JotUI.Label);
        DispatcherTimer? timer = null;
        if (!_ctx.Mouse.IsConnected)
        {
            status.Text = T("Мышь не подключена — этот шаг можно пропустить и вернуться позже из мастера настройки.");
            bar.Visibility = Visibility.Collapsed;
        }
        else
        {
            try
            {
                _meter = new MouseAudioCapture(_ctx.Mouse, ledSync: false, openMic: false);
                _meter.Level += level =>
                {
                    Interlocked.Increment(ref packets);
                    var loud = level > 0.14;
                    consecutive = loud ? consecutive + 1 : 0;
                    if (consecutive >= 5 && !_heard)
                    {
                        _heard = true;
                        Dispatcher.BeginInvoke(() => { status.Text = T("Громко и ясно!"); NextButton.Content = T("Далее"); });
                    }
                    Dispatcher.BeginInvoke(() => { bar.Value = Math.Max(bar.Value * 0.6, level); levelText.Text = T("Уровень {0:0.00}", level); });
                };
                _ = _meter.StartAsync(CancellationToken.None);
            }
            catch (Exception e)
            {
                status.Text = T("Не удалось открыть микрофон мыши: ") + e.Message;
            }
            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            timer.Tick += (_, _) =>
            {
                if (!_heard && (DateTime.UtcNow - started).TotalSeconds > 4 && packets == 0)
                    status.Text = T("Мышь не передаёт звук — проверьте, что приёмник подключён, и зажмите кнопку.");
                packetsText.Text = packets > 0 ? Count(packets, "пакет звука", "пакета звука", "пакетов звука", "audio packet", "audio packets") : "";
            };
            timer.Start();
            Closed += (_, _) => timer.Stop();
        }
        return Ui.Stack(Ui.Card(null, status, bar, Ui.Horizontal(packetsText, levelText)));
    }

    private UIElement ButtonsStep()
    {
        var b = _ctx.Settings.Read(s => s.Buttons);
        UIElement Line(string left, MouseAction action) => Ui.Row(Ui.Text(left, JotUI.BodyLarge), Ui.Text(action.Description(), JotUI.BodyLarge, FontWeights.Medium));
        var card = Ui.Card(null,
            Line(T("Голосовая кнопка · щелчок"), b.PrimaryClick),
            Line(T("Голосовая кнопка · удержание"), b.PrimaryHold),
            Line(T("Голосовая кнопка · двойной щелчок"), b.PrimaryDoubleClick),
            Line(T("Кнопка «Поиск»"), b.SecondaryClick.IsDictation() || b.SecondaryClick != MouseAction.Disabled || b.SecondaryHold != MouseAction.Disabled ? b.SecondaryClick == MouseAction.Disabled ? b.SecondaryHold : b.SecondaryClick : MouseAction.Disabled),
            Ui.Subtitle(T("Язык (русский / английский) переключается из меню значка в трее.")));
        return Ui.Stack(card);
    }

    private UIElement TryStep()
    {
        var box = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MinHeight = 160,
            FontSize = JotUI.BodyLarge,
            Padding = new Thickness(JotUI.S),
        };
        var heard = Ui.Text(T("Услышано: —"), JotUI.Label);
        _ctx.Coordinator.TextSink = text =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (box.Text.Length > 0)
                    box.AppendText(" ");
                box.AppendText(text);
                _heard = true;
                heard.Text = T("Услышано: {0}", Count(text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length, "слово", "слова", "слов", "word", "words"));
                NextButton.Content = T("Далее");
            });
            return true;
        };
        _ctx.Router.TestMode = false;
        var card = Ui.Card(null,
            Ui.Text(T("Зажмите голосовую кнопку, скажите фразу и отпустите."), JotUI.Body, wrap: true),
            box,
            heard);
        return Ui.Stack(card);
    }

    private UIElement DoneStep()
    {
        var check = new CheckBox { Content = T("Запускать вместе с Windows"), IsChecked = true, FontSize = JotUI.Body, Margin = new Thickness(0, JotUI.Xs, 0, JotUI.Xs) };
        check.SetResourceReference(Control.ForegroundProperty, "Brush.OnSurface");
        var finishHandler = new RoutedEventHandler((_, _) =>
        {
            var launch = check.IsChecked == true;
            try
            {
                Autostart.Set(launch);
                _ctx.Settings.Update(s => s.LaunchAtStartup = launch, save: true, nameof(AppSettings.LaunchAtStartup));
            }
            catch (Exception e)
            {
                AiMouseDictation.Core.AppLog.Warn("autostart: " + e.Message);
            }
        });
        NextButton.Click += finishHandler;
        Closed += (_, _) => NextButton.Click -= finishHandler;
        return Ui.Stack(
            Ui.Card(null,
                check,
                Ui.Subtitle(T("Значок в трее открывает меню: диктовка без рук, вставка последней фразы, история, язык, настройки."))),
            Ui.Card(T("Что дальше"),
                Ui.Text(T("Удерживайте голосовую кнопку и говорите. Щёлкните её — и говорите, не удерживая; второй щелчок вставит текст."), JotUI.Body, wrap: true)));
    }

    private static Border Pill(string text)
    {
        return new Border
        {
            Child = Ui.Text(text, JotUI.Label),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(JotUI.S, JotUI.Xxs, JotUI.S, JotUI.Xxs),
            Margin = new Thickness(0, 0, JotUI.Xs, 0),
            Background = SystemColors.ControlBrush,
        };
    }
}
