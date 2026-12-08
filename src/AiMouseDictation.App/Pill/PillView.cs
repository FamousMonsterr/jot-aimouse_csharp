using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AiMouseDictation.App.Design;
using AiMouseDictation.Core;
using AiMouseDictation.Core.Pill;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.App.Pill;

/// <summary>Draws the pill: geometry, states and animations per Jot's PillView. Height 48 in
/// every surface state; state-specific widths; the shape morphs with a spring.</summary>
public sealed class PillView : FrameworkElement
{
    public const double PillHeight = 48;
    /// <summary>Room around the pill for the soft shadow drawn by the window.</summary>
    public const double Margin = 10;
    private const double Padding = 16;

    private readonly PillModel _model;
    private readonly Waveform _wave = new();
    private readonly Typeface _font = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private double _w = 40, _h = 8, _vw, _vh;          // animated size and velocity
    private double _tw = 40, _th = 8, _k = 438, _c = 35.6;
    private double _successScale = 1, _successV;
    private PillKind _drawnKind = PillKind.Hidden;
    private DateTimeOffset? _shownAt;
    private DateTimeOffset? _lastFrame;
    private readonly DateTimeOffset _clock0 = DateTimeOffset.Now;
    private Rect _hitRect, _stopRect;

    public PillView(PillModel model)
    {
        _model = model;
        _dragWatch.Tick += WatchPress;
        IsHitTestVisible = true;
        Focusable = false;
        SnapsToDevicePixels = false;
    }

