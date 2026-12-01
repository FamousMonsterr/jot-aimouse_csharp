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
        _timer.Tick += (_, _) => Tick();
        SourceInitialized += OnSourceInitialized;
        Theme.Changed += () => _view.InvalidateVisual();
    }

    public PillView View => _view;
    public bool IsPillVisible => IsVisible;

    /// <summary>Top centre (Windows default) or bottom centre (Jot) for the resting indicator.</summary>
    public bool IdleAtTop { get; set; } = true;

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

    private void UpdatePosition(ScreenArea? area = null)
    {
        if (_hwnd == 0 || !IsVisible)
            return;
        area ??= Screens.ForWindow(TargetWindow?.Invoke() ?? 0);
        var a = area.Value;
        if (WindowInterop.GetRect(_hwnd) is not { } rect)
            return;
        var x = a.Left + (a.Width - rect.Width) / 2;
        var resting = _view.Model.State.Kind == PillKind.IdleDot && IdleAtTop;
        var y = resting ? a.Top + (int)(24 * a.Scale) : a.Bottom - (int)(24 * a.Scale) - rect.Height;
        WindowInterop.Move(_hwnd, x, y);
    }
}
