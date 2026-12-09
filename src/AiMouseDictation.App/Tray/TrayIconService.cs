using AiMouseDictation.App.Pill;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
    /// <summary>The animation frames as ready-made native icons, one per frame: the tray is given them by turn.</summary>
    private readonly Dictionary<string, System.Drawing.Icon> _frames = [];
    /// <summary>Frames of a theme that is no longer in use. They are disposed with the tray: the one last handed to the
    /// tray must stay alive.</summary>
    private readonly List<System.Drawing.Icon> _retired = [];
    private TrayVisual _visual = TrayVisual.Idle;
    private int _frame;
    private int _listeningIndex = 1;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    /// <summary>Null in a screenshot or probe copy. The control creates its icon in its own constructor — so says the IL of
    /// Hardcodet 2.0.1 — and nothing done after it can keep that icon out of the tray: a copy that must not be seen makes no
    /// control at all. Everything of the tray is asked through this service and skips itself when there is no control.</summary>
    public TaskbarIcon? Icon { get; }

    /// <param name="noIcon">A screenshot or probe copy puts nothing into the tray: with every check its icon appeared next
    /// to the user's own and vanished again — «a test copy appearing and disappearing», the user said on 2026-12-09.</param>
    public TrayIconService(bool noIcon = false)
    {
        Icon = noIcon ? null : new TaskbarIcon();
        if (Icon is not null)
            Icon.ToolTipText = T("Диктовка AiMouse");
        _timer.Tick += (_, _) => Step();
        Theme.Changed += () =>
        {
            _retired.AddRange(_frames.Values);
            _frames.Clear();
            Apply();
        };
        Apply();
    }

    public string ToolTip
    {
        get => Icon?.ToolTipText ?? "";
        set
        {
            if (Icon is not null)
                Icon.ToolTipText = value;
        }
    }

    /// <summary>A demo or test copy runs next to the user's real one: it gets a dot in the corner of its icon
    /// and says so in the tooltip, so the two are never confused.</summary>
    public bool TestMode
    {
        get => _testMode;
        set
        {
            _testMode = value;
            if (Icon is not null)
                Icon.ToolTipText = value ? T("Диктовка AiMouse — тестовая копия") : T("Диктовка AiMouse");
            Apply();
        }
    }
    private bool _testMode;

    private System.Drawing.Icon Render(double[] bars, double alpha)
    {
        var key = $"{string.Join(',', bars)}|{alpha:0.00}|{Theme.IsDark}|{_testMode}";
        if (_frames.TryGetValue(key, out var cached))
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
        var icon = ToNativeIcon(group);
        _frames[key] = icon;
        return icon;
    }

    /// <summary>
    /// The drawing as a native icon, made once. The tray control builds a new icon whenever its image source changes:
    /// four GDI objects and one icon handle for every animation frame, given back only when the garbage collector
    /// reached them. After a day of dictations the program had all 10 000 GDI objects Windows allows a process,
    /// and from then on nothing could be drawn and no window opened. Ready-made icons are only handed over.
    /// </summary>
    private static System.Drawing.Icon ToNativeIcon(DrawingGroup drawing)
    {
        var size = Math.Max(16, GetSystemMetrics(49));             // SM_CXSMICON: the tray's icon size at this display scaling
        var bounds = drawing.Bounds;
        if (bounds.IsEmpty)
            bounds = new Rect(0, 0, 18, 18);
        var scale = size / Math.Max(bounds.Width, bounds.Height);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, size, size));
            dc.PushTransform(new TranslateTransform((size - bounds.Width * scale) / 2 - bounds.X * scale, (size - bounds.Height * scale) / 2 - bounds.Y * scale));
            dc.PushTransform(new ScaleTransform(scale, scale));
            dc.DrawDrawing(drawing);
            dc.Pop();
            dc.Pop();
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var png = new MemoryStream();
        encoder.Save(png);
        // An .ico file with one PNG inside — the form Windows keeps its own icons in. System.Drawing reads it and owns the handle.
        using var ico = new MemoryStream();
        using (var writer = new BinaryWriter(ico, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write((ushort)0);
            writer.Write((ushort)1);                                // an icon, not a cursor
            writer.Write((ushort)1);                                // one image
            writer.Write((byte)size);
            writer.Write((byte)size);
            writer.Write((byte)0);                                  // colours in the palette, reserved
            writer.Write((byte)0);
            writer.Write((ushort)1);                                // colour planes, bits per pixel
            writer.Write((ushort)32);
            writer.Write((int)png.Length);
            writer.Write(6 + 16);                                   // the image starts after the header and its entry
            writer.Write(png.GetBuffer(), 0, (int)png.Length);
        }
        ico.Position = 0;
        return new System.Drawing.Icon(ico);
    }

    public void SetVisual(TrayVisual visual)
    {
        _visual = visual;
        _frame = 0;
        Apply();
    }

    private void Apply()
    {
        if (Icon is null)
            return;
        Icon.Icon = _visual switch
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
        if (Icon is null)
            return;                                                 // nothing to turn: the timer would tick for nobody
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
        Icon?.Dispose();                                           // the tray lets go of the icon it was given
        foreach (var icon in _frames.Values.Concat(_retired))
            icon.Dispose();
        _frames.Clear();
        _retired.Clear();
    }
}
