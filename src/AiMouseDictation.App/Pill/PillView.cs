using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AiMouseDictation.App.Design;
using AiMouseDictation.App.Platform;
using AiMouseDictation.Core;
using AiMouseDictation.Core.Engines.Local;
using AiMouseDictation.Core.Pill;
using AiMouseDictation.Core.Sessions;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.App.Pill;

    /// <summary>One change of the state of the pill as <see cref="PillView.PopProbe"/> measured it, for the check: what
/// came in started fully transparent and at its full size, and everything that went is gone at the end.</summary>
public sealed record ChangeReport(string Name, int Frames, double OpacityStart, double WidthFirst, double WidthEnd, double Smallest, double Largest,
    double OpacityEnd, bool LeavingAtEnd, bool AnimatingAtEnd, string Timer = "")
{
    /// <summary>The numbers as lines «name-…=value», with a dot as the decimal point.</summary>
    public IEnumerable<string> Lines() =>
    [
        FormattableString.Invariant($"{Name}-frames={Frames}"),
        FormattableString.Invariant($"{Name}-opacity-start={OpacityStart:0.000}"),
        FormattableString.Invariant($"{Name}-width-first={WidthFirst:0.0}"),
        FormattableString.Invariant($"{Name}-width-end={WidthEnd:0.0}"),
        FormattableString.Invariant($"{Name}-smallest={Smallest:0.0}"),
        FormattableString.Invariant($"{Name}-largest={Largest:0.0}"),
        FormattableString.Invariant($"{Name}-opacity-end={OpacityEnd:0.000}"),
        FormattableString.Invariant($"{Name}-leaving={LeavingAtEnd}"),
        FormattableString.Invariant($"{Name}-animating={AnimatingAtEnd}"),
        FormattableString.Invariant($"{Name}-timer={Timer}"),
    ];
}

/// <summary>What <see cref="PillView.PopProbe"/> measured, for the check: the coming of the check mark, its going away, the
/// pop by the clock — and, since 0.1.21, every other change of the state the same way.</summary>
public sealed record PopReport(int Frames, double ScaleStart, double OpacityStart, double CircleMin, double CircleMax, double OpacityMin, double OpacityMax, bool PopStillLeaving,
    int ExitFrames, double DotMin, double DotMax, double DotOpacity, bool ExitStillLeaving, bool DrawFailureContained, int ClockMs, bool ClockAnimating, double EndScale,
    IReadOnlyList<ChangeReport>? Changes = null, IReadOnlyList<(string Name, double Width)>? Notices = null)
    {
        /// <summary>The numbers as lines «name=value», with a dot as the decimal point.</summary>
        public IEnumerable<string> Lines()
        {
            foreach (var line in PopLines())
                yield return line;
            if (Changes is not null)
            {
                yield return FormattableString.Invariant($"changes={Changes.Count}");
                foreach (var change in Changes)
                    foreach (var line in change.Lines())
                        yield return line;
            }
            // Since 0.1.25: how wide the notices are as the pill draws them, and how wide they may be.
            if (Notices is null)
                yield break;
            foreach (var (name, width) in Notices)
                yield return FormattableString.Invariant($"notice-{name}={width:0.0}");
            yield return FormattableString.Invariant($"notice-limit={PillView.NoticeTextWidth:0.0}");
            yield return FormattableString.Invariant($"error-limit={PillView.ErrorTextWidth:0.0}");
        }

    private IEnumerable<string> PopLines() =>
    [
        FormattableString.Invariant($"frames={Frames}"),
        FormattableString.Invariant($"scale-start={ScaleStart:0.000}"),
        FormattableString.Invariant($"opacity-start={OpacityStart:0.000}"),
        FormattableString.Invariant($"circle-min={CircleMin:0.0}"),
        FormattableString.Invariant($"circle-max={CircleMax:0.0}"),
        FormattableString.Invariant($"opacity-min={OpacityMin:0.000}"),
        FormattableString.Invariant($"opacity-max={OpacityMax:0.000}"),
        FormattableString.Invariant($"pop-leaving={PopStillLeaving}"),
        FormattableString.Invariant($"exit-frames={ExitFrames}"),
        FormattableString.Invariant($"dot-min={DotMin:0.0}"),
        FormattableString.Invariant($"dot-max={DotMax:0.0}"),
        FormattableString.Invariant($"dot-opacity={DotOpacity:0.000}"),
        FormattableString.Invariant($"exit-leaving={ExitStillLeaving}"),
        FormattableString.Invariant($"draw-failure-contained={DrawFailureContained}"),
        FormattableString.Invariant($"clock-ms={ClockMs}"),
        FormattableString.Invariant($"clock-animating={ClockAnimating}"),
        FormattableString.Invariant($"clock-scale={EndScale:0.000}"),
    ];
}

/// <summary>Draws the pill: geometry, states and animations per Jot's PillView. Height 48 in every surface state;
/// state-specific widths. Every change of the state is one and the same animation, as in Jot's SwiftUI: the view of the state
/// that goes stays where it was and fades out, the view of the state that comes fades in at its full size — and the badge with
/// the check mark also scales from 0.6 and back. Within a state the surface takes another shape with a spring.</summary>
public sealed class PillView : FrameworkElement
{
    public const double PillHeight = 48;
    /// <summary>Room around the pill for the soft shadow drawn by the window.</summary>
    public const double Margin = 10;
    private const double Padding = 16;
    /// <summary>Jot's check mark (CheckmarkShape): a frame of 20 × 20 in the middle of the circle and a stroke of 2.5 with round caps.</summary>
    private const double MarkSize = 20, MarkStroke = 2.5;
    /// <summary>Room under the pill for the words of a long dictation («33 слова»): Jot's spacing and a line of LabelSmall.</summary>
    private const double LabelRoom = 22;
    /// <summary>Jot's expressiveDefaultSpatial — spring(response 0.32, damping 0.8): the shape of the pill and, with it, every transition between states.</summary>
    private const double PillK = 385, PillC = 31.4;
    /// <summary>Jot: the badge comes in with `.transition(.scale(scale: 0.6).combined(with: .opacity))` — and goes away the same way.</summary>
    private const double BadgeStartScale = 0.6;
    /// <summary>How far the spring of the badge may swing out past its full size (Jot's does: by about half a pixel).</summary>
    private const double BadgeOvershoot = 1.1;

