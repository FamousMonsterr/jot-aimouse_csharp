"""Hover fix for the pill, resting indicator position setting, smooth four-colour processing sweep."""
import io

ROOT = r"C:\Users\famou\jot-aimouse-windows"


def read(path):
    return io.open(path, encoding="utf-8").read()


def write(path, text):
    io.open(path, "w", encoding="utf-8", newline="\n").write(text)


def replace_once(path, old, new):
    s = read(path)
    if old not in s:
        raise SystemExit(f"NOT FOUND in {path}: {old[:90]!r}")
    write(path, s.replace(old, new, 1))


app = ROOT + r"\src\AiMouseDictation.App"
core = ROOT + r"\src\AiMouseDictation.Core"

# (a) the view must be hit-testable although it only draws in OnRender
replace_once(app + r"\Pill\PillView.cs", """    public PillModel Model => _model;
    /// <summary>Where the pill was last drawn, in this element's coordinates.</summary>""", """    public PillModel Model => _model;

    /// <summary>A FrameworkElement without a Background is invisible to the pointer even when it draws in
    /// OnRender; without this override the resting dot never saw a hover (found with the real pointer).</summary>
    protected override HitTestResult HitTestCore(PointHitTestParameters hitTestParameters) =>
        new PointHitTestResult(this, hitTestParameters.HitPoint);

    /// <summary>Where the pill was last drawn, in this element's coordinates.</summary>""")

# (b) resting indicator position: top centre by default on Windows (chat apps keep their input at the bottom centre)
replace_once(core + r"\Storage\Settings.cs", "    public bool ShowIdleIndicator { get; set; } = true;\n",
             "    public bool ShowIdleIndicator { get; set; } = true;\n"
             "    /// <summary>Resting indicator at the top centre instead of the bottom centre. Bottom is Jot's place, but chat\n"
             "    /// apps keep their input box there and the expanded «Диктовать» button would cover it.</summary>\n"
             "    public bool IdleIndicatorAtTop { get; set; } = true;\n")
replace_once(app + r"\Pill\PillWindow.xaml.cs", """    public PillView View => _view;
    public bool IsPillVisible => IsVisible;
""", """    public PillView View => _view;
    public bool IsPillVisible => IsVisible;

    /// <summary>Top centre (Windows default) or bottom centre (Jot) for the resting indicator.</summary>
    public bool IdleAtTop { get; set; } = true;
""")
replace_once(app + r"\Pill\PillWindow.xaml.cs", """    public void Retarget()
    {
        _view.Retarget();
        if (_view.Model.State.Kind != PillKind.Hidden)
            ShowPill();
        else
            HidePill();
    }""", """    public void Retarget()
    {
        var before = _view.Model.State.Kind;
        _view.Retarget();
        if (_view.Model.State.Kind != PillKind.Hidden)
            ShowPill();
        else
            HidePill();
        if (before != _view.Model.State.Kind && before == PillKind.IdleDot || _view.Model.State.Kind == PillKind.IdleDot && before is PillKind.Listening or PillKind.Processing or PillKind.Notice or PillKind.Error or PillKind.Success)
            UpdatePosition();          // the resting indicator lives at another edge than the working pill
    }""")
replace_once(app + r"\Pill\PillWindow.xaml.cs", """        var x = a.Left + (a.Width - rect.Width) / 2;
        var y = a.Bottom - (int)(24 * a.Scale) - rect.Height;
        WindowInterop.Move(_hwnd, x, y);""", """        var x = a.Left + (a.Width - rect.Width) / 2;
        var resting = _view.Model.State.Kind == PillKind.IdleDot && IdleAtTop;
        var y = resting ? a.Top + (int)(24 * a.Scale) : a.Bottom - (int)(24 * a.Scale) - rect.Height;
        WindowInterop.Move(_hwnd, x, y);""")
# settings page: a combo instead of the checkbox
replace_once(app + r"\Pages\Pages.cs", """            Ui.Row(Ui.Text("Показывать индикатор покоя"), Ui.Toggle("", S(ctx, s => s.ShowIdleIndicator), v => Set(ctx, s => s.ShowIdleIndicator = v, nameof(AppSettings.ShowIdleIndicator)))),
""", """            Ui.Row(Ui.Text("Индикатор покоя"), Ui.Combo(new[] { "Вверху по центру", "Внизу по центру (как в Jot)", "Скрыть" },
                S(ctx, s => s.ShowIdleIndicator) ? (S(ctx, s => s.IdleIndicatorAtTop) ? "Вверху по центру" : "Внизу по центру (как в Jot)") : "Скрыть",
                v => Set(ctx, s =>
                {
                    s.ShowIdleIndicator = v != "Скрыть";
                    s.IdleIndicatorAtTop = v == "Вверху по центру";
                    if (v == "Скрыть") s.ShowIdleIndicator = false;
                    s.ShowIdleIndicator = v != "Скрыть";
                }, "IdleIndicator"))),
""")
replace_once(app + r"\Pill\PillController.cs", """    public void SettingsChanged(string name)
    {
        if (name == nameof(AppSettings.ShowIdleIndicator) && _model.State.Kind is PillKind.IdleDot or PillKind.Hidden)
            SetIdle();
    }""", """    public void SettingsChanged(string name)
    {
        if (name == nameof(AppSettings.ShowIdleIndicator) or nameof(AppSettings.IdleIndicatorAtTop) or "IdleIndicator")
        {
            if (Window is not null)
                Window.IdleAtTop = settings.Read(s => s.IdleIndicatorAtTop);
            if (_model.State.Kind is PillKind.IdleDot or PillKind.Hidden)
                SetIdle();
        }
    }""")
replace_once(app + r"\Pill\PillController.cs", """        window.View.StopClick += () => coordinator.Handle(HotkeyIntent.Finalize);
""", """        window.View.StopClick += () => coordinator.Handle(HotkeyIntent.Finalize);
        window.IdleAtTop = settings.Read(s => s.IdleIndicatorAtTop);
""")

# (c) processing waveform: a smooth four-colour travelling gradient (blue -> red -> yellow -> green), as in Jot
replace_once(app + r"\Pill\PillModel.cs", """    public Color BarColor(int index)
    {
        if (!Processing)
            return JotUI.GoogleBlue;
        var position = (index / 5.0 + SweepPosition) % 1.0;
        return JotUI.Quad[(int)(position * 4) % 4];
    }""", """    /// <summary>While processing the bars carry one gradient that travels across them (Jot's brand sweep).</summary>
    public Color BarColor(int index)
    {
        if (!Processing)
            return JotUI.GoogleBlue;
        var position = ((index + 0.5) / 5.0 + SweepPosition) % 1.0;
        var scaled = position * 4.0;
        var i = (int)scaled % 4;
        var t = scaled - Math.Floor(scaled);
        var a = JotUI.Quad[i];
        var b = JotUI.Quad[(i + 1) % 4];
        return Color.FromRgb(
            (byte)(a.R + (b.R - a.R) * t),
            (byte)(a.G + (b.G - a.G) * t),
            (byte)(a.B + (b.B - a.B) * t));
    }""")
replace_once(app + r"\Pill\PillModel.cs", "            var sweep = time % 1.2 / 1.2;\n            SweepPosition = sweep;\n", "            SweepPosition = time % 1.2 / 1.2;\n")
print("patched")
