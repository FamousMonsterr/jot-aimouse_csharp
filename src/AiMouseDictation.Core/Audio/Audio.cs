using System.Buffers.Binary;
using System.Diagnostics;

namespace AiMouseDictation.Core.Audio;

/// <summary>Level metering curve and small PCM helpers (ported from Jot's AudioLevelCurve).</summary>
public static class AudioMath
{
    public const int CaptureSampleRate = 16000;      // everything inside the app is 16 kHz mono Int16
    public const int MouseSampleRate = 16000;
    public const int MicLinkSampleRate = 8000;

    public static double Rms(ReadOnlySpan<short> samples)
    {
        if (samples.Length == 0)
            return 0;
        double sum = 0;
        foreach (var s in samples)
        {
            var v = s / 32768.0;
            sum += v * v;
        }
        return Math.Sqrt(sum / samples.Length);
    }

    /// <summary>gain 11, exponent 0.65; saturates at about −20.8 dBFS.</summary>
    public static float LevelFromRms(double rms) =>
        rms > 0 ? (float)Math.Min(1, Math.Pow(Math.Min(rms * 11, 1), 0.65)) : 0f;

    public static double RmsFromLevel(float level) =>
        level > 0 ? Math.Pow(Math.Min(level, 1), 1 / 0.65) / 11 : 0;

    public static double DbfsFromLevel(float level) => DbfsFromRms(RmsFromLevel(level));

    public static double DbfsFromRms(double rms) => rms > 0 ? Math.Max(-120, 20 * Math.Log10(rms)) : -120;

    public static float Level(ReadOnlySpan<short> samples) => LevelFromRms(Rms(samples));

    /// <summary>16 kHz → 8 kHz by averaging sample pairs (as the MicLink cloud wants 8 kHz).</summary>
    public static short[] Decimate2(ReadOnlySpan<short> samples)
    {
        var n = samples.Length / 2;
        var output = new short[n];
        for (var i = 0; i < n; i++)
            output[i] = (short)((samples[2 * i] + samples[2 * i + 1]) / 2);
        return output;
    }

    /// <summary>Linear resampling from any rate to 16 kHz mono (for WAV files and other devices).</summary>
    public static short[] ResampleTo16k(ReadOnlySpan<short> samples, int rate)
    {
        if (rate == CaptureSampleRate)
            return samples.ToArray();
        var outLen = (int)((long)samples.Length * CaptureSampleRate / rate);
        var output = new short[outLen];
        for (var j = 0; j < outLen; j++)
        {
            var t = (double)j * rate / CaptureSampleRate;
            var i = (int)t;
            var a = samples[Math.Min(i, samples.Length - 1)];
            var b = samples[Math.Min(i + 1, samples.Length - 1)];
            output[j] = (short)Math.Clamp(Math.Round(a + (b - a) * (t - i)), -32768, 32767);
        }
        return output;
    }

    public static byte[] ToBytes(ReadOnlySpan<short> samples)
    {
        var bytes = new byte[samples.Length * 2];
        for (var i = 0; i < samples.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2), samples[i]);
        return bytes;
    }

    public static short[] ToSamples(ReadOnlySpan<byte> pcm16Le)
    {
        var output = new short[pcm16Le.Length / 2];
        for (var i = 0; i < output.Length; i++)
            output[i] = BinaryPrimitives.ReadInt16LittleEndian(pcm16Le.Slice(i * 2, 2));
        return output;
    }
}

/// <summary>Rolling noise-floor estimate: 10th percentile of the last N level samples (dBFS).</summary>
public sealed class NoiseFloorEstimator
{
    public const int MinimumSamples = 8;
    public const double Percentile = 0.10;

    private readonly double[] _window;
    private int _count;
    private int _next;

    public NoiseFloorEstimator(int capacity = 600)
    {
        _window = new double[capacity];
    }

    public double PeakDb { get; private set; } = -120;
    public double? FloorDb { get; private set; }
    public double MeasuredSNR => FloorDb is { } f ? PeakDb - f : 0;

