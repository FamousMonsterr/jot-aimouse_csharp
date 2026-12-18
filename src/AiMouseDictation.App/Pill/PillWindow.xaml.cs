using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using AiMouseDictation.Core.Platform;
using AiMouseDictation.Core.Sessions;
using AiMouseDictation.App.Design;

namespace AiMouseDictation.App.Pill;

/// <summary>Hosts the pill: a non-activating, always-on-top layered window at the bottom centre of
/// the screen the user works on, 24 px above the work area (as Jot). Never takes the focus.</summary>
public partial class PillWindow : Window
{
    private readonly PillView _view;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private nint _hwnd;
    private bool _clickThrough;

    /// <summary>Supplies the window whose screen the pill should appear on (null = cursor screen).</summary>
    public Func<nint>? TargetWindow { get; set; }

    public PillWindow(PillModel model)
    {
        InitializeComponent();
        _view = new PillView(model);
        Root.Children.Add(_view);
        _view.SizeChanged += (_, _) => UpdatePosition();
        _view.AnimationWanted += () => { if (IsVisible && !_timer.IsEnabled) _timer.Start(); };   // e.g. the hover bloom
        // Dragging with the left button: the window follows the pointer and the new place is remembered at the end.
        _view.DragStarted += () =>
        {
            _draggingResting = _view.Model.State.Kind == PillKind.IdleDot;
            if (WindowInterop.GetRect(_hwnd) is { } r)
                _dragBase = (r.Left, r.Top);
        };
        _view.DragDelta += (dx, dy) =>
        {
            if (_hwnd == 0 || WindowInterop.GetRect(_hwnd) is not { } r)
                return;
            var a = Screens.ForWindow(TargetWindow?.Invoke() ?? 0);
            WindowInterop.Move(_hwnd, (int)Math.Clamp(_dragBase.X + dx, a.Left, Math.Max(a.Left, a.Right - r.Width)),
                                      (int)Math.Clamp(_dragBase.Y + dy, a.Top, Math.Max(a.Top, a.Bottom - r.Height)));
        };
        _view.DragFinished += () =>
        {
            if (_hwnd == 0 || WindowInterop.GetRect(_hwnd) is not { } r)
                return;
            var a = Screens.ForWindow(TargetWindow?.Invoke() ?? 0);
            var (dx, dy) = DefaultPlace(a, r.Width, r.Height);
            var offset = new Point(Math.Round((r.Left - dx) / a.Scale), Math.Round((r.Top - dy) / a.Scale));
            if (_draggingResting)
                RestingOffset = offset;
            else
                WorkingOffset = offset;
            AiMouseDictation.Core.AppLog.Info($"pill dragged: {(_draggingResting ? "resting" : "working")} offset {offset.X:0}, {offset.Y:0} DIPs (window {r.Left},{r.Top})");
            OffsetChanged?.Invoke(_draggingResting, offset);
        };
        _timer.Tick += (_, _) => Tick();
        SourceInitialized += OnSourceInitialized;
        Theme.Changed += () => _view.InvalidateVisual();
    }

    public PillView View => _view;
    public bool IsPillVisible => IsVisible;

    /// <summary>Top centre (Windows default) or bottom centre (Jot) for the resting indicator.</summary>
    public bool IdleAtTop { get; set; } = true;

