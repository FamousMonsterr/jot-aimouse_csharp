using System.Runtime.InteropServices;

namespace AiMouseDictation.Core.Platform;

/// <summary>Win32 declarations for the HID stack (hid.dll / setupapi.dll / kernel32).</summary>
internal static partial class Native
{
    private const string Kernel32 = "kernel32.dll";
    private const string Setupapi = "setupapi.dll";
    private const string Hid = "hid.dll";

    internal const uint GENERIC_READ = 0x80000000;
    internal const uint GENERIC_WRITE = 0x40000000;
    internal const uint FILE_SHARE_READ = 0x1;
    internal const uint FILE_SHARE_WRITE = 0x2;
    internal const uint OPEN_EXISTING = 3;
    internal const uint FILE_FLAG_OVERLAPPED = 0x40000000;
    internal const uint DIGCF_PRESENTONLY = 0x2;
    internal const uint DIGCF_DEVICEINTERFACE = 0x10;
    internal const uint ERROR_IO_PENDING = 997;
    internal const uint WAIT_OBJECT_0 = 0;
    internal const uint WAIT_TIMEOUT = 0x102;
    internal const uint WAIT_FAILED = 0xFFFFFFFF;
    internal const int HIDP_STATUS_SUCCESS = 0x00110000;
    internal static readonly nint INVALID_HANDLE = -1;

    [StructLayout(LayoutKind.Sequential)]
    internal struct SP_DEVICE_INTERFACE_DATA
    {
        public uint cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public nint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct HIDD_ATTRIBUTES
    {
        public uint Size;
        public ushort VendorID;
        public ushort ProductID;
        public ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct HIDP_CAPS
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct OVERLAPPED
    {
        public nint Internal;
        public nint InternalHigh;
        public uint Offset;
        public uint OffsetHigh;
        public nint hEvent;
    }

    [DllImport(Kernel32, SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern nint CreateFileW(string name, uint access, uint share, nint security, uint creation, uint flags, nint templateFile);

    [DllImport(Kernel32, SetLastError = true)]
    internal static extern bool CloseHandle(nint handle);

    [DllImport(Kernel32, SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern nint CreateEventW(nint security, bool manualReset, bool initialState, string? name);

    [DllImport(Kernel32, SetLastError = true)]
    internal static extern bool ResetEvent(nint handle);

    [DllImport(Kernel32, SetLastError = true)]
    internal static extern uint WaitForSingleObject(nint handle, uint milliseconds);

    internal const uint ERROR_OPERATION_ABORTED = 995;

    // The OVERLAPPED goes in as a pointer: it must stay put, and stay valid, until the kernel is done with
    // the request, which is long after these calls return. OverlappedIo keeps them in unmanaged memory.
    [DllImport(Kernel32, SetLastError = true, EntryPoint = "CancelIoEx")]
    internal static extern bool CancelIoEx(nint handle, nint overlapped);

    [DllImport(Kernel32, SetLastError = true, EntryPoint = "CancelIoEx")]
    internal static extern bool CancelIoExAll(nint handle, nint overlapped);

    [DllImport(Kernel32, SetLastError = true)]
    internal static extern bool CancelIo(nint handle);

    [DllImport(Kernel32, SetLastError = true)]
    internal static extern bool GetOverlappedResult(nint handle, nint overlapped, out uint transferred, bool wait);

    [DllImport(Kernel32, SetLastError = true)]
    internal static extern bool ReadFile(nint handle, byte[] buffer, uint toRead, out uint read, nint overlapped);

    [DllImport(Kernel32, SetLastError = true)]
    internal static extern bool WriteFile(nint handle, byte[] buffer, uint toWrite, out uint written, nint overlapped);

    [DllImport(Kernel32)]
    internal static extern uint GetTickCount64();

    [DllImport(Setupapi, SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern nint SetupDiGetClassDevsW(ref Guid classGuid, string? enumerator, nint parent, uint flags);

    [DllImport(Setupapi, SetLastError = true)]
    internal static extern bool SetupDiEnumDeviceInterfaces(nint deviceInfoSet, nint deviceInfoData, ref Guid interfaceClassGuid, uint memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

    [DllImport(Setupapi, SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern bool SetupDiGetDeviceInterfaceDetailW(nint deviceInfoSet, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData, nint deviceInterfaceDetailData, uint deviceInterfaceDetailDataSize, out uint requiredSize, nint deviceInfoData);

    [DllImport(Setupapi, SetLastError = true)]
    internal static extern bool SetupDiDestroyDeviceInfoList(nint deviceInfoSet);

    [DllImport(Hid, SetLastError = true)]
    internal static extern void HidD_GetHidGuid(out Guid hidGuid);

    [DllImport(Hid, SetLastError = true)]
    internal static extern bool HidD_GetAttributes(nint device, ref HIDD_ATTRIBUTES attributes);

    [DllImport(Hid, SetLastError = true)]
    internal static extern bool HidD_GetPreparsedData(nint device, out nint preparsedData);

    [DllImport(Hid, SetLastError = true)]
    internal static extern bool HidD_FreePreparsedData(nint preparsedData);

    [DllImport(Hid, SetLastError = true)]
    internal static extern int HidP_GetCaps(nint preparsedData, ref HIDP_CAPS capabilities);

    [DllImport(Hid, SetLastError = true)]
    internal static extern bool HidD_SetNumInputBuffers(nint device, uint count);
}
