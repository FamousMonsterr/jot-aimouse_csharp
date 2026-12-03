using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using AiMouseDictation.Core;
using AiMouseDictation.Core.Audio;
using AiMouseDictation.Core.Storage;
using NAudio.CoreAudioApi;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.App.Platform;

/// <summary><see cref="Installed"/>: the microphone is here. <see cref="InstalledWaiting"/>: the driver is in place, its
/// devices have not appeared yet (a minute or a reboot). <see cref="NoPackage"/>: the package inside the program could
/// not be prepared. <see cref="Declined"/>: Windows was not allowed to install.</summary>
public enum DriverInstallOutcome { Installed, InstalledWaiting, Declined, Failed, NoPackage }

/// <summary>The outcome, the words for the page, the cable when it is here, and the folder with the vendor's setup when
/// a manual installation is left to try.</summary>
public sealed record DriverInstallResult(DriverInstallOutcome Outcome, string Detail, VirtualCable? Cable, string? Folder = null);

/// <summary>
/// The virtual microphone VB-CABLE (VB-Audio Software). Its original package ships inside the program and is
/// installed — silently, by the vendor's own setup — only when the user asks for it; Windows then asks once for the
/// administrator's permission. What is played into «CABLE Input» comes out of «CABLE Output», and that is the
/// microphone the other programs see.
/// </summary>
public static class VirtualMicDriver
{
    public const string Package = VirtualMicPackage.Package;
    public const string Site = VirtualMicPackage.Site;
    public const string Setup = VirtualMicPackage.Setup;

    /// <summary>Is the microphone of VB-CABLE on this computer already?</summary>
    public static bool IsInstalled() => VirtualMicPackage.IsInstalled();

    /// <summary>Is the driver installed (its service is registered) while its microphone is not here yet?</summary>
    public static bool IsWaiting() => !IsInstalled() && VirtualMicPackage.DriverInstalled();

    /// <summary>The cable of VB-CABLE when its devices are here.</summary>
    public static VirtualCable? Find() => FindVbCable();

    /// <summary>The folder with the vendor's setup (see <see cref="VirtualMicPackage.Prepare"/>).</summary>
    public static string Folder(string root) => VirtualMicPackage.Folder(root);

