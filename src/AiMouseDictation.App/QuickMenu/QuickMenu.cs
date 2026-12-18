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
using AiMouseDictation.Core;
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

/// <summary>
/// Draws the quick menu: a title with a «×» that closes it, cells of quick commands, and the latest phrases folded
/// under their own header — a click on the header unfolds them (without cells the phrases are the menu and are
/// shown at once). The pointer highlights a cell, the header or a row; a click chooses it. The window never takes
/// the focus from the user's app.
/// </summary>
public sealed class QuickMenuView : FrameworkElement
{
    public const double Width = 600;
    public const double RowHeight = 44;
    public const int Columns = 4;
    public const double TileWidth = 134;
    public const double TileHeight = 62;
    public const double Gap = 8;
    public const double CloseSize = 28;
    public const double HeaderHeight = 38;
    private const double Top = 58;          // title block + spacing
    private const double TitleTop = 24;
    private const double Inner = 12;        // panel margin + inner padding
    private const double Edge = 18;         // panel margin + inner padding of the texts
    private readonly Typeface _font = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private IReadOnlyList<QuickMenuEntry> _items = [];
    private IReadOnlyList<QuickTile> _tiles = [];
    private int _hoverRow = -1;
    private int _hoverTile = -1;
    private bool _hoverClose;
    private bool _hoverHeader;
    private bool _phrasesOpen;

    /// <summary>How many mouse moves and left presses the window brought here (a check reads them).</summary>
    public int DebugMoves { get; private set; }
    public int DebugDowns { get; private set; }
    public int DebugUps { get; private set; }

    public event Action<int>? Chosen;       // 1-based phrase
    /// <summary>A cell was clicked (0-based).</summary>
    public event Action<int>? TileChosen;
    /// <summary>The «×» was clicked.</summary>
    public event Action? CloseRequested;
    /// <summary>A click anywhere on the menu (the one who shows it starts its timeout anew).</summary>
    public event Action? Interacted;

    public QuickMenuView()
    {
        IsHitTestVisible = true;
        Focusable = false;
    }

    /// <summary>Are the latest phrases unfolded? They start folded when there are cells.</summary>
    public bool PhrasesOpen => _phrasesOpen;
    /// <summary>Do the phrases have their own header (there are cells above them)?</summary>
    public bool HasHeader => _tiles.Count > 0;

    public void SetItems(IReadOnlyList<QuickMenuEntry> items, IReadOnlyList<QuickTile>? tiles = null)
    {
        _items = items;
        _tiles = tiles ?? [];
        _phrasesOpen = false;
        _hoverRow = -1;
        _hoverTile = -1;
        _hoverClose = false;
        _hoverHeader = false;
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>Folds or unfolds the phrases (the header, or a digit pressed while they are folded).</summary>
    public void TogglePhrases()
    {
        _phrasesOpen = !_phrasesOpen;
        InvalidateMeasure();
        InvalidateVisual();
    }

    private int TileRows => (_tiles.Count + Columns - 1) / Columns;
    private double TilesBottom => Top + TileRows * (TileHeight + Gap) - Gap;

    /// <summary>The top of the phrases part: their header under the cells, the title itself without cells.</summary>
    private double HeaderTop => _tiles.Count == 0 ? TitleTop : TilesBottom + 14;
    private double RowsTop => HeaderTop + HeaderHeight;
    private bool RowsShown => _tiles.Count == 0 || _phrasesOpen;

    public double RequiredHeight => RowsTop + (RowsShown ? Math.Max(1, _items.Count) * RowHeight : 0) + 12;

    protected override Size MeasureOverride(Size availableSize) => new(Width, RequiredHeight);

    private Rect Panel => new(10, 10, ActualWidth - 20, Math.Max(ActualHeight, RequiredHeight) - 20);
    private Rect CloseRect => new(Panel.Right - Inner - CloseSize, TitleTop - 6, CloseSize, CloseSize);
    private Rect HeaderRect => new(Panel.Left + 10, HeaderTop - 12, Panel.Width - 20, HeaderHeight);

    public static Rect TileRect(int index)
    {
        var column = index % Columns;
        var row = index / Columns;
        return new Rect(Inner + column * (TileWidth + Gap), Top + row * (TileHeight + Gap), TileWidth, TileHeight);
    }

    /// <summary>Centres of what can be clicked, for checks that post clicks to the window.</summary>
    public Point CenterOfTile(int index)
    {
        var rect = TileRect(index);
        return new Point(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2);
    }
    public Point CenterOfClose => new(CloseRect.Left + CloseSize / 2, CloseRect.Top + CloseSize / 2);
    public Point CenterOfHeader => new(HeaderRect.Left + HeaderRect.Width / 2, HeaderRect.Top + HeaderRect.Height / 2);
    public Point CenterOfRow(int index) => new(Width / 2, RowsTop + index * RowHeight + RowHeight / 2);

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
        if (!RowsShown || p.X < Inner || p.X > ActualWidth - Inner)
            return -1;
        var row = (int)Math.Floor((p.Y - RowsTop) / RowHeight);
        return row >= 0 && row < _items.Count ? row : -1;
    }

