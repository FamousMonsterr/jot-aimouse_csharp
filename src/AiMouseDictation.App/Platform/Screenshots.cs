using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AiMouseDictation.App.Pill;
using AiMouseDictation.App.QuickMenu;
using AiMouseDictation.Core.Sessions;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.App.Platform;

/// <summary>The images of the README that need no window chrome: the pill in every state as one strip, and the
/// quick menu. They are rendered, not photographed — exact pixels on a transparent background, at twice the
/// resolution so that they stay sharp on high-DPI screens. The windows with a title bar are photographed by
/// tools/screenshots.ps1. Run with: AiMouseDictation.exe --shots --lang en --render &lt;dir&gt;.</summary>
public static class Screenshots
{
    private const double Scale = 2;
    private const double Gap = 44;      // between the states of the strip

    /// <summary>One still of the pill: its state and what the model holds besides it.</summary>
    public sealed record Shot(PillState State, string Partial = "", float Level = 0, double Elapsed = 0, int Ms = 2400, bool Hover = false, bool Slow = false);

    /// <summary>The states in the order of the README strip; `--gallery` shows the same ones in turn.</summary>
    public static IReadOnlyList<Shot> States() =>
    [
        new(new PillState(PillKind.IdleDot)),
        new(new PillState(PillKind.IdleDot), Hover: true),
        new(new PillState(PillKind.Listening), Level: 0.55f, Elapsed: 4),
        new(new PillState(PillKind.Listening), SampleData.Draft(), 0.7f, 27, Ms: 3200),
        new(new PillState(PillKind.Listening, Locked: true), Level: 0.4f, Elapsed: 95),
        new(new PillState(PillKind.Processing), Elapsed: 28, Slow: true),
        new(new PillState(PillKind.Processing), SampleData.Final(), Elapsed: 28),
        new(new PillState(PillKind.Success, Words: 87), Ms: 3200),
        new(new PillState(PillKind.Notice, Text: T("Речь не расслышана"))),
        new(new PillState(PillKind.Error, Text: PillTexts.Error(FailureKind.Network)), Ms: 3200),
    ];

    public static void Render(string dir)
    {
        Directory.CreateDirectory(dir);
        var model = new PillModel { Language = IsEnglish ? "EN" : "RU" };
        var view = new PillView(model);
        var stills = new List<BitmapSource>();
        foreach (var shot in States())
        {
            model.Partial = shot.Partial;
            model.Level = shot.Level;
            model.Elapsed = shot.Elapsed;
            model.Hover = shot.Hover;
            model.Slow = shot.Slow;
            model.State = shot.State;
            view.Retarget();
            view.Settle(shot.Level);
            stills.Add(Snap(view));
        }
        Save(Strip(stills), Path.Combine(dir, "pill-states.png"));

        var menu = new QuickMenuView();
        menu.SetItems(SampleData.QuickMenu(), SampleData.QuickTiles());
        Save(Snap(menu), Path.Combine(dir, "quick-menu.png"));            // as it opens: the phrases folded
        menu.TogglePhrases();
        Save(Snap(menu), Path.Combine(dir, "quick-menu-phrases.png"));    // the phrases unfolded
    }

    /// <summary>A window of the app as WPF itself draws its client area (with its padding, without the system frame). Independent
    /// of the screen: the window may stay covered by other windows the whole time, or never be shown at all. Call once the
    /// window is laid out.</summary>
    public static void RenderWindow(Window window, string path, bool fullPage = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (window.ActualWidth == 0 && window.Content is FrameworkElement page)
        {
            // A window that was never shown gets no layout from the screen: its page is laid out at the size the window
            // declares, over the background the window would paint.
            var size = new Size(window.Width, window.Height);
            if (fullPage)
            {
                // Every card, nothing below the fold: the page as tall as it wants to be (as wide as the window).
                page.Measure(new Size(window.Width, double.PositiveInfinity));
                size = new Size(window.Width, Math.Max(window.Height, Math.Ceiling(page.DesiredSize.Height)));
            }
            page.Measure(size);
            page.Arrange(new Rect(0, 0, size.Width, size.Height));
            page.UpdateLayout();
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                var area = new Rect(0, 0, page.ActualWidth, page.ActualHeight);
                dc.DrawRectangle(window.TryFindResource("Brush.WindowBackground") as Brush ?? Brushes.White, null, area);
                dc.DrawRectangle(new VisualBrush(page), null, area);
            }
            var inner = new RenderTargetBitmap(Pixels(page.ActualWidth), Pixels(page.ActualHeight), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
            inner.Render(visual);
            inner.Freeze();
            Save(inner, path);
            return;
        }
        window.UpdateLayout();
        var bitmap = new RenderTargetBitmap(Pixels(window.ActualWidth), Pixels(window.ActualHeight), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        bitmap.Render(window);
        bitmap.Freeze();
        Save(bitmap, path);
    }

    /// <summary>Lays the element out on its own, apart from any window, and draws it.</summary>
    private static BitmapSource Snap(FrameworkElement element)
    {
        element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        element.Arrange(new Rect(0, 0, element.DesiredSize.Width, element.DesiredSize.Height));
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap(Pixels(element.ActualWidth), Pixels(element.ActualHeight), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        bitmap.Render(element);
        bitmap.Freeze();
        return bitmap;
    }

    private static BitmapSource Strip(IReadOnlyList<BitmapSource> stills)
    {
        var width = stills.Sum(image => image.PixelWidth / Scale) + Gap * (stills.Count - 1);
        var height = stills.Max(image => image.PixelHeight / Scale);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var x = 0.0;
            foreach (var image in stills)
            {
                var w = image.PixelWidth / Scale;
                var h = image.PixelHeight / Scale;
                dc.DrawImage(image, new Rect(x, (height - h) / 2, w, h));
                x += w + Gap;
            }
        }
        var bitmap = new RenderTargetBitmap(Pixels(width), Pixels(height), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static int Pixels(double dip) => (int)Math.Ceiling(dip * Scale);

    private static void Save(BitmapSource bitmap, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