    private readonly PillModel _model;
    private readonly Waveform _wave = new();
    private readonly Typeface _font = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private double _w = 40, _h = 8, _vw, _vh;          // animated size and velocity
    private double _tw = 40, _th = 8, _k = 438, _c = 35.6;
    private PillKind _drawnKind = PillKind.Hidden;
    private PillState _drawnState = new(PillKind.Hidden);
    private double _successScale = 1, _successV;       // the badge shown now: 0.6 → 1, with the spring's little overshoot
    private bool _successAtRest = true;                 // the spring of the badge has put its size to rest exactly
    private double _modelHintWidth;                     // measured once: the capsule of a recording that says the model is being loaded

    /// <summary>The widest capsule of a notice and of an error. The words are one line, so they may be as wide as the capsule
    /// less its padding (and the «!» of an error): <see cref="PopProbe"/> measures every notice for the check.</summary>
    public const double NoticeCapsule = 560, ErrorCapsule = 600;
    public const double NoticeTextWidth = NoticeCapsule - Padding * 2 - JotUI.Xxs;
    public const double ErrorTextWidth = ErrorCapsule - Padding * 2 - JotUI.Xxs - 21;

    /// <summary>The width of the capsule of a recording while it says that the model is being loaded: the words, the wave and
    /// the padding — never narrower than the capsule of the seconds.</summary>
    private double ModelHintWidth
    {
        get
        {
            if (_modelHintWidth == 0)
                _modelHintWidth = Math.Max(200.0, Math.Ceiling(Format(T("Загружаю модель…"), JotUI.Label, Theme.Pick(JotUI.OnSurfaceVariantPair), FontWeights.Medium).Width + Padding * 2 + JotUI.S + Waveform.TotalWidth));
            return _modelHintWidth;
        }
    }
    private long _fadingSince = long.MinValue / 2;      // TickCount64: when the change of state that is animated began
    // A change of state as Jot's SwiftUI does it (`.animation(spatial, value: model.state)`): the view of the state that goes
    // stays where it was and fades out, the view of the state that comes fades in at its full size; the badge with the mark
    // also scales (`.transition`). One animation for every change of the state, and each state that goes fades on its own.
    private readonly List<Leaving> _leaving = [];       // empty: nothing is leaving
    // What the state shown was drawn with last: the controller may clear the words or the timer before it tells of the
    // change, and what goes must look as it looked a moment before.
    private string _shownPartial = "", _shownLanguage = "";
    private double _shownElapsed;
    private string _timerLabel = "";                   // the seconds or the words of waiting drawn last, for the check
    private bool _shownSlow;
    private double _enteringOpacity = 1, _enteringV;   // the state that came: 0 → 1
    private DateTimeOffset? _shownAt;
    private DateTimeOffset? _lastFrame;
    private readonly DateTimeOffset _clock0 = DateTimeOffset.Now;
    private Rect _hitRect, _stopRect;
    private string? _drawFailure;                      // the drawing that failed last, in the journal
    private DateTimeOffset _drawFailureAt = DateTimeOffset.MinValue;

    /// <summary>The label of the seconds drawn in the frames since the last taking ("" when none was), for the check.</summary>
    public string TakeTimerLabel()
    {
        var label = _timerLabel;
        _timerLabel = "";
        return label;
    }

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

    /// <summary>
    /// A change of state is being faded or scaled through: the window gives the view every frame of the screen. True only while
    /// something really moves — and never for longer than <see cref="MaxFadeMilliseconds"/>: the frames of the screen are a
    /// cost that must end by itself, whatever the springs do. (The first form of 0.1.20 looked at the scale of the layer that
    /// leaves, which stays 1 for every state but the badge: after the first check mark the screen went on giving 60 frames a
    /// second for good. Found by the check of the real window.)
    /// </summary>
    public bool Transitioning =>
        Environment.TickCount64 - _fadingSince < MaxFadeMilliseconds &&
        (_leaving.Count > 0 || _enteringOpacity < 0.999 || (_drawnKind == PillKind.Success && !_successAtRest));
    /// <summary>No transition is longer: after so many milliseconds the frames of the screen are switched off.</summary>
    private const long MaxFadeMilliseconds = 2000;

    public PillModel Model => _model;

    /// <summary>A FrameworkElement without a Background is invisible to the pointer even when it draws in
    /// OnRender; without this override the resting dot never saw a hover (found with the real pointer).</summary>
    protected override HitTestResult HitTestCore(PointHitTestParameters hitTestParameters) =>
        new PointHitTestResult(this, hitTestParameters.HitPoint);

    /// <summary>Where the pill was last drawn, in this element's coordinates (the badge: as scaled at that moment).</summary>
    public Rect PillRect { get; private set; }

    /// <summary>The scale of the badge shown now (1: at its full size), the opacity of the state that came in, and whether a
    /// state is still leaving — for the check.</summary>
    public double SuccessScale => _successScale;
    public double EnteringOpacity => _enteringOpacity;
    public bool IsLeaving => _leaving.Count > 0;
    /// <summary>How many states are on their way out — for the check.</summary>
    public int LeavingCount => _leaving.Count;
    /// <summary>For the check of the containment: once set, the next frame cannot be drawn (one frame only).</summary>
    public static bool FailNextFrameForCheck;
    /// <summary>What could not be drawn last (null: nothing) — for the check.</summary>
    public string? LastDrawFailure => _drawFailure;