    private static int TileAt(Point p)
    {
        for (var i = 0; i < Columns * 4; i++)
        {
            if (TileRect(i).Contains(p))
                return i;
        }
        return -1;
    }

    private bool OverTile(Point p) => TileAt(p) is var tile && tile >= 0 && tile < _tiles.Count;

    protected override void OnRender(DrawingContext dc)
    {
        var height = Math.Max(ActualHeight, RequiredHeight);
        var panel = Panel;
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
        var title = Format(hasCells ? T("Быстрые команды") : T("Последние фразы"), JotUI.Label, onSurfaceVariant, FontWeights.Medium);
        dc.DrawText(title, new Point(panel.Left + Edge, TitleTop + 2));
        var hint = Format(hasCells ? T("клик — выполнить") : T("номер или клик — вставить"), JotUI.LabelSmall, onSurfaceVariant, FontWeights.Normal);
        dc.DrawText(hint, new Point(CloseRect.Left - 12 - hint.Width, TitleTop + 4));
        DrawClose(dc, onSurface, onSurfaceVariant);

        for (var i = 0; i < _tiles.Count; i++)
            DrawTile(dc, i, onSurface, onSurfaceVariant);

        if (hasCells)
        {
            // The phrases under their header: folded until the header is clicked.
            var line = new Rect(panel.Left + 10, HeaderTop - 12, panel.Width - 20, 1);
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x22, onSurface.R, onSurface.G, onSurface.B)), null, line);
            if (_hoverHeader)
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x1A, onSurface.R, onSurface.G, onSurface.B)), null, new Rect(HeaderRect.Left, HeaderRect.Top + 3, HeaderRect.Width, HeaderRect.Height - 3), 10, 10);
            var chevronX = panel.Left + 24;
            var chevronY = HeaderTop + 9;
            var pen = new Pen(new SolidColorBrush(onSurface), 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (_phrasesOpen)
            {
                dc.DrawLine(pen, new Point(chevronX - 4, chevronY - 2), new Point(chevronX, chevronY + 2));
                dc.DrawLine(pen, new Point(chevronX + 4, chevronY - 2), new Point(chevronX, chevronY + 2));
            }
            else
            {
                dc.DrawLine(pen, new Point(chevronX - 2, chevronY - 4), new Point(chevronX + 2, chevronY));
                dc.DrawLine(pen, new Point(chevronX - 2, chevronY + 4), new Point(chevronX + 2, chevronY));
            }
            dc.DrawText(Format(T("Последние фразы"), JotUI.Label, onSurface, FontWeights.Medium), new Point(panel.Left + 40, HeaderTop));
            if (_items.Count > 0)
            {
                var chip = new Rect(panel.Right - Edge - 24, HeaderTop - 4, 24, 24);
                dc.DrawRoundedRectangle(Theme.Get("Brush.PrimaryContainer"), null, chip, 8, 8);
                var count = Format(_items.Count.ToString(), JotUI.LabelSmall, Theme.Pick(JotUI.OnPrimaryContainerPair), FontWeights.SemiBold);
                dc.DrawText(count, new Point(chip.Left + (24 - count.Width) / 2, chip.Top + (24 - count.Height) / 2));
            }
        }
        if (!RowsShown)
            return;
        if (_items.Count == 0)
        {
            var empty = Format(T("Пока нет фраз — продиктуйте что-нибудь, и фраза появится здесь."), JotUI.Body, onSurfaceVariant, FontWeights.Normal);
            dc.DrawText(empty, new Point(panel.Left + Edge, RowsTop + 11));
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

    /// <summary>The «×» at the top right: the way to close the menu with the mouse alone.</summary>
    private void DrawClose(DrawingContext dc, Color onSurface, Color onSurfaceVariant)
    {
        if (_hoverClose)
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x1F, onSurface.R, onSurface.G, onSurface.B)), null, CloseRect, 8, 8);
        var pen = new Pen(new SolidColorBrush(_hoverClose ? onSurface : onSurfaceVariant), 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var inset = 9;
        dc.DrawLine(pen, new Point(CloseRect.Left + inset, CloseRect.Top + inset), new Point(CloseRect.Right - inset, CloseRect.Bottom - inset));
        dc.DrawLine(pen, new Point(CloseRect.Right - inset, CloseRect.Top + inset), new Point(CloseRect.Left + inset, CloseRect.Bottom - inset));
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

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        DebugMoves++;
        UpdateHover(e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        DebugUps++;
    }

    protected override void OnMouseLeave(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        SetHover(-1, -1, false, false);
    }

    /// <summary>What the pointer is over: a cell, the «×», the header of the phrases, or a row.</summary>
    private void UpdateHover(Point p)
    {
        var close = CloseRect.Contains(p);
        var header = HasHeader && !close && HeaderRect.Contains(p);
        var tile = !close && !header && TileAt(p) is var t && t >= 0 && t < _tiles.Count ? t : -1;
        var row = !close && !header && tile < 0 ? RowAt(p) : -1;
        SetHover(tile, row, close, header);
    }

    private void SetHover(int tile, int row, bool close, bool header)
    {
        if (tile == _hoverTile && row == _hoverRow && close == _hoverClose && header == _hoverHeader)
            return;
        _hoverTile = tile;
        _hoverRow = row;
        _hoverClose = close;
        _hoverHeader = header;
        Cursor = tile >= 0 || row >= 0 || close || header ? Cursors.Hand : Cursors.Arrow;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        DebugDowns++;
        Press(e.GetPosition(this));
        e.Handled = true;
    }

    /// <summary>A left click at this point of the menu (its units): the «×», a cell, the header of the phrases, or a
    /// phrase. What the click handler does — in one method, so that checks can press the menu the same way.</summary>
    public void Press(Point p)
    {
        Interacted?.Invoke();
        if (CloseRect.Contains(p))
            CloseRequested?.Invoke();
        else if (TileAt(p) is var tile && tile >= 0 && tile < _tiles.Count)
            TileChosen?.Invoke(tile);
        else if (HasHeader && HeaderRect.Contains(p))
            TogglePhrases();
        else if (RowAt(p) is var row && row >= 0)
            Chosen?.Invoke(row + 1);
    }
}

