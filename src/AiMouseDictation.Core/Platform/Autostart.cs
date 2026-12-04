using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.Core.Platform;

/// <summary>Launch at sign-in through the per-user Run key.</summary>
public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "AiMouseDictation";

    public static string Command => $"\"{Environment.ProcessPath}\"";

    public static bool IsEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(ValueName) is string value && value.Contains("AiMouseDictation", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }
    }

    public static void Set(bool enable)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
        if (key is null)
            return;
        if (enable)
            key.SetValue(ValueName, Command, RegistryValueKind.String);
        else
            key.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}

/// <summary>Stores API keys in Windows Credential Manager (the Keychain equivalent).</summary>
public static class CredentialStore
{
    private const uint CredTypeGeneric = 1;
    private const uint CredPersistLocalMachine = 2;

    public const string DeepgramTarget = "AiMouseDictation/deepgram-api-key";
    public const string GeminiTarget = "AiMouseDictation/gemini-api-key";

    /// <summary>
    /// A value type, and it has to stay one: a class handed to CredWriteW by ref does not arrive in Windows as this
    /// structure at all, and every save was refused with «invalid parameter» (87) — found on 2026-12-04, when a key was
    /// saved for the first time. The same fields as a struct are written.
    /// </summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CREDENTIAL
    {
        public uint Flags;
        public uint Type;
        public string? TargetName;
        public string? Comment;
        public long LastWritten;
        public uint CredentialBlobSize;
        public nint CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public nint Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWriteW(ref CREDENTIAL credential, uint flags);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredReadW(string target, uint type, uint flags, out nint credential);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern void CredFree(nint credential);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDeleteW(string target, uint type, uint flags);

    public static string? Get(string target)
    {
        if (!OperatingSystem.IsWindows() || !CredReadW(target, CredTypeGeneric, 0, out var pointer))
            return null;
        try
        {
            var credential = Marshal.PtrToStructure<CREDENTIAL>(pointer);
            if (credential.CredentialBlobSize == 0)
                return "";
            var bytes = new byte[credential.CredentialBlobSize];
            Marshal.Copy(credential.CredentialBlob, bytes, 0, bytes.Length);
            return Encoding.UTF8.GetString(bytes);
        }
        finally
        {
            CredFree(pointer);
        }
    }

    /// <summary>The key as it is stored: without the spaces and the line break that copying a key leaves around it.
    /// Null when there is nothing to store — an empty field must not replace a saved key.</summary>
    public static string? Normalize(string? secret)
    {
        var key = secret?.Trim() ?? "";
        return key.Length == 0 ? null : key;
    }

    public static void Set(string target, string secret)
    {
        var bytes = Encoding.UTF8.GetBytes(secret);
        var blob = Marshal.AllocHGlobal(Math.Max(1, bytes.Length));
        try
        {
            if (bytes.Length > 0)
                Marshal.Copy(bytes, 0, blob, bytes.Length);
            var credential = new CREDENTIAL
            {
                Type = CredTypeGeneric,
                TargetName = target,
                CredentialBlobSize = (uint)bytes.Length,
                CredentialBlob = blob,
                Persist = CredPersistLocalMachine,
                UserName = "AiMouseDictation",
            };
            if (!CredWriteW(ref credential, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error(), T("Не удалось сохранить ключ в диспетчере учётных данных"));
        }
        finally
        {
            Marshal.FreeHGlobal(blob);
        }
    }

    public static void Delete(string target) => CredDeleteW(target, CredTypeGeneric, 0);
}
