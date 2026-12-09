using System.Buffers.Binary;
using System.Text;
using AiMouseDictation.Core.Audio;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.Core.Engines.Local;

/// <summary>
/// Sound for the local recognizer: the bytes of the program (16 kHz mono Int16) and WAV files as floats, and where a long
/// recording is cut. Nothing here needs the model — the unit checks try all of it.
/// </summary>
internal static class LocalAudio
{
    public const int Rate = 16000;

    /// <summary>A dictation is recognized whole; only what is longer is cut — a forced cut loses the punctuation and the
    /// sentence it falls into (measured on 2026-12-09).</summary>
    public const int MaxPieceSeconds = 100;

    /// <summary>The cut looks for the quietest moment this near the even split.</summary>
    public const int SearchSeconds = 10;

    private const int Frame = Rate / 50;                // 20 ms: the quietest moment is judged frame by frame …
    private const int HushFrames = 25;                  // … by the sound of half a second on each side of it

    public static float[] ToFloat(ReadOnlySpan<short> samples)
    {
        var result = new float[samples.Length];
        for (var i = 0; i < result.Length; i++)
            result[i] = samples[i] / 32768f;
        return result;
    }

    /// <summary>A RIFF/WAVE file with 16-bit PCM (what the program writes): the first channel as floats at 16 kHz. Anything
    /// else is refused with <see cref="InvalidDataException"/>.</summary>
    public static float[] FromWav(ReadOnlyMemory<byte> wav)
    {
        var bytes = wav.Span;
        if (bytes.Length < 12 || !bytes[..4].SequenceEqual("RIFF"u8) || !bytes.Slice(8, 4).SequenceEqual("WAVE"u8))
            throw new InvalidDataException(T("это не звуковой файл WAV"));
        int format = 0, channels = 0, rate = 0, bits = 0;
        ReadOnlySpan<byte> data = [];
        var position = 12;
        while (position >= 0 && position + 8 <= bytes.Length)
        {
            var name = bytes.Slice(position, 4);
            var size = BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(position + 4, 4));
            var start = position + 8;
            var available = Math.Max(0, Math.Min(size, bytes.Length - start));
            if (name.SequenceEqual("fmt "u8) && available >= 16)
            {
                format = BinaryPrimitives.ReadInt16LittleEndian(bytes.Slice(start, 2));
                channels = BinaryPrimitives.ReadInt16LittleEndian(bytes.Slice(start + 2, 2));
                rate = BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(start + 4, 4));
                bits = BinaryPrimitives.ReadInt16LittleEndian(bytes.Slice(start + 14, 2));
            }
            else if (name.SequenceEqual("data"u8))
                data = bytes.Slice(start, available);
            position = start + size + (size & 1);
        }
        if (format != 1)
            throw new InvalidDataException(T("файл WAV записан не в формате PCM ({0})", format));
        if (bits != 16)
            throw new InvalidDataException(T("файл WAV записан с {0} битами на отсчёт", bits));
        if (channels < 1 || rate < 8000)
            throw new InvalidDataException(T("файл WAV записан с {0} каналами и {1} Гц", channels, rate));
        var frames = data.Length / 2 / channels;
        var samples = new short[frames];
        for (var i = 0; i < frames; i++)
            samples[i] = BinaryPrimitives.ReadInt16LittleEndian(data.Slice(i * 2 * channels, 2));
        return ToFloat(rate == Rate ? samples : AudioMath.ResampleTo16k(samples, rate));
    }

    /// <summary>
    /// Where a long recording is cut: the starts of the pieces after the first, in samples. As many pieces as keep every
    /// one at most <see cref="MaxPieceSeconds"/>; each cut stands at the quietest moment within <see cref="SearchSeconds"/>
    /// of the even split. A recording that is short enough is one piece.
    /// </summary>
    public static IReadOnlyList<int> CutPoints(ReadOnlySpan<float> samples)
    {
        var limit = MaxPieceSeconds * Rate;
        var total = samples.Length;
        if (total <= limit)
            return [];
        var pieces = (int)((long)(total + limit - 1) / limit);
        var target = total / pieces;
        var search = SearchSeconds * Rate;
        var points = new List<int>(pieces - 1);
        var previous = 0;
        for (var i = 1; i < pieces; i++)
        {
            var centre = target * i;
            // No piece longer than the limit — neither the one before the cut nor those after it (every cut leaves the rest
            // of the recording room enough for the pieces still to come) — and none shorter than the search allows around
            // the even split. (The first form of the rule forgot the pieces to come: a recording of 190 s with no quiet
            // place could end with a piece of 105 s.)
            var from = Math.Max(Math.Max(previous, centre - search), total - (pieces - i) * limit);
            var to = Math.Min(Math.Min(previous + limit, centre + search), i * limit);
            // The answer is a whole frame that begins no earlier than the start of the stretch, and the limits are whole
            // frames too — so no piece grows longer than the limit even when the stretch is one sample wide or none (a
            // recording that is three pieces less one sample).
            points.Add(Quietest(samples, from, to));
            previous = points[^1];
        }
        return points;
    }

    /// <summary>
    /// A short pause in front of the sound, for the recognizer. A recording that begins in the middle of a word makes the
    /// model give the whole dictation without commas and capital letters; the same sound with a pause before the first word
    /// comes out punctuated (measured on 2026-12-09: 100 ms are enough, 50 ms are not). It does not help when the first
    /// words of a phrase are missing altogether — then the model hears a phrase without a beginning and keeps the plain
    /// style to the end.
    /// </summary>
    public const int LeadSamples = Rate / 5;

    public static float[] Lead(float[] samples)
    {
        var result = new float[LeadSamples + samples.Length];
        samples.CopyTo(result, LeadSamples);
        return result;
    }

    /// <summary>The pieces of a recording: the sound of each — the whole recording, or cut by <see cref="CutPoints"/>.</summary>
    public static IReadOnlyList<float[]> Pieces(float[] samples)
    {
        var points = CutPoints(samples);
        if (points.Count == 0)
            return [samples];
        var result = new List<float[]>(points.Count + 1);
        var start = 0;
        foreach (var point in points.Append(samples.Length))
        {
            var piece = new float[point - start];
            Array.Copy(samples, start, piece, 0, piece.Length);
            result.Add(piece);
            start = point;
        }
        return result;
    }

    /// <summary>The quietest frame of a stretch <paramref name="from"/>…<paramref name="to"/> (in samples): the one with the
    /// least sound half a second around it. The answer is in samples, a multiple of 20 ms, and never before the start of
    /// the stretch.</summary>
    public static int Quietest(ReadOnlySpan<float> samples, int from, int to)
    {
        var lastPossible = Math.Max(0, (samples.Length - 1) / Frame);
        var first = Math.Clamp((from + Frame - 1) / Frame, 0, lastPossible);     // the frame that begins at the start or after it
        var last = Math.Clamp((to - 1) / Frame, first, lastPossible);
        var begin = Math.Max(0, first - HushFrames);
        var end = Math.Min(lastPossible, last + HushFrames);
        // The loudness of every frame of the stretch and a little around it; then the running sum, so that the sum over a
        // window is the difference of two of its values.
        var running = new double[end - begin + 2];
        for (var frame = begin; frame <= end; frame++)
        {
            double sum = 0;
            var stop = Math.Min(samples.Length, (frame + 1) * Frame);
            for (var i = frame * Frame; i < stop; i++)
                sum += samples[i] * samples[i];
            running[frame - begin + 1] = running[frame - begin] + Math.Sqrt(sum / Math.Max(1, stop - frame * Frame));
        }
        var best = first;
        var bestSum = double.MaxValue;
        for (var frame = first; frame <= last; frame++)
        {
            var low = Math.Max(begin, frame - HushFrames);
            var high = Math.Min(end, frame + HushFrames);
            var sum = running[high - begin + 1] - running[low - begin];
            if (sum < bestSum)
            {
                bestSum = sum;
                best = frame;
            }
        }
        return best * Frame;
    }

    /// <summary>The text of the recognizer as the program uses it: without the marks of the model (<c>&lt;unk&gt;</c>), with
    /// single spaces between the words and without ends.</summary>
    public static string Clean(string text)
    {
        var builder = new StringBuilder(text.Length);
        var space = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '<')
            {
                var end = text.IndexOf('>', i + 1);
                if (end > i && end - i <= 12 && IsToken(text.AsSpan(i + 1, end - i - 1)))
                {
                    i = end;                                  // <unk> and the other marks of the model
                    space |= builder.Length > 0;
                    continue;
                }
            }
            if (char.IsWhiteSpace(c))
            {
                space |= builder.Length > 0;
                continue;
            }
            if (space)
            {
                builder.Append(' ');
                space = false;
            }
            builder.Append(c);
        }
        return builder.ToString();
    }

    private static bool IsToken(ReadOnlySpan<char> text) =>
        text.Length > 0 && !text.ContainsAnyExcept("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ|_");
}
