using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace AiMouseDictation.Core.Audio;

/// <summary>An audio endpoint as the user sees it in the sound settings.</summary>
public sealed record AudioEndpoint(string Id, string Name);

/// <summary>A virtual audio cable: what a program plays into <see cref="Render"/> comes out of <see cref="Capture"/>,
/// where other programs record it as from an ordinary microphone.</summary>
public sealed record VirtualCable(string Kind, AudioEndpoint Render, AudioEndpoint Capture)
{
    /// <summary>VB-Audio's VB-CABLE — the cable this app installs itself (its package ships inside the program).</summary>
    public const string VbCable = "VB-CABLE";
    /// <summary>The cable Steam installs for Remote Play; it is used when it is already there.</summary>
    public const string SteamCable = "Steam Streaming Microphone";

    public bool IsVbCable => Kind == VbCable;
    /// <summary>What the microphone is called in the programs that record it.</summary>
    public string MicrophoneName => Capture.Name;
}

/// <summary>The audio endpoints of Windows and the virtual cables among them.</summary>
public static class AudioEndpoints
{
    private static readonly Regex VbInput = new(@"cable[^(]*\binput\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex VbOutput = new(@"cable[^(]*\boutput\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex VbStem = new(@"^(.*?cable[^(]*?)\s*(?:input|output)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>The endpoints that work now, in the order of the sound settings.</summary>
    public static List<AudioEndpoint> List(DataFlow flow)
    {
        if (!OperatingSystem.IsWindows())
            return [];
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var devices = enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active);
            var list = new List<AudioEndpoint>();
            for (var i = 0; i < devices.Count; i++)
            {
                using var device = devices[i];
                list.Add(new AudioEndpoint(device.ID, device.FriendlyName));
            }
            return list;
        }
        catch (Exception e)
        {
            AppLog.Warn($"audio endpoints ({flow}): {e.Message}");
            return [];
        }
    }

    /// <summary>The default endpoint of a direction, or null when Windows names none.</summary>
    public static string? DefaultId(DataFlow flow)
    {
        if (!OperatingSystem.IsWindows())
            return null;
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(flow, Role.Console);
            return device.ID;
        }
        catch
        {
            return null;
        }
    }

    public static bool Exists(DataFlow flow, string id) => List(flow).Any(e => e.Id == id);

    /// <summary>Makes an endpoint the Windows default (console, multimedia and communications).</summary>
    public static void SetDefault(string id) => DefaultAudioDevice.SetDefaultEndpoint(id);

    /// <summary>The cable the mouse microphone goes into: VB-CABLE when it is installed, else another virtual cable that
    /// is already on the computer (Steam's).</summary>
    public static VirtualCable? FindCable() => Pair(List(DataFlow.Render), List(DataFlow.Capture)).FirstOrDefault();

