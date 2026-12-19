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

    /// <summary>A right click on a cell (0-based): the owner shows what can be changed there — through <see cref="ShowPopup"/>.</summary>
    public event Action<int>? TileMenuRequested;
    /// <summary>The «＋» cell after the cells was clicked: the owner shows what can be added.</summary>
    public event Action? AddRequested;
    /// <summary>A line of the list over the cells was chosen (the list closes by itself).</summary>
    public event Action<PopupRow>? PopupChosen;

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
        window.View.TileMenuRequested += index => TileMenuRequested?.Invoke(index);
        window.View.AddRequested += () => AddRequested?.Invoke();
        window.View.PopupChosen += row => PopupChosen?.Invoke(row);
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

    /// <summary>The cells changed while the menu is open (a cell was made bigger, taken away or added): the menu shows the
    /// new ones at once; the phrases and the pointer stay where they are. Only on the thread of the interface.</summary>
    public void SetTiles(IReadOnlyList<QuickTile> tiles)
    {
        _tiles = tiles.ToList();
        _window?.View.SetTiles(_tiles);
    }

    /// <summary>A list of lines over the cells, under the given place of the grid (a cell, or the «＋» cell): what a cell can
    /// do, or what can be added. It stands until a line is chosen or the menu is clicked elsewhere.</summary>
    public void ShowPopup(IReadOnlyList<PopupRow> rows, int placeIndex) => _window?.View.ShowPopup(rows, placeIndex);

    /// <summary>Does a list stand over the cells?</summary>
    public bool PopupOpen => _window?.View.PopupOpen ?? false;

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
