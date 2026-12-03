using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using AiMouseDictation.Core;
using AiMouseDictation.Core.Audio;
using NAudio.CoreAudioApi;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.App.Platform;

public enum DriverInstallOutcome { Installed, RestartNeeded, Declined, Failed, NoPackage }

public sealed record DriverInstallResult(DriverInstallOutcome Outcome, string Detail, VirtualCable? Cable);

/// <summary>
/// The virtual microphone VB-CABLE (VB-Audio Software). Its original package ships inside the program and is
/// installed — silently, by the vendor's own setup — only when the user asks for it; Windows then asks once for the
/// administrator's permission. What is played into «CABLE Input» comes out of «CABLE Output», and that is the
/// microphone the other programs see.
/// </summary>
public static class VirtualMicDriver
{
    public const string Package = "VBCABLE_Driver_Pack46.zip";
    /// <summary>The package as VB-Audio published it (https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack46.zip): it is embedded unmodified.</summary>
    public const string PackageSha256 = "BC44E8974191A5A2427D6C979E2DABB09925F3F435DFA2F0BA3E45B6EB90";
    public const string Site = "https://www.vb-cable.com";
    public const string Setup = "VBCABLE_Setup_x64.exe";

    /// <summary>Is VB-CABLE on this computer already?</summary>
    public static bool IsInstalled() => AudioEndpoints.Pair(AudioEndpoints.List(DataFlow.Render), AudioEndpoints.List(DataFlow.Capture)).Any(c => c.IsVbCable);

    /// <summary>The vendor's setup, unpacked from the embedded package next to the program's data (the folder the sounds
    /// live in). The package must be the original one and the setup must carry the author's signature.</summary>
    public static string Prepare(string root)
    {
        var folder = Path.Combine(root, "driver", Path.GetFileNameWithoutExtension(Package));
        var setup = Path.Combine(folder, Setup);
        if (!File.Exists(setup))
        {
            var assembly = System.Reflection.Assembly.GetEntryAssembly() ?? typeof(VirtualMicDriver).Assembly;
            using var source = assembly.GetManifestResourceStream("driver." + Package) ?? throw new FileNotFoundException(T("пакет виртуального микрофона не найден в программе"));
            Directory.CreateDirectory(Path.Combine(root, "driver"));
            var zip = Path.Combine(root, "driver", Package);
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
        if (!SignedByAuthor(setup))
            throw new InvalidDataException(T("подпись установщика виртуального микрофона не совпала"));
        return setup;
    }

    /// <summary>The setup program carries the signature of the author (Vincent Burel, VB-Audio Software).</summary>
    public static bool SignedByAuthor(string path)
    {
        try
        {
            using var certificate = X509Certificate.CreateFromSignedFile(path);
            return certificate.Subject.Contains("BUREL VINCENT", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e)
        {
            AppLog.Warn("virtual microphone: signature of the setup — " + e.Message);
            return false;
        }
    }

    /// <summary>Installs VB-CABLE. The speakers that were the default stay the default (a new device likes to take
    /// their place); the microphone stays as it is or is given back when <paramref name="cableBecomesDefault"/> is
    /// false and the driver changed it.</summary>
    public static async Task<DriverInstallResult> InstallAsync(string root, bool cableBecomesDefault)
    {
        string setup;
        try
        {
            setup = Prepare(root);
        }
        catch (Exception e)
        {
            AppLog.Error("virtual microphone: the package could not be prepared", e);
            return new DriverInstallResult(DriverInstallOutcome.NoPackage, e.Message, null);
        }
        var speakers = AudioEndpoints.DefaultId(DataFlow.Render);
        var microphone = AudioEndpoints.DefaultId(DataFlow.Capture);
        Process process;
        try
        {
            var start = new ProcessStartInfo(setup, "-i -h")        // install, hidden: the setup of the vendor, started with the administrator's rights
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Path.GetDirectoryName(setup)!,
                CreateNoWindow = true,
            };
            process = Process.Start(start) ?? throw new InvalidOperationException(T("установщик не запустился"));
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223)
        {
            AppLog.Info("virtual microphone: the user did not allow the installation");
            return new DriverInstallResult(DriverInstallOutcome.Declined, T("Разрешение Windows не дано — микрофон не установлен."), null);
        }
        catch (Exception e)
        {
            AppLog.Error("virtual microphone: the setup did not start", e);
            return new DriverInstallResult(DriverInstallOutcome.Failed, e.Message, null);
        }
        AppLog.Info("virtual microphone: VB-CABLE setup started (silent install)");
        var finished = await Task.Run(() => process.WaitForExit(240000));
        var code = finished ? process.ExitCode : -1;
        process.Dispose();
        AppLog.Info($"virtual microphone: VB-CABLE setup ended with code {code}");
        if (!finished)
            return new DriverInstallResult(DriverInstallOutcome.Failed, T("Установщик не закончил за четыре минуты."), null);

        // The endpoints appear a moment after the driver is in place.
        VirtualCable? cable = null;
        for (var i = 0; i < 30 && cable is null; i++)
        {
            await Task.Delay(500);
            cable = AudioEndpoints.FindCable();
            if (cable is { IsVbCable: false })
                cable = null;
        }
        try
        {
            // A freshly installed device likes to become the default: the speakers get their place back, and the
            // microphone too when the mode does not make the cable the default anyway.
            if (speakers is { } before && AudioEndpoints.DefaultId(DataFlow.Render) is { } now && now != before && AudioEndpoints.Exists(DataFlow.Render, before))
            {
                AudioEndpoints.SetDefault(before);
                AppLog.Info("virtual microphone: the default speakers are back");
            }
            if (!cableBecomesDefault && microphone is { } mic && AudioEndpoints.DefaultId(DataFlow.Capture) is { } nowMic && nowMic != mic && nowMic == cable?.Capture.Id)
            {
                AudioEndpoints.SetDefault(mic);
                AppLog.Info("virtual microphone: the default microphone is back");
            }
        }
        catch (Exception e)
        {
            AppLog.Warn("virtual microphone: defaults after the installation — " + e.Message);
        }
        if (cable is not null)
        {
            AppLog.Info($"virtual microphone: VB-CABLE installed ({cable.MicrophoneName})");
            return new DriverInstallResult(DriverInstallOutcome.Installed, T("VB-CABLE установлен — микрофон «{0}».", cable.MicrophoneName), cable);
        }
        return code == 0
            ? new DriverInstallResult(DriverInstallOutcome.RestartNeeded, T("Драйвер установлен, но микрофон появится после перезагрузки Windows."), null)
            : new DriverInstallResult(DriverInstallOutcome.Failed, T("Установщик закончил с кодом {0}.", code), null);
    }
}
