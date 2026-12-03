using System.Runtime.InteropServices;
using AiMouseDictation.Core.Mouse;
using AiMouseDictation.Core.Platform;
using AiMouseDictation.Core.Storage;
using NAudio.CoreAudioApi;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.Core.Audio;

public enum MouseMicState { Off, NoMouse, NoCable, On, Paused, Failed }

/// <summary>
/// «The mouse is a microphone»: the microphone of the mouse stays open, and its sound is played into a virtual audio
/// cable, where other programs record it as from an ordinary microphone (the browser, the desktop chat). A dictation
/// goes on working as before — the button is held, the words are transcribed; while that lasts the cable gets silence,
/// so the same words are not dictated and heard by another program at once.
/// </summary>
public sealed class MouseMicrophoneBridge : IDisposable
{
    /// <summary>Without a movement of the mouse or a key for this long the microphone closes (the battery of the mouse);
    /// the first movement opens it again.</summary>
    public static readonly TimeSpan IdlePause = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan TickEvery = TimeSpan.FromMilliseconds(150);
    /// <summary>Without an audio frame for this long the command to open the microphone goes out again.</summary>
    public static readonly TimeSpan ReopenAfter = TimeSpan.FromMilliseconds(700);
    private const int ScratchSamples = 256;

    private readonly MouseHub _hub;
    private readonly SettingsStore _settings;
    private readonly Func<bool>? _dictationActive;
    private readonly short[] _scratch = new short[ScratchSamples];
    private Timer? _timer;
    private CableWriter? _writer;
    private VirtualCable? _cable;
    private string? _writerCable;
    private MouseMicState _state = MouseMicState.Off;
    private volatile bool _running;
    private volatile bool _muted;
    private bool _wasEnabled;
    private int _inside;
    private int _disposed;
    private long _lastFrameAt;
    private long _lastOpenAt;
    private long _lastLookupAt;
    private long _rearms;
    private string? _failure;

    public MouseMicrophoneBridge(MouseHub hub, SettingsStore settings, Func<bool>? dictationActive = null)
    {
        _hub = hub;
        _settings = settings;
        _dictationActive = dictationActive;
    }

    public MouseMicState State => _state;
    public VirtualCable? Cable => _cable;
    /// <summary>Level of the last audio frame from the mouse, 0..1 (the meter of the settings page).</summary>
    public volatile float Level;
    /// <summary>Audio frames received since the microphone was opened.</summary>
    public long FramesIn { get; private set; }
    public long Underruns => _writer?.Underruns ?? 0;
    public long DroppedBytes => _writer?.DroppedBytes ?? 0;

    /// <summary>The state, the cable or the level source changed (on a worker thread).</summary>
    public event Action? Changed;

    public bool Enabled => _settings.Value.MouseMicForApps;

    /// <summary>Starts watching; the microphone itself opens when the setting, the mouse and a cable allow it.</summary>
    public void Start()
    {
        _timer ??= new Timer(_ => TickNow(), null, TickEvery, TickEvery);
        TickNow();
    }

    /// <summary>Switches the mode and saves the setting. The microphone follows at the next tick (at once).</summary>
    public void SetEnabled(bool enabled)
    {
        _settings.Update(s => s.MouseMicForApps = enabled, save: true, nameof(AppSettings.MouseMicForApps));
        TickNow();
    }

    /// <summary>Looks for a cable again at once (after the virtual microphone was installed).</summary>
    public void Refresh()
    {
        _cable = null;
        _lastLookupAt = 0;
        TickNow();
    }

