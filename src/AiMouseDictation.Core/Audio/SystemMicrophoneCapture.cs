using AiMouseDictation.Core.Sessions;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.Core.Audio;

/// <summary>The computer's microphone over WASAPI (Jot's AudioCaptureEngine): records from the
/// default input device or the one chosen in the tray, converts to 16 kHz mono, and keeps
/// recording in the same session when the default device changes.</summary>
public sealed class SystemMicrophoneCapture : IAudioCapture
{
    private readonly string? _deviceId;
    private WasapiCapture? _capture;
    private readonly LinearResampler _resampler = new();
    private float _peak;
    private long _frames;
    private volatile bool _stopped;

    public event Action<ReadOnlyMemory<byte>>? Pcm;
    public event Action<float>? Level;
    public event Action<string>? DeviceChanged;
    public event Action<string>? EngineDied;

    public SystemMicrophoneCapture(string? deviceId)
    {
        _deviceId = deviceId;
    }

    public sealed record DeviceInfo(string Id, string Name, bool IsDefault);

    public static List<DeviceInfo> ListDevices()
    {
        if (!OperatingSystem.IsWindows())
            return [];
        using var enumerator = new MMDeviceEnumerator();
        string defaultId;
        using (var defaultDevice = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console))
            defaultId = defaultDevice.ID;
        var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
        var list = new List<DeviceInfo>();
        for (var i = 0; i < devices.Count; i++)
        {
            using var device = devices[i];
            list.Add(new DeviceInfo(device.ID, device.FriendlyName, device.ID == defaultId));
        }
        return list;
    }

    public Task StartAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows())
            throw new CaptureException(FailureKind.NoMicrophone, T("Микрофон компьютера доступен только в Windows"));
        MMDevice target;
        try
        {
            var enumerator = new MMDeviceEnumerator();
            target = _deviceId is not null && DeviceExists(enumerator, _deviceId)
                ? enumerator.GetDevice(_deviceId)
                : enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
        }
        catch (Exception e)
        {
            throw new CaptureException(FailureKind.NoMicrophone, T("Микрофон не найден — подключите его или выберите другой в настройках"), e);
        }
        try
        {
            _capture = new WasapiCapture(target);
            _capture.DataAvailable += OnData;
            _capture.RecordingStopped += (_, args) =>
            {
                if (!_stopped)
                    EngineDied?.Invoke(args.Exception is null ? T("Микрофон отключился") : T("Микрофон отключился (") + args.Exception.Message + ")");
            };
            _stopped = false;
            _capture.StartRecording();
        }
        catch (Exception e)
        {
            throw new CaptureException(FailureKind.Audio, T("Микрофон не запустился — попробуйте ещё раз"), e);
        }
        return Task.CompletedTask;
    }

    private static bool DeviceExists(MMDeviceEnumerator enumerator, string id)
    {
        try
        {
            var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
            for (var i = 0; i < devices.Count; i++)
            {
                using var device = devices[i];
                if (device.ID == id)
                    return true;
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        if (_stopped || _capture is null)
            return;
        var format = _capture.WaveFormat;
        var bytes = e.Buffer.AsSpan(0, e.BytesRecorded);
        var mono = ToMono(bytes, format);
        var samples = _resampler.Resample(mono, format.SampleRate, AudioMath.CaptureSampleRate);
        if (samples.Length == 0)
            return;
        var level = AudioMath.Level(samples);
        if (level > _peak)
            _peak = level;
        _frames += samples.Length;
        Pcm?.Invoke(AudioMath.ToBytes(samples));
        Level?.Invoke(level);
    }

    /// <summary>Any WASAPI mix format → mono floats (channel 0..n averaged).</summary>
    private static float[] ToMono(ReadOnlySpan<byte> bytes, WaveFormat format)
    {
        var channels = Math.Max(1, format.Channels);
        int frames;
        float[] mono;
        switch (format.Encoding)
        {
            case WaveFormatEncoding.IeeeFloat:
                frames = bytes.Length / (4 * channels);
                mono = new float[frames];
                for (var i = 0; i < frames; i++)
                {
                    float sum = 0;
                    for (var c = 0; c < channels; c++)
                        sum += BitConverter.ToSingle(bytes.Slice((i * channels + c) * 4, 4));
                    mono[i] = Math.Clamp(sum / channels, -1f, 1f);
                }
                break;
            case WaveFormatEncoding.Pcm when format.BitsPerSample == 16:
                frames = bytes.Length / (2 * channels);
                mono = new float[frames];
                for (var i = 0; i < frames; i++)
                {
                    float sum = 0;
                    for (var c = 0; c < channels; c++)
                        sum += BitConverter.ToInt16(bytes.Slice((i * channels + c) * 2, 2)) / 32768f;
                    mono[i] = Math.Clamp(sum / channels, -1f, 1f);
                }
                break;
            case WaveFormatEncoding.Pcm when format.BitsPerSample == 24:
                frames = bytes.Length / (3 * channels);
                mono = new float[frames];
                for (var i = 0; i < frames; i++)
                {
                    float sum = 0;
                    for (var c = 0; c < channels; c++)
                    {
                        var o = (i * channels + c) * 3;
                        var value = bytes[o] | bytes[o + 1] << 8 | (sbyte)bytes[o + 2] << 16;
                        sum += value / 8388608f;
                    }
                    mono[i] = Math.Clamp(sum / channels, -1f, 1f);
                }
                break;
            case WaveFormatEncoding.Pcm when format.BitsPerSample == 32:
                frames = bytes.Length / (4 * channels);
                mono = new float[frames];
                for (var i = 0; i < frames; i++)
                {
                    float sum = 0;
                    for (var c = 0; c < channels; c++)
                        sum += BitConverter.ToInt32(bytes.Slice((i * channels + c) * 4, 4)) / 2147483648f;
                    mono[i] = Math.Clamp(sum / channels, -1f, 1f);
                }
                break;
            default:
                return [];
        }
        return mono;
    }

    public async Task<CaptureResult> StopAsync(CancellationToken ct)
    {
        _stopped = true;
        var capture = _capture;
        _capture = null;
        if (capture is not null)
        {
            try
            {
                capture.StopRecording();
                // WasapiCapture finalizes on a worker thread; give it a moment so the device is released before the next session.
                for (var i = 0; i < 20 && capture.CaptureState != CaptureState.Stopped; i++)
                    await Task.Delay(10, ct);
                capture.DataAvailable -= OnData;
                capture.Dispose();
            }
            catch (Exception e)
            {
                AppLog.Warn($"microphone stop: {e.Message}");
            }
        }
        return new CaptureResult(_frames, _peak, PeakTrustworthy: true);
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None);
    }

    /// <summary>Notifies about default-device changes while a session is running (recording continues).</summary>
    public sealed class DefaultDeviceWatcher : IMMNotificationClient, IDisposable
    {
        private readonly MMDeviceEnumerator _enumerator = new();
        private string? _lastDefault;
        public event Action<string>? DefaultChanged;

        public DefaultDeviceWatcher()
        {
            _lastDefault = SafeDefault();
            _enumerator.RegisterEndpointNotificationCallback(this);
        }

        private string? SafeDefault()
        {
            try
            {
                using var device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
                return device.ID;
            }
            catch
            {
                return null;
            }
        }

        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
        {
            if (flow != DataFlow.Capture || role != Role.Console)
                return;
            if (defaultDeviceId == _lastDefault)
                return;
            _lastDefault = defaultDeviceId;
            string name = T("другой микрофон");
            try
            {
                using var device = _enumerator.GetDevice(defaultDeviceId);
                name = device.FriendlyName;
            }
            catch { }
            DefaultChanged?.Invoke(name);
        }

        public void OnDeviceAdded(string deviceId) { }
        public void OnDeviceRemoved(string deviceId) { }
        public void OnDeviceStateChanged(string deviceId, DeviceState newState) { }
        public void OnPropertyValueChanged(string deviceId, PropertyKey key) { }

        public void Dispose()
        {
            try { _enumerator.UnregisterEndpointNotificationCallback(this); } catch { }
            _enumerator.Dispose();
        }
    }
}

