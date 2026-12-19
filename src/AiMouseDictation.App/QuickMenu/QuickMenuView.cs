using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AiMouseDictation.App.Design;
using AiMouseDictation.Core.Mouse;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.App.QuickMenu;

/// <summary>One line of the quick menu.</summary>
public sealed record QuickMenuEntry(string Text, string FullText, string Hint);

/// <summary>A line of a list the menu shows over its cells (what a cell can do, the sizes of a cell…): its words and the tag
/// the owner gets back when the line is chosen.</summary>
public sealed record PopupRow(string Text, string Tag);

/// <summary>A cell of quick commands: its name, a line about its state (empty when there is nothing to say), what a click
/// does, and its size in squares of the grid. An emphasized cell is a switch that is on now.</summary>
public sealed record QuickTile(string Label, string Detail, Action Run, bool Emphasized = false, int Width = 2, int Height = 1);

/// <summary>
/// Draws the quick menu: a title with a «×» that closes it, cells of quick commands on a grid of squares (a cell is so many
/// squares wide and high; after the cells a dashed «＋» asks for one more), and the latest phrases folded under their own
/// header — a click on the header unfolds them. The pointer highlights a cell, the header or a row; a click chooses it. A
/// right click on a cell asks the owner for its list of changes, and a list stands over the cells until a line is chosen.
/// The window never takes the focus from the user's app.
/// </summary>
public sealed class QuickMenuView : FrameworkElement
{
    public const double Width = 600;
    public const double RowHeight = 44;
    public const double CloseSize = 28;
    public const double HeaderHeight = 38;
    /// <summary>A cell of the standard size, as the checks and the demos place their clicks: two squares wide, one high.</summary>
    public static readonly double TileWidth = TileGrid.SizeOf(2);
    public const double TileHeight = TileGrid.Unit;
    private const double Top = 58;          // title block + spacing
    private const double TitleTop = 24;
    /// <summary>The cells fill the panel from side to side: eight squares and seven gaps between.</summary>
    private static readonly double Inner = (Width - TileGrid.SizeOf(TileGrid.Columns)) / 2;
    private const double Edge = 18;         // panel margin + inner padding of the texts
    private const double PopupWidth = 224, PopupRow = 34, PopupPad = 6;
    private readonly Typeface _font = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private IReadOnlyList<QuickMenuEntry> _items = [];
    private IReadOnlyList<QuickTile> _tiles = [];
    private List<TileGrid.Placement> _places = [];
    private int _hoverRow = -1;
    private int _hoverTile = -1;
    private bool _hoverClose;
    private bool _hoverHeader;
    private bool _phrasesOpen;
    private IReadOnlyList<PopupRow> _popup = [];
    private Point _popupAt;
    private int _hoverPopupRow = -1;
    private double _popupExtra;

    /// <summary>How many mouse moves and left presses the window brought here (a check reads them).</summary>
    public int DebugMoves { get; private set; }
    public int DebugDowns { get; private set; }
    public int DebugUps { get; private set; }
    /// <summary>How many right presses the window brought here.</summary>
    public int DebugRights { get; private set; }

    public event Action<int>? Chosen;       // 1-based phrase
    /// <summary>A cell was clicked (0-based).</summary>
    public event Action<int>? TileChosen;
    /// <summary>A cell was clicked with the right button (0-based): the owner shows what can be changed.</summary>
    public event Action<int>? TileMenuRequested;
    /// <summary>The «＋» cell was clicked: the owner shows what can be added.</summary>
    public event Action? AddRequested;
    /// <summary>A line of the list over the cells was chosen.</summary>
    public event Action<PopupRow>? PopupChosen;
    /// <summary>The «×» was clicked.</summary>
    public event Action? CloseRequested;
    /// <summary>A click anywhere on the menu (the one who shows it starts its timeout anew).</summary>
    public event Action? Interacted;

    /// <summary>Is the dashed «＋» cell drawn after the cells?</summary>
    public bool ShowAddCell { get; set; } = true;

    public QuickMenuView()
    {
        IsHitTestVisible = true;
        Focusable = false;
    }

