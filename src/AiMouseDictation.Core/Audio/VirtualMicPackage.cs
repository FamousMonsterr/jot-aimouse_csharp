using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.Core.Audio;

/// <summary>
/// The vendor's package of the virtual microphone VB-CABLE (VB-Audio Software, donationware). It ships inside the
/// program unmodified; <see cref="Prepare"/> unpacks it and proves that it is the original one (the SHA-256 of the
/// zip — the unit checks compare it with the file of the repository) and that the setup carries the author's
/// signature. Nothing is installed here: the installation is <c>VirtualMicDriver</c> of the app.
/// </summary>
public static class VirtualMicPackage
{
    public const string Package = "VBCABLE_Driver_Pack46.zip";
    /// <summary>SHA-256 of the package as VB-Audio published it (https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack46.zip).</summary>
    public const string PackageSha256 = "BC44E8974191A5A2427D6C979E2DAB08DBB09925F3F435DFA2F0BA3E45B6EB90";
    public const string Site = "https://www.vb-cable.com";
    public const string Setup = "VBCABLE_Setup_x64.exe";
    public const string Inf = "vbMmeCable64_win10.inf";
    /// <summary>Whose signature the setup must carry (Vincent Burel, VB-Audio Software).</summary>
    public const string Author = "BUREL VINCENT";
    /// <summary>The kernel service of the driver (its INF names it): the key is there as soon as the driver is
    /// installed — before its devices have appeared.</summary>
    public const string Service = "VBAudioVACMME";

    /// <summary>Is the microphone of VB-CABLE here already?</summary>
    public static bool IsInstalled() => AudioEndpoints.Pair(AudioEndpoints.List(DataFlow.Render), AudioEndpoints.List(DataFlow.Capture)).Any(c => c.IsVbCable);

    /// <summary>Is the driver installed (its service is registered), whether or not its devices have appeared yet?</summary>
    public static bool DriverInstalled()
    {
        if (!OperatingSystem.IsWindows())
            return false;
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + Service);
        return key is not null;
    }

    /// <summary>The folder <paramref name="root"/>/driver/VBCABLE_Driver_Pack46 with the unpacked package, the zip
    /// next to it.</summary>
    public static string Folder(string root) => Path.Combine(root, "driver", Path.GetFileNameWithoutExtension(Package));

    /// <summary>The vendor's setup, unpacked from the package (inside the program by default, or <paramref name="source"/>)
    /// under <paramref name="root"/>. The package must be the original one and the setup must carry the author's signature.</summary>
    public static string Prepare(string root, Stream? source = null)
    {
        var folder = Folder(root);
        var setup = Path.Combine(folder, Setup);
        if (!File.Exists(setup))
        {
            // The package comes from inside the program when no stream is given.
            if (source is null)
            {
                var entry = System.Reflection.Assembly.GetEntryAssembly();
                source = (entry ?? typeof(VirtualMicPackage).Assembly).GetManifestResourceStream("driver." + Package)
                    ?? typeof(VirtualMicPackage).Assembly.GetManifestResourceStream("driver." + Package)
                    ?? throw new FileNotFoundException(T("пакет виртуального микрофона не найден в программе"));
            }
            using (source)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
                var zip = Path.Combine(Path.GetDirectoryName(folder)!, Package);
                using (var file = File.Create(zip))
                    source.CopyTo(file);
                var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(zip)));
                if (!hash.Equals(PackageSha256, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(zip);
                    throw new InvalidDataException(T("пакет виртуального микрофона отличается от оригинала"));
                }
                Directory.CreateDirectory(folder);
                ZipFile.ExtractToDirectory(zip, folder, overwriteFiles: true);
                AppLog.Info("virtual microphone: the VB-CABLE package is unpacked");
            }
        }
        if (!SignedByAuthor(setup, out var subject))
            throw new InvalidDataException(T("подпись установщика виртуального микрофона не совпала"));
        AppLog.Info($"virtual microphone: the setup is signed by «{subject}»");
        return setup;
    }

    /// <summary>The setup program carries the signature of the author; <paramref name="subject"/> tells whose it is.</summary>
    public static bool SignedByAuthor(string path, out string subject)
    {
        subject = "";
        try
        {
            if (!OperatingSystem.IsWindows())
                return false;
            using var certificate = X509Certificate.CreateFromSignedFile(path);
            subject = certificate.Subject;
            return subject.Contains(Author, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e)
        {
            AppLog.Warn("virtual microphone: signature of the setup — " + e.Message);
            return false;
        }
    }

    /// <summary>The kernel service the INF of the package names (for the checks: it must be the one the program looks for).</summary>
    public static string? ServiceOfInf(Stream inf)
    {
        using var reader = new StreamReader(inf);
        var text = reader.ReadToEnd();
        var value = Regex.Match(text, "^ServiceName\\s*=\\s*\"?([^\"\\r\\n]+)\"?", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        return value.Success ? value.Groups[1].Value.Trim() : null;
    }
}
