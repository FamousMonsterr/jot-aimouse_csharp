using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AiMouseDictation.App.Pill;

/// <summary>Pictures of the pill drawn by the program itself, without a window: the view is laid out and rendered into a
/// bitmap. For checks and for a look at an animation while the user works — nothing appears on the screen.</summary>
public static class PillPictures
{
    /// <summary>The room the view is given by default: the pill is centred in it.</summary>
    public const double SlotWidth = 300, SlotHeight = 96;
    /// <summary>The room for the pictures of a change of state: the chip of an error is wider than the capsule.</summary>
    public const double ChangeWidth = 640;
    /// <summary>Pictures come twice the size by default: a check mark of 20 pixels must be made out in them.</summary>
    public const double Zoom = 2;
    private const double CaptionHeight = 22;

    /// <summary>The view as it is drawn at this moment, in the default room.</summary>
    public static BitmapSource Picture(PillView view) => Picture(view, SlotWidth, SlotHeight, Zoom);

    /// <summary>The view as it is drawn at this moment: in a room of the given size (the pill is centred in it), at
    /// <paramref name="zoom"/> times the size.</summary>
    public static BitmapSource Picture(PillView view, double width, double height, double zoom)
    {
        var slot = new Size(width, height);
        view.Measure(slot);
        view.Arrange(new Rect(slot));
        var bitmap = new RenderTargetBitmap((int)(width * zoom), (int)(height * zoom), 96 * zoom, 96 * zoom, PixelFormats.Pbgra32);
        bitmap.Render(view);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>The frames side by side (all of one size), each under its caption, on a background of the given colour.</summary>
    public static BitmapSource Sheet(IList<(string Caption, BitmapSource Frame)> frames, int columns, Color background)
    {
        columns = Math.Max(1, columns);
        var cellWidth = frames.Count == 0 ? SlotWidth * Zoom : frames[0].Frame.PixelWidth;
        var frameHeight = frames.Count == 0 ? SlotHeight * Zoom : frames[0].Frame.PixelHeight;
        var cellHeight = frameHeight + CaptionHeight;
        var rows = (frames.Count + columns - 1) / columns;
        var visual = new DrawingVisual();
        var luminance = 0.299 * background.R + 0.587 * background.G + 0.114 * background.B;
        var captionBrush = new SolidColorBrush(luminance > 140 ? Color.FromRgb(0x1F, 0x1F, 0x1F) : Color.FromRgb(0xE3, 0xE3, 0xE3));
        var hairline = new Pen(new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x80)), 1);
        var typeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(background), null, new Rect(0, 0, cellWidth * columns, cellHeight * rows));
            for (var i = 0; i < frames.Count; i++)
            {
                var x = (i % columns) * cellWidth;
                var y = (i / columns) * cellHeight;
                dc.DrawRectangle(null, hairline, new Rect(x + 0.5, y + 0.5, cellWidth - 1, cellHeight - 1));
                dc.DrawImage(frames[i].Frame, new Rect(x, y + CaptionHeight, cellWidth, frameHeight));
                dc.DrawText(new FormattedText(frames[i].Caption, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 13, captionBrush, 1.0),
                    new Point(x + 6, y + 2));
            }
        }
        var sheet = new RenderTargetBitmap((int)(cellWidth * columns), (int)(cellHeight * rows), 96, 96, PixelFormats.Pbgra32);
        sheet.Render(visual);
        sheet.Freeze();
        return sheet;
    }

    /// <summary>Writes a picture as a PNG.</summary>
    public static void Save(BitmapSource picture, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