    private void TickNow()
    {
        if (Volatile.Read(ref _disposed) != 0 || Interlocked.Exchange(ref _inside, 1) == 1)
            return;
        try
        {
            var settings = _settings.Value;
            var now = Environment.TickCount64;
            var connected = _hub.IsConnected;
            var idle = settings.MouseMicForAppsPauseIdle && UserActivity.IdleMilliseconds() >= IdlePause.TotalMilliseconds;
            var dictating = _dictationActive?.Invoke() == true;

            VirtualCable? cable = null;
            if (settings.MouseMicForApps && connected && !idle)
            {
                // A missing cable is looked for every few seconds (it may be installed or appear after a restart of the
                // sound system), a present one is checked half a minute apart (VB-CABLE may be installed next to Steam's).
                if (_cable is null ? now - _lastLookupAt >= 4000 : now - _lastLookupAt >= 30000)
                {
                    _lastLookupAt = now;
                    var found = AudioEndpoints.FindCable();
                    if (found?.Capture.Id != _cable?.Capture.Id)
                        AppLog.Info($"mouse microphone: virtual cable {(found is null ? "not found" : found.Kind + " -> " + found.Capture.Name)}");
                    _cable = found;
                }
                cable = _cable;
            }
            var wanted = settings.MouseMicForApps && connected && !idle && cable is not null;
            _muted = dictating;

            if (wanted && (!_running || cable!.Capture.Id != _writerCable))
                StartStreaming(cable!);
            else if (!wanted && _running)
            {
                // A dictation is using the stream of the mouse: the microphone closes after it, not in the middle.
                if (!dictating)
                    StopStreaming();
            }

            // In silence the mouse stops sending a second or three after it was opened (it was measured: 1–3 s),
            // and while the program keeps the microphone open the voice button does not start it again by itself — so
            // the command to open is sent again as soon as the frames stop coming, during a dictation as well: that is
            // what keeps the mouse listening. The command in the middle of a stream does no harm (the macOS Jot sends
            // it at the start of every session, the button already streaming).
            if (_running && now - _lastFrameAt > ReopenAfter.TotalMilliseconds && now - _lastOpenAt >= ReopenAfter.TotalMilliseconds)
            {
                _rearms++;
                if (_rearms is 1 or 2 or 3 or 300 or 3000)
                    AppLog.Info($"mouse microphone: no audio for {ReopenAfter.TotalMilliseconds / 1000:0.0} s, opening the mic again ({_rearms})");
                OpenMic(log: false);
            }

            if (settings.MouseMicForApps != _wasEnabled)
            {
                if (_wasEnabled)
                    ReleaseDefault();
                _wasEnabled = settings.MouseMicForApps;
            }

            var state = !settings.MouseMicForApps ? MouseMicState.Off
                : idle && !dictating ? MouseMicState.Paused
                : !connected ? MouseMicState.NoMouse
                : cable is null ? MouseMicState.NoCable
                : MouseMicState.On;
            SetState(state);
        }
        catch (Exception e)
        {
            AppLog.Warn("mouse microphone: " + e.Message);
        }
        finally
        {
            Interlocked.Exchange(ref _inside, 0);
        }
    }

    private void SetState(MouseMicState state)
    {
        if (_state == state)
            return;
        AppLog.Info($"mouse microphone: {state}");
        _state = state;
        Changed?.Invoke();
    }

    private void StartStreaming(VirtualCable cable)
    {
        StopStreaming(sendClose: false);
        _failure = null;
        var writer = new CableWriter(cable.Render.Id);
        writer.Failed += message =>
        {
            _failure = message;
            AppLog.Warn("mouse microphone: the virtual microphone stopped — " + message);
            _cable = null;              // look for it again
            Task.Run(TickNow);
        };
        _writer = writer;
        _writerCable = cable.Capture.Id;
        _rearms = 0;
        FramesIn = 0;
        _lastFrameAt = Environment.TickCount64;
        _hub.ReportReceived += OnReport;
        writer.Start();
        _running = true;
        AppLog.Info($"mouse microphone: open, sound goes to {cable.Capture.Name}");
        OpenMic();
        TakeDefault(cable);
        Changed?.Invoke();
    }

    private void OpenMic(bool log = true)
    {
        _lastOpenAt = Environment.TickCount64;
        if (!_hub.TrySendCommand(MouseProtocol.CmdOpenMic, log))
            AppLog.Warn("mouse microphone: the mouse did not take the command to open the mic");
    }

