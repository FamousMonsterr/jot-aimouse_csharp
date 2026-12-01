using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using AiMouseDictation.Core.Platform;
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
        _timer.Stop();
    }

    public void Retarget()
    {
        var before = _view.Model.State.Kind;
        _view.Retarget();
        if (_view.Model.State.Kind != PillKind.Hidden)
            ShowPill();
        else
            HidePill();
        if (before != _view.Model.State.Kind && before == PillKind.IdleDot || _view.Model.State.Kind == PillKind.IdleDot && before is PillKind.Listening or PillKind.Processing or PillKind.Notice or PillKind.Error or PillKind.Success)
            UpdatePosition();          // the resting indicator lives at another edge than the working pill
    }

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
        _view.Frame();
        if (!_view.Animating && _view.Model.State.Kind is not (PillKind.Listening or PillKind.Processing))
            _timer.Stop();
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
        area ??= Screens.ForWindow(TargetWindow?.Invoke() ?? 0);
        var a = area.Value;
        if (_view.IsDragging || WindowInterop.GetRect(_hwnd) is not { } rect)
            return;                                  // under the pointer, not at a computed place
        var (x, y) = Place(a, rect.Width, rect.Height, _view.Model.State.Kind == PillKind.IdleDot ? RestingOffset : WorkingOffset);
        WindowInterop.Move(_hwnd, (int)x, (int)y);
    }

    /// <summary>Bottom centre, 24 px above the work area; the resting indicator at the top instead (24 px below).</summary>
    private (double X, double Y) DefaultPlace(ScreenArea a, double width, double height)
    {
        var resting = _view.Model.State.Kind == PillKind.IdleDot && IdleAtTop;
        return (a.Left + (a.Width - width) / 2, resting ? a.Top + 24 * a.Scale : a.Bottom - 24 * a.Scale - height);
    }

    /// <summary>The default place plus the user's offset, kept inside the work area.</summary>
    private (double X, double Y) Place(ScreenArea a, double width, double height, Point offset)
    {
        var (dx, dy) = DefaultPlace(a, width, height);
        return (Math.Clamp(dx + offset.X * a.Scale, a.Left, Math.Max(a.Left, a.Right - width)),
                Math.Clamp(dy + offset.Y * a.Scale, a.Top, Math.Max(a.Top, a.Bottom - height)));
    }
}