    /// <summary>Recomputes the target size and spring for the current model state. <paramref name="inPlace"/>: false when the
    /// next state lives at another edge of the screen (the resting indicator at the top): what was shown cannot fade out where
    /// it was, and the next state fades in at its own place.</summary>
    public void Retarget(bool inPlace = true)
    {
        var kind = _model.State.Kind;
        var previous = _drawnKind;
        var change = kind != previous;
        if (change)
        {
            // Jot: every change of state is one and the same animation (`.animation(spatial, value: model.state)`). The view
            // of the state that goes stays where it was and fades out — from the opacity and the size it had at that moment, so
            // a state that was still coming in does not light up again; the view of the state that comes fades in at its full
            // size; the badge with the mark also scales (`.transition`). Within a state the surface takes another shape.
            _shownAt = DateTimeOffset.Now;
            _fadingSince = Environment.TickCount64;
            if (!inPlace)
                _leaving.Clear();                      // the window goes to another place: nothing can fade out where it was
            else if (previous != PillKind.Hidden)
            {
                _leaving.Add(new Leaving
                {
                    Kind = previous,
                    State = _drawnState,
                    Partial = _shownPartial,
                    Language = _shownLanguage,
                    Elapsed = _shownElapsed,
                    Slow = _shownSlow,
                    Width = previous == PillKind.Success ? PillHeight : _w,
                    Height = previous == PillKind.Success ? PillHeight : _h,
                    Opacity = _enteringOpacity,
                    OpacityV = _enteringV,
                    Scale = previous == PillKind.Success ? _successScale : 1,
                    ScaleV = previous == PillKind.Success ? _successV : 0,
                });
                while (_leaving.Count > 4)
                    _leaving.RemoveAt(0);              // four on their way out at once is the most: a fifth has long been invisible
            }
            _enteringOpacity = kind == PillKind.Hidden ? 1 : 0;
            _enteringV = 0;
            _successScale = kind == PillKind.Success ? BadgeStartScale : 1;
            _successV = 0;
            _successAtRest = kind != PillKind.Success;
        }
        // The same state in another shape (the lock, the words as they arrive, «Ещё считаю…», the dot in bloom) is the same
        // thing: nothing comes in anew, and a state that is still coming in goes on coming.
        _drawnKind = kind;
        _drawnState = _model.State;
        var text = kind is PillKind.Notice or PillKind.Error ? MeasureText(kind).Width : 0;
        (_tw, _th, _k, _c) = kind switch
        {
            PillKind.Hidden => (0.0, 0.0, 0.0, 0.0),
            PillKind.IdleDot when _model.Hover => (116.0, 34.0, 195.0, 15.4),   // bloom: response 0.45, damping 0.55
            PillKind.IdleDot => (40.0, 8.0, 438.0, 35.6),                      // settle: response 0.30, damping 0.85
            // Without words the capsule of a recording is 200 (268 locked); with the words of the model being loaded — as wide as they are.
            PillKind.Listening => (_model.Partial.Length > 0 ? 520.0 : _model.State.Locked ? 268.0 : _model.ModelLoading ? ModelHintWidth : 200.0, PillHeight, PillK, PillC),
            PillKind.Processing => (_model.Partial.Length > 0 ? 520.0 : _model.Slow ? 220.0 : 132.0, PillHeight, PillK, PillC),
            PillKind.Success => (PillHeight, PillHeight, PillK, PillC),
            PillKind.Notice => (Math.Min(NoticeCapsule, text + Padding * 2 + JotUI.Xxs), PillHeight, PillK, PillC),
            PillKind.Error => (Math.Min(ErrorCapsule, text + Padding * 2 + JotUI.Xxs + 21), PillHeight, PillK, PillC),   // + the "!" icon
            _ => (200.0, PillHeight, PillK, PillC),
        };
        if (kind == PillKind.Hidden)
            _w = _h = _vw = _vh = 0;                   // nothing is shown; what is leaving goes on fading
        else if (change)
        {
            _w = _tw;                                  // the state that comes is at its full size from its first frame on
            _h = _th;
            _vw = _vh = 0;
        }
        if (kind != PillKind.Hidden || _leaving.Count > 0)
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
    /// The check of the check mark, nothing shown: a pill that has finished processing shows the mark, and its frames last
    /// what <paramref name="frameSeconds"/> says — the two late frames of 2026-12-08 and ordinary ones; then a third of a
    /// second more; then the resting dot comes back under the same frames and as long again. Every frame is laid out and
    /// drawn the way the window does it. At the end the pop is ticked by the clock, the way the window ticks it, until the
    /// pill rests again.
    /// </summary>
    public static PopReport PopProbe(IEnumerable<double> frameSeconds)
    {
        var model = new PillModel { State = new PillState(PillKind.Processing) };
        var view = new PillView(model);
        void Lay()
        {
            view.Measure(new Size(700, 120));
            view.Arrange(new Rect(0, 0, 700, 120));
        }
        static void Take(ref double lowest, ref double highest, double value)
        {
            lowest = Math.Min(lowest, value);
            highest = Math.Max(highest, value);
        }
        view.Retarget();
        view.Settle(0);
        var given = frameSeconds.ToArray();
        model.State = new PillState(PillKind.Success, Words: 33);
        view.Retarget();
        var scaleStart = view.SuccessScale;        // Jot: the badge comes in from 0.6 of its size…
        var opacityStart = view.EnteringOpacity;   // …and fully transparent
        double circleMin = double.MaxValue, circleMax = 0, opacityMin = 1, opacityMax = 0;
        foreach (var dt in given.Concat(Enumerable.Repeat(1 / 60.0, 20)))
        {
            view.Advance(dt);
            Lay();
            Take(ref circleMin, ref circleMax, view.PillRect.Width);
            Take(ref opacityMin, ref opacityMax, view.EnteringOpacity);
        }
        var popStillLeaving = view.IsLeaving;
        // A frame that cannot be drawn must stay inside the pill: caught, written to the journal, and the next frame is drawn again.
        PillView.FailNextFrameForCheck = true;
        view.Advance(0);
        Lay();
        var drawFailureContained = view.LastDrawFailure is not null;
        model.State = new PillState(PillKind.IdleDot);
        view.Retarget();
        double dotMin = double.MaxValue, dotMax = 0;
        var exitFrames = 0;
        foreach (var dt in given.Concat(Enumerable.Repeat(1 / 60.0, 20)))
        {
            view.Advance(dt);
            Lay();
            Take(ref dotMin, ref dotMax, view.PillRect.Width);
            exitFrames++;
        }
        var exitStillLeaving = view.IsLeaving;
        var dotOpacity = view.EnteringOpacity;

        model.State = new PillState(PillKind.Processing);
        view.Retarget();
        view.Settle(0);
        model.State = new PillState(PillKind.Success, Words: 33);
        view.Retarget();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (view.Animating && clock.ElapsedMilliseconds < 2000)
        {
            view.Frame();                      // the frame the window gets: as long as the clock says
            Lay();
            Thread.Sleep(5);
        }
        // Every other change of the state goes the same way: recording, processing, an error, the resting dot, away (hidden),
        // the resting dot again — under the same frames and as long again each.
        var changes = new List<ChangeReport>();
        foreach (var (name, state) in new (string, PillState)[]
        {
            ("listen", new PillState(PillKind.Listening)),
            ("wait", new PillState(PillKind.Listening)),            // the microphone has not begun to hear
            ("model", new PillState(PillKind.Listening)),           // the model of the local engine is being loaded
            ("process", new PillState(PillKind.Processing)),
            ("error", new PillState(PillKind.Error, Text: PillTexts.Error(FailureKind.Network))),
            ("dot", new PillState(PillKind.IdleDot)),
            ("hide", new PillState(PillKind.Hidden)),
            ("show", new PillState(PillKind.IdleDot)),
        })
        {
            model.Waiting = name == "wait";
            model.ModelLoading = name == "model";
            model.State = state;
            view.Retarget();
            var opacityAtStart = view.EnteringOpacity;     // what comes in is fully transparent
            double smallest = double.MaxValue, largest = 0, widthFirst = 0, widthEnd = 0;
            var frames = 0;
            foreach (var dt in given.Concat(Enumerable.Repeat(1 / 60.0, 20)))
            {
                view.Advance(dt);
                Lay();
                Take(ref smallest, ref largest, view.PillRect.Width);
                if (frames == 0)
                    widthFirst = view.PillRect.Width;       // at its full size from the first frame on
                widthEnd = view.PillRect.Width;
                frames++;
            }
            changes.Add(new ChangeReport(name, frames, opacityAtStart, widthFirst, widthEnd, smallest == double.MaxValue ? 0 : smallest, largest,
                view.EnteringOpacity, view.IsLeaving, view.Animating, view.TakeTimerLabel()));
            model.Waiting = false;
            model.ModelLoading = false;
        }
        // The notices a dictation can end with, as wide as the pill draws them: a notice is one line of its capsule.
        double Notice(string text) => view.Format(text, JotUI.Label, Theme.Pick(JotUI.OnSurfacePair)).Width;
        string Words(AiMouseDictation.Core.Engines.TranscribeException reason) => reason.Notice ?? reason.Message;      // as the coordinator hands them over
        var notices = new List<(string Name, double Width)>
        {
            ("offline", Notice(PillTexts.Queued(false))),
            ("local-missing", Notice(PillTexts.Queued(true, Words(LocalService.NotReady(LocalModelState.Missing, 0, null))))),
            ("local-downloading", Notice(PillTexts.Queued(true, Words(LocalService.NotReady(LocalModelState.Downloading, 0.4312, null))))),
            ("local-failed", Notice(PillTexts.Queued(true, Words(LocalService.NotReady(LocalModelState.Failed, 0, "HTTP 503"))))),
            ("local-slow", Notice(PillTexts.Queued(true, Words(LocalService.TooSlow())))),
            ("local-other", Notice(PillTexts.Queued(true))),
            ("copied", Notice(PillTexts.CopiedToClipboard)),
            ("blind", Notice(PillTexts.InsertedBlind)),
            ("switched", Notice(PillTexts.SwitchedApps)),
            ("tinyasr", Notice(PillTexts.SwitchedToTinyAsr)),
            ("held", Notice(T("Здесь нельзя вставить — сохранено в истории"))),
        };
        foreach (var failure in Enum.GetValues<FailureKind>())
            notices.Add(("error-" + failure, Notice(PillTexts.Error(failure))));
        return new PopReport(Frames: given.Length, ScaleStart: scaleStart, OpacityStart: opacityStart,
            CircleMin: circleMin, CircleMax: circleMax, OpacityMin: opacityMin, OpacityMax: opacityMax, PopStillLeaving: popStillLeaving,
            ExitFrames: exitFrames, DotMin: dotMin, DotMax: dotMax, DotOpacity: dotOpacity, ExitStillLeaving: exitStillLeaving,
            DrawFailureContained: drawFailureContained, ClockMs: (int)clock.ElapsedMilliseconds, ClockAnimating: view.Animating, EndScale: view.SuccessScale,
            Changes: changes, Notices: notices);
    }

    /// <summary>
    /// The same moment as pictures, for a look without a window: the pill that has finished processing; the check mark coming
    /// in, every frame lasting <paramref name="frame"/> seconds, for half a second; then the way back to the resting dot, as
    /// long again. The view is drawn in a room of <paramref name="width"/> × <paramref name="height"/> at <paramref name="zoom"/>
    /// times the size. Returns the frames of the coming in (the last processing frame first) and of the going away.
    /// </summary>
    public static (List<(string Caption, BitmapSource Frame)> Pop, List<(string Caption, BitmapSource Frame)> Exit) PopPictures(double frame, int? words,
        double zoom = PillPictures.Zoom, double width = PillPictures.SlotWidth, double height = PillPictures.SlotHeight)
    {
        var model = new PillModel { State = new PillState(PillKind.Processing) };
        var view = new PillView(model);
        BitmapSource Picture() => PillPictures.Picture(view, width, height, zoom);
        view.Retarget();
        view.Settle(0);
        List<(string, BitmapSource)> Run()
        {
            var frames = new List<(string, BitmapSource)>();
            for (var i = 1; i * frame <= 0.5; i++)
            {
                view.Advance(frame);
                frames.Add(($"{i * frame * 1000:0} ms", Picture()));
            }
            return frames;
        }
        var pop = new List<(string, BitmapSource)> { ("processing", Picture()) };
        model.State = new PillState(PillKind.Success, Words: words);
        view.Retarget();
        pop.AddRange(Run());
        model.State = new PillState(PillKind.IdleDot);
        view.Retarget();
        return (pop, Run());
    }

    /// <summary>The changes of the state of the pill that are not the check mark, for pictures.</summary>
    public enum PillChange { DotToListening, ListeningToProcessing, WordsToCorrection, ProcessingToError, ErrorToDot, DotToHidden, HiddenToDot, WaitingToModel }

    /// <summary>
    /// One of those changes as pictures, for a look without a window: the state before it, then half a second of frames after
    /// it, every frame lasting <paramref name="frame"/> seconds. The view is drawn in a room of <paramref name="width"/> ×
    /// <paramref name="height"/> at <paramref name="zoom"/> times the size.
    /// </summary>
    public static List<(string Caption, BitmapSource Frame)> ChangePictures(PillChange change, double frame = 1 / 60.0,
        double zoom = 1.5, double width = PillPictures.ChangeWidth, double height = PillPictures.SlotHeight)
    {
        var model = new PillModel { Language = "EN" };
        var view = new PillView(model);
        var error = PillTexts.Error(FailureKind.Network);
        var words = SampleData.Draft();      // the running guess of a live dictation, as the pictures of the README show it
        var (before, after) = change switch
        {
            PillChange.DotToListening => (new PillState(PillKind.IdleDot), new PillState(PillKind.Listening)),
            PillChange.ListeningToProcessing => (new PillState(PillKind.Listening), new PillState(PillKind.Processing)),
            PillChange.WordsToCorrection => (new PillState(PillKind.Listening), new PillState(PillKind.Processing)),
            PillChange.ProcessingToError => (new PillState(PillKind.Processing), new PillState(PillKind.Error, Text: error)),
            PillChange.ErrorToDot => (new PillState(PillKind.Error, Text: error), new PillState(PillKind.IdleDot)),
            PillChange.DotToHidden => (new PillState(PillKind.IdleDot), new PillState(PillKind.Hidden)),
            // The same recording: the words of waiting become those of the model being loaded, and the capsule widens.
            PillChange.WaitingToModel => (new PillState(PillKind.Listening), new PillState(PillKind.Listening)),
            _ => (new PillState(PillKind.Hidden), new PillState(PillKind.IdleDot)),
        };
        var live = change == PillChange.WordsToCorrection;
        model.Partial = live ? words : "";
        model.Waiting = change == PillChange.WaitingToModel;
        model.State = before;
        view.Retarget();
        view.Settle(0.55f);
        model.Level = 0.55f;
        var frames = new List<(string, BitmapSource)> { (change.ToString(), PillPictures.Picture(view, width, height, zoom)) };
        model.Partial = live ? words : "";
        model.Waiting = false;
        model.ModelLoading = change == PillChange.WaitingToModel;
        model.State = after;
        view.Retarget();
        for (var i = 1; i * frame <= 0.5; i++)
        {
            view.Advance(frame);
            frames.Add(($"{i * frame * 1000:0} ms", PillPictures.Picture(view, width, height, zoom)));
        }
        return frames;
    }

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
        var active = false;
        var before = (_w, _h, _leaving.Count);
        if (kind != PillKind.Hidden)
        {
            if (PillSpring.Step(_tw, ref _w, ref _vw, _k, _c, dt))
                active = true;
            if (PillSpring.Step(_th, ref _h, ref _vh, _k, _c, dt))
                active = true;
            _w = Math.Max(0, _w);          // an underdamped spring can overshoot below zero at the start
            _h = Math.Max(0, _h);
        }
        // What is leaving fades with the same spring (`.animation(spatial, value:)`): the view that goes fades out, and a
        // badge also shrinks back to 0.6. Each one on its own; gone at zero.
        for (var i = _leaving.Count - 1; i >= 0; i--)
        {
            var layer = _leaving[i];
            if (PillSpring.Step(0, ref layer.Opacity, ref layer.OpacityV, PillK, PillC, dt, settle: 0.001, settleSpeed: 0.02))
                active = true;
            if (layer.Kind == PillKind.Success)
                PillSpring.Step(BadgeStartScale, ref layer.Scale, ref layer.ScaleV, PillK, PillC, dt, settle: 0.001, settleSpeed: 0.05);
            if (layer.Opacity <= 0)
                _leaving.RemoveAt(i);                   // gone
        }
        if (_enteringOpacity < 0.999)
        {
            if (PillSpring.Step(1, ref _enteringOpacity, ref _enteringV, PillK, PillC, dt, settle: 0.001, settleSpeed: 0.02))
                active = true;
            if (_enteringOpacity >= 0.999)
                _enteringOpacity = 1;      // it is there: the spring would overshoot by a hair, and nothing is drawn more than fully there
        }
        else
        {
            _enteringOpacity = 1;
        }
        if (kind == PillKind.Success && !_successAtRest)
        {
            // The pop of the badge is a spring in fixed sub-steps (PillSpring). In one step a frame it went below zero on
            // two late frames, and a rectangle of a negative size ended the drawing with an error dialog (2026-12-08 22:48).
            // It is left its little swing past the full size, as Jot's does; at rest the spring puts it exactly there.
            var moving = PillSpring.Step(1, ref _successScale, ref _successV, PillK, PillC, dt, settle: 0.0005, settleSpeed: 0.02);
            _successAtRest = !moving;
            active |= moving;
        }
        if (before != (_w, _h, _leaving.Count))
            InvalidateMeasure();
        InvalidateVisual();
        Animating = active || kind is PillKind.Listening or PillKind.Processing;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        // A surface that is leaving needs its room until it is gone; the badge is never wider than the circle.
        var words = HasWords(_drawnKind, _drawnState) || _leaving.Any(layer => HasWords(layer.Kind, layer.State));
        var leavingWidth = _leaving.Count == 0 ? 0 : _leaving.Max(layer => layer.Kind == PillKind.Success ? 0 : layer.Width);
        var width = Math.Max(Math.Max(140, _w), leavingWidth) + Margin * 2;
        var height = Math.Max(PillHeight, _h) + (words ? LabelRoom : 0) + Margin * 2;
        return new Size(width, height);
    }

