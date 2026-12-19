namespace AiMouseDictation.Core.Pill;

/// <summary>When a press on the pill is a click and when it is the beginning of a drag.</summary>
public static class PillClick
{
    /// <summary>How far (in DIPs) the pointer may wander while the button is held for the press to stay a click: a hand
    /// trembles a little, and on the stop button of a dictation that is not the wish to drag (0.1.29).</summary>
    public const double Tolerance = 6;

    /// <summary>Has the pointer left the place of the press? The points of the screen are PIXELS; the system's drag distance
    /// and <see cref="Tolerance"/> are DIPs — they are multiplied by the scale of the screen first. Until 0.1.29 the two were
    /// compared as they were: at 300 % the way to a drag was 1,3 px, and three of four presses of the user on Stop were taken
    /// for a drag of 1–3 DIPs (2026-12-19 14:42).</summary>
    public static bool Moved(double dxPx, double dyPx, double scaleX, double scaleY, double systemDragX, double systemDragY) =>
        Math.Abs(dxPx) >= Math.Max(systemDragX, Tolerance) * scaleX || Math.Abs(dyPx) >= Math.Max(systemDragY, Tolerance) * scaleY;
}