    /// <summary>Are the latest phrases unfolded? They start folded when there are cells.</summary>
    public bool PhrasesOpen => _phrasesOpen;
    /// <summary>Do the phrases have their own header (there are cells above them)?</summary>
    public bool HasHeader => _tiles.Count > 0 || ShowAddCell;
    /// <summary>Does a list stand over the cells?</summary>
    public bool PopupOpen => _popup.Count > 0;
    /// <summary>The index the «＋» cell has among the places of the grid (-1 when it is not drawn).</summary>
    public int AddIndex => ShowAddCell ? _tiles.Count : -1;
    /// <summary>The lines of the list over the cells.</summary>
    public IReadOnlyList<PopupRow> Popup => _popup;
    /// <summary>The cells as they are shown, their number and the name on one (a check reads them).</summary>
    public IReadOnlyList<QuickTile> Tiles => _tiles;
    public int TileCount => _tiles.Count;
    public string TileLabel(int index) => index >= 0 && index < _tiles.Count ? _tiles[index].Label : "";

    public void SetItems(IReadOnlyList<QuickMenuEntry> items, IReadOnlyList<QuickTile>? tiles = null)
    {
        _items = items;
        _tiles = tiles ?? [];
        _phrasesOpen = false;
        ClosePopup();
        ClearHover();
        Relayout();
    }

    /// <summary>The cells changed while the menu is open: the new ones are shown at once, the phrases and the pointer stay as they are.</summary>
    public void SetTiles(IReadOnlyList<QuickTile> tiles)
    {
        _tiles = tiles;
        if (_hoverTile >= _tiles.Count && _hoverTile != AddIndex)
            _hoverTile = -1;
        Relayout();
    }