/// <summary>A non-activating, always-on-top frame for the quick menu, placed next to the pointer and kept whole on
/// the screen when the menu grows (the phrases unfolded).</summary>
public sealed class QuickMenuWindow : Window
{
    private nint _hwnd;

    public QuickMenuView View { get; } = new();
    /// <summary>The window's handle (0 until it is shown).</summary>
    public nint Handle => _hwnd;
    /// <summary>A check shows the window beyond every screen: it is never moved onto one.</summary>
    public bool OffScreen { get; set; }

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
            MenuProbe.MarkWindow(_hwnd);                     // tells this window apart from the pill for checks
        };
        Action themeChanged = () => View.InvalidateVisual();
        Theme.Changed += themeChanged;
        Closed += (_, _) => Theme.Changed -= themeChanged;
        View.SizeChanged += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(FitOnScreen));
    }

    /// <summary>Shows the menu so that its top left corner is at the given point of the screen (pixels); moved to
    /// fit when there is no room to the right or below.</summary>
    public void ShowAt(int left, int top)
    {
        Show();
        if (OffScreen)
        {
            WindowInterop.Move(_hwnd, left, top);
            return;
        }
        if (WindowInterop.GetRect(_hwnd) is not { } rect)
            return;
        var area = Screens.ForWindow(_hwnd);
        if (left + rect.Width > area.Right - 8)
            left -= 32 + rect.Width;                  // to the left of the pointer instead
        if (top + rect.Height > area.Bottom - 8)
            top -= 44 + rect.Height;                  // above the pointer instead
        WindowInterop.Move(_hwnd, Clamp(left, area, rect.Width), Clamp(top, area, rect.Height, vertical: true));
    }

    public void ShowNearCursor()
    {
        var cursor = Screens.Cursor;
        ShowAt(cursor.X + 16, cursor.Y + 22);
    }

    /// <summary>The menu grew (the phrases were unfolded) or shrank: it stays whole on its screen.</summary>
    public void FitOnScreen()
    {
        if (OffScreen || _hwnd == 0 || WindowInterop.GetRect(_hwnd) is not { } rect)
            return;
        var area = Screens.ForWindow(_hwnd);
        var top = rect.Top;
        if (top + rect.Height > area.Bottom - 8)
            top = Math.Max(area.Top + 8, area.Bottom - 8 - rect.Height);
        var left = Clamp(rect.Left, area, rect.Width);
        if (left != rect.Left || top != rect.Top)
            WindowInterop.Move(_hwnd, left, top);
    }

    private static int Clamp(int value, ScreenArea area, int size, bool vertical = false)
    {
        var start = vertical ? area.Top + 8 : area.Left + 8;
        var end = (vertical ? area.Bottom : area.Right) - 8 - size;
        return Math.Clamp(value, start, Math.Max(start, end));
    }

    public bool Contains(int x, int y) =>
        WindowInterop.GetRect(_hwnd) is { } r && x >= r.Left && x <= r.Left + r.Width && y >= r.Top && y <= r.Top + r.Height;
}