    private static bool HasWords(PillKind kind, PillState state) => kind == PillKind.Success && state.Words is > 20;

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

    /// <summary>A state of the pill on its way out: as it was drawn, where it was, fading with the spring of the change; a
    /// badge also shrinks back to 0.6. Each one fades on its own, as the views do that SwiftUI takes away.</summary>
    private sealed class Leaving
    {
        public PillKind Kind;
        public PillState State = new(PillKind.Hidden);
        public string Partial = "", Language = "";
        public double Elapsed;
        public bool Slow;
        public double Width, Height;                     // the size its surface had
        public double Opacity = 1, OpacityV;             // → 0
        public double Scale = 1, ScaleV;                 // a badge: → 0.6
    }

    /// <summary>A state of the pill as it is drawn: the one shown now, or the one that is leaving — drawn as it was, only
    /// fading out. Width and height are those of its surface (the badge has the circle's); scale and opacity are those of the
    /// transition of the moment.</summary>
    private readonly record struct Layer(PillKind Kind, PillState State, string Partial, string Language, double Elapsed, bool Slow,
        double Width, double Height, double Scale, double Opacity, bool Live);

    protected override void OnRender(DrawingContext dc)
    {
        try
        {
            Draw(dc);
        }
        catch (Exception e)
        {
            // The pill is the decoration of the moment: a frame that cannot be drawn must not stop a dictation with a dialog
            // (2026-12-08 22:48: a rectangle of a negative size did). It goes into the journal — the first time, and then
            // once in ten minutes while it goes on.
            var failure = e.GetType().Name + ": " + e.Message;
            if (failure != _drawFailure || (DateTimeOffset.Now - _drawFailureAt).TotalMinutes >= 10)
            {
                _drawFailure = failure;
                _drawFailureAt = DateTimeOffset.Now;
                AppLog.Error("pill: a frame could not be drawn — " + failure, e);
            }
        }
    }