    private void Relayout()
    {
        var sizes = _tiles.Select(t => (t.Width, t.Height)).ToList();
        if (ShowAddCell)
            sizes.Add((1, 1));
        _places = TileGrid.Place(sizes);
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

    private static Rect RectOf(TileGrid.Placement place) =>
        new(Inner + place.Column * (TileGrid.Unit + TileGrid.Gap), Top + place.Row * (TileGrid.Unit + TileGrid.Gap),
            TileGrid.SizeOf(place.Width), TileGrid.SizeOf(place.Height));

    private double GridBottom => _places.Count == 0 ? Top - TileGrid.Gap : _places.Max(p => Top + p.Row * (TileGrid.Unit + TileGrid.Gap) + TileGrid.SizeOf(p.Height));

    /// <summary>The top of the phrases part: their header under the cells, the title itself without cells.</summary>
    private double HeaderTop => _places.Count == 0 ? TitleTop : GridBottom + 14;
    private double RowsTop => HeaderTop + HeaderHeight;
    private bool RowsShown => _places.Count == 0 || _phrasesOpen;
    private double PanelBottom => RowsTop + (RowsShown ? Math.Max(1, _items.Count) * RowHeight : 0) + 12 - 10;

    public double RequiredHeight => PanelBottom + 10 + _popupExtra;
    public Rect PopupRect => new(_popupAt.X, _popupAt.Y, PopupWidth, PopupPad * 2 + _popup.Count * PopupRow);

    protected override Size MeasureOverride(Size availableSize) => new(Width, RequiredHeight);

    /// <summary>The width the menu is laid out at; its declared one until it is laid out at all (a list may be asked for
    /// before the first layout: in a picture that is drawn without a window).</summary>
    private double ViewWidth => ActualWidth > 0 ? ActualWidth : Width;
    private Rect Panel => new(10, 10, Math.Max(0, ViewWidth - 20), Math.Max(0, Math.Max(ActualHeight, RequiredHeight) - 20));
    private Rect CloseRect => new(Panel.Right - Edge - CloseSize, TitleTop - 6, CloseSize, CloseSize);
    private Rect HeaderRect => new(Panel.Left + 10, HeaderTop - 12, Panel.Width - 20, HeaderHeight);

    /// <summary>Where a cell stands (its index among the cells and the «＋» cell; empty when there is none).</summary>
    public Rect TileRect(int index) => index >= 0 && index < _places.Count ? RectOf(_places[index]) : Rect.Empty;
    public Rect AddRect => TileRect(AddIndex);

    /// <summary>Centres of what can be clicked, for checks that post clicks to the window.</summary>
    public Point CenterOfTile(int index) => Center(TileRect(index));
    public Point CenterOfAdd => Center(AddRect);
    public Point CenterOfClose => new(CloseRect.Left + CloseSize / 2, CloseRect.Top + CloseSize / 2);
    public Point CenterOfHeader => new(HeaderRect.Left + HeaderRect.Width / 2, HeaderRect.Top + HeaderRect.Height / 2);
    public Point CenterOfRow(int index) => new(Width / 2, RowsTop + index * RowHeight + RowHeight / 2);
    public Point CenterOfPopupRow(int row) => new(_popupAt.X + PopupWidth / 2, _popupAt.Y + PopupPad + row * PopupRow + PopupRow / 2);
    private static Point Center(Rect rect) => new(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2);

    /// <summary>Shows a list of lines over the cells, under the given place of the grid (above it when there is no room below).
    /// It stands until a line is chosen or the menu is clicked elsewhere.</summary>
    public void ShowPopup(IReadOnlyList<PopupRow> rows, int placeIndex)
    {
        _popup = rows;
        _popupExtra = 0;                     // measured from the panel as it stands without a list
        var anchor = TileRect(placeIndex);
        var height = PopupPad * 2 + rows.Count * PopupRow;
        var panel = Panel;
        var x = panel.Width >= PopupWidth + 16 ? Math.Clamp(anchor.Left, panel.Left + 8, panel.Right - 8 - PopupWidth) : panel.Left;
        var below = anchor.Bottom + 4;
        var above = anchor.Top - 4 - height;
        var y = below + height <= PanelBottom - 10 ? below : above >= panel.Top + 10 ? above : below;
        _popupAt = new Point(x, y);
        _popupExtra = Math.Max(0, y + height + 10 - PanelBottom);
        _hoverPopupRow = -1;
        ClearHover();
        InvalidateMeasure();
        InvalidateVisual();
    }

    public void ClosePopup()
    {
        _popup = [];
        _popupExtra = 0;
        InvalidateMeasure();
        InvalidateVisual();
    }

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
        if (!RowsShown || p.X < Edge || p.X > ActualWidth - Edge)
            return -1;
        var row = (int)Math.Floor((p.Y - RowsTop) / RowHeight);
        return row >= 0 && row < _items.Count ? row : -1;
    }

    /// <summary>The place of the grid at this point: a cell (its index), the «＋» cell (<see cref="AddIndex"/>) or -1.</summary>
    private int PlaceAt(Point p)
    {
        for (var i = 0; i < _places.Count; i++)
            if (RectOf(_places[i]).Contains(p))
                return i;
        return -1;
    }

    private bool OverTile(Point p) => PlaceAt(p) is var tile && tile >= 0 && tile < _tiles.Count;
    private int PopupRowAt(Point p)
    {
        if (!PopupOpen || !PopupRect.Contains(p))
            return -1;
        var row = (int)Math.Floor((p.Y - _popupAt.Y - PopupPad) / PopupRow);
        return row >= 0 && row < _popup.Count ? row : -1;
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
        var title = Format(hasCells ? T("Быстрые команды") : T("Последние фразы"), JotUI.Label, onSurfaceVariant, FontWeights.Medium);
        dc.DrawText(title, new Point(panel.Left + Edge, TitleTop + 2));
        var hint = Format(hasCells ? T("клик — выполнить · правый клик — изменить") : T("номер или клик — вставить"), JotUI.LabelSmall, onSurfaceVariant, FontWeights.Normal);
        dc.DrawText(hint, new Point(CloseRect.Left - 12 - hint.Width, TitleTop + 4));
        DrawClose(dc, onSurface, onSurfaceVariant);

        for (var i = 0; i < _tiles.Count; i++)
            DrawTile(dc, i, onSurface, onSurfaceVariant);
        if (ShowAddCell)
            DrawAdd(dc, onSurface, onSurfaceVariant);

        if (hasCells || ShowAddCell)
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
        if (RowsShown)
            DrawRows(dc, panel, onSurface, onSurfaceVariant);
        if (PopupOpen)
            DrawPopup(dc, onSurface, onSurfaceVariant);
    }