/// <summary>
/// The quick menu on a long press of the Search button: cells of quick commands (the mouse as a microphone for
/// other programs, hands-free dictation, the last phrase, the language…) and the latest dictations (and the
/// clipboard) folded under a header. A click runs a cell; a number, a click or a pointer pick inserts a phrase into
/// the window the user was working in.
/// </summary>
public sealed class QuickMenuController
{
    private const int WhMouseLl = 14;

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

    // The window and everything about it belong to the thread of the interface; the buttons act on a thread of the
    // pool, so Close() from such a thread only asks that thread — and never touches the window itself (0.1.13–0.1.14
    // did: the timeout and the click-elsewhere hook were taken away, the handlers were detached, and the window,
    // dead and always on top, stayed on the screen).
    private volatile QuickMenuWindow? _window;
    private nint _handle;
    private List<QuickMenuEntry> _items = [];
    private List<QuickTile> _tiles = [];
    private nint _target;
    private nint _mouseHook;
    private DispatcherTimer? _timeout;
    private readonly HashSet<QuickMenuWindow> _shown = [];

    /// <summary>How long the menu stays without a click on it. Every click starts the time anew.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);
    /// <summary>Where the menu opens (screen pixels); by default next to the pointer. For checks and demos.</summary>
    public (int X, int Y)? Placement { get; set; }
    /// <summary>A check shows the menu beyond every screen (it is laid out and takes clicks, but nobody sees it).</summary>
    public bool OffScreen { get; set; }
    /// <summary>A click elsewhere closes the menu (the mouse hook). A check switches it off: the clicks of the user,
    /// who is at the same computer, would otherwise close the menu being checked.</summary>
    public bool WatchClicks { get; set; } = true;

    public bool IsOpen => _window is not null;
    /// <summary>The handle of the window while the menu is open (checks post clicks to it).</summary>
    public nint WindowHandle => _handle;
    /// <summary>The open window (only to be touched on the thread of the interface; checks read its view).</summary>
    public QuickMenuWindow? Window => _window;
    /// <summary>Replaces insertion (tests): returns the outcome for the chosen text.</summary>
    public Func<string, nint, InsertOutcome>? InsertOverride { get; set; }
    /// <summary>Replaces the cells (tests and demos): gets the number of the chosen cell (0-based), returns whether it ran.</summary>
    public Func<int, bool>? TileOverride { get; set; }