    /// <summary>Prepares the package and reports what is in order: nothing is installed (the check of the program
    /// itself, `--check-driver`).</summary>
    public static string Check(string root)
    {
        var setup = VirtualMicPackage.Prepare(root);
        VirtualMicPackage.SignedByAuthor(setup, out var subject);
        return "ok" + Environment.NewLine
            + "setup: " + setup + Environment.NewLine
            + "size: " + new FileInfo(setup).Length + Environment.NewLine
            + "signature: " + subject + Environment.NewLine
            + "sha256 of the setup: " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(setup))) + Environment.NewLine
            + "files in the folder: " + Directory.GetFiles(Path.GetDirectoryName(setup)!).Length + Environment.NewLine
            + "driver installed on this computer: " + VirtualMicPackage.DriverInstalled() + Environment.NewLine
            + "microphone here: " + IsInstalled();
    }

    /// <summary>After a restart of Windows that finished the installation: the devices that came are given the place
    /// they took back (see <see cref="AppSettings.CableInstallSpeakers"/>). Returns true when something was put back.</summary>
    public static bool RestoreDefaultsAfterRestart(SettingsStore settings)
    {
        if (settings.Read(s => s.CableInstallSpeakers is null && s.CableInstallMicrophone is null))
            return false;
        var cable = FindVbCable();
        if (cable is null)
            return false;
        return RestoreDefaults(settings, cable);
    }

    private static VirtualCable? FindVbCable() => AudioEndpoints.Pair(AudioEndpoints.List(DataFlow.Render), AudioEndpoints.List(DataFlow.Capture)).FirstOrDefault(c => c.IsVbCable);

    private static void LogDevices(string what)
    {
        try
        {
            var render = AudioEndpoints.List(DataFlow.Render).Select(d => d.Name);
            var capture = AudioEndpoints.List(DataFlow.Capture).Select(d => d.Name);
            AppLog.Info($"virtual microphone: {what}: driver service {VirtualMicPackage.DriverInstalled()}; play: {string.Join(" | ", render)}; record: {string.Join(" | ", capture)}");
        }
        catch (Exception e)
        {
            AppLog.Warn("virtual microphone: the devices could not be listed — " + e.Message);
        }
    }

    /// <summary>Installs VB-CABLE. The speakers and the microphone that were the default get their place back when
    /// the devices of the cable come — unless the mode «mouse — microphone for programs» is on and wants the cable as
    /// the default microphone. <paramref name="progress"/> receives the words for the page while it goes.</summary>
    public static async Task<DriverInstallResult> InstallAsync(SettingsStore settings, string root, Action<string>? progress = null)
    {
        string setup;
        try
        {
            progress?.Invoke(T("Готовится пакет виртуального микрофона…"));
            setup = VirtualMicPackage.Prepare(root);
        }
        catch (Exception e)
        {
            AppLog.Error("virtual microphone: the package could not be prepared", e);
            return new(DriverInstallOutcome.NoPackage, T("Пакет виртуального микрофона не удалось приготовить: {0}", e.Message), null,
                Directory.Exists(VirtualMicPackage.Folder(root)) ? VirtualMicPackage.Folder(root) : null);
        }
        var folder = Path.GetDirectoryName(setup)!;
        settings.Update(s =>
        {
            s.CableInstallSpeakers = AudioEndpoints.DefaultId(DataFlow.Render);
            s.CableInstallMicrophone = AudioEndpoints.DefaultId(DataFlow.Capture);
        }, save: true, nameof(AppSettings.CableInstallSpeakers));
        Process process;
        try
        {
            var start = new ProcessStartInfo(setup, "-i -h")        // install, hidden: the setup of the vendor, started with the administrator's rights
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = folder,
                CreateNoWindow = true,
            };
            process = Process.Start(start) ?? throw new InvalidOperationException(T("установщик не запустился"));
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223)
        {
            settings.Update(s => Forget(s));
            AppLog.Info("virtual microphone: the user did not allow the installation");
            return new(DriverInstallOutcome.Declined, T("Разрешение Windows не дано — микрофон не установлен."), null, folder);
        }
        catch (Exception e)
        {
            settings.Update(s => Forget(s));
            AppLog.Error("virtual microphone: the setup did not start", e);
            return new(DriverInstallOutcome.Failed, T("Установщик не запустился: {0}", e.Message), null, folder);
        }
        AppLog.Info("virtual microphone: VB-CABLE setup started (silent install)");
        progress?.Invoke(T("Установка идёт — около минуты. Если откроется окно установщика, нажмите в нём «Install Driver!» и закройте его."));
        var finished = await Task.Run(() => process.WaitForExit(240000));
        int code;
        try
        {
            code = finished ? process.ExitCode : -1;
        }
        catch (Exception e)
        {
            AppLog.Warn("virtual microphone: the exit code of the setup is unknown — " + e.Message);
            code = -2;
        }
        process.Dispose();
        AppLog.Info($"virtual microphone: VB-CABLE setup ended with code {code} ({(finished ? "by itself" : "still running after four minutes")})");
        LogDevices("after the setup");

        if (!finished)
            return new(DriverInstallOutcome.Failed, T("Установщик не закончил за четыре минуты."), null, folder);

        // The devices of the cable appear a moment — sometimes a minute — after the driver is in place.
        progress?.Invoke(T("Драйвер устанавливается — Windows подключает микрофон…"));
        var cable = await AwaitCableAsync(settings, attempts: 40);
        if (cable is not null)
            return new(DriverInstallOutcome.Installed, T("VB-CABLE установлен — микрофон «{0}».", cable.MicrophoneName), cable, folder);

        if (VirtualMicPackage.DriverInstalled() || code == 0)
        {
            // The driver is installed, its devices are not here yet. They may still come: watched for three more minutes.
            _ = AwaitCableAsync(settings, attempts: 360);
            return new(DriverInstallOutcome.InstalledWaiting,
                T("Драйвер VB-CABLE установлен. Микрофон «CABLE Output» появится через минуту-две; если его нет — перезагрузите Windows."), null, folder);
        }
        settings.Update(s => Forget(s));
        return new(DriverInstallOutcome.Failed,
            T("Установщик закончился с кодом {0}, микрофон не установлен. Можно поставить вручную: откройте папку установщика и запустите VBCABLE_Setup_x64.exe от имени администратора.", code),
            null, folder);
    }

    private static void Forget(AppSettings s)
    {
        s.CableInstallSpeakers = null;
        s.CableInstallMicrophone = null;
    }

    /// <summary>Waits for the devices of the cable (every half a second, <paramref name="attempts"/> times) and puts
    /// the previous defaults back when they come.</summary>
    private static async Task<VirtualCable?> AwaitCableAsync(SettingsStore settings, int attempts)
    {
        VirtualCable? cable = null;
        for (var i = 0; i < attempts && cable is null; i++)
        {
            await Task.Delay(500);
            cable = FindVbCable();
        }
        if (cable is null)
            return null;
        AppLog.Info($"virtual microphone: the devices of VB-CABLE are here ({cable.Render.Name} → {cable.MicrophoneName})");
        RestoreDefaults(settings, cable);
        return cable;
    }

    /// <summary>A freshly installed device likes to become the default: the speakers get their place back, and the
    /// microphone too — unless the mode is on and wants the cable as the default microphone (then the microphone that
    /// was there before is what the mode gives back when it is switched off).</summary>
    private static bool RestoreDefaults(SettingsStore settings, VirtualCable cable)
    {
        var changed = false;
        try
        {
            var s = settings.Value;
            if (s.CableInstallSpeakers is { } before && AudioEndpoints.DefaultId(DataFlow.Render) is { } now && now != before && AudioEndpoints.Exists(DataFlow.Render, before))
            {
                AudioEndpoints.SetDefault(before);
                changed = true;
                AppLog.Info("virtual microphone: the default speakers are back");
            }
            var microphone = s.CableInstallMicrophone;
            var cableKeepsTheMicrophone = s.MouseMicForApps && s.MouseMicForAppsDefault;
            var cableIsDefault = AudioEndpoints.DefaultId(DataFlow.Capture) == cable.Capture.Id;
            if (!cableKeepsTheMicrophone && microphone is { } mic && mic != cable.Capture.Id && cableIsDefault && AudioEndpoints.Exists(DataFlow.Capture, mic))
            {
                AudioEndpoints.SetDefault(mic);
                changed = true;
                AppLog.Info("virtual microphone: the default microphone is back");
            }
            settings.Update(value =>
            {
                if (cableKeepsTheMicrophone && cableIsDefault && value.MouseMicPreviousCapture is null && microphone is { } was && was != cable.Capture.Id && AudioEndpoints.Exists(DataFlow.Capture, was))
                    value.MouseMicPreviousCapture = was;        // the new device took the place by itself: the mode gives it back later
                Forget(value);
            });
        }
        catch (Exception e)
        {
            AppLog.Warn("virtual microphone: defaults after the installation — " + e.Message);
        }
        return changed;
    }
}
