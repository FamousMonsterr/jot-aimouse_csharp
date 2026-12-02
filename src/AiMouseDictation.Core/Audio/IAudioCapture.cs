using AiMouseDictation.Core.Sessions;
using AiMouseDictation.Core.Mouse;
using AiMouseDictation.Core.Platform;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.Core.Audio;

public sealed class CaptureException(FailureKind kind, string message, Exception? inner = null)
    : Exception(inner?.Message ?? message, inner)
{
    public FailureKind Kind { get; } = kind;
}

public sealed record CaptureResult(long FramesWritten, float PeakLevel, bool PeakTrustworthy);

/// <summary>An audio source for one dictation session: the mouse microphone or the computer microphone.</summary>
public interface IAudioCapture : IAsyncDisposable
{
    /// <summary>Starts delivering audio. Throws <see cref="CaptureException"/> when the source cannot start.</summary>
    Task StartAsync(CancellationToken ct);

    Task<CaptureResult> StopAsync(CancellationToken ct);

    /// <summary>The session became hands-free after it started: keep the audio coming without the button.</summary>
    Task LockAsync(CancellationToken ct) => Task.CompletedTask;

    /// <summary>16 kHz mono Int16 little-endian.</summary>
    event Action<ReadOnlyMemory<byte>>? Pcm;
    event Action<float>? Level;
    /// <summary>The input device changed while recording (recording continues in the same file).</summary>
    event Action<string>? DeviceChanged;
    /// <summary>The capture engine died; whatever was captured so far is kept.</summary>
    event Action<string>? EngineDied;
}

/// <summary>The AiMouse microphone: while the voice key is held the mouse streams audio by itself
/// (report 0xA5, IMA ADPCM); for hands-free dictation the mic is opened with a command.
/// The M108L has no microphone switch — the mic simply works through the button.</summary>
public sealed class MouseAudioCapture(MouseHub hub, bool ledSync, bool openMic) : IAudioCapture
{
    private const int ScratchSamples = 256;
    private readonly short[] _scratch = new short[ScratchSamples];
    private float _peak;
    private long _frames;
    private bool _stopped;
    private bool _micOpen;

    public event Action<ReadOnlyMemory<byte>>? Pcm;
    public event Action<float>? Level;
    public event Action<string>? DeviceChanged;
    public event Action<string>? EngineDied;

    public long Frames => _frames;

    public async Task StartAsync(CancellationToken ct)
    {
        if (!hub.IsConnected)
            throw new CaptureException(FailureKind.NoAudio, T("Мышь не подключена"));
        hub.ReportReceived += OnReport;
        hub.ConnectionChanged += OnConnectionChanged;
        if (openMic)
        {
            _micOpen = await hub.SendCommandAsync(MouseProtocol.CmdOpenMic, ct);
            if (!_micOpen)
            {
                hub.ReportReceived -= OnReport;
                hub.ConnectionChanged -= OnConnectionChanged;
                throw new CaptureException(FailureKind.Audio, T("Мышь не приняла команду «открыть микрофон»"));
            }
        }
        if (ledSync && hub.IsConnected)
            await hub.SendCommandAsync(MouseProtocol.CmdLedOn, ct);
        _stopped = false;
    }

    private void OnConnectionChanged()
    {
        if (_stopped || hub.IsConnected)
            return;
        EngineDied?.Invoke(T("Мышь отключилась"));
    }

    private void OnReport(ReadOnlyMemory<byte> report)
    {
        if (_stopped)
            return;
        var span = report.Span;
        if (!MouseProtocol.IsAudio(span))
            return;
        var n = AdpcmDecoder.DecodeAudioFrame(span, _scratch);
        if (n == 0)
            return;
        var samples = _scratch.AsSpan(0, n);
        var level = AudioMath.Level(samples);
        if (level > _peak)
            _peak = level;
        var bytes = AudioMath.ToBytes(samples);
        _frames += n;
        Pcm?.Invoke(bytes);
        Level?.Invoke(level);
    }

    /// <summary>Opens the mouse microphone if it is not open yet (the button alone only streams while held).</summary>
    public async Task LockAsync(CancellationToken ct)
    {
        if (_micOpen || _stopped)
            return;
        _micOpen = await hub.SendCommandAsync(MouseProtocol.CmdOpenMic, ct);
        AppLog.Info(_micOpen ? "mic opened for hands-free" : "mic open command failed");
    }

    public async Task<CaptureResult> StopAsync(CancellationToken ct)
    {
        // Keep frames arriving during the settle window (Jot drops them; that loses the tail).
        if (_micOpen)
            await hub.SendCommandAsync(MouseProtocol.CmdCloseMic, ct);
        if (ledSync)
            await hub.SendCommandAsync(MouseProtocol.CmdLedOff, ct);
        await Task.Delay(120, ct);
        _stopped = true;
        hub.ReportReceived -= OnReport;
        hub.ConnectionChanged -= OnConnectionChanged;
        return new CaptureResult(_frames, _peak, PeakTrustworthy: true);
    }

    public ValueTask DisposeAsync()
    {
        _stopped = true;
        hub.ReportReceived -= OnReport;
        hub.ConnectionChanged -= OnConnectionChanged;
        return ValueTask.CompletedTask;
    }
}
