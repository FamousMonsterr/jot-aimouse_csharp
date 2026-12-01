using System.ComponentModel;
using System.Runtime.InteropServices;
using static AiMouseDictation.Core.Platform.Native;

namespace AiMouseDictation.Core.Hid;

/// <summary>Overlapped reads and writes on an open handle whose other end may stay silent for minutes.
/// With FILE_FLAG_OVERLAPPED the kernel keeps writing into the buffer and the OVERLAPPED structure after
/// ReadFile/WriteFile return, so neither may live in the moving part of the managed heap: the buffers are
/// pinned for the lifetime of this object and the structures sit in unmanaged memory.</summary>
public sealed class OverlappedIo : IDisposable
{
    private const int WriteTimeoutMs = 2000;
    private const int CancelGraceMs = 5000;
    private const int SliceMs = 250;
    private readonly nint _handle;
    private readonly object _readGate = new(), _writeGate = new();
    private readonly byte[]? _readBuffer, _writeBuffer;
    private readonly nint _readOverlapped, _writeOverlapped;
    private readonly nint _readEvent, _writeEvent;
    private bool _readPending, _writePending;      // a cancelled request the driver has not confirmed yet
    private volatile bool _disposed;

    /// <param name="readLength">Longest input report, or 0 when the handle is never read.</param>
    /// <param name="writeLength">Longest output report, or 0 when the handle is never written.</param>
    public OverlappedIo(nint handle, int readLength, int writeLength)
    {
        _handle = handle;
        if (readLength > 0)
        {
            _readBuffer = GC.AllocateArray<byte>(readLength, pinned: true);
            _readOverlapped = Marshal.AllocHGlobal(Marshal.SizeOf<OVERLAPPED>());
            _readEvent = CreateEventW(0, true, false, null);
        }
        if (writeLength > 0)
        {
            _writeBuffer = GC.AllocateArray<byte>(writeLength, pinned: true);
            _writeOverlapped = Marshal.AllocHGlobal(Marshal.SizeOf<OVERLAPPED>());
            _writeEvent = CreateEventW(0, true, false, null);
        }
    }

    /// <summary>One input report, or null when nothing arrived within the timeout.</summary>
    public byte[]? Read(int timeoutMs)
    {
        var buffer = _readBuffer ?? throw new InvalidOperationException("The handle is not opened for reads.");
        lock (_readGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            AwaitReleased(ref _readPending, _readEvent);
            Marshal.StructureToPtr(new OVERLAPPED { hEvent = _readEvent }, _readOverlapped, false);
            ResetEvent(_readEvent);
            if (!ReadFile(_handle, buffer, (uint)buffer.Length, out _, _readOverlapped))
            {
                var err = Marshal.GetLastWin32Error();
                if (err != ERROR_IO_PENDING)
                    throw new Win32Exception(err, "ReadFile");
                var deadline = Environment.TickCount64 + Math.Clamp(timeoutMs, 1, 60_000);
                uint wait;
                while ((wait = WaitForSingleObject(_readEvent, Slice(deadline))) == WAIT_TIMEOUT)
                {
                    if (_disposed || Environment.TickCount64 >= deadline)
                    {
                        CancelAndRelease(ref _readPending, _readEvent, _readOverlapped);
                        return null;
                    }
                }
                if (wait != WAIT_OBJECT_0)
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "WaitForSingleObject(read)");
            }
            if (!GetOverlappedResult(_handle, _readOverlapped, out var done, false))
            {
                var err = Marshal.GetLastWin32Error();
                if (err == ERROR_OPERATION_ABORTED) return null;
                throw new Win32Exception(err, "GetOverlappedResult(read)");
            }
            return buffer.AsSpan(0, (int)done).ToArray();      // the pinned buffer is reused by the next read
        }
    }

    /// <summary>Writes one report. False when it did not complete in time.</summary>
    public bool Write(ReadOnlySpan<byte> report)
    {
        var buffer = _writeBuffer;
        if (buffer is null || report.IsEmpty || report.Length > buffer.Length)
            return false;
        lock (_writeGate)
        {
            if (_disposed)
                return false;
            AwaitReleased(ref _writePending, _writeEvent);
            report.CopyTo(buffer);
            Marshal.StructureToPtr(new OVERLAPPED { hEvent = _writeEvent }, _writeOverlapped, false);
            ResetEvent(_writeEvent);
            if (!WriteFile(_handle, buffer, (uint)report.Length, out _, _writeOverlapped))
            {
                var err = Marshal.GetLastWin32Error();
                if (err != ERROR_IO_PENDING)
                    return false;
                var deadline = Environment.TickCount64 + WriteTimeoutMs;
                uint wait;
                while ((wait = WaitForSingleObject(_writeEvent, Slice(deadline))) == WAIT_TIMEOUT)
                {
                    if (_disposed || Environment.TickCount64 >= deadline)
                    {
                        CancelAndRelease(ref _writePending, _writeEvent, _writeOverlapped);
                        return false;
                    }
                }
                if (wait != WAIT_OBJECT_0)
                    return false;
            }
            return GetOverlappedResult(_handle, _writeOverlapped, out _, false);
        }
    }

    /// <summary>Wakes up at least every quarter second so a disposed or timed-out request is noticed.</summary>
    private static uint Slice(long deadline) => (uint)Math.Clamp(deadline - Environment.TickCount64, 1, SliceMs);

    /// <summary>Cancels the request and, when the driver still holds it, remembers that until it is confirmed.</summary>
    private void CancelAndRelease(ref bool pending, nint evt, nint overlapped)
    {
        pending = true;
        CancelIoEx(_handle, overlapped);
        if (WaitForSingleObject(evt, CancelGraceMs) == WAIT_OBJECT_0)
            pending = false;
    }

    /// <summary>Never hands the buffer or the structure to a new request while the kernel may still use them.</summary>
    private void AwaitReleased(ref bool pending, nint evt)
    {
        if (pending && WaitForSingleObject(evt, CancelGraceMs) != WAIT_OBJECT_0)
            throw new IOException("The device has not released the previous request.");
        pending = false;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        CancelIoExAll(_handle, 0);                  // ends a read parked in its timeout wait
        lock (_readGate) lock (_writeGate)          // calls in flight finish first, then free what they used
        {
            if (_readOverlapped != 0) Marshal.FreeHGlobal(_readOverlapped);
            if (_writeOverlapped != 0) Marshal.FreeHGlobal(_writeOverlapped);
            if (_readEvent != 0) CloseHandle(_readEvent);
            if (_writeEvent != 0) CloseHandle(_writeEvent);
        }
    }
}