    private void StopStreaming(bool sendClose = true)
    {
        if (!_running)
            return;
        _running = false;
        _hub.ReportReceived -= OnReport;
        if (sendClose && _hub.IsConnected)
            _hub.TrySendCommand(MouseProtocol.CmdCloseMic);
        var writer = _writer;
        _writer = null;
        _writerCable = null;
        Level = 0;
        try { writer?.Dispose(); }
        catch (Exception e) { AppLog.Warn("mouse microphone: writer stop — " + e.Message); }
        AppLog.Info("mouse microphone: closed");
        Changed?.Invoke();
    }

    private void OnReport(ReadOnlyMemory<byte> report)
    {
        var span = report.Span;
        if (!MouseProtocol.IsAudio(span))
            return;
        var n = AdpcmDecoder.DecodeAudioFrame(span, _scratch);
        if (n == 0)
            return;
        _lastFrameAt = Environment.TickCount64;
        FramesIn++;
        if (_muted)
            return;
        var samples = new ReadOnlySpan<short>(_scratch, 0, n);
        Level = AudioMath.Level(samples);
        _writer?.Push(samples);
    }

    /// <summary>While the mode is on, the virtual microphone is what Windows hands to programs that ask for «the
    /// microphone»; the one that was the default before is remembered.</summary>
    private void TakeDefault(VirtualCable cable)
    {
        try
        {
            if (!_settings.Value.MouseMicForAppsDefault)
                return;
            var current = AudioEndpoints.DefaultId(DataFlow.Capture);
            if (current is null || current == cable.Capture.Id)
                return;
            _settings.Update(s => s.MouseMicPreviousCapture = current, save: true, nameof(AppSettings.MouseMicPreviousCapture));
            AudioEndpoints.SetDefault(cable.Capture.Id);
            AppLog.Info($"mouse microphone: {cable.Capture.Name} is now the default microphone (before: {current})");
        }
        catch (Exception e)
        {
            AppLog.Warn("mouse microphone: could not make the virtual microphone the default — " + e.Message);
        }
    }

    /// <summary>The mode was switched off: the microphone that was the default before gets its place back.</summary>
    private void ReleaseDefault()
    {
        var previous = _settings.Value.MouseMicPreviousCapture;
        if (previous is null)
            return;
        try
        {
            var current = AudioEndpoints.DefaultId(DataFlow.Capture);
            if (current is not null && current != previous && current == _cable?.Capture.Id && AudioEndpoints.Exists(DataFlow.Capture, previous))
            {
                AudioEndpoints.SetDefault(previous);
                AppLog.Info($"mouse microphone: the default microphone is {previous} again");
            }
        }
        catch (Exception e)
        {
            AppLog.Warn("mouse microphone: could not give the default microphone back — " + e.Message);
        }
        finally
        {
            _settings.Update(s => s.MouseMicPreviousCapture = null, save: true, nameof(AppSettings.MouseMicPreviousCapture));
        }
    }

    /// <summary>One line for the tray and the settings page.</summary>
    public string StateText => _state switch
    {
        MouseMicState.On => Cable is { } c ? T("Мышь работает как микрофон для программ — {0}", c.Capture.Name) : T("Мышь работает как микрофон для программ"),
        MouseMicState.NoMouse => T("Микрофон для программ: подключите мышь"),
        MouseMicState.NoCable => T("Микрофон для программ: виртуальный микрофон не установлен"),
        MouseMicState.Paused => T("Микрофон для программ приостановлен — компьютер не используется"),
        MouseMicState.Failed => T("Микрофон для программ: ошибка — {0}", _failure ?? "?"),
        _ => T("Микрофон для программ выключен"),
    };

    /// <summary>A few words for the cell of the quick menu and the tray item.</summary>
    public string ShortText => _state switch
    {
        MouseMicState.On => T("вкл."),
        MouseMicState.NoMouse => T("подключите мышь"),
        MouseMicState.NoCable => T("не установлен"),
        MouseMicState.Paused => T("пауза"),
        MouseMicState.Failed => T("ошибка"),
        _ => T("выкл."),
    };

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        _timer?.Dispose();
        _timer = null;
        for (var i = 0; i < 20 && Volatile.Read(ref _inside) == 1; i++)
            Thread.Sleep(50);
        StopStreaming();
        if (_wasEnabled)
            ReleaseDefault();
    }
}
