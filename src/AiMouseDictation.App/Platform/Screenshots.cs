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

        // The cells as widgets (0.1.27): a big one, a wide one and two small ones, and the list a right click opens.
        var tiles = SampleData.QuickTiles();
        tiles[0] = tiles[0] with { Width = 2, Height = 2 };
        tiles[1] = tiles[1] with { Width = 4, Height = 1 };
        tiles[2] = tiles[2] with { Width = 1, Height = 1 };
        tiles[3] = tiles[3] with { Width = 1, Height = 1 };
        var changed = new QuickMenuView();
        changed.SetItems(SampleData.QuickMenu(), tiles);
        changed.ShowPopup([new(T("Что делает…"), "what"), new(T("Шире"), "wider"), new(T("Выше"), "taller"), new(T("Убрать"), "remove")], 1);
        Save(Snap(changed), Path.Combine(dir, "quick-menu-changed.png"));
    }

    /// <summary>A window of the app as WPF itself draws its client area (with its padding, without the system frame). Independent
    /// of the screen: the window may stay covered by other windows the whole time, or never be shown at all. Call once the
    /// window is laid out.</summary>
    public static void RenderWindow(Window window, string path, bool fullPage = false, (UIElement First, UIElement Last)? part = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (window.ActualWidth == 0 && window.Content is FrameworkElement page)
        {
            // A window that was never shown gets no layout from the screen: its page is laid out at the size the window
            // declares, over the background the window would paint.
            var size = new Size(window.Width, window.Height);
            if (fullPage || part is not null)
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
                // The page from its own corner, at its own size. A brush without a view box stretches the bounds of what is
                // drawn: on 2026-12-19 a page drawn whole (it has no scroll bar) ended at the right edge of its cards, 24 short
                // of the page, and the picture came out stretched from the left by 2,6 %.
                var pageBrush = new VisualBrush(page) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area };
                dc.DrawRectangle(pageBrush, null, area);
            }
            var inner = new RenderTargetBitmap(Pixels(page.ActualWidth), Pixels(page.ActualHeight), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
            inner.Render(visual);
            inner.Freeze();
            if (part is { } span)
            {
                // The margin on the left of the cards and the one on the right are the background, equally wide. If they are not
                // the same, the picture is distorted — on 2026-12-19 a brush without a view box stretched a page drawn whole from
                // the left by 2,6 %, and three weeks passed before anybody looked at such a picture. The copy says so and ends with 1.
                double Left(UIElement card) => card.TranslatePoint(new Point(), page).X;
                var pad = Math.Max(0, page.ActualWidth - Left(span.Last) - span.Last.RenderSize.Width);
                var y = Pixels(page.ActualHeight / 2);
                var cardRight = Left(span.Last) + span.Last.RenderSize.Width;
                if (Colour(inner, Pixels(Left(span.First) - pad / 2), y) != Colour(inner, Pixels(cardRight + pad / 2), y))
                {
                    AiMouseDictation.Core.AppLog.Error($"screenshot: the picture of the cards «{Path.GetFileName(path)}» is distorted — the margin on the left of the cards and the one on the right are not the same");
                    Environment.ExitCode = 1;
                }
            }
            Save(part is { } cards ? Cards(inner, page, cards) : inner, path);
            return;
        }
        window.UpdateLayout();
        var bitmap = new RenderTargetBitmap(Pixels(window.ActualWidth), Pixels(window.ActualHeight), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        bitmap.Render(window);
        bitmap.Freeze();
        Save(bitmap, path);
    }

    /// <summary>The colour of one pixel of a drawn picture, as a number.</summary>
    private static int Colour(BitmapSource bitmap, int x, int y)
    {
        var pixel = new byte[4];
        bitmap.CopyPixels(new Int32Rect(Math.Clamp(x, 0, bitmap.PixelWidth - 1), Math.Clamp(y, 0, bitmap.PixelHeight - 1), 1, 1), pixel, 4, 0);
        return BitConverter.ToInt32(pixel, 0);
    }

    /// <summary>The part of a page from its first card to its last — the cards that sit below the fold (`--render-part`):
    /// with the margin of the page on the left and on the right, and the gap that follows a card above and below.</summary>
    private static BitmapSource Cards(BitmapSource page, FrameworkElement whole, (UIElement First, UIElement Last) span)
    {
        double Left(UIElement card) => card.TranslatePoint(new Point(), whole).X;
        double Top(UIElement card) => card.TranslatePoint(new Point(), whole).Y;
        var gap = (span.Last as FrameworkElement)?.Margin.Bottom ?? 0;
        var pad = Math.Max(0, whole.ActualWidth - Left(span.Last) - span.Last.RenderSize.Width);       // between a card and the edge of the page
        var left = Math.Max(0, Left(span.First) - pad);
        var top = Math.Max(0, Top(span.First) - gap);
        var right = Math.Min(whole.ActualWidth, Left(span.Last) + span.Last.RenderSize.Width + pad);
        var bottom = Math.Min(whole.ActualHeight, Top(span.Last) + span.Last.RenderSize.Height + gap);
        const int inside = 4;       // pixels: the lower edge of the card above and the upper edge of the card below stay out
        // The rectangle stays inside the picture whatever the layout: a card that begins at a fractional position (the
        // navigation is as wide as its longest line since 0.1.29) made the two rounded widths one pixel too many together.
        var x = Math.Clamp(Pixels(left), 0, page.PixelWidth - 1);
        var y = Math.Clamp(Pixels(top) + inside, 0, page.PixelHeight - 1);
        var crop = new CroppedBitmap(page, new Int32Rect(x, y, Math.Max(1, Math.Min(Pixels(right - left), page.PixelWidth - x)), Math.Max(1, Math.Min(Pixels(bottom - top) - 2 * inside, page.PixelHeight - y))));
        crop.Freeze();
        return crop;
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
