namespace AiMouseDictation.Core.Pill;

/// <summary>
/// The damped spring the sizes of the pill follow, integrated in fixed sub-steps of 1/240 s: however long a frame of the
/// interface thread lasted — under load 0.1 s — every step stays small, so a late frame can never make the spring diverge.
/// In one step a frame the spring of the check mark's pop swung below zero on two late frames (50 ms, then 100 ms), and
/// a rectangle of a negative size ended the drawing with an error dialog (2026-12-08 22:48).
/// </summary>
public static class PillSpring
{
    /// <summary>
    /// Advances <paramref name="x"/> towards <paramref name="target"/> by <paramref name="dt"/> seconds (a spring of the
    /// stiffness <paramref name="k"/> and the damping <paramref name="c"/>; the stiffness 0 jumps). The value always ends
    /// the frame a finite number between 0 and the larger of the target and 600, the speed between −4000 and 4000.
    /// Returns true while the spring still moves; nearer than <paramref name="settle"/> to the target and slower than
    /// <paramref name="settleSpeed"/> it is put to rest exactly there.
    /// </summary>
    public static bool Step(double target, ref double x, ref double v, double k, double c, double dt, double settle = 0.25, double settleSpeed = 4)
    {
        if (k == 0)
        {
            x = target;
            v = 0;
            return false;
        }
        const double step = 1.0 / 240;
        var remaining = Math.Max(0, dt);
        while (remaining > 1e-9)
        {
            var h = Math.Min(step, remaining);
            var a = k * (target - x) - c * v;
            v += a * h;
            x += v * h;
            remaining -= h;
        }
        if (!double.IsFinite(x) || !double.IsFinite(v))
        {
            x = double.IsFinite(target) ? target : 0;      // a value that is no number must not reach the drawing
            v = 0;
            return false;
        }
        x = Math.Clamp(x, 0, Math.Max(target, 600));
        v = Math.Clamp(v, -4000, 4000);
        if (Math.Abs(x - target) < settle && Math.Abs(v) < settleSpeed)
        {
            x = target;
            v = 0;
            return false;
        }
        return true;
    }
}