    /// <summary>Where the user dragged the resting indicator / the working pill, in DIPs from the default place.</summary>
    public Point RestingOffset { get; set; }
    public Point WorkingOffset { get; set; }
    /// <summary>A drag ended: the offset to remember (first argument: it was the resting indicator).</summary>
    public event Action<bool, Point>? OffsetChanged;
    private (double X, double Y) _dragBase;
    private bool _draggingResting;

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        WindowInterop.MakeNonActivating(_hwnd);
        // Beyond every screen BEFORE the first frame: until 0.1.25 the window of a check stood, for a moment, where Windows puts
        // a new window — and the check of the real window (0.1.20) may have shown a dot there for that moment.
        if (OffScreen && WindowInterop.GetRect(_hwnd) is { } start)
            WindowInterop.Move(_hwnd, start.Left - OffScreenShift, start.Top);
    }

    /// <summary>Pass clicks through everywhere except the states with controls (resting dot, Stop button).</summary>
    public void SetClickThrough(bool passThrough)
    {
        if (_hwnd == 0 || passThrough == _clickThrough)
            return;
        _clickThrough = passThrough;
        WindowInterop.SetClickThrough(_hwnd, passThrough);
    }

    public void ShowPill()
    {
        if (!IsVisible)
        {
            AiMouseDictation.Core.AppLog.Info($"pill show: visibility={Visibility} hwnd={_hwnd} state={_view.Model.State.Kind}");
            Show();
            AiMouseDictation.Core.AppLog.Info($"pill shown: IsVisible={IsVisible} visibility={Visibility} rect={WindowInterop.GetRect(_hwnd)}");
            if (OffScreen && WindowInterop.GetRect(_hwnd) is { } shown && shown.Left > -OffScreenShift / 2)
            {
                OffScreenWindowShownOnScreen = true;
                AiMouseDictation.Core.AppLog.Warn("pill shown ON THE SCREEN though it is the window of a check");
            }
            UpdatePosition();
        }
        StartTimer();
    }

    public void HidePill()
    {
        if (IsVisible)
        {
            AiMouseDictation.Core.AppLog.Info($"pill hide: state={_view.Model.State.Kind}");
            Hide();
        }
        SetSmooth(false);
        _timer.Stop();
    }

    public void Retarget()
    {
        var kind = _view.Model.State.Kind;
        var before = _lastKind;              // what was shown until now (the model already holds the new state)
        // With the resting indicator at the top edge the working pill does not fade into the dot: the window goes to the
        // other edge at once, and nothing can fade out where it was. At the bottom edge the dot comes in where the pill is —
        // one place, as in Jot.
        var otherEdge = IdleAtTop && before != PillKind.Hidden && kind != PillKind.Hidden
            && (before == PillKind.IdleDot || kind == PillKind.IdleDot) && before != kind;
        _lastKind = kind;
        _view.Retarget(inPlace: !otherEdge);
        if (kind != PillKind.Hidden || _view.IsLeaving)
            ShowPill();                      // when the pill hides, what was shown goes on fading: the window stays until it has gone
        else
            HidePill();
        if (otherEdge && kind != PillKind.Hidden)
            UpdatePosition();          // the resting indicator lives at another edge than the working pill
        SetSmooth(_view.Transitioning);          // from the change itself on, not from the next tick of the timer
    }
    private PillKind _lastKind = PillKind.Hidden;

    private void StartTimer()
    {
        if (!_timer.IsEnabled)
        {
            _view.Retarget();
            _timer.Start();
        }
    }

    private void Tick()
    {
        TimerFrames++;
        _view.Frame();                 // besides the frames of the screen: should the screen give none, the transition goes on here
        SetSmooth(_view.Transitioning);
        if (!_view.Animating && _view.Model.State.Kind is not (PillKind.Listening or PillKind.Processing))
        {
            if (_view.Model.State.Kind == PillKind.Hidden)
                HidePill();            // everything that was shown has faded: the window goes
            else
                _timer.Stop();
        }
    }

    /// <summary>While a change of state is faded or scaled through, the view gets every frame of the screen, as SwiftUI gives
    /// them: a timer of the interface thread wakes only every 16–31 ms, and that makes a quarter of a second look steppy.
    /// The timer keeps going as well, so the change is over after the same time even where the screen gives no frames.</summary>
    private void SetSmooth(bool on)
    {
        if (on == _smooth)
            return;
        _smooth = on;
        if (on)
            CompositionTarget.Rendering += OnFrame;
        else
            CompositionTarget.Rendering -= OnFrame;
    }
    private bool _smooth;      // hooked to CompositionTarget.Rendering
    /// <summary>How many frames the view got from the screen so far — for the check.</summary>
    public int ScreenFrames { get; private set; }
    /// <summary>How many frames the view got from the timer of the window so far — for the check.</summary>
    public int TimerFrames { get; private set; }
    private void OnFrame(object? sender, EventArgs e)
    {
        ScreenFrames++;
        _view.Frame();
    }

    /// <summary>For a check: the window is placed exactly as usual, only <see cref="OffScreenShift"/> pixels to the left of
    /// it — beyond every screen. The pill lives through its real window and its real frames, and nobody sees it.</summary>
    public bool OffScreen { get; set; }
    private const int OffScreenShift = 30000;
    /// <summary>For a check: the window of the check (OffScreen) stood on this side of the screens at the moment it was shown —
    /// the first frame could have been seen then. It must never happen.</summary>
    public static bool OffScreenWindowShownOnScreen { get; private set; }
    /// <summary>Where the window was placed last (without the shift of <see cref="OffScreen"/>), and the work area it was
    /// placed in — for the check.</summary>
    public Point PlacedAt { get; private set; }
    /// <summary>The width of the surface of the pill as drawn — for a check.</summary>
    public double PillWidth => _view.PillRect.Width;
    public ScreenArea? PlacedArea { get; private set; }
    public nint Handle => _hwnd;

    /// <summary>
    /// The check of the transitions in the real window of the pill, nothing to be seen: the window stands beyond every screen.
    /// The working pill, the check mark, the resting dot again — once with the resting indicator at the bottom edge (as Jot)
    /// and once at the top one — reports, as lines «name=value», how many frames the screen gave each transition and how long
    /// it lasted, where the window stood, and that the frames of the screen are switched off again at the end.
    /// </summary>
    public static IReadOnlyList<string> WindowProbe()
    {
        var lines = new List<string>();
        var offered = 0;                                   // every frame the screen gave while a window of the check lived
        EventHandler count = (_, _) => offered++;
        CompositionTarget.Rendering += count;
        try
        {
            foreach (var top in new[] { false, true })
            {
                var model = new PillModel { State = new PillState(PillKind.Hidden) };
                var window = new PillWindow(model) { IdleAtTop = top, OffScreen = true };
                var view = window._view;
                // numbers with a dot, whatever the language of the system: the check reads them as such
                string Num(object? value) => value switch
                {
                    null => "null",
                    double d => d.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
                    IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
                    _ => value.ToString() ?? "null",
                };
                void Say(string name, object? value) => lines.Add($"{(top ? "top-" : "bottom-")}{name}={Num(value)}");
                try
                {
                    model.State = new PillState(PillKind.Processing);
                    window.Retarget();
                    Wait(() => false, 150);                                // the window is shown and its shape has settled
                    var idle0 = offered;
                    Wait(() => false, 400);                                // how fast the screen ticks while nothing of ours asks for its frames
                    Say("idle-screen-frames", offered - idle0);
                    Say("area-top", window.PlacedArea?.Top);
                    Say("area-bottom", window.PlacedArea?.Bottom);
                    Say("area-scale", window.PlacedArea?.Scale);
                    (int Screen, int Offered, int Timer, int Ms, bool Hooked, double YAtOnce, int Ghosts, bool VisibleAtOnce) Through(PillState state)
                    {
                        model.State = state;
                        window.Retarget();
                        var hooked = window._smooth;                       // hooked at the change itself, not at the next tick
                        var yAtOnce = window.PlacedAt.Y;                   // where the window stands from the change itself on
                        var ghosts = view.LeavingCount;                    // states on their way out: none where the window changes its place
                        var visibleAtOnce = window.IsVisible;              // when the pill hides, the window stays for what fades out
                        var screen0 = window.ScreenFrames;
                        var timer0 = window.TimerFrames;
                        var offered0 = offered;
                        var clock = System.Diagnostics.Stopwatch.StartNew();
                        Wait(() => !view.Transitioning && !window._smooth, 4000);
                        return (window.ScreenFrames - screen0, offered - offered0, window.TimerFrames - timer0, (int)clock.ElapsedMilliseconds, hooked, yAtOnce, ghosts,
                            visibleAtOnce);
                    }
                    var pop = Through(new PillState(PillKind.Success, Words: 33));
                    Say("pop-hooked", pop.Hooked);
                    Say("pop-screen-frames", pop.Screen);
                    Say("pop-offered", pop.Offered);
                    Say("pop-timer-frames", pop.Timer);
                    Say("pop-ms", pop.Ms);
                    var popRect = WindowInterop.GetRect(window._hwnd);
                    Say("pop-x", window.PlacedAt.X);
                    Say("pop-y", window.PlacedAt.Y);
                    Say("pop-width", popRect?.Width);
                    Say("pop-height", popRect?.Height);
                    var exit = Through(new PillState(PillKind.IdleDot));
                    Say("exit-hooked", exit.Hooked);
                    Say("exit-screen-frames", exit.Screen);
                    Say("exit-offered", exit.Offered);
                    Say("exit-timer-frames", exit.Timer);
                    Say("exit-ms", exit.Ms);
                    Say("exit-y-at-once", exit.YAtOnce);
                    Say("exit-ghosts-at-once", exit.Ghosts);
                    Say("smooth-at-end", window._smooth);
                    var exitRect = WindowInterop.GetRect(window._hwnd);
                    Say("exit-x", window.PlacedAt.X);
                    Say("exit-y", window.PlacedAt.Y);
                    Say("exit-width", exitRect?.Width);
                    Say("exit-height", exitRect?.Height);
                    // the window as it really stands: shifted beyond every screen
                    Say("window-right", exitRect is { } r ? r.Left + r.Width : double.NaN);
                    Say("window-bottom", exitRect is { } r2 ? r2.Top + r2.Height : double.NaN);
                    // Every other change goes the same way (0.1.21): recording, processing, an error, the resting dot, away
                    // (hidden), the resting dot again.
                    foreach (var (name, state) in new (string, PillState)[]
                    {
                        ("listen", new PillState(PillKind.Listening)),
                        ("process", new PillState(PillKind.Processing)),
                        ("error", new PillState(PillKind.Error, Text: PillTexts.Error(FailureKind.Network))),
                        ("dot", new PillState(PillKind.IdleDot)),
                        ("hide", new PillState(PillKind.Hidden)),
                        ("show", new PillState(PillKind.IdleDot)),
                    })
                    {
                        var change = Through(state);
                        Say(name + "-hooked", change.Hooked);
                        Say(name + "-screen-frames", change.Screen);
                        Say(name + "-timer-frames", change.Timer);
                        Say(name + "-ms", change.Ms);
                        Say(name + "-ghosts-at-once", change.Ghosts);
                        Say(name + "-window-visible-at-once", change.VisibleAtOnce);
                        Say(name + "-y", change.YAtOnce);
                        Say(name + "-leaving", view.IsLeaving);
                        if (name is "hide" or "show")
                        {
                            if (name == "hide")
                                Wait(() => !window.IsVisible, 1500);       // the window goes by itself once everything has faded
                            Say(name + "-window-visible", window.IsVisible);
                            Say(name + "-smooth", window._smooth);
                        }
                    }
                    Say("final-y", window.PlacedAt.Y);
                }
                catch (Exception e)
                {
                    Say("failed", e.GetType().Name + ": " + e.Message);
                }
                finally
                {
                    window.Close();
                }
            }
        }
        finally
        {
            CompositionTarget.Rendering -= count;
        }
        return lines;
    }

    /// <summary>Works the interface thread (frames of the screen, the timer, layout) until <paramref name="done"/> is true or
    /// <paramref name="timeoutMs"/> have passed — for the check, which must not block the thread it measures.</summary>
    private static void Wait(Func<bool> done, int timeoutMs)
    {
        var frame = new DispatcherFrame();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(5), DispatcherPriority.Background,
            (_, _) => { if (done() || clock.ElapsedMilliseconds >= timeoutMs) frame.Continue = false; }, Dispatcher.CurrentDispatcher);
        timer.Start();
        try
        {
            Dispatcher.PushFrame(frame);
        }
        finally
        {
            timer.Stop();
        }
    }

    /// <summary>Screen choice as in Jot: the screen of the front app's window, else the cursor's screen.</summary>
    public void RepositionTo(nint target)
    {
        var area = target != 0 ? Screens.ForWindow(target) : Screens.ForCursor();
        UpdatePosition(area);
    }

    /// <summary>Places the pill again after the offsets changed (e.g. «Вернуть на место»).</summary>
    public void Reposition() => UpdatePosition();

    private void UpdatePosition(ScreenArea? area = null)
    {
        if (_hwnd == 0 || !IsVisible)
            return;
        if (_view.Model.State.Kind == PillKind.Hidden && _view.IsLeaving)
            return;                                  // what was shown is fading: the window stands still until it has gone
        area ??= Screens.ForWindow(TargetWindow?.Invoke() ?? 0);
        var a = area.Value;
        if (_view.IsDragging || WindowInterop.GetRect(_hwnd) is not { } rect)
            return;                                  // under the pointer, not at a computed place
        // The size is the one the view has laid out, not the one the window stands in: the window is given the new size of
        // the view a moment after the view has changed. With the size of a moment ago the pill was put a label's height too
        // high whenever the words of a long dictation went away (found by the check of the real window, 0.1.20).
        var dpi = VisualTreeHelper.GetDpi(_view);
        var size = _view.ActualWidth > 0 && _view.ActualHeight > 0
            ? new Size(_view.ActualWidth * dpi.DpiScaleX, _view.ActualHeight * dpi.DpiScaleY)
            : new Size(rect.Width, rect.Height);
        var (x, y) = Place(a, size.Width, size.Height, _view.Model.State.Kind == PillKind.IdleDot ? RestingOffset : WorkingOffset);
        PlacedAt = new Point(x, y);
        PlacedArea = a;
        WindowInterop.Move(_hwnd, (int)x - (OffScreen ? OffScreenShift : 0), (int)y);
    }

    /// <summary>The room the band of the pill takes in every state: its 48 and the margin of the shadow around it. The words
    /// of a long dictation stand under it: that room hangs below and never moves the band on the screen.</summary>
    private static double BandHeight => PillView.PillHeight + PillView.Margin * 2;

    /// <summary>Bottom centre, 24 px above the work area — the band of the pill, whatever stands under it; the resting
    /// indicator at the top instead (24 px below).</summary>
    private (double X, double Y) DefaultPlace(ScreenArea a, double width, double height)
    {
        var resting = _view.Model.State.Kind == PillKind.IdleDot && IdleAtTop;
        return (a.Left + (a.Width - width) / 2, resting ? a.Top + 24 * a.Scale : a.Bottom - 24 * a.Scale - Math.Min(height, BandHeight * a.Scale));
    }

    /// <summary>The default place plus the user's offset. The band stays inside the work area; the words under the pill may
    /// hang below it.</summary>
    private (double X, double Y) Place(ScreenArea a, double width, double height, Point offset)
    {
        var (dx, dy) = DefaultPlace(a, width, height);
        var band = Math.Min(height, BandHeight * a.Scale);
        return (Math.Clamp(dx + offset.X * a.Scale, a.Left, Math.Max(a.Left, a.Right - width)),
                Math.Clamp(dy + offset.Y * a.Scale, a.Top, Math.Max(a.Top, a.Bottom - band)));
    }
}
