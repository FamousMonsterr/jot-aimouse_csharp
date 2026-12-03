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

/// <summary>A cell of quick commands: its name, a line about its state (empty when there is nothing to say) and what
/// a click does. An emphasized cell is a switch that is on now.</summary>
public sealed record QuickTile(string Label, string Detail, Action Run, bool Emphasized = false);

/// <summary>Draws the quick menu: cells of quick commands, then the latest phrases as one-line entries. The pointer
/// highlights a cell or a row, a click chooses it; the window never takes the focus from the user's app.</summary>
public sealed class QuickMenuView : FrameworkElement
{
    public const double Width = 600;
    public const double RowHeight = 44;
    public const int Columns = 4;
    public const double TileWidth = 134;
    public const double TileHeight = 62;
    public const double Gap = 8;
    private const double Top = 58;          // title block + spacing
    private const double TitleTop = 24;
    private const double Inner = 12;        // panel margin + inner padding
    private readonly Typeface _font = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private IReadOnlyList<QuickMenuEntry> _items = [];
    private IReadOnlyList<QuickTile> _tiles = [];
    private int _hoverRow = -1;
    private int _hoverTile = -1;

    public event Action<int>? Chosen;       // 1-based phrase
    /// <summary>A cell was clicked (0-based).</summary>
    public event Action<int>? TileChosen;

    public QuickMenuView()
    {
        IsHitTestVisible = true;
        Focusable = false;
    }

    public void SetItems(IReadOnlyList<QuickMenuEntry> items, IReadOnlyList<QuickTile>? tiles = null)
    {
        _items = items;
        _tiles = tiles ?? [];
        _hoverRow = -1;
        _hoverTile = -1;
        InvalidateMeasure();
        InvalidateVisual();
    }

    private int TileRows => (_tiles.Count + Columns - 1) / Columns;

    /// <summary>Where the phrases start (their title when there are cells, the first row right below the title otherwise).</summary>
    private double PhrasesTop => _tiles.Count == 0 ? TitleTop : Top + TileRows * (TileHeight + Gap) + 2;

    private double RowsTop => _tiles.Count == 0 ? Top : PhrasesTop + 34;

    public double RequiredHeight => RowsTop + Math.Max(1, _items.Count) * RowHeight + 12;

    protected override Size MeasureOverride(Size availableSize) => new(Width, RequiredHeight);

    private FormattedText Format(string text, double emSize, Color color, FontWeight weight)
    {
        var typeface = new Typeface(_font.FontFamily, FontStyles.Normal, weight, FontStretches.Normal);
        return new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, emSize, new SolidColorBrush(color), VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }

    /// <summary>One line, cut with an ellipsis when it does not fit.</summary>
    private static FormattedText OneLine(FormattedText text, double width)
    {
        text.MaxTextWidth = Math.Max(40, width);
        text.MaxLineCount = 1;
        text.Trimming = TextTrimming.CharacterEllipsis;
        return text;
    }

    private int RowAt(Point p)
    {
        if (p.X < Inner || p.X > ActualWidth - Inner)
            return -1;
        var row = (int)Math.Floor((p.Y - RowsTop) / RowHeight);
        return row >= 0 && row < _items.Count ? row : -1;
    }

    private static Rect TileRect(int index)
    {
        var column = index % Columns;
        var row = index / Columns;
        return new Rect(Inner + column * (TileWidth + Gap), Top + row * (TileHeight + Gap), TileWidth, TileHeight);
    }