    private void Draw(DrawingContext dc)
    {
        if (FailNextFrameForCheck)
        {
            FailNextFrameForCheck = false;
            throw new InvalidOperationException("pill check: a frame that cannot be drawn");
        }
        var kind = _drawnKind;
        _hitRect = Rect.Empty;
        _stopRect = Rect.Empty;
        // As in Jot's switch over the state: the state that stands later in the enumeration is drawn over the one that
        // stands earlier — whether it is coming or going. What leaves goes under what comes of the same state.
        var layers = new List<Layer>(_leaving.Count + 1);
        foreach (var layer in _leaving)
            layers.Add(new Layer(layer.Kind, layer.State, layer.Partial, layer.Language, layer.Elapsed, layer.Slow, layer.Width, layer.Height,
                layer.Scale, layer.Opacity, Live: false));
        if (kind != PillKind.Hidden)               // hidden: nothing is shown, what is leaving fades out
            layers.Add(new Layer(kind, _drawnState, _model.Partial, _model.Language, _model.Elapsed, _model.Slow, _w, _h,
                kind == PillKind.Success ? _successScale : 1, _enteringOpacity, Live: true));
        foreach (var layer in layers.OrderBy(layer => (int)layer.Kind).ThenBy(layer => layer.Live ? 1 : 0))
            DrawLayer(dc, layer);
        // What the state shown was drawn with — so that it goes the way it looked if it leaves before the next frame.
        (_shownPartial, _shownLanguage, _shownElapsed, _shownSlow) = (_model.Partial, _model.Language, _model.Elapsed, _model.Slow);
    }