    /// <summary>Finds the virtual cables among the endpoints. VB-Audio's are named by what they are —
    /// «CABLE Input (VB-Audio Virtual Cable)» plays into «CABLE Output (VB-Audio Virtual Cable)»; the same cable of
    /// Steam carries one name in both directions («Динамики (Steam Streaming Microphone)» → «Микрофон (…)»). VB-CABLE
    /// comes first.</summary>
    public static List<VirtualCable> Pair(IReadOnlyList<AudioEndpoint> render, IReadOnlyList<AudioEndpoint> capture)
    {
        var found = new List<VirtualCable>();
        foreach (var input in render)
        {
            if (!VbInput.IsMatch(input.Name))
                continue;
            var stem = Stem(input.Name);
            var output = capture.FirstOrDefault(c => VbOutput.IsMatch(c.Name) && Stem(c.Name) == stem);
            if (output is not null)
                found.Add(new VirtualCable(stem == "cable" ? VirtualCable.VbCable : stem.ToUpperInvariant(), input, output));
        }
        var steamRender = render.FirstOrDefault(r => r.Name.Contains(VirtualCable.SteamCable, StringComparison.OrdinalIgnoreCase));
        var steamCapture = capture.FirstOrDefault(c => c.Name.Contains(VirtualCable.SteamCable, StringComparison.OrdinalIgnoreCase));
        if (steamRender is not null && steamCapture is not null)
            found.Add(new VirtualCable(VirtualCable.SteamCable, steamRender, steamCapture));
        return found
            .OrderBy(c => c.Kind == VirtualCable.VbCable ? 0 : c.Kind == VirtualCable.SteamCable ? 2 : 1)
            .ThenBy(c => c.Kind, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>«CABLE Input (VB-Audio Virtual Cable)» and «CABLE Output (…)» both give «cable»; VB-CABLE A gives «vb-cable a».</summary>
    private static string Stem(string name)
    {
        var match = VbStem.Match(name);
        if (!match.Success)
            return name.ToLowerInvariant();
        var stem = match.Groups[1].Value.ToLowerInvariant();
        var bracket = stem.LastIndexOf('(');
        return (bracket >= 0 ? stem[(bracket + 1)..] : stem).Trim();
    }
}

/// <summary>Changes the default audio endpoints through IPolicyConfig — the interface Windows itself and every
/// device switcher use; it is not documented, but it has had this shape from Windows 7 to 11.</summary>
public static class DefaultAudioDevice
{
    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string device, out IntPtr format);
        [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string device, [MarshalAs(UnmanagedType.Bool)] bool byDefault, out IntPtr format);
        [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string device);
        [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string device, IntPtr endpointFormat, IntPtr mixFormat);
        [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string device, [MarshalAs(UnmanagedType.Bool)] bool driverPeriod, out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string device, ref long period);
        [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string device, out IntPtr mode);
        [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string device, IntPtr mode);
        [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string device, [MarshalAs(UnmanagedType.Bool)] bool fxStore, ref Guid formatId, uint propertyId, out IntPtr data);
        [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string device, [MarshalAs(UnmanagedType.Bool)] bool fxStore, ref Guid formatId, uint propertyId, IntPtr data);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string device, int role);
        [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string device, [MarshalAs(UnmanagedType.Bool)] bool visible);
    }

    public static void SetDefaultEndpoint(string id)
    {
        if (!OperatingSystem.IsWindows())
            return;
        var type = Type.GetTypeFromCLSID(new Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9"), throwOnError: true)!;
        var policy = (IPolicyConfig)Activator.CreateInstance(type)!;
        try
        {
            foreach (var role in new[] { 0, 1, 2 })      // console, multimedia, communications
                Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, role));
        }
        finally
        {
            Marshal.ReleaseComObject(policy);
        }
    }
}

/// <summary>Bytes in, bytes out, first in first out: a bounded ring that can drop its oldest audio.</summary>
internal sealed class PcmRing
{
    private readonly byte[] _buffer;
    private int _head;          // where the next byte is written
    private int _count;

    public PcmRing(int capacityBytes) => _buffer = new byte[capacityBytes];

    public int Count => _count;
    public int Capacity => _buffer.Length;

    /// <summary>Copies audio in, dropping the oldest audio when there is no room. Returns the bytes dropped.</summary>
    public int Write(ReadOnlySpan<byte> data)
    {
        if (data.Length > _buffer.Length)
            data = data[^_buffer.Length..];        // only the newest fits
        var dropped = Drop(_count + data.Length - _buffer.Length);
        var first = Math.Min(data.Length, _buffer.Length - _head);
        data[..first].CopyTo(_buffer.AsSpan(_head));
        if (data.Length > first)
            data[first..].CopyTo(_buffer);
        _head = (_head + data.Length) % _buffer.Length;
        _count += data.Length;
        return dropped;
    }

    /// <summary>Throws the oldest audio away (nothing when there is less than that). Returns the bytes dropped.</summary>
    public int Drop(int bytes)
    {
        if (bytes <= 0 || _count == 0)
            return 0;
        var dropped = Math.Min(bytes, _count);
        _count -= dropped;
        return dropped;
    }

    /// <summary>Copies out as much as fits; returns the byte count.</summary>
    public int Read(Span<byte> target)
    {
        var take = Math.Min(target.Length, _count);
        if (take == 0)
            return 0;
        var start = (_head - _count + _buffer.Length) % _buffer.Length;
        var first = Math.Min(take, _buffer.Length - start);
        _buffer.AsSpan(start, first).CopyTo(target);
        if (take > first)
            _buffer.AsSpan(0, take - first).CopyTo(target[first..]);
        _count -= take;
        return take;
    }

    public void Clear() => _count = 0;
}

