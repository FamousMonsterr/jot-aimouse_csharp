using AiMouseDictation.App.Pill;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AiMouseDictation.App.Design;
using Hardcodet.Wpf.TaskbarNotification;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.App.Tray;

/// <summary>A command that runs an action (no parameter).</summary>
public sealed class RelayCommand(Action action, Func<bool>? canRun = null) : ICommand
{
    public bool CanExecute(object? parameter) => canRun?.Invoke() ?? true;
    public void Execute(object? parameter) => action();
    public event EventHandler? CanExecuteChanged { add => CommandManager.RequerySuggested += value; remove => CommandManager.RequerySuggested -= value; }
}

/// <summary>The notification-area icon: Jot's glyph (a pill outline with three bars), animated
/// while listening and processing, dimmed for attention.</summary>
public sealed class TrayIconService : IDisposable
{
    private static readonly double[][] IdleBars = [[3.5, 6, 3.5]];
    private static readonly double[][] ListeningFrames =
    [
        [3, 6.5, 4], [5, 4, 6], [6.5, 5.5, 3.5], [4, 7, 5], [3.5, 5, 6.5],
    ];
    private static readonly double[][] ProcessingFrames =
    [
        [6, 4, 4], [4, 6, 4], [4, 4, 6], [4, 6, 4],
    ];

    private readonly DispatcherTimer _timer = new();
    private readonly Dictionary<string, DrawingImage> _cache = [];
    private TrayVisual _visual = TrayVisual.Idle;
    private int _frame;
    private int _listeningIndex = 1;

    public TaskbarIcon Icon { get; } = new();

    public TrayIconService()
    {
        Icon.ToolTipText = T("Диктовка AiMouse");
        _timer.Tick += (_, _) => Step();
        Theme.Changed += () => { _cache.Clear(); Apply(); };
        Apply();
    }

    public string ToolTip
    {
        get => Icon.ToolTipText;
        set => Icon.ToolTipText = value;
    }

    /// <summary>A demo or test copy runs next to the user's real one: it gets a dot in the corner of its icon
    /// and says so in the tooltip, so the two are never confused.</summary>
    public bool TestMode
    {
        get => _testMode;
        set
        {
            _testMode = value;
            Icon.ToolTipText = value ? T("Диктовка AiMouse — тестовая копия") : T("Диктовка AiMouse");
            Apply();
        }
    }
    private bool _testMode;

    private DrawingImage Render(double[] bars, double alpha)
    {
        var key = $"{string.Join(',', bars)}|{alpha:0.00}|{Theme.IsDark}|{_testMode}";
        if (_cache.TryGetValue(key, out var cached))
            return cached;
        var glyph = Theme.IsDark ? Colors.White : Colors.Black;
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(
            null,
            new Pen(new SolidColorBrush(Color.FromArgb((byte)(255 * alpha), glyph.R, glyph.G, glyph.B)), 1.5),
            new RectangleGeometry(new Rect(1, 3.5, 16, 11), 5.5, 5.5)));
        for (var i = 0; i < bars.Length; i++)
        {
            var h = bars[i];
            group.Children.Add(new GeometryDrawing(
                new SolidColorBrush(Color.FromArgb((byte)(255 * alpha), glyph.R, glyph.G, glyph.B)),
                null,
                new RectangleGeometry(new Rect(5.1 + i * 3, 9 - h / 2, 1.8, h), 0.9, 0.9)));
        }
        if (_testMode)
            group.Children.Add(new GeometryDrawing(
                new SolidColorBrush(Color.FromArgb(255, 0xE8, 0x8B, 0x2A)), null,
                new EllipseGeometry(new Point(17.2, 3.8), 2.6, 2.6)));
        group.Freeze();
        var image = new DrawingImage(group);
        image.Freeze();
        _cache[key] = image;
        return image;
    }

    public void SetVisual(TrayVisual visual)
    {
        _visual = visual;
        _frame = 0;
        Apply();
    }

    private void Apply()
    {
        Icon.IconSource = _visual switch
        {
            TrayVisual.Listening => Render(ListeningFrames[_frame % ListeningFrames.Length], 1.0),
            TrayVisual.Processing => Render(ProcessingFrames[_frame % ProcessingFrames.Length], 1.0),
            TrayVisual.Attention => Render(IdleBars[0], 0.4),
            _ => Render(IdleBars[0], 1.0),
        };
    }

    private void Step()
    {
        _frame++;
        Apply();
    }

    public void StartAnimation()
    {
        _timer.Interval = _visual == TrayVisual.Processing ? TimeSpan.FromMilliseconds(250) : TimeSpan.FromMilliseconds(120);
        if (!_timer.IsEnabled)
        {
            _frame = 0;
            _timer.Start();
        }
    }

    public void StopAnimation()
    {
        _timer.Stop();
        Apply();
    }

    public void Dispose()
    {
        _timer.Stop();
        Icon.Dispose();
    }
}
