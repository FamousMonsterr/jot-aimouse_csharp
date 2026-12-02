using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using AiMouseDictation.App.Design;
using AiMouseDictation.App.Pill;
using AiMouseDictation.Core.Input;
using AiMouseDictation.Core.Platform;
using AiMouseDictation.Core.Sessions;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.App.QuickMenu;

/// <summary>One line of the quick menu.</summary>
public sealed record QuickMenuEntry(string Text, string FullText, string Hint);

/// <summary>Draws the quick menu: a title and up to a few one-line entries. The pointer
/// highlights a row, a click chooses it; the window never takes the focus from the user's app.</summary>
public sealed class QuickMenuView : FrameworkElement
{
    public const double Width = 560;
    public const double RowHeight = 44;
    private const double Top = 58;          // title block + spacing
    private IReadOnlyList<QuickMenuEntry> _items = [];
    private int _hover = -1;
    private readonly Typeface _font = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    public event Action<int>? Chosen;       // 1-based

    public QuickMenuView()
    {
        IsHitTestVisible = true;
        Focusable = false;
    }

    public void SetItems(IReadOnlyList<QuickMenuEntry> items)
    {
        _items = items;
        _hover = -1;
        InvalidateMeasure();
        InvalidateVisual();
    }

    public double RequiredHeight => Top + Math.Max(1, _items.Count) * RowHeight + 12;

    protected override Size MeasureOverride(Size availableSize) => new(Width, RequiredHeight);

    private FormattedText Format(string text, double emSize, Color color, FontWeight weight)
    {
        var typeface = new Typeface(_font.FontFamily, FontStyles.Normal, weight, FontStretches.Normal);
        return new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, emSize, new SolidColorBrush(color), VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }

    private int RowAt(Point p)
    {
        if (p.X < 12 || p.X > ActualWidth - 12)
            return -1;
        var row = (int)Math.Floor((p.Y - Top) / RowHeight);
        return row >= 0 && row < _items.Count ? row : -1;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var height = Math.Max(ActualHeight, RequiredHeight);
        var panel = new Rect(10, 10, ActualWidth - 20, height - 20);
        for (var i = 5; i >= 1; i--)
        {
            var grow = i * 1.5;
            var shadow = new Rect(panel.Left - grow, panel.Top - grow + 2, panel.Width + 2 * grow, panel.Height + 2 * grow);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x0A, 0, 0, 0)), null, shadow, 16 + grow, 16 + grow);
        }
        var surface = Theme.Pick(JotUI.SurfacePair);
        var onSurface = Theme.Pick(JotUI.OnSurfacePair);
        var onSurfaceVariant = Theme.Pick(JotUI.OnSurfaceVariantPair);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xF7, surface.R, surface.G, surface.B)), null, panel, 16, 16);

        var title = _items.Count == 0 ? T("Пока нет фраз") : T("Последние фразы");
        dc.DrawText(Format(title, JotUI.Label, onSurfaceVariant, FontWeights.Medium), new Point(panel.Left + 18, panel.Top + 14));
        if (_items.Count > 0)
        {
            var hint = Format(T("номер или клик — вставить · Esc — закрыть"), JotUI.LabelSmall, onSurfaceVariant, FontWeights.Normal);
            dc.DrawText(hint, new Point(panel.Right - 18 - hint.Width, panel.Top + 16));
        }
        if (_items.Count == 0)
        {
            dc.DrawText(Format(T("Продиктуйте что-нибудь — фраза появится здесь, и её можно будет вставить снова."), JotUI.Body, onSurface, FontWeights.Normal), new Point(panel.Left + 18, panel.Top + 46));
            return;
        }
        for (var i = 0; i < _items.Count; i++)
        {
            var row = new Rect(panel.Left + 10, Top + i * RowHeight + 2, panel.Width - 20, RowHeight - 4);
            if (i == _hover)
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x1A, onSurface.R, onSurface.G, onSurface.B)), null, row, 10, 10);
            var chip = new Rect(row.Left + 6, row.Top + (row.Height - 24) / 2, 24, 24);
            dc.DrawRoundedRectangle(Theme.Get("Brush.PrimaryContainer"), null, chip, 8, 8);
            var number = Format((i + 1).ToString(), JotUI.LabelSmall, Theme.Pick(JotUI.OnPrimaryContainerPair), FontWeights.SemiBold);
            dc.DrawText(number, new Point(chip.Left + (24 - number.Width) / 2, chip.Top + (24 - number.Height) / 2));
            var hint = Format(_items[i].Hint, JotUI.LabelSmall, onSurfaceVariant, FontWeights.Normal);
            var textLeft = chip.Right + 12;
            var text = Format(_items[i].Text, JotUI.Body, onSurface, FontWeights.Normal);
            text.MaxTextWidth = Math.Max(60, row.Right - 18 - hint.Width - 16 - textLeft);
            text.MaxLineCount = 1;                // one short line per entry, cut with an ellipsis
            text.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawText(text, new Point(textLeft, row.Top + (row.Height - text.Height) / 2));
            dc.DrawText(hint, new Point(row.Right - 18 - hint.Width, row.Top + (row.Height - hint.Height) / 2));
        }
    }

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var hover = RowAt(e.GetPosition(this));
        if (hover == _hover)
            return;
        _hover = hover;
        Cursor = hover >= 0 ? Cursors.Hand : Cursors.Arrow;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover >= 0)
        {
            _hover = -1;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeftButtonDown(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var row = RowAt(e.GetPosition(this));
        if (row >= 0)
            Chosen?.Invoke(row + 1);
        e.Handled = true;
    }
}