    public void Ingest(float level)
    {
        var db = AudioMath.DbfsFromLevel(level);
        PeakDb = Math.Max(PeakDb, db);
        _window[_next] = db;
        _next = (_next + 1) % _window.Length;
        if (_count < _window.Length)
            _count++;
        if (_count < MinimumSamples)
            return;
        var sorted = new double[_count];
        Array.Copy(_window, sorted, _count);
        Array.Sort(sorted);
        FloorDb = sorted[(int)Math.Round((sorted.Length - 1) * Percentile)];
    }
}

/// <summary>Streaming 16-bit mono PCM WAV writer. The header is patched on dispose, but a file
/// killed mid-way still decodes (sizes just read as the declared maximum).</summary>
public sealed class WavWriter : IDisposable
{
    private readonly FileStream _stream;
    private readonly BinaryWriter _writer;
    private long _dataBytes;
    private bool _disposed;

    public WavWriter(string path, int sampleRate = AudioMath.CaptureSampleRate)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        if (File.Exists(path))
            File.Delete(path);
        _stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 64 * 1024);
        _writer = new BinaryWriter(_stream);
        _writer.Write("RIFF"u8);
        _writer.Write(36);                 // patched at the end
        _writer.Write("WAVEfmt "u8);
        _writer.Write(16);
        _writer.Write((ushort)1);          // PCM
        _writer.Write((ushort)1);          // mono
        _writer.Write(sampleRate);
        _writer.Write(sampleRate * 2);
        _writer.Write((ushort)2);
        _writer.Write((ushort)16);
        _writer.Write("data"u8);
        _writer.Write(0);                  // patched at the end
    }

    public long FramesWritten { get; private set; }

    public void Write(ReadOnlySpan<byte> pcm16Le)
    {
        if (_disposed)
            return;
        _writer.Write(pcm16Le);
        _dataBytes += pcm16Le.Length;
        FramesWritten += pcm16Le.Length / 2;
        _stream.Flush();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _writer.Flush();
        var size = (uint)(36 + _dataBytes);
        _stream.Position = 4;
        _writer.Write(size);
        _stream.Position = 40;
        _writer.Write((uint)_dataBytes);
        _writer.Dispose();
        _stream.Dispose();
        GC.SuppressFinalize(this);
    }
}

public sealed record WavData(short[] Samples, int Rate)
{
    public double DurationSeconds => Samples.Length / (double)Rate;
    /// <summary>As 16 kHz mono little-endian bytes.</summary>
    public byte[] Pcm16k => AudioMath.ToBytes(AudioMath.ResampleTo16k(Samples, Rate));
}

public static class WavReader
{
    public static WavData Read(string path)
    {
        using var fs = File.OpenRead(path);
        using var br = new BinaryReader(fs);
        Span<byte> riff = stackalloc byte[4];
        if (br.Read(riff) != 4 || !riff.SequenceEqual("RIFF"u8))
            throw new InvalidDataException("Not a RIFF file: " + path);
        br.ReadUInt32();
        if (br.Read(riff) != 4 || !riff.SequenceEqual("WAVE"u8))
            throw new InvalidDataException("Not a WAVE file: " + path);
        int rate = 0, channels = 1, bits = 16;
        byte[]? data = null;
        while (fs.Position < fs.Length - 1)
        {
            if (br.Read(riff) != 4)
                break;
            var size = br.ReadUInt32();
            if (riff.SequenceEqual("fmt "u8))
            {
                var fmt = br.ReadBytes((int)size);
                channels = BitConverter.ToUInt16(fmt, 2);
                rate = BitConverter.ToInt32(fmt, 4);
                bits = BitConverter.ToUInt16(fmt, 14);
            }
            else if (riff.SequenceEqual("data"u8))
            {
                var take = (int)Math.Min(size, fs.Length - fs.Position);
                data = br.ReadBytes(take);
            }
            else
            {
                fs.Seek(size, SeekOrigin.Current);
            }
            if ((size & 1) == 1)
                fs.Seek(1, SeekOrigin.Current);
        }
        if (data is null)
            throw new InvalidDataException("No data chunk: " + path);
        if (bits != 16)
            throw new InvalidDataException($"Unsupported sample width {bits}: {path}");
        var frames = data.Length / 2 / Math.Max(1, channels);
        var samples = new short[frames];
        for (var i = 0; i < frames; i++)
            samples[i] = BitConverter.ToInt16(data, i * 2 * channels);
        return new WavData(samples, rate);
    }
}