/// <summary>Streaming linear resampler: input samples wait in a small FIFO until an output sample
/// can be interpolated, so consecutive buffers join seamlessly.</summary>
public sealed class LinearResampler
{
    private readonly List<float> _buffer = [];
    private double _position;        // fractional index (in FIFO samples) of the next output sample

    public short[] Resample(ReadOnlySpan<float> input, int inputRate, int outputRate)
    {
        if (inputRate == outputRate)
        {
            var direct = new short[input.Length];
            for (var i = 0; i < input.Length; i++)
                direct[i] = (short)Math.Clamp(Math.Round(input[i] * 32767), -32768, 32767);
            return direct;
        }
        foreach (var sample in input)
            _buffer.Add(sample);
        var ratio = (double)inputRate / outputRate;
        var count = _buffer.Count >= 2 ? (int)Math.Floor((_buffer.Count - 1 - _position) / ratio) + 1 : 0;
        if (count <= 0)
            return [];
        var output = new short[count];
        for (var o = 0; o < count; o++)
        {
            var index = _position + o * ratio;
            var i0 = (int)Math.Floor(index);
            var frac = index - i0;
            var a = _buffer[Math.Min(i0, _buffer.Count - 1)];
            var b = _buffer[Math.Min(i0 + 1, _buffer.Count - 1)];
            output[o] = (short)Math.Clamp(Math.Round((a + (b - a) * frac) * 32767), -32768, 32767);
        }
        _position += count * ratio;
        var consumed = (int)Math.Floor(_position);
        if (consumed > 0)
        {
            _buffer.RemoveRange(0, Math.Min(consumed, _buffer.Count));
            _position -= consumed;
        }
        return output;
    }
}