    /// <summary>Shows the menu (on the thread of the interface): a menu that is still open goes first.</summary>
    public void Show(IReadOnlyList<QuickMenuEntry> items, IReadOnlyList<QuickTile>? tiles = null)
    {
        Close();
        CloseLeftovers();
        _items = items.ToList();
        _tiles = tiles?.ToList() ?? [];
        _target = _targetWindow();
        var window = new QuickMenuWindow { OffScreen = OffScreen };
        _window = window;
        window.View.SetItems(_items, _tiles);
        window.View.Chosen += Choose;
        window.View.TileChosen += ChooseTile;
        window.View.CloseRequested += Close;
        window.View.Interacted += Arm;
        _shown.Add(window);
        if (Placement is { } at)
            window.ShowAt(at.X, at.Y);
        else
            window.ShowNearCursor();
        _handle = window.Handle;
        if (OperatingSystem.IsWindows() && WatchClicks)
            _mouseHook = SetWindowsHookEx(WhMouseLl, _mouseProc, GetModuleHandleW(null), 0);   // closes on a click elsewhere
        Arm();
        AppLog.Info($"quick menu opened with {_tiles.Count} cells and {_items.Count} phrases");
    }

    /// <summary>Closes the menu. May be called from any thread: from another one it only asks the thread of the
    /// interface, where the window lives.</summary>
    public void Close()
    {
        var dispatcher = Application.Current.Dispatcher;
        if (!dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(Close));
            return;
        }
        var window = _window;
        if (window is null)
            return;
        _window = null;                         // from this moment the menu is closed for every thread
        _handle = 0;
        try
        {
            _timeout?.Stop();
            _timeout = null;
            if (_mouseHook != 0)
                UnhookWindowsHookEx(_mouseHook);
            _mouseHook = 0;
            window.View.Chosen -= Choose;
            window.View.TileChosen -= ChooseTile;
            window.View.CloseRequested -= Close;
            window.View.Interacted -= Arm;
            window.Close();
            _shown.Remove(window);
            AppLog.Info("quick menu closed");
        }
        catch (Exception e)
        {
            // Whatever went wrong, nothing of the menu may stay over the user's work.
            AppLog.Error("quick menu: closing", e);
            try { window.Hide(); } catch { }
        }
    }

    /// <summary>No menu window may outlive its menu: whatever is still on the screen from an earlier bug or a failed
    /// closing is closed before a new one opens.</summary>
    private void CloseLeftovers()
    {
        foreach (var old in _shown.ToList())
        {
            AppLog.Warn("quick menu: a window of an earlier menu was still open — closed");
            try { old.Close(); } catch { }
            _shown.Remove(old);
        }
    }

    /// <summary>Starts the timeout anew: the menu goes after <see cref="Timeout"/> without a click on it.</summary>
    private void Arm()
    {
        if (_timeout is null)
            _timeout = new DispatcherTimer(TimeSpan.FromSeconds(30), DispatcherPriority.Normal, (_, _) => Close(), Application.Current.Dispatcher);
        _timeout.Interval = Timeout;
        _timeout.Stop();
        _timeout.Start();
    }

    public void Choose(int number)
    {
        if (number < 1 || number > _items.Count)
            return;
        var text = _items[number - 1].FullText;
        AppLog.Info($"quick menu: phrase {number} chosen ({text.Length} chars)");
        Close();
        var outcome = (InsertOverride ?? _insert)(text, _target);
        if (outcome == InsertOutcome.InsertedBlind)
            _notice(PillTexts.InsertedBlind, TimeSpan.FromSeconds(5), NoticeSound.Success);
        else if (outcome != InsertOutcome.Inserted)
            _notice(PillTexts.CopiedToClipboard, TimeSpan.FromSeconds(4), NoticeSound.Success);
    }

    /// <summary>Runs a cell once the menu is gone, so nothing of it stays over the window the command opens.</summary>
    public void ChooseTile(int index)
    {
        if (index < 0 || index >= _tiles.Count)
            return;
        var tile = _tiles[index];
        AppLog.Info($"quick menu: cell {index + 1} chosen ({tile.Label})");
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
                AppLog.Error("quick menu cell: " + tile.Label, e);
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
        var hook = _mouseHook;
        if (code >= 0 && (int)wParam is 0x201 or 0x204 or 0x207)
        {
            var info = Marshal.PtrToStructure<MsLlHookStruct>(lParam);
            ClickElsewhere(info.X, info.Y);
        }
        return CallNextHookEx(hook, code, wParam, lParam);
    }

    /// <summary>A mouse button went down at this point of the screen (the hook, or a check): outside the menu it closes it.</summary>
    public void ClickElsewhere(int x, int y)
    {
        var window = _window;
        if (window is not null && !window.Contains(x, y))
            Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(Close));
    }
}