/// <summary>Plays 16 kHz mono PCM into a render endpoint as one endless stream: whatever arrived goes out in order,
/// and where nothing arrived the stream goes on with silence — a microphone never stops. The sound buffer of the
/// endpoint (a tenth of a second) is kept full, so the uneven arrival of the mouse's frames is not heard; the audio
/// engine of Windows converts the rate and the channels (AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM).</summary>
public sealed class CableWriter : IDisposable
{
    private const int Rate = AudioMath.CaptureSampleRate;
    private const int Second = Rate * 2;                     // bytes of one second
    private const int QueueBytes = Second;                   // at most a second between the mouse and the endpoint
    private const int FullBytes = Second / 2;                // more than that waiting: the oldest audio goes
    private const int KeepBytes = Second / 4;                // ... until this much is left
    private const int BufferHundredNs = 1000000;             // a tenth of a second in the endpoint

    private static readonly byte[] Silence = new byte[Second / 10];

    private readonly string _renderId;
    private readonly PcmRing _ring = new(QueueBytes);
    private readonly ManualResetEventSlim _wake = new(false);
    private Thread? _thread;
    private volatile bool _stopping;
    private long _dropped;

    /// <summary>Frames (samples) sent to the endpoint.</summary>
    public long FramesWritten { get; private set; }
    /// <summary>How often the stream had to go on with silence because the mouse had sent nothing for a tenth of a second.</summary>
    public long Underruns { get; private set; }
    /// <summary>Audio that did not fit: the clock of the mouse is not the clock of the sound card.</summary>
    public long DroppedBytes => Interlocked.Read(ref _dropped);

    /// <summary>The endpoint went away or refused the stream.</summary>
    public event Action<string>? Failed;

    public CableWriter(string renderId) => _renderId = renderId;

    /// <summary>16 kHz mono Int16 from any thread; returns at once.</summary>
    public void Push(ReadOnlySpan<short> samples)
    {
        var bytes = AudioMath.ToBytes(samples);
        int dropped;
        lock (_ring)
        {
            dropped = _ring.Write(bytes);
            if (dropped == 0 && _ring.Count > FullBytes)
                dropped = _ring.Drop(_ring.Count - KeepBytes);
        }
        if (dropped > 0)
            Interlocked.Add(ref _dropped, dropped);
        _wake.Set();
    }

    public void Start()
    {
        _stopping = false;
        lock (_ring)
            _ring.Clear();
        _thread = new Thread(Loop) { IsBackground = true, Name = "AiMouse virtual microphone" };
        _thread.Start();
    }

    public void Stop()
    {
        _stopping = true;
        _wake.Set();
        _thread?.Join(3000);
        _thread = null;
    }

    private void Loop()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDevice(_renderId);
            var client = device.AudioClient;
            client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality, BufferHundredNs, 0, new WaveFormat(Rate, 16, 1), Guid.Empty);
            var render = client.AudioRenderClient;
            var bufferFrames = client.BufferSize;
            var chunk = new byte[bufferFrames * 2];
            // A little audio in hand before the stream starts, so it does not begin with a gap; the delay of the
            // microphone is this and the buffer of the endpoint together — about a fifth of a second.
            var preRoll = Stopwatch.StartNew();
            while (!_stopping && preRoll.ElapsedMilliseconds < 150)
            {
                lock (_ring)
                {
                    if (_ring.Count >= Second / 16)
                        break;
                }
                Thread.Sleep(2);
            }
            client.Start();
            var underrunning = false;
            while (!_stopping)
            {
                var free = bufferFrames - client.CurrentPadding;
                if (free > 0)
                {
                    var frames = Math.Min(free, chunk.Length / 2);
                    int got;
                    lock (_ring)
                        got = _ring.Read(chunk.AsSpan(0, frames * 2));
                    var target = render.GetBuffer(frames);
                    if (got > 0)
                    {
                        Marshal.Copy(chunk, 0, target, got);
                        underrunning = false;
                    }
                    if (got < frames * 2)
                    {
                        Marshal.Copy(Silence, 0, target + got, frames * 2 - got);
                        if (got == 0 && !underrunning)
                        {
                            Underruns++;
                            underrunning = true;
                        }
                    }
                    render.ReleaseBuffer(frames, AudioClientBufferFlags.None);
                    FramesWritten += frames;
                }
                if (_wake.Wait(5))
                    _wake.Reset();
            }
            client.Stop();
        }
        catch (Exception e)
        {
            if (!_stopping)
                Failed?.Invoke(e.Message);
        }
    }

    public void Dispose()
    {
        Stop();
        _wake.Dispose();
    }
}