    private void DrawRows(DrawingContext dc, Rect panel, Color onSurface, Color onSurfaceVariant)
    {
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

    /// <summary>The dashed «＋» after the cells: one more cell.</summary>
    private void DrawAdd(DrawingContext dc, Color onSurface, Color onSurfaceVariant)
    {
        var rect = AddRect;
        if (rect.IsEmpty)
            return;
        var hovered = _hoverTile == AddIndex;
        if (hovered)
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x1A, onSurface.R, onSurface.G, onSurface.B)), null, rect, 12, 12);
        var pen = new Pen(new SolidColorBrush(hovered ? onSurface : onSurfaceVariant), 1.3) { DashStyle = DashStyles.Dash };
        dc.DrawRoundedRectangle(null, pen, rect, 12, 12);
        var plus = new Pen(new SolidColorBrush(hovered ? onSurface : onSurfaceVariant), 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var centre = Center(rect);
        dc.DrawLine(plus, new Point(centre.X - 7, centre.Y), new Point(centre.X + 7, centre.Y));
        dc.DrawLine(plus, new Point(centre.X, centre.Y - 7), new Point(centre.X, centre.Y + 7));
    }

    /// <summary>The list over the cells: what a cell can do, or what can be added.</summary>
    private void DrawPopup(DrawingContext dc, Color onSurface, Color onSurfaceVariant)
    {
        var rect = PopupRect;
        for (var i = 3; i >= 1; i--)
        {
            var grow = i * 1.5;
            var shadow = new Rect(rect.Left - grow, rect.Top - grow + 2, rect.Width + 2 * grow, rect.Height + 2 * grow);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x0A, 0, 0, 0)), null, shadow, 12 + grow, 12 + grow);
        }
        var surface = Theme.Pick(JotUI.SurfacePair);
        var outline = Theme.Pick(JotUI.OutlineVariantPair);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xFF, surface.R, surface.G, surface.B)), new Pen(new SolidColorBrush(outline), 1), rect, 12, 12);
        for (var i = 0; i < _popup.Count; i++)
        {
            var row = new Rect(rect.Left + 4, rect.Top + PopupPad + i * PopupRow, rect.Width - 8, PopupRow);
            if (i == _hoverPopupRow)
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x1A, onSurface.R, onSurface.G, onSurface.B)), null, row, 8, 8);
            var text = OneLine(Format(_popup[i].Text, JotUI.Label, onSurface, FontWeights.Normal), row.Width - 20);
            dc.DrawText(text, new Point(row.Left + 10, row.Top + (row.Height - text.Height) / 2));
        }
    }

    private void DrawTile(DrawingContext dc, int index, Color onSurface, Color onSurfaceVariant)
    {
        var tile = _tiles[index];
        var rect = TileRect(index);
        if (rect.IsEmpty)
            return;
        var container = Theme.Pick(JotUI.SurfaceContainerPair);
        var fill = tile.Emphasized ? Theme.Pick(JotUI.PrimaryContainerPair) : container;
        var radius = rect.Height > TileGrid.Unit + 1 ? 14 : 12;
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xFF, fill.R, fill.G, fill.B)), null, rect, radius, radius);
        if (index == _hoverTile)
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x1F, onSurface.R, onSurface.G, onSurface.B)), null, rect, radius, radius);
        var titleColor = tile.Emphasized ? Theme.Pick(JotUI.OnPrimaryContainerPair) : onSurface;
        // The type grows with the cell; a small cell (one square) holds its name in three short lines and nothing more than one line of detail.
        var tall = rect.Height > TileGrid.Unit + 1;
        var small = rect.Width < TileGrid.Unit + 1;
        var pad = small ? 6 : 10;
        var labelSize = tall ? (rect.Height > TileGrid.SizeOf(2) + 1 ? 20 : 16) : small ? 11 : 13;
        var detailSize = tall ? 12.5 : small ? 10.5 : 11.5;
        var label = Format(tile.Label, labelSize, titleColor, FontWeights.SemiBold);
        label.MaxTextWidth = Math.Max(40, rect.Width - 2 * pad);
        label.MaxLineCount = tile.Detail.Length == 0 ? (tall ? 4 : small ? 3 : 2) : (tall ? 3 : small ? 2 : 1);
        label.Trimming = TextTrimming.CharacterEllipsis;
        FormattedText? detail = null;
        if (tile.Detail.Length > 0)
        {
            detail = Format(tile.Detail, detailSize, tile.Emphasized ? titleColor : onSurfaceVariant, FontWeights.Normal);
            detail.MaxTextWidth = Math.Max(40, rect.Width - 2 * pad);
            detail.MaxLineCount = tall ? 2 : 1;
            detail.Trimming = TextTrimming.CharacterEllipsis;
        }
        var block = label.Height + (detail is null ? 0 : 3 + detail.Height);
        var top = Math.Max(rect.Top + pad, rect.Top + (rect.Height - block) / 2);
        dc.DrawText(label, new Point(rect.Left + pad, top));
        if (detail is not null)
            dc.DrawText(detail, new Point(rect.Left + pad, top + label.Height + 3));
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
        ClearHover();
    }

    /// <summary>What the pointer is over: a line of the list, a cell, the «＋», the «×», the header of the phrases, or a row.</summary>
    private void UpdateHover(Point p)
    {
        if (PopupOpen)
        {
            SetPopupHover(PopupRowAt(p));
            return;
        }
        var close = CloseRect.Contains(p);
        var header = HasHeader && !close && HeaderRect.Contains(p);
        var tile = !close && !header ? PlaceAt(p) : -1;
        if (tile >= _tiles.Count && tile != AddIndex)
            tile = -1;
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

    private void SetPopupHover(int row)
    {
        if (row == _hoverPopupRow)
            return;
        _hoverPopupRow = row;
        Cursor = row >= 0 ? Cursors.Hand : Cursors.Arrow;
        InvalidateVisual();
    }

    private void ClearHover()
    {
        _hoverRow = -1;
        _hoverTile = -1;
        _hoverClose = false;
        _hoverHeader = false;
        Cursor = Cursors.Arrow;
    }

    protected override void OnMouseLeftButtonDown(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        DebugDowns++;
        Press(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnMouseRightButtonDown(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        DebugRights++;
        RightPress(e.GetPosition(this));
        e.Handled = true;
    }

    /// <summary>A left click at this point of the menu (its units): a line of the list, the «×», a cell, the «＋», the header
    /// of the phrases, or a phrase. While the list stands, a click outside it only closes the list. What the click handler
    /// does — in one method, so that checks can press the menu the same way.</summary>
    public void Press(Point p)
    {
        Interacted?.Invoke();
        if (PopupOpen)
        {
            var row = PopupRowAt(p);
            var lines = _popup;
            ClosePopup();
            if (row >= 0)
                PopupChosen?.Invoke(lines[row]);
            return;
        }
        var place = PlaceAt(p);
        if (CloseRect.Contains(p))
            CloseRequested?.Invoke();
        else if (place >= 0 && place < _tiles.Count)
            TileChosen?.Invoke(place);
        else if (place == AddIndex)
            AddRequested?.Invoke();
        else if (HasHeader && HeaderRect.Contains(p))
            TogglePhrases();
        else if (RowAt(p) is var row && row >= 0)
            Chosen?.Invoke(row + 1);
    }

    /// <summary>A right click at this point of the menu (its units): on a cell it asks for the list of its changes; with the
    /// list standing it closes the list.</summary>
    public void RightPress(Point p)
    {
        Interacted?.Invoke();
        if (PopupOpen)
        {
            ClosePopup();
            return;
        }
        if (PlaceAt(p) is var place && place >= 0 && place < _tiles.Count)
            TileMenuRequested?.Invoke(place);
    }
}
