using AiMouseDictation.Core;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace AiMouseDictation.App.Platform;

/// <summary>
/// An opaque window of our own, laid over another window for a moment and taken away again — the way the program hides
/// a Chromium window and shows it once more (FocusedInput.Reveal). The window takes neither the foreground nor the
/// keyboard focus: the program under it keeps both, and the user's dictation goes on from where it was.
/// </summary>
internal static class Cover
{
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hwnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SetWindowTextW(nint hwnd, string text);

    private const int WS_POPUP = unchecked((int)0x80000000), WS_VISIBLE = 0x10000000;
    private const int WS_EX_TOPMOST = 0x00000008, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x00000080;
    private const uint SWP_NOACTIVATE = 0x0010, SWP_NOZORDER = 0x0004, SWP_NOSENDCHANGING = 0x0400;

    /// <summary>
    /// How long the window stays covered. Chromium notices that its window is covered not at once but on its own clock
    /// (about half a second later), so the cover is kept long enough for that.
    /// </summary>
    private static readonly TimeSpan Hold = TimeSpan.FromMilliseconds(2000);

    /// <summary>Where the window and the cover lay, in the program's own screen pixels — for the `--cover-probe` of the checks.</summary>
    public static string LastReport = "";

    /// <summary>Covers the window for a moment. Runs on the caller's thread; the window itself lives on the interface
    /// thread. Returns false when the window has no place on screen or the interface thread is gone.</summary>
    public static bool Over(nint window)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted)
            return false;
        if (!GetWindowRect(window, out var rect) || rect.Right <= rect.Left || rect.Bottom <= rect.Top)
            return false;
        HwndSource? cover = null;
        try
        {
            dispatcher.Invoke(() =>
            {
                // A plain window of the system, not a Window of the framework: a Window moves itself once more after it is
                // shown when the scale of its monitor differs from what it assumed (measured: 1275 pixels away), and that
                // must not happen over a window of the user's. The place is set in screen pixels from the first moment.
                cover = new HwndSource(new HwndSourceParameters("AiMouseDictation.Cover")
                {
                    WindowStyle = WS_POPUP | WS_VISIBLE,
                    ExtendedWindowStyle = WS_EX_TOPMOST | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW,
                    PositionX = rect.Left,
                    PositionY = rect.Top,
                    Width = rect.Right - rect.Left,
                    Height = rect.Bottom - rect.Top,
                    AcquireHwndFocusInMenuMode = false,
                });
                _ = SetWindowTextW(cover.Handle, "AiMouseDictation");
                var picture = new DrawingVisual();
                using (var drawing = picture.RenderOpen())
                    drawing.DrawRectangle(Brushes.Black, null, new Rect(-200000, -200000, 400000, 400000));   // far beyond the edges, whatever the scale of the monitor
                cover.RootVisual = picture;
                // The interface thread takes the cover down by itself a moment after the time is up, whatever became of the
                // thread that laid it: a black window must never stay over a window of the user's.
                var own = cover;
                var timer = new DispatcherTimer(DispatcherPriority.Send, dispatcher) { Interval = Hold + TimeSpan.FromSeconds(3) };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    if (!own.IsDisposed)
                        own.Dispose();
                };
                timer.Start();
            });
        }
        catch (Exception e)
        {
            AppLog.Info($"cover: {e.GetType().Name}");
            try
            {
                dispatcher.Invoke(() => cover?.Dispose());
            }
            catch (Exception second)
            {
                AppLog.Info($"cover: not taken away: {second.GetType().Name}");
            }
            return false;
        }
        try
        {
            // The place is watched for the whole time: the cover must lie exactly over the window — a strip left free keeps
            // Chromium from seeing a cover.
            nint handle = 0;
            dispatcher.Invoke(() => handle = cover?.Handle ?? 0);
            var clock = Stopwatch.StartNew();
            var corrections = 0;
            while (clock.Elapsed < Hold)
            {
                if (handle != 0 && (!GetWindowRect(handle, out var own) || own.Left != rect.Left || own.Top != rect.Top || own.Right != rect.Right || own.Bottom != rect.Bottom))
                {
                    corrections++;
                    _ = SetWindowPos(handle, 0, rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top, SWP_NOACTIVATE | SWP_NOZORDER | SWP_NOSENDCHANGING);
                }
                Thread.Sleep(50);
            }
            _ = GetWindowRect(handle, out var last);
            _ = GetWindowRect(window, out var targetNow);
            LastReport = $"the window {targetNow.Left},{targetNow.Top}-{targetNow.Right},{targetNow.Bottom}, the cover {last.Left},{last.Top}-{last.Right},{last.Bottom}, the place set {corrections} time{(corrections == 1 ? "" : "s")}, in the program's own screen pixels";
            AppLog.Info($"cover: {LastReport}");
        }
        finally
        {
            try
            {
                dispatcher.Invoke(() => cover?.Dispose());
            }
            catch (Exception e)
            {
                AppLog.Info($"cover: not taken away cleanly: {e.GetType().Name}");
            }
        }
        return true;
    }
}
