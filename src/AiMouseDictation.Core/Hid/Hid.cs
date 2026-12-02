using System.ComponentModel;
using System.Runtime.InteropServices;
using static AiMouseDictation.Core.Platform.Native;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.Core.Hid;

public sealed record HidDeviceInfo(
    string Path, ushort VendorId, ushort ProductId, ushort Version,
    ushort UsagePage, ushort Usage, ushort InputReportLength, ushort OutputReportLength);

/// <summary>Enumerates HID interfaces present in the system (SetupAPI + hid.dll).</summary>
public static class HidEnumerator
{
    public static List<HidDeviceInfo> Enumerate()
    {
        HidD_GetHidGuid(out var guid);
        var set = SetupDiGetClassDevsW(ref guid, null, 0, DIGCF_PRESENTONLY | DIGCF_DEVICEINTERFACE);
        if (set == INVALID_HANDLE)
            return [];
        var list = new List<HidDeviceInfo>();
        try
        {
            for (uint i = 0; ; i++)
            {
                var data = new SP_DEVICE_INTERFACE_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
                if (!SetupDiEnumDeviceInterfaces(set, 0, ref guid, i, ref data))
                    break;
                var path = GetPath(set, ref data);
                if (path is null)
                    continue;
                var h = CreateFileW(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, 0, OPEN_EXISTING, 0, 0);
                if (h == INVALID_HANDLE)
                    continue;
                try
                {
                    var attrs = new HIDD_ATTRIBUTES { Size = (uint)Marshal.SizeOf<HIDD_ATTRIBUTES>() };
                    if (!HidD_GetAttributes(h, ref attrs))
                        continue;
                    ushort usagePage = 0, usage = 0, inputLen = 0, outputLen = 0;
                    if (HidD_GetPreparsedData(h, out var preparsed))
                    {
                        try
                        {
                            var caps = new HIDP_CAPS();
                            if (HidP_GetCaps(preparsed, ref caps) == HIDP_STATUS_SUCCESS)
                            {
                                usagePage = caps.UsagePage;
                                usage = caps.Usage;
                                inputLen = caps.InputReportByteLength;
                                outputLen = caps.OutputReportByteLength;
                            }
                        }
                        finally
                        {
                            HidD_FreePreparsedData(preparsed);
                        }
                    }
                    list.Add(new HidDeviceInfo(path, attrs.VendorID, attrs.ProductID, attrs.VersionNumber, usagePage, usage, inputLen, outputLen));
                }
                finally
                {
                    CloseHandle(h);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
        return list;
    }

    private static string? GetPath(nint set, ref SP_DEVICE_INTERFACE_DATA data)
    {
        SetupDiGetDeviceInterfaceDetailW(set, ref data, 0, 0, out var required, 0);
        if (required == 0)
            return null;
        var buf = Marshal.AllocHGlobal((nint)required);
        try
        {
            // Documented cbSize is 6; builds 26xxx+ accept only 8 (observed on this PC).
            foreach (var cb in new uint[] { 8, 6 })
            {
                Marshal.WriteInt32(buf, (int)cb);
                if (SetupDiGetDeviceInterfaceDetailW(set, ref data, buf, required, out _, 0))
                    return Marshal.PtrToStringUni(buf + 4);
            }
            return null;
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }
}

/// <summary>An open HID interface with overlapped reads/writes. CRT-style wrappers reject
/// HID handles, so everything goes through ReadFile/WriteFile with an event.</summary>
public sealed class HidFile : IDisposable
{
    private readonly nint _handle;
    private readonly OverlappedIo _io;
    private bool _disposed;

    public bool CanWrite { get; }
    public ushort InputLength { get; }
    public ushort OutputLength { get; }
    /// <summary>Input ring size accepted from the driver (the default is only 32 reports).</summary>
    public int InputBuffers { get; private set; }

    public HidFile(HidDeviceInfo info)
    {
        InputLength = Math.Max(info.InputReportLength, (ushort)64);
        OutputLength = info.OutputReportLength;
        var access = GENERIC_READ | GENERIC_WRITE;
        _handle = CreateFileW(info.Path, access, FILE_SHARE_READ | FILE_SHARE_WRITE, 0, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, 0);
        if (_handle == INVALID_HANDLE)
        {
            access = GENERIC_READ;
            _handle = CreateFileW(info.Path, access, FILE_SHARE_READ | FILE_SHARE_WRITE, 0, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, 0);
        }
        if (_handle == INVALID_HANDLE)
            throw new Win32Exception(Marshal.GetLastWin32Error(), T("Не удалось открыть мышь: ") + info.Path);
        CanWrite = (access & GENERIC_WRITE) != 0;
        try
        {
            foreach (var n in new uint[] { 512, 400, 200, 128, 64 })
            {
                if (HidD_SetNumInputBuffers(_handle, n))
                {
                    InputBuffers = (int)n;
                    break;
                }
            }
            _io = new OverlappedIo(_handle, InputLength, CanWrite ? Math.Max((int)OutputLength, 64) : 0);
        }
        catch
        {
            CloseHandle(_handle);
            throw;
        }
    }

    /// <summary>One input report, or null when nothing arrived within the timeout.</summary>
    public byte[]? Read(int timeoutMs) => _io.Read(timeoutMs);

    public bool Write(byte[] report) =>
        CanWrite && (report.Length == OutputLength || OutputLength == 0) && _io.Write(report);

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _io.Dispose();
        CloseHandle(_handle);
    }
}