/// <summary>What checks need from the window of the menu: a true click of the pointer on it, whether anything is above it, and how many menus are on the screen.</summary>
public static class MenuProbe
{
    private const string Mark = "AiMouseDictation.QuickMenu";

    private delegate bool EnumWindowsProc(nint hwnd, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct PointPx
    {
        public int X, Y;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, nint lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SetPropW(nint hwnd, string name, nint value);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetPropW(nint hwnd, string name);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(nint hwnd, ref PointPx point);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(ref PointPx point);

    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(PointPx point);

    internal static void MarkWindow(nint hwnd) => SetPropW(hwnd, Mark, (nint)1);

    /// <summary>How many menu windows of this program are on the screen (0 when every menu is closed).</summary>
    public static int WindowsOnScreen()
    {
        var count = 0;
        var pid = (uint)Environment.ProcessId;
        EnumWindowsProc callback = (hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var owner);          // not «_ = …»: inside this lambda the underscore is its parameter
            if (owner == pid && IsWindowVisible(hwnd) && GetPropW(hwnd, Mark) != 0)
                count++;
            return true;
        };
        _ = EnumWindows(callback, 0);
        return count;
    }

    /// <summary>Would a real click at this point of the menu's window reach that window (and not something above it)?</summary>
    public static bool WindowIsOnTopAt(nint hwnd, Point dip)
    {
        var scale = GetDpiForWindow(hwnd) / 96.0;
        var point = new PointPx { X = (int)Math.Round(dip.X * scale), Y = (int)Math.Round(dip.Y * scale) };
        _ = ClientToScreen(hwnd, ref point);
        return WindowFromPoint(point) == hwnd;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X, Y;
        public uint MouseData, Flags, Time;
        public nint ExtraInfo;
    }

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    /// <summary>A true click of the pointer at this point of the menu (units of the menu): the pointer goes there,
    /// the window's thread gets the move and the click while the pointer is still there, and the pointer is put back.
    /// Only for a check while the user is away from the computer. Tells what happened.</summary>
    public static async Task<(bool Clicked, string What)> RealClickAsync(nint hwnd, Point dip)
    {
        var scale = GetDpiForWindow(hwnd) / 96.0;
        var point = new PointPx { X = (int)Math.Round(dip.X * scale), Y = (int)Math.Round(dip.Y * scale) };
        _ = ClientToScreen(hwnd, ref point);
        var back = new PointPx();
        _ = GetCursorPos(ref back);
        var moved = SetCursorPos(point.X, point.Y);
        await Task.Delay(150);                              // not on the window's thread: it gets the move while the pointer is there
        var now = new PointPx();
        _ = GetCursorPos(ref now);
        var under = WindowFromPoint(point);
        var size = Marshal.SizeOf<Input>();
        var down = SendInput(1, [new Input { Type = 0, Data = new InputUnion { Mouse = new MouseInput { Flags = 0x0002 } } }], size);     // left button down
        await Task.Delay(70);
        var up = SendInput(1, [new Input { Type = 0, Data = new InputUnion { Mouse = new MouseInput { Flags = 0x0004 } } }], size);       // left button up
        await Task.Delay(200);
        var err = Marshal.GetLastWin32Error();
        _ = SetCursorPos(back.X, back.Y);
        return (true, $"target {point.X},{point.Y}; SetCursorPos {moved}, pointer {now.X},{now.Y}; the window under the target {(under == hwnd ? "is the menu" : "is 0x" + under.ToInt64().ToString("X"))}; SendInput down {down}, up {up}, last error {err}; the pointer is back at {back.X},{back.Y}");
    }
}
