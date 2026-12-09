using System.Windows;
using System.Windows.Media;
using AiMouseDictation.App.Design;

namespace AiMouseDictation.App.Pill;

public enum PillKind { Hidden, IdleDot, Listening, Processing, Success, Notice, Error }

/// <summary>The pill's semantic state — a pure projection of the coordinator state (as Jot's PillState).</summary>
public sealed record PillState(PillKind Kind, bool Locked = false, int? Words = null, string? Text = null);

/// <summary>What the pill shows. Display only: partial text is a guess the recognizer keeps revising.</summary>
public sealed class PillModel
{
    public PillState State { get; set; } = new(PillKind.IdleDot);
    public volatile float Level;
    public double Elapsed;
    public bool Slow;
    public volatile string Partial = "";
    /// <summary>Language badge (RU, EN, DE…): the cloud cannot detect the language, so the user must see which one is active.</summary>
    public string Language = "";
    /// <summary>The button is pressed, but the microphone has not begun to hear: in place of the seconds the pill asks to wait.</summary>
    public volatile bool Waiting;
    /// <summary>The microphone hears the user, but the model of the local engine is still being loaded: in place of the seconds the pill says so.</summary>
    public volatile bool ModelLoading;
    /// <summary>The pointer is over the resting dot: it blooms into the «Диктовать» button.</summary>
    public volatile bool Hover;
}

/// <summary>The 5-bar amplitude-reactive waveform (Jot's WaveformView): fast attack, slow release,
/// calm idle undulation, and the four-colour travelling sweep while processing.</summary>
public sealed class Waveform
{
    public const double BarWidth = 6, Gap = 4, MinHeight = 6, MaxHeight = 38;
    public const double TotalWidth = BarWidth * 5 + Gap * 4;
    private static readonly double[] Weights = [0.6, 0.88, 1.0, 0.8, 0.55];
    private static readonly double[] Phases = [0.0, 0.9, 1.7, 2.6, 3.4];
    private readonly double[] _values = new double[5];
    public bool Processing { get; set; }
    /// <summary>The heights of the last step: what a state that is leaving is drawn with, standing still.</summary>
    public double[] LastHeights { get; private set; } = [MinHeight, MinHeight, MinHeight, MinHeight, MinHeight];

    /// <summary>Heights of the five bars for the current frame.</summary>
    public double[] Step(float level, double time)
    {
        var heights = new double[5];
        var sweep = time % 1.2 / 1.2;
        SweepPosition = sweep;
        for (var i = 0; i < 5; i++)
        {
            double height;
            if (Processing)
            {
                height = 16 + Math.Sin(time * 2 * Math.PI / 1.4 + Phases[i]) * 6;   // gentle chase, "thinking"
            }
            else
            {
                var shimmer = Math.Sin(time * 2 * Math.PI * (2.4 + i * 0.55) + Phases[i] * 2);
                var target = Math.Clamp(level * Weights[i] * (1 + shimmer * 0.35), 0, 1);
                var coefficient = target > _values[i] ? 0.38 : 0.09;
                _values[i] += (target - _values[i]) * coefficient;
                var idle = Math.Sin(time * 2 * Math.PI * 0.8 + Phases[i]) * 2;
                height = MinHeight + idle + _values[i] * (MaxHeight - MinHeight);
            }
            heights[i] = Math.Clamp(height, MinHeight, MaxHeight);
        }
        LastHeights = heights;
        return heights;
    }

    public double SweepPosition { get; private set; }

    /// <summary>While processing the bars carry one gradient that travels across them (Jot's brand sweep).</summary>
    public Color BarColor(int index)
    {
        if (!Processing)
            return JotUI.GoogleBlue;
        var position = ((index + 0.5) / 5.0 + SweepPosition) % 1.0;
        var scaled = position * 4.0;
        var i = (int)scaled % 4;
        var t = scaled - Math.Floor(scaled);
        var a = JotUI.Quad[i];
        var b = JotUI.Quad[(i + 1) % 4];
        return Color.FromRgb(
            (byte)(a.R + (b.R - a.R) * t),
            (byte)(a.G + (b.G - a.G) * t),
            (byte)(a.B + (b.B - a.B) * t));
    }
}