    private void DrawLayer(DrawingContext dc, Layer layer)
    {
        var kind = layer.Kind;
        if (kind == PillKind.Hidden)
            return;
        var opacity = Math.Clamp(layer.Opacity, 0, 1);       // a spring may overshoot; WPF takes 0…1
        var scale = Math.Clamp(layer.Scale, 0, BadgeOvershoot);   // the badge may be a hair larger than its full size
        if (opacity <= 0.002 || scale <= 0.002)
            return;
        var state = layer.State;
        var words = HasWords(kind, state);
        var time = (DateTimeOffset.Now - _clock0).TotalSeconds;
        var surface = Theme.Pick(JotUI.SurfacePair);
        var onSurface = Theme.Pick(JotUI.OnSurfacePair);
        var onSurfaceVariant = Theme.Pick(JotUI.OnSurfaceVariantPair);
        // The band of the pill stands Margin above the element's bottom (under it is the room for the words of a long
        // dictation): the window is placed by its bottom edge, so the pill keeps its place on the screen whatever is drawn under it.
        var pillTop = ActualHeight - Margin - (words ? LabelRoom : 0) - PillHeight;
        var pill = kind == PillKind.Success
            ? new Rect((ActualWidth - PillHeight) / 2, pillTop, PillHeight, PillHeight)
            : new Rect((ActualWidth - layer.Width) / 2, pillTop + (PillHeight - layer.Height) / 2, Math.Max(0, layer.Width), Math.Max(0, layer.Height));

        // Error: ±4 px horizontal shake, 3 cycles in 0.25 s — the state shown now, the moment it came.
        if (kind == PillKind.Error && layer.Live && _shownAt is { } shown)
        {
            var age = (DateTimeOffset.Now - shown).TotalSeconds;
            if (age is >= 0 and < 0.25)
                pill.Offset(4 * Math.Sin((1 - Math.Pow(1 - age / 0.25, 2.6)) * Math.PI * 6), 0);   // approximation of timingCurve(0.36, 0.07, 0.19, 0.97)
        }
        if (layer.Live)
        {
            // what the pointer can take hold of: the surface as it is drawn, the badge in its size of the moment
            PillRect = scale < 0.999
                ? new Rect(pill.Left + pill.Width * (1 - scale) / 2, pill.Top + pill.Height * (1 - scale) / 2, pill.Width * scale, pill.Height * scale)
                : pill;
        }

        var label = words ? Format(Count(state.Words ?? 0, "слово", "слова", "слов", "word", "words"), JotUI.LabelSmall, onSurfaceVariant) : null;
        // Jot scales the badge about the middle of the whole of it — the circle and the words under it.
        var centreX = ActualWidth / 2;
        var centreY = label is null ? pill.Top + PillHeight / 2 : pill.Top + (PillHeight + JotUI.Xxs + label.Height) / 2;
        var pushed = 0;
        try
        {
            if (opacity < 0.999)
            {
                dc.PushOpacity(opacity);
                pushed++;
            }
            if (scale < 0.999)
            {
                dc.PushTransform(new ScaleTransform(scale, scale, centreX, centreY));
                pushed++;
            }
            DrawSurface(dc, layer, pill, label, surface, onSurface, onSurfaceVariant, time);
        }
        finally
        {
            for (; pushed > 0; pushed--)
                dc.Pop();
        }
        // The target of the resting dot keeps its pixel of alpha 1 whatever the opacity of the moment: a click must not
        // pass through it while the dot is still fading in.
        if (layer.Live && kind == PillKind.IdleDot && _hitRect.Width is > 0 and < 100)
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)), null, _hitRect, 9.5, 9.5);
    }

    private void DrawSurface(DrawingContext dc, Layer layer, Rect pill, FormattedText? label, Color surface, Color onSurface, Color onSurfaceVariant, double time)
    {
        var kind = layer.Kind;
        var state = layer.State;
        var radius = pill.Height / 2;
        // soft shadow: many concentric capsules of a very low alpha (a BlurEffect sibling disturbed the layout). Together
        // about 20 % of black over ten pixels, as Jot's shadow of radius 12 — and too thin each to be made out as a ring.
        var shadow = new SolidColorBrush(Color.FromArgb(0x04, 0, 0, 0));
        for (var i = 14; i >= 1; i--)
        {
            var grow = i * 0.7;
            var shadowRect = new Rect(pill.Left - grow, pill.Top - grow + 2, pill.Width + 2 * grow, pill.Height + 2 * grow);
            dc.DrawRoundedRectangle(shadow, null, shadowRect, shadowRect.Height / 2, shadowRect.Height / 2);
        }

        if (kind == PillKind.Success)
        {
            // Jot's successBadge: a circle of 48 with the check mark of 20 × 20 in its middle.
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xD8, surface.R, surface.G, surface.B)), null, pill, radius, radius);
            var r = new Rect(pill.Left + (PillHeight - MarkSize) / 2, pill.Top + (PillHeight - MarkSize) / 2, MarkSize, MarkSize);
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(new Point(r.Left + r.Width * 0.05, r.Top + r.Height * 0.6), false, false);
                ctx.LineTo(new Point(r.Left + r.Width * 0.38, r.Bottom - r.Height * 0.12), true, false);
                ctx.LineTo(new Point(r.Right - r.Width * 0.02, r.Top + r.Height * 0.15), true, false);
            }
            geo.Freeze();
            dc.DrawGeometry(null, new Pen(Theme.Success, MarkStroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, geo);
            if (label is { } words)
                dc.DrawText(words, new Point((ActualWidth - words.Width) / 2, pill.Top + PillHeight + JotUI.Xxs));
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
            var hover = layer.Live && _model.Hover;
            var tint = new SolidColorBrush(Color.FromArgb(hover ? (byte)0x0A : (byte)0x2E, onSurfaceVariant.R, onSurfaceVariant.G, onSurfaceVariant.B));
            dc.DrawRoundedRectangle(tint, null, pill, radius, radius);
            // Bloom (as Jot): the dot grows into the "Диктовать" capsule. The mic and the label sit where they
            // belong in the full capsule, fade in as it grows and are clipped to what is drawn so far.
            var bloom = Math.Clamp((layer.Width - 40) / 76, 0, 1);
            if (!layer.Live)
                return;
            if (hover || bloom > 0.02)
            {
                var alpha = Math.Clamp((bloom - 0.45) / 0.4, 0, 1);       // readable once the capsule is nearly there
                var cx = pill.Left + pill.Width / 2;
                var cy = pill.Top + pill.Height / 2;
                var x = cx - BloomWidth / 2 + Padding - 2;
                if (alpha > 0)
                {
                    dc.PushClip(new RectangleGeometry(pill));
                    DrawMic(dc, x, cy, Fade(JotUI.GoogleBlue, alpha));
                    var dictate = Format(T("Диктовать"), JotUI.Label, Fade(onSurface, alpha), FontWeights.Medium);
                    dc.DrawText(dictate, new Point(x + 16, cy - dictate.Height / 2));
                    dc.Pop();
                }
                // generous hover target: 139 × 41 around the 116 × 34 capsule, the same from the first frame on
                _hitRect = new Rect(cx - 69.5, cy - 20.5, 139, 41);
            }
            else
            {
                // 96 × 19 target around the 40 × 8 dot
                _hitRect = new Rect(pill.Left + pill.Width / 2 - 48, pill.Top + pill.Height / 2 - 9.5, 96, 19);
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
            var text = Format(state.Text ?? "", JotUI.Label, color);
            dc.DrawText(text, new Point(x, cy - text.Height / 2));
            return;
        }

        // Listening / Processing. The state shown now moves; a state that is leaving is drawn with the waveform it had.
        _wave.Processing = kind == PillKind.Processing;
        var centerY = pill.Top + pill.Height / 2;
        var cursor = pill.Left + Padding;
        if (state.Locked)
        {
            DrawLock(dc, cursor, centerY, onSurfaceVariant);
            cursor += 18;
        }
        // The seconds are there from the first one: Jot shows them only after ten, but the user asked for them at once
        // (2026-12-09) — and until the microphone begins to hear the pill asks to wait in their place. What is leaving keeps
        // the seconds it had.
        // While the model of the local engine is being loaded the pill says so in the same place (0.1.25: seven seconds
        // without a word at the first dictation looked as if the engine had not switched).
        var waiting = layer.Live && kind == PillKind.Listening && layer.Partial.Length == 0 && (_model.Waiting || _model.ModelLoading);
        var seconds = waiting ? (_model.ModelLoading && !_model.Waiting ? T("Загружаю модель…") : T("Секунду…")) : TimerText(layer.Elapsed);
        if (layer.Live)
            _timerLabel = seconds;
        var timerText = Format(seconds, JotUI.Label, onSurfaceVariant, FontWeights.Medium);
        dc.DrawText(timerText, new Point(cursor, centerY - timerText.Height / 2));
        cursor += timerText.Width + JotUI.S;
        var heights = layer.Live ? _wave.Step(_model.Level, time) : _wave.LastHeights;
        for (var i = 0; i < 5; i++)
        {
            var h = kind == PillKind.Processing && layer.Partial.Length > 0 ? Math.Clamp(heights[i], 6, 38) : heights[i];
            dc.DrawRoundedRectangle(new SolidColorBrush(_wave.BarColor(i)), null, new Rect(cursor + i * (Waveform.BarWidth + Waveform.Gap), centerY - h / 2, Waveform.BarWidth, h), Waveform.BarWidth / 2, Waveform.BarWidth / 2);
        }
        cursor += Waveform.TotalWidth + JotUI.S;

        var right = pill.Right - Padding;
        if (state.Locked)
        {
            if (layer.Live)
                // The press is taken on a field wider than the circle: at 300 % a press of the user landed 11 DIPs to the left of
                // it, on the body of the pill, and did nothing (2026-12-19 15:11:52). The right end of the pill, its whole height,
                // is Stop — a press there without movement has meant nothing else until now.
                _stopRect = new Rect(right - PillHeight, pill.Top, PillHeight, pill.Height);
            dc.DrawEllipse(Theme.Primary, null, new Point(right - 16, centerY), 16, 16);
            dc.DrawRoundedRectangle(Theme.Get("Brush.OnPrimary"), null, new Rect(right - 21, centerY - 5, 10, 10), 2.5, 2.5);
            right -= 32 + JotUI.S;
        }
        if (layer.Language.Length > 0 && layer.Partial.Length > 0)
        {
            var badge = Format(layer.Language, JotUI.LabelSmall, JotUI.GoogleBlue, FontWeights.SemiBold);
            dc.DrawText(badge, new Point(right - badge.Width, centerY - badge.Height / 2));
            right -= badge.Width + JotUI.S;
        }
        if (layer.Partial.Length > 0)
        {
            var text = TailText(layer.Partial, Math.Max(40, right - cursor), onSurfaceVariant);
            dc.DrawText(text, new Point(right - text.Width, centerY - text.Height / 2));
        }
        else if (kind == PillKind.Processing && layer.Slow)
        {
            var text = Format(T("Ещё считаю…"), JotUI.Label, onSurfaceVariant);
            dc.DrawText(text, new Point(cursor, centerY - text.Height / 2));
        }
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
            // The points of the screen are pixels, the system's drag distance is in DIPs: they are brought to one measure
            // (PillClick). Until 0.1.29 they were compared as they were — at 300 % three of four presses of the user on Stop
            // were taken for a drag of 1–3 DIPs (2026-12-19 14:42).
            var dpi = VisualTreeHelper.GetDpi(this);
            if (!AiMouseDictation.Core.Pill.PillClick.Moved(dx, dy, dpi.DpiScaleX, dpi.DpiScaleY, SystemParameters.MinimumHorizontalDragDistance, SystemParameters.MinimumVerticalDragDistance))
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
