using System.Diagnostics;
using AiMouseDictation.Core.Hid;
using AiMouseDictation.Core.Platform;
using static AiMouseDictation.Core.Platform.Native;

namespace AiMouseDictation.Core.Mouse;

/// <summary>Keeps one open connection to the mouse (USB dongle or Bluetooth HID), reads every
/// input report on a dedicated thread and sends commands to the mouse. Reconnects by itself.</summary>
public sealed class MouseHub : IDisposable
{
    private readonly object _gate = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Thread? _thread;
    private HidFile? _file;
    private bool _connected;
    private bool _disposed;

    public MouseHub()
    {
        if (OperatingSystem.IsWindows())
            _thread = new Thread(WatchLoop) { IsBackground = true, Name = "AiMouse HID" };
        _thread?.Start();
    }

    public event Action<ReadOnlyMemory<byte>>? ReportReceived;
    /// <summary>Every input report, before any filtering (for the hardware monitor).</summary>
    public event Action<ReadOnlyMemory<byte>>? RawReport;
    public event Action? ConnectionChanged;
    /// <summary>The mouse echoes every command it accepted (0x62–0x65).</summary>
    public event Action<byte>? CommandAck;
    public event Action<byte, byte, byte>? StatusReceived;
    public event Action<ButtonEvent>? ButtonReceived;

    public bool IsConnected => _connected;
    public MouseTransport Transport { get; private set; } = MouseTransport.None;
    public HidDeviceInfo? Device { get; private set; }
    public ushort? BatteryGuess { get; private set; }
    public int? InputBuffers => _file?.InputBuffers;

    public static HidDeviceInfo? FindMouse()
    {
        if (!OperatingSystem.IsWindows())
            return null;
        return HidEnumerator.Enumerate().FirstOrDefault(d =>
            d.VendorId == MouseProtocol.VendorId &&
            (d.ProductId == MouseProtocol.DongleProductId || d.ProductId == MouseProtocol.BluetoothProductId) &&
            d.UsagePage == MouseProtocol.VendorUsagePage);
    }

    private void WatchLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            HidDeviceInfo? info = null;
            try
            {
                info = FindMouse();
            }
            catch (Exception e)
            {
                AppLog.Warn($"HID enumeration failed: {e.Message}");
            }
            if (info is null)
            {
                Thread.Sleep(2000);
                continue;
            }
            HidFile file;
            try
            {
                file = new HidFile(info);
            }
            catch (Exception e)
            {
                AppLog.Warn($"open mouse failed ({e.Message}); retrying");
                Thread.Sleep(2000);
                continue;
            }
            lock (_gate)
            {
                _file = file;
                Device = info;
                Transport = MouseProtocol.TransportFor(info.ProductId);
                _connected = true;
            }
            AppLog.Info($"mouse connected via {Transport} (VID {info.VendorId:X4} PID {info.ProductId:X4}, FW {info.Version}, in {info.InputReportLength} out {info.OutputReportLength}, write {file.CanWrite}, ring {file.InputBuffers})");
            ConnectionChanged?.Invoke();
            try
            {
                while (!_cts.IsCancellationRequested)
                {
                    var rep = file.Read(250);
                    if (rep is null)
                        continue;
                    var memory = new ReadOnlyMemory<byte>(rep);
                    RawReport?.Invoke(memory);
                    if (TryDispatch(memory.Span))
                        ReportReceived?.Invoke(memory);
                }
            }
            catch (Exception e)
            {
                if (!_cts.IsCancellationRequested)
                    AppLog.Info($"mouse disconnected ({e.Message})");
            }
            lock (_gate)
            {
                _file = null;
                _connected = false;
                Device = null;
                Transport = MouseTransport.None;
            }
            file.Dispose();
            if (!_cts.IsCancellationRequested)
                ConnectionChanged?.Invoke();
            Thread.Sleep(1000);
        }
    }

    /// <summary>Handles control frames here (acks, status, buttons). Returns true for audio frames,
    /// which go to <see cref="ReportReceived"/>; everything else is consumed or dropped.</summary>
    private bool TryDispatch(ReadOnlySpan<byte> span)
    {
        switch (MouseProtocol.ClassifyFrame(span))
        {
            case MouseProtocol.FrameKind.Audio:
                return true;
            case MouseProtocol.FrameKind.Status:
                MouseProtocol.TryGetStatus(span, out var b5, out var b6, out var b8);
                BatteryGuess = b5;
                StatusReceived?.Invoke(b5, b6, b8);
                break;
            case MouseProtocol.FrameKind.Ack:
                MouseProtocol.TryGetControlCode(span, out var ack);
                CommandAck?.Invoke(ack);
                break;
            case MouseProtocol.FrameKind.Button:
                MouseProtocol.TryGetControlCode(span, out var code);
                if (MouseProtocol.TryClassify(code, DateTimeOffset.Now, out var ev))
                {
                    AppLog.Info($"button {ev}");
                    ButtonReceived?.Invoke(ev);
                }
                break;
        }
        return false;
    }

    /// <summary>Sends a command report to the mouse. False when no writable mouse is connected. A command that is
    /// sent over and over (keeping the microphone open) is not written to the log every time.</summary>
    public bool TrySendCommand(byte op, bool log = true)
    {
        HidFile? file;
        int len;
        lock (_gate)
        {
            file = _file;
            len = Device?.OutputReportLength ?? 33;
        }
        if (file is null || !file.CanWrite)
            return false;
        try
        {
            var ok = file.Write(MouseProtocol.BuildCommand(op, len));
            if (log)
                AppLog.Info($"command 0x{op:X2} -> {(ok ? "sent" : "failed")}");
            return ok;
        }
        catch (Exception e)
        {
            AppLog.Warn($"command 0x{op:X2} failed: {e.Message}");
            return false;
        }
    }

    public async Task<bool> SendCommandAsync(byte op, CancellationToken ct = default)
    {
        var ok = TrySendCommand(op);
        await Task.Delay(50, ct);          // the mouse wants ~50 ms between commands
        return ok;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _cts.Cancel();
        lock (_gate)
        {
            try { _file?.Dispose(); } catch { }
            _file = null;
        }
        _thread?.Join(3000);
        _cts.Dispose();
    }
}