    public event Action? DotClick;
    public event Action? StopClick;
    /// <summary>Raised by <see cref="Retarget"/> when frames are needed: the hover bloom starts and ends without
    /// the pill changing state, and the window only ticks while asked to.</summary>
    public event Action? AnimationWanted;
    /// <summary>The left button is held on the dot or the Stop button and the pointer moves: the pill is dragged.
    /// Distances are in screen pixels from the press; <see cref="DragFinished"/> says whether to remember the place.</summary>
    public event Action? DragStarted;
    public event Action<double, double>? DragDelta;
    public event Action? DragFinished;
    public bool IsDragging => _dragging;
    private bool _pressed, _dragging, _onDot, _onStop;
    private Point _pressScreen;
    private readonly DispatcherTimer _dragWatch = new() { Interval = TimeSpan.FromMilliseconds(40) };

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }      // POINT: two 32-bit integers, not doubles
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);

    /// <summary>True while frames keep changing (the window ticks the view only then).</summary>
    public bool Animating { get; private set; }

    public PillModel Model => _model;

    /// <summary>A FrameworkElement without a Background is invisible to the pointer even when it draws in
    /// OnRender; without this override the resting dot never saw a hover (found with the real pointer).</summary>
    protected override HitTestResult HitTestCore(PointHitTestParameters hitTestParameters) =>
        new PointHitTestResult(this, hitTestParameters.HitPoint);

    /// <summary>Where the pill was last drawn, in this element's coordinates.</summary>
    public Rect PillRect { get; private set; }

    /// <summary>Recomputes the target size and spring for the current model state.</summary>
    public void Retarget()
    {
        var kind = _model.State.Kind;
        if (kind != _drawnKind)
        {
            _shownAt = DateTimeOffset.Now;
            if (kind == PillKind.Success)
            {
                _successScale = 0.6;
                _successV = 0;
            }
        }
        _drawnKind = kind;
        const double pillK = 385, pillC = 31.4;                 // spring(response 0.32, damping 0.8)
        var text = kind is PillKind.Notice or PillKind.Error ? MeasureText(kind).Width : 0;
        (_tw, _th, _k, _c) = kind switch
        {
            PillKind.Hidden => (0.0, 0.0, 0.0, 0.0),
            PillKind.IdleDot when _model.Hover => (116.0, 34.0, 195.0, 15.4),   // bloom: response 0.45, damping 0.55
            PillKind.IdleDot => (40.0, 8.0, 438.0, 35.6),                      // settle: response 0.30, damping 0.85
            PillKind.Listening => (_model.Partial.Length > 0 ? 520.0 : _model.State.Locked ? 268.0 : 200.0, PillHeight, pillK, pillC),
            PillKind.Processing => (_model.Partial.Length > 0 ? 520.0 : _model.Slow ? 220.0 : 132.0, PillHeight, pillK, pillC),
            PillKind.Success => (PillHeight, PillHeight, pillK, pillC),
            PillKind.Notice => (Math.Min(560, text + Padding * 2 + JotUI.Xxs), PillHeight, pillK, pillC),
            PillKind.Error => (Math.Min(600, text + Padding * 2 + JotUI.Xxs + 21), PillHeight, pillK, pillC),   // + the "!" icon
            _ => (200.0, PillHeight, pillK, pillC),
        };
        if (_drawnKind is PillKind.Hidden)
        {
            _w = _h = _vw = _vh = 0;
            Animating = false;
        }
        else
        {
            if (!Animating)
                _lastFrame = null;    // an animation that begins after a pause: its first frame is an ordinary one, not a late one
            Animating = true;
        }
        InvalidateMeasure();
        InvalidateVisual();
        if (Animating)
            AnimationWanted?.Invoke();
    }

    /// <summary>Advances the animation by one frame.</summary>
    public void Frame()
    {
        var now = DateTimeOffset.Now;
        var dt = _lastFrame is { } last ? Math.Clamp((now - last).TotalSeconds, 0.001, 0.1) : 1 / 30.0;
        _lastFrame = now;
        Step(dt);
    }

    /// <summary>Advances the animation by one frame that lasted <paramref name="dt"/> seconds — for the check of the pop,
    /// which must not wait for real frames.</summary>
    public void Advance(double dt) => Step(dt);

    /// <summary>
    /// The check of the pop of the check mark: a pill that has finished processing shows the mark, and its frames last
    /// what <paramref name="frameSeconds"/> says — the two late frames of 2026-12-08 and ordinary ones. Every frame is
    /// laid out and drawn the way the window does it; nothing is shown. Then the same pop by the clock, ticked the way
    /// the window ticks it, until the pill rests again. Returns the smallest and the biggest width the mark was drawn at,
    /// the number of frames, and — by the clock — the milliseconds it took, whether the pill still animates, and the
    /// scale it ended at.
    /// </summary>
    public static (double Smallest, double Biggest, int Frames, int ClockMs, bool StillAnimating, double EndScale) PopProbe(IEnumerable<double> frameSeconds)
    {
        var model = new PillModel { State = new PillState(PillKind.Processing) };
        var view = new PillView(model);
        view.Retarget();
        view.Settle(0);
        model.State = new PillState(PillKind.Success, Words: 33);
        view.Retarget();
        double smallest = double.MaxValue, biggest = 0;
        var frames = 0;
        foreach (var dt in frameSeconds)
        {
            view.Advance(dt);
            view.Measure(new Size(700, 120));
            view.Arrange(new Rect(0, 0, 700, 120));
            smallest = Math.Min(smallest, view.PillRect.Width);
            biggest = Math.Max(biggest, view.PillRect.Width);
            frames++;
        }

        model.State = new PillState(PillKind.Processing);
        view.Retarget();
        view.Settle(0);
        model.State = new PillState(PillKind.Success, Words: 33);
        view.Retarget();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (view.Animating && clock.ElapsedMilliseconds < 2000)
        {
            view.Frame();                      // the frame the timer of the window delivers: as long as the clock says
            view.Measure(new Size(700, 120));
            view.Arrange(new Rect(0, 0, 700, 120));
            Thread.Sleep(5);
        }
        return (smallest, biggest, frames, (int)clock.ElapsedMilliseconds, view.Animating, view.SuccessScale);
    }

    /// <summary>The scale of the pop of the check mark now (1: the mark is at its full size) — for the check.</summary>
    public double SuccessScale => _successScale;

    /// <summary>Brings the animation to its end at once, in fixed steps, and lets the waveform react to the level
    /// as if time had passed (screenshots: a still has had no frames).</summary>
    public void Settle(float level)
    {
        for (var i = 0; i < 150; i++)
        {
            Step(1.0 / 60);                  // 2.5 s of animation: every spring of the pill is at rest long before
            _wave.Step(level, (DateTimeOffset.Now - _clock0).TotalSeconds + i / 60.0);
        }
        _shownAt = DateTimeOffset.Now - TimeSpan.FromSeconds(1);      // no error shake in a still
    }

    private void Step(double dt)
    {
        var kind = _drawnKind;
        if (kind == PillKind.Hidden)
        {
            Animating = false;
            return;
        }
        var active = false;
        var before = (_w, _h);
        if (PillSpring.Step(_tw, ref _w, ref _vw, _k, _c, dt))
            active = true;
        if (PillSpring.Step(_th, ref _h, ref _vh, _k, _c, dt))
            active = true;
        _w = Math.Max(0, _w);          // an underdamped spring can overshoot below zero at the start
        _h = Math.Max(0, _h);
        if (_successScale < 0.999)
        {
            // The pop of the mark is a spring of the same family, in the same fixed sub-steps. It used to take one step a
            // frame: two late frames (50 ms, then 100 ms) threw it below zero, and a rectangle of a negative size ended
            // the drawing with an error dialog (2026-12-08 22:48). It rests only right at the target: a size settles
            // within a quarter of a pixel, a scale has no pixel to be lenient about.
            if (PillSpring.Step(1, ref _successScale, ref _successV, 385, 31.4, dt, settle: 0.001, settleSpeed: 0.05))
                active = true;
        }
        else
        {
            _successScale = 1;
        }
        if (before != (_w, _h))
            InvalidateMeasure();
        InvalidateVisual();
        Animating = active || kind is PillKind.Listening or PillKind.Processing;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var words = _drawnKind == PillKind.Success && _model.State.Words is > 20;
        var width = Math.Max(140, _w) + Margin * 2;
        var height = Math.Max(PillHeight, _h) + (words ? 22 : 0) + Margin * 2;
        return new Size(width, height);
    }

    // ------------------------------------------------------------------ text

    private FormattedText Format(string text, double emSize, Color color, FontWeight? weight = null)
    {
        var ppd = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var typeface = weight is { } w ? new Typeface(_font.FontFamily, FontStyles.Normal, w, FontStretches.Normal) : _font;
        return new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, emSize, new SolidColorBrush(color), ppd);
    }

    private FormattedText MeasureText(PillKind kind)
    {
        var color = kind == PillKind.Error ? Theme.Pick(JotUI.OnErrorContainerPair) : Theme.Pick(JotUI.OnSurfacePair);
        return Format(_model.State.Text ?? "", JotUI.Label, color);
    }

    /// <summary>Single line, tail-anchored: when it does not fit, the newest words win and the head is cut.</summary>
    private FormattedText TailText(string text, double maxWidth, Color color)
    {
        const double em = JotUI.LabelSmall;
        var full = Format(text, em, color);
        if (full.Width <= maxWidth || text.Length == 0)
            return full;
        int lo = 1, hi = text.Length;
        while (lo < hi)
        {
            var mid = lo + (hi - lo + 1) / 2;
            if (Format("…" + text[(text.Length - mid)..], em, color).Width <= maxWidth)
                lo = mid;
            else
                hi = mid - 1;
        }
        var start = text.Length - lo;
        // never split a surrogate pair
        if (start > 0 && char.IsLowSurrogate(text[start]))
            start++;
        return Format("…" + text[start..], em, color);
    }

    private static string TimerText(double seconds)
    {
        var s = Math.Max(0, (int)seconds);
        return $"{s / 60}:{s % 60:00}";
    }

    // ------------------------------------------------------------------ drawing

    protected override void OnRender(DrawingContext dc)
    {
        var kind = _drawnKind;
        if (kind == PillKind.Hidden)
            return;
        var state = _model.State;
        var time = (DateTimeOffset.Now - _clock0).TotalSeconds;
        var surface = Theme.Pick(JotUI.SurfacePair);
        var onSurface = Theme.Pick(JotUI.OnSurfacePair);
        var onSurfaceVariant = Theme.Pick(JotUI.OnSurfaceVariantPair);

        var width = Math.Max(140, _w);
        var words = kind == PillKind.Success && state.Words is > 20;
        var pillTop = words ? Margin : (ActualHeight - PillHeight) / 2;
        var pill = new Rect((ActualWidth - _w) / 2, pillTop + (PillHeight - _h) / 2, Math.Max(0, _w), Math.Max(0, _h));
        _hitRect = Rect.Empty;
        _stopRect = Rect.Empty;

        // Error: ±4 px horizontal shake, 3 cycles in 0.25 s.
        if (kind == PillKind.Error && _shownAt is { } shown)
        {
            var age = (now() - shown).TotalSeconds;
            if (age is >= 0 and < 0.25)
            {
                var p = age / 0.25;
                var eased = 1 - Math.Pow(1 - p, 2.6);          // approximation of timingCurve(0.36, 0.07, 0.19, 0.97)
                pill.Offset(4 * Math.Sin(eased * Math.PI * 6), 0);
            }
        }
        var radius = pill.Height / 2;
        PillRect = pill;
        // soft shadow: a few concentric capsules of low alpha (a BlurEffect sibling disturbed the layout)
        for (var i = 6; i >= 1; i--)
        {
            var grow = i * 1.6;
            var shadowRect = new Rect(pill.Left - grow, pill.Top - grow + 2, pill.Width + 2 * grow, pill.Height + 2 * grow);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x0A, 0, 0, 0)), null, shadowRect, shadowRect.Height / 2, shadowRect.Height / 2);
        }

        if (kind == PillKind.Success)
        {
            // The pop draws the mark between nothing and its full size, whatever the spring holds at the moment — a rectangle
            // is never given a negative size (the last line behind the spring, see PillSpring).
            var scale = Math.Clamp(_successScale, 0, 1);
            pill = new Rect((ActualWidth - PillHeight * scale) / 2, pillTop + (PillHeight - PillHeight * scale) / 2, PillHeight * scale, PillHeight * scale);
            radius = pill.Height / 2;
            PillRect = pill;
            var glass = new SolidColorBrush(Color.FromArgb(0xD8, surface.R, surface.G, surface.B));
            dc.DrawRoundedRectangle(glass, null, pill, radius, radius);
            // checkmark (Jot's CheckmarkShape), stroke 2.5 round caps
            var r = pill;
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(new Point(r.Left + r.Width * 0.05, r.Top + r.Height * 0.6), false, false);
                ctx.LineTo(new Point(r.Left + r.Width * 0.38, r.Bottom - r.Height * 0.12), true, false);
                ctx.LineTo(new Point(r.Right - r.Width * 0.02, r.Top + r.Height * 0.15), true, false);
            }
            geo.Freeze();
            dc.DrawGeometry(null, new Pen(Theme.Success, 2.5 * scale) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, geo);
            if (words)
            {
                var label = Format(Count(state.Words ?? 0, "слово", "слова", "слов", "word", "words"), JotUI.LabelSmall, onSurfaceVariant);
                dc.DrawText(label, new Point((ActualWidth - label.Width) / 2, pillTop + PillHeight + JotUI.Xxs));
            }
            return;
        }

        // capsule surface
        Brush fill = kind switch
        {
            PillKind.Error => new SolidColorBrush(Theme.Pick(JotUI.ErrorContainerPair)),
            PillKind.IdleDot => new SolidColorBrush(Color.FromArgb(0xD8, surface.R, surface.G, surface.B)),
            _ => new SolidColorBrush(Color.FromArgb(0xD8, surface.R, surface.G, surface.B)),
        };
        dc.DrawRoundedRectangle(fill, null, pill, radius, radius);
        if (kind == PillKind.IdleDot)
        {
            var tint = new SolidColorBrush(Color.FromArgb(_model.Hover ? (byte)0x0A : (byte)0x2E, onSurfaceVariant.R, onSurfaceVariant.G, onSurfaceVariant.B));
            dc.DrawRoundedRectangle(tint, null, pill, radius, radius);
            // Bloom (as Jot): the dot grows into the "Диктовать" capsule. The mic and the label sit where they
            // belong in the full capsule, fade in as it grows and are clipped to what is drawn so far.
            var bloom = Math.Clamp((_w - 40) / 76, 0, 1);
            if (_model.Hover || bloom > 0.02)
            {
                var alpha = Math.Clamp((bloom - 0.45) / 0.4, 0, 1);       // readable once the capsule is nearly there
                var cx = pill.Left + pill.Width / 2;
                var cy = pill.Top + pill.Height / 2;
                var x = cx - BloomWidth / 2 + Padding - 2;
                if (alpha > 0)
                {
                    dc.PushClip(new RectangleGeometry(pill));
                    DrawMic(dc, x, cy, Fade(JotUI.GoogleBlue, alpha));
                    var label = Format(T("Диктовать"), JotUI.Label, Fade(onSurface, alpha), FontWeights.Medium);
                    dc.DrawText(label, new Point(x + 16, cy - label.Height / 2));
                    dc.Pop();
                }
                // generous hover target: 139 × 41 around the 116 × 34 capsule, the same from the first frame on
                _hitRect = new Rect(cx - 69.5, cy - 20.5, 139, 41);
            }
            else
            {
                // 96 × 19 target around the 40 × 8 dot; alpha 1 keeps it clickable in a layered window
                _hitRect = new Rect(pill.Left + pill.Width / 2 - 48, pill.Top + pill.Height / 2 - 9.5, 96, 19);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)), null, _hitRect, 9.5, 9.5);
            }
            return;
        }

        if (kind is PillKind.Notice or PillKind.Error)
        {
            var color = kind == PillKind.Error ? Theme.Pick(JotUI.OnErrorContainerPair) : onSurface;
            var cy = pill.Top + pill.Height / 2;
            var x = pill.Left + Padding;
            if (kind == PillKind.Error)
            {
                dc.DrawEllipse(new SolidColorBrush(color), null, new Point(x + 6.5, cy), 6.5, 6.5);
                var bang = Format("!", 10, Theme.Pick(JotUI.ErrorContainerPair), FontWeights.Bold);
                dc.DrawText(bang, new Point(x + 6.5 - bang.Width / 2, cy - bang.Height / 2));
                x += 13 + JotUI.Xs;
            }
            var label = Format(state.Text ?? "", JotUI.Label, color);
            dc.DrawText(label, new Point(x, cy - label.Height / 2));
            return;
        }

        // Listening / Processing
        _wave.Processing = kind == PillKind.Processing;
        var centerY = pill.Top + pill.Height / 2;
        var cursor = pill.Left + Padding;
        var timerVisible = state.Locked || _model.Elapsed >= 10;
        if (state.Locked)
        {
            DrawLock(dc, cursor, centerY, onSurfaceVariant);
            cursor += 18;
        }
        if (timerVisible)
        {
            var timer = Format(TimerText(_model.Elapsed), JotUI.Label, onSurfaceVariant, FontWeights.Medium);
            dc.DrawText(timer, new Point(cursor, centerY - timer.Height / 2));
            cursor += timer.Width + JotUI.S;
        }
        var heights = _wave.Step(_model.Level, time);
        for (var i = 0; i < 5; i++)
        {
            var h = kind == PillKind.Processing && _model.Partial.Length > 0 ? Math.Clamp(heights[i], 6, 38) : heights[i];
            dc.DrawRoundedRectangle(new SolidColorBrush(_wave.BarColor(i)), null, new Rect(cursor + i * (Waveform.BarWidth + Waveform.Gap), centerY - h / 2, Waveform.BarWidth, h), Waveform.BarWidth / 2, Waveform.BarWidth / 2);
        }
        cursor += Waveform.TotalWidth + JotUI.S;

        var right = pill.Right - Padding;
        if (state.Locked)
        {
            _stopRect = new Rect(right - 32, centerY - 16, 32, 32);
            dc.DrawEllipse(Theme.Primary, null, new Point(_stopRect.Left + 16, centerY), 16, 16);
            dc.DrawRoundedRectangle(Theme.Get("Brush.OnPrimary"), null, new Rect(_stopRect.Left + 11, centerY - 5, 10, 10), 2.5, 2.5);
            right -= 32 + JotUI.S;
        }
        if (_model.Language.Length > 0 && _model.Partial.Length > 0)
        {
            var badge = Format(_model.Language, JotUI.LabelSmall, JotUI.GoogleBlue, FontWeights.SemiBold);
            dc.DrawText(badge, new Point(right - badge.Width, centerY - badge.Height / 2));
            right -= badge.Width + JotUI.S;
        }
        if (_model.Partial.Length > 0)
        {
            var text = TailText(_model.Partial, Math.Max(40, right - cursor), onSurfaceVariant);
            dc.DrawText(text, new Point(right - text.Width, centerY - text.Height / 2));
        }
        else if (kind == PillKind.Processing && _model.Slow)
        {
            var label = Format(T("Ещё считаю…"), JotUI.Label, onSurfaceVariant);
            dc.DrawText(label, new Point(cursor, centerY - label.Height / 2));
        }
        return;

        static DateTimeOffset now() => DateTimeOffset.Now;
    }

    private const double BloomWidth = 116;

    private static Color Fade(Color color, double alpha) => Color.FromArgb((byte)(color.A * alpha), color.R, color.G, color.B);

    private void DrawMic(DrawingContext dc, double x, double cy, Color color)
    {
        var brush = new SolidColorBrush(color);
        dc.DrawRoundedRectangle(brush, null, new Rect(x + 4, cy - 9, 6, 10), 3, 3);
        var arc = new StreamGeometry();
        using (var ctx = arc.Open())
        {
            ctx.BeginFigure(new Point(x + 2, cy - 1), false, false);
            ctx.LineTo(new Point(x + 2, cy + 0.5), true, false);
            ctx.ArcTo(new Point(x + 12, cy + 0.5), new Size(5, 5), 0, false, SweepDirection.Clockwise, true, false);
            ctx.LineTo(new Point(x + 12, cy - 1), true, false);
        }
        arc.Freeze();
        var pen = new Pen(brush, 1.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawGeometry(null, pen, arc);
        dc.DrawLine(pen, new Point(x + 7, cy + 5.5), new Point(x + 7, cy + 9));
    }

    private static void DrawLock(DrawingContext dc, double x, double cy, Color color)
    {
        var brush = new SolidColorBrush(color);
        dc.DrawRoundedRectangle(brush, null, new Rect(x + 1, cy - 1, 10, 7.5), 1.5, 1.5);
        var shackle = new StreamGeometry();
        using (var ctx = shackle.Open())
        {
            ctx.BeginFigure(new Point(x + 3, cy - 1), false, false);
            ctx.LineTo(new Point(x + 3, cy - 4), true, false);
            ctx.ArcTo(new Point(x + 9, cy - 4), new Size(3, 3), 0, false, SweepDirection.Clockwise, true, false);
            ctx.LineTo(new Point(x + 9, cy - 1), true, false);
        }
        shackle.Freeze();
        dc.DrawGeometry(null, new Pen(brush, 1.5), shackle);
    }

    // ------------------------------------------------------------------ mouse

    private void UpdateHover(Point p)
    {
        if (_model.State.Kind != PillKind.IdleDot)
            return;
        var hover = _hitRect.Contains(p);
        if (hover == _model.Hover)
            return;
        _model.Hover = hover;
        Cursor = hover ? Cursors.Hand : Cursors.Arrow;
        Retarget();
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        UpdateHover(e.GetPosition(this));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        UpdateHover(e.GetPosition(this));
        if (_pressed)
        {
            var s = PointToScreen(e.GetPosition(this));
            StepDrag(s.X, s.Y);
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_pressed)
            return;                 // the pointer may trail the window for a frame while it is dragged
        if (_model.Hover)
        {
            _model.Hover = false;
            Retarget();
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var p = e.GetPosition(this);
        // The dot and the hands-free pill are the states in which the window takes clicks; anywhere on them
        // starts a drag, and a press on the dot or the Stop button without movement is a click.
        var onPill = _model.State.Kind == PillKind.IdleDot ? _hitRect.Contains(p) : PillRect.Contains(p);
        _onDot = _model.State.Kind == PillKind.IdleDot && onPill;
        _onStop = _model.State.Kind == PillKind.Listening && _model.State.Locked && _stopRect.Contains(p);
        _pressed = onPill;
        _dragging = false;
        if (_pressed)
        {
            _pressScreen = PointToScreen(p);
            var captured = CaptureMouse();       // the window never activates, so this only holds inside it
            _dragWatch.Start();                  // ...and the watcher follows the pointer everywhere else
            AppLog.Info($"pill press on {(_onDot ? "dot" : "stop")} at {p.X:0},{p.Y:0}: capture={captured}");
        }
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        EndPress();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        AppLog.Info($"pill capture lost (pressed={_pressed}, dragging={_dragging})");
        if (!_dragging)
            EndPress();
    }

    private void WatchPress(object? sender, EventArgs e)
    {
        if ((GetAsyncKeyState(0x01) & 0x8000) == 0)
        {
            AppLog.Info($"pill press ended by the watcher (pressed={_pressed}, dragging={_dragging})");
            EndPress();                          // released where this window could not see it
            return;
        }
        if (_pressed && GetCursorPos(out var cursor))
            StepDrag(cursor.X, cursor.Y);        // the pointer outran the window for a moment
    }

    private void StepDrag(double sx, double sy)
    {
        var dx = sx - _pressScreen.X;
        var dy = sy - _pressScreen.Y;
        if (!_dragging)
        {
            if (Math.Abs(dx) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(dy) < SystemParameters.MinimumVerticalDragDistance)
                return;
            _dragging = true;
            Cursor = Cursors.SizeAll;
            DragStarted?.Invoke();
        }
        DragDelta?.Invoke(dx, dy);
    }

    private void EndPress()
    {
        if (!_pressed)
            return;
        _pressed = false;
        _dragWatch.Stop();
        if (_dragging)
        {
            _dragging = false;
            Cursor = Cursors.Arrow;
            if (GetCursorPos(out var last))
                DragDelta?.Invoke(last.X - _pressScreen.X, last.Y - _pressScreen.Y);   // the pointer's final place
            if (IsMouseCaptured)
                ReleaseMouseCapture();
            DragFinished?.Invoke();
            return;
        }
        if (IsMouseCaptured)
            ReleaseMouseCapture();
        // a press without movement is a click
        if (_onDot && _model.State.Kind == PillKind.IdleDot)
        {
            AppLog.Info("pill click on the dot");
            _model.Hover = false;
            DotClick?.Invoke();
        }
        else if (_onStop && _model.State.Kind == PillKind.Listening && _model.State.Locked)
        {
            StopClick?.Invoke();
        }
    }
}