/// <summary>A non-activating, always-on-top frame for the quick menu, placed next to the pointer.</summary>
public sealed class QuickMenuWindow : Window
{
    private nint _hwnd;

    public QuickMenuView View { get; } = new();

    public QuickMenuWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        Focusable = false;
        Width = QuickMenuView.Width;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        var grid = new Grid();
        grid.Children.Add(View);
        Content = grid;
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            WindowInterop.MakeNonActivating(_hwnd);
        };
        Theme.Changed += () => View.InvalidateVisual();
    }

    public void ShowNearCursor()
    {
        var cursor = Screens.Cursor;
        var area = Screens.ForCursor();
        Left = (cursor.X + 16 - area.Left) / area.Scale;
        Top = (cursor.Y + 22 - area.Top) / area.Scale;
        Show();
        if (WindowInterop.GetRect(_hwnd) is not { } rect)
            return;
        var left = cursor.X + 16;
        var top = cursor.Y + 22;
        if (left + rect.Width > area.Right)
            left = cursor.X - rect.Width - 16;
        if (top + rect.Height > area.Bottom)
            top = cursor.Y - rect.Height - 22;
        left = Math.Clamp(left, area.Left + 8, Math.Max(area.Left + 8, area.Right - rect.Width - 8));
        top = Math.Clamp(top, area.Top + 8, Math.Max(area.Top + 8, area.Bottom - rect.Height - 8));
        WindowInterop.Move(_hwnd, left, top);
    }

    public bool Contains(int x, int y) =>
        WindowInterop.GetRect(_hwnd) is { } r && x >= r.Left && x <= r.Left + r.Width && y >= r.Top && y <= r.Top + r.Height;
}

/// <summary>The quick menu: recent dictations (and the clipboard) as short lines; a number, a click
/// or a pointer pick inserts the phrase into the window the user was working in.</summary>
public sealed class QuickMenuController
{
    private const int WhMouseLl = 14;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(12);

    private delegate nint LowLevelMouseProc(int code, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct MsLlHookStruct
    {
        public int X, Y;
        public uint MouseData, Flags, Time;
        public nint ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetWindowsHookEx(int idHook, LowLevelMouseProc proc, nint module, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(nint hook);

    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandleW(string? moduleName);

    private readonly Func<nint> _targetWindow;
    private readonly Func<string, nint, InsertOutcome> _insert;
    private readonly Action<string, TimeSpan, NoticeSound> _notice;
    private readonly LowLevelMouseProc _mouseProc;

    public QuickMenuController(Func<nint> targetWindow, Func<string, nint, InsertOutcome> insert, Action<string, TimeSpan, NoticeSound> notice)
    {
        _targetWindow = targetWindow;
        _insert = insert;
        _notice = notice;
        _mouseProc = OnMouseHook;
    }

    private QuickMenuWindow? _window;
    private List<QuickMenuEntry> _items = [];
    private nint _target;
    private nint _mouseHook;
    private DispatcherTimer? _timeout;

    public bool IsOpen => _window is not null;
    /// <summary>Replaces insertion (tests): returns the outcome for the chosen text.</summary>
    public Func<string, nint, InsertOutcome>? InsertOverride { get; set; }

    public void Show(IReadOnlyList<QuickMenuEntry> items)
    {
        Close();
        _items = items.ToList();
        _target = _targetWindow();
        _window = new QuickMenuWindow();
        _window.View.SetItems(_items);
        _window.View.Chosen += Choose;
        _window.ShowNearCursor();
        if (OperatingSystem.IsWindows())
            _mouseHook = SetWindowsHookEx(WhMouseLl, _mouseProc, GetModuleHandleW(null), 0);   // closes on a click elsewhere
        _timeout = new DispatcherTimer(Timeout, DispatcherPriority.Normal, (_, _) => Close(), Application.Current.Dispatcher);
        _timeout.Start();
        Core.AppLog.Info($"quick menu opened with {_items.Count} entries");
    }

    public void Close()
    {
        if (_window is null)
            return;
        _timeout?.Stop();
        _timeout = null;
        if (_mouseHook != 0)
            UnhookWindowsHookEx(_mouseHook);
        _mouseHook = 0;
        var window = _window;
        _window = null;
        window.View.Chosen -= Choose;
        window.Close();
        Core.AppLog.Info("quick menu closed");
    }

    public void Choose(int number)
    {
        if (number < 1 || number > _items.Count)
            return;
        var text = _items[number - 1].FullText;
        Core.AppLog.Info($"quick menu: entry {number} chosen ({text.Length} chars)");
        Close();
        var outcome = (InsertOverride ?? _insert)(text, _target);
        if (outcome != InsertOutcome.Inserted)
            _notice(PillTexts.CopiedToClipboard, TimeSpan.FromSeconds(4), NoticeSound.Success);
    }

    /// <summary>A key while the menu is open: digits choose, Esc closes (both swallowed); any other key just closes it.</summary>
    public bool HandleKey(ushort vk)
    {
        if (vk == 0x1B)
        {
            Close();
            return true;
        }
        if (vk is >= 0x31 and <= 0x39)
        {
            Choose(vk - 0x30);
            return true;
        }
        Close();
        return false;
    }

    private nint OnMouseHook(int code, nint wParam, nint lParam)
    {
        if (code >= 0 && (int)wParam is 0x201 or 0x204 or 0x207 && _window is not null)
        {
            var info = Marshal.PtrToStructure<MsLlHookStruct>(lParam);
            if (!_window.Contains(info.X, info.Y))
                Application.Current.Dispatcher.BeginInvoke(Close);
        }
        return CallNextHookEx(_mouseHook, code, wParam, lParam);
    }
}