    private int TileAt(Point p)
    {
        for (var i = 0; i < _tiles.Count; i++)
        {
            if (TileRect(i).Contains(p))
                return i;
        }
        return -1;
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

        var hasCells = _tiles.Count > 0;
        var title = hasCells ? T("Быстрые команды") : T("Последние фразы");
        dc.DrawText(Format(title, JotUI.Label, onSurfaceVariant, FontWeights.Medium), new Point(panel.Left + 18, TitleTop + 2));
        var hint = Format(hasCells ? T("клик — выполнить · Esc — закрыть") : T("номер или клик — вставить · Esc — закрыть"), JotUI.LabelSmall, onSurfaceVariant, FontWeights.Normal);
        dc.DrawText(hint, new Point(panel.Right - 18 - hint.Width, TitleTop + 4));

        for (var i = 0; i < _tiles.Count; i++)
            DrawTile(dc, i, onSurface, onSurfaceVariant);

        if (hasCells)
        {
            var phrases = Format(T("Последние фразы"), JotUI.Label, onSurfaceVariant, FontWeights.Medium);
            dc.DrawText(phrases, new Point(panel.Left + 18, PhrasesTop));
            var line = new Rect(panel.Left + 10, PhrasesTop - 9, panel.Width - 20, 1);
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x22, onSurface.R, onSurface.G, onSurface.B)), null, line);
        }
        if (_items.Count == 0)
        {
            var empty = Format(T("Пока нет фраз — продиктуйте что-нибудь, и фраза появится здесь."), JotUI.Body, onSurfaceVariant, FontWeights.Normal);
            dc.DrawText(empty, new Point(panel.Left + 18, RowsTop + 11));
            return;
        }
        for (var i = 0; i < _items.Count; i++)
        {
            var row = new Rect(panel.Left + 10, RowsTop + i * RowHeight + 2, panel.Width - 20, RowHeight - 4);
            if (i == _hoverRow)
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x1A, onSurface.R, onSurface.G, onSurface.B)), null, row, 10, 10);
            var chip = new Rect(row.Left + 6, row.Top + (row.Height - 24) / 2, 24, 24);
            dc.DrawRoundedRectangle(Theme.Get("Brush.PrimaryContainer"), null, chip, 8, 8);
            var number = Format((i + 1).ToString(), JotUI.LabelSmall, Theme.Pick(JotUI.OnPrimaryContainerPair), FontWeights.SemiBold);
            dc.DrawText(number, new Point(chip.Left + (24 - number.Width) / 2, chip.Top + (24 - number.Height) / 2));
            var hint2 = Format(_items[i].Hint, JotUI.LabelSmall, onSurfaceVariant, FontWeights.Normal);
            var textLeft = chip.Right + 12;
            var text = Format(_items[i].Text, JotUI.Body, onSurface, FontWeights.Normal);
            text.MaxTextWidth = Math.Max(60, row.Right - 18 - hint2.Width - 16 - textLeft);
            text.MaxLineCount = 1;                // one short line per entry, cut with an ellipsis
            text.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawText(text, new Point(textLeft, row.Top + (row.Height - text.Height) / 2));
            dc.DrawText(hint2, new Point(row.Right - 18 - hint2.Width, row.Top + (row.Height - hint2.Height) / 2));
        }
    }

    private void DrawTile(DrawingContext dc, int index, Color onSurface, Color onSurfaceVariant)
    {
        var tile = _tiles[index];
        var rect = TileRect(index);
        var container = Theme.Pick(JotUI.SurfaceContainerPair);
        var fill = tile.Emphasized ? Theme.Pick(JotUI.PrimaryContainerPair) : container;
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xFF, fill.R, fill.G, fill.B)), null, rect, 12, 12);
        if (index == _hoverTile)
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x1F, onSurface.R, onSurface.G, onSurface.B)), null, rect, 12, 12);
        var titleColor = tile.Emphasized ? Theme.Pick(JotUI.OnPrimaryContainerPair) : onSurface;
        // The name may take two lines when there is nothing to say under it; one line, cut with an ellipsis, otherwise.
        var label = Format(tile.Label, 13, titleColor, FontWeights.SemiBold);
        label.MaxTextWidth = TileWidth - 20;
        label.MaxLineCount = tile.Detail.Length == 0 ? 2 : 1;
        label.Trimming = TextTrimming.CharacterEllipsis;
        var top = rect.Top + (tile.Detail.Length == 0 ? Math.Max(8, (TileHeight - label.Height) / 2) : 9);
        dc.DrawText(label, new Point(rect.Left + 10, top));
        if (tile.Detail.Length > 0)
            dc.DrawText(OneLine(Format(tile.Detail, 11.5, tile.Emphasized ? titleColor : onSurfaceVariant, FontWeights.Normal), TileWidth - 20), new Point(rect.Left + 10, top + label.Height + 3));
    }

    private void SetHover(int tile, int row)
    {
        if (tile == _hoverTile && row == _hoverRow)
            return;
        _hoverTile = tile;
        _hoverRow = row;
        Cursor = tile >= 0 || row >= 0 ? Cursors.Hand : Cursors.Arrow;
        InvalidateVisual();
    }

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.GetPosition(this);
        var tile = TileAt(p);
        SetHover(tile, tile >= 0 ? -1 : RowAt(p));
    }

    protected override void OnMouseLeave(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        SetHover(-1, -1);
    }

    protected override void OnMouseLeftButtonDown(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var p = e.GetPosition(this);
        var tile = TileAt(p);
        if (tile >= 0)
            TileChosen?.Invoke(tile);
        else if (RowAt(p) is var row && row >= 0)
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

/// <summary>The quick menu on a long press of the Search button: cells of quick commands (the mouse as a microphone
/// for other programs, hands-free dictation, the last phrase, the language…) and the latest dictations (and the
/// clipboard) as short lines. A click runs a cell; a number, a click or a pointer pick inserts a phrase into the
/// window the user was working in.</summary>
public sealed class QuickMenuController
{
    private const int WhMouseLl = 14;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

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
    private List<QuickTile> _tiles = [];
    private nint _target;
    private nint _mouseHook;
    private DispatcherTimer? _timeout;

    public bool IsOpen => _window is not null;
    /// <summary>Replaces insertion (tests): returns the outcome for the chosen text.</summary>
    public Func<string, nint, InsertOutcome>? InsertOverride { get; set; }
    /// <summary>Replaces the cells (tests and demos): gets the number of the chosen cell (0-based), returns whether it ran.</summary>
    public Func<int, bool>? TileOverride { get; set; }

    public void Show(IReadOnlyList<QuickMenuEntry> items, IReadOnlyList<QuickTile>? tiles = null)
    {
        Close();
        _items = items.ToList();
        _tiles = tiles?.ToList() ?? [];
        _target = _targetWindow();
        _window = new QuickMenuWindow();
        _window.View.SetItems(_items, _tiles);
        _window.View.Chosen += Choose;
        _window.View.TileChosen += ChooseTile;
        _window.ShowNearCursor();
        if (OperatingSystem.IsWindows())
            _mouseHook = SetWindowsHookEx(WhMouseLl, _mouseProc, GetModuleHandleW(null), 0);   // closes on a click elsewhere
        _timeout = new DispatcherTimer(Timeout, DispatcherPriority.Normal, (_, _) => Close(), Application.Current.Dispatcher);
        _timeout.Start();
        Core.AppLog.Info($"quick menu opened with {_tiles.Count} cells and {_items.Count} phrases");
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
        window.View.TileChosen -= ChooseTile;
        window.Close();
        Core.AppLog.Info("quick menu closed");
    }

    public void Choose(int number)
    {
        if (number < 1 || number > _items.Count)
            return;
        var text = _items[number - 1].FullText;
        Core.AppLog.Info($"quick menu: phrase {number} chosen ({text.Length} chars)");
        Close();
        var outcome = (InsertOverride ?? _insert)(text, _target);
        if (outcome != InsertOutcome.Inserted)
            _notice(PillTexts.CopiedToClipboard, TimeSpan.FromSeconds(4), NoticeSound.Success);
    }

    /// <summary>Runs a cell once the menu is gone, so nothing of it stays over the window the command opens.</summary>
    public void ChooseTile(int index)
    {
        if (index < 0 || index >= _tiles.Count)
            return;
        var tile = _tiles[index];
        Core.AppLog.Info($"quick menu: cell {index + 1} chosen ({tile.Label})");
        Close();
        if (TileOverride is { } replace)
        {
            _ = replace(index);
            return;
        }
        var run = tile.Run;
        Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
        {
            try
            {
                run();
            }
            catch (Exception e)
            {
                Core.AppLog.Error("quick menu cell: " + tile.Label, e);
            }
        }));
    }

    /// <summary>A key while the menu is open: digits choose a phrase, Esc closes (both swallowed); any other key just closes it.</summary>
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
