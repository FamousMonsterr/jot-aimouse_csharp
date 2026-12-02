using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.Core.Updates;

/// <summary>One file of a release, as GitHub lists it.</summary>
public sealed record ReleaseAsset(string Name, string Url, long Size, string? Sha256);

/// <summary>How this copy was put on the computer.</summary>
public enum InstallMode
{
    /// <summary>A single exe anywhere (Downloads, a stick): it updates by replacing itself.</summary>
    Portable,
    /// <summary>Installed by the setup for the current user only (no administrator rights): updates by replacing itself.</summary>
    PerUser,
    /// <summary>Installed by the setup for everyone into Program Files: only the setup (elevated) may replace it.</summary>
    PerMachine,
}

/// <summary>A GitHub release that carries the Windows exe (portable) and, optionally, the setup.</summary>
public sealed record ReleaseInfo(Version Version, string Tag, DateTimeOffset Published, string Notes, string PageUrl, string AssetName, string AssetUrl, long AssetSize, string? Sha256, ReleaseAsset? Setup = null)
{
    public ReleaseAsset Exe => new(AssetName, AssetUrl, AssetSize, Sha256);
    public override string ToString() => Tag;
}

/// <summary>Update checks and downloads from the project's GitHub releases, plus the self-install
/// step a freshly downloaded exe runs with `--apply-update`.</summary>
public sealed class UpdateService(string repository, string currentVersion)
{
    public const string Repository = "FamousMonsterr/jot-aimouse_csharp";
    public const string AssetName = "AiMouseDictation.exe";
    /// <summary>The setup on releases: AiMouseDictation-Setup-&lt;version&gt;.exe in older releases, AiMouseDictation-Setup-x64.exe now —
    /// a fixed name, so that the download link of the README never changes. Both start with this prefix.</summary>
    public const string SetupAssetPrefix = "AiMouseDictation-Setup-";
    /// <summary>The setup's entry among the installed programs: AppId + "_is1", under HKLM (everyone) or HKCU (this user).</summary>
    public const string UninstallKeyName = "{8E0D5C2A-7B4F-4E6A-9C3D-1A2B3C4D5E6F}_is1";
    private static readonly Regex TagPattern = new(@"^win-v(\d+)\.(\d+)\.(\d+)$", RegexOptions.Compiled);

    public string CurrentVersion { get; } = currentVersion;

    /// <summary>The version baked into the running exe («0.1.3», «0.1.3-dev.2», «0.0.0-dev» for a build without a tag).</summary>
    public static string RunningVersion
    {
        get
        {
            var informational = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
            var plus = informational.IndexOf('+');                  // the SDK appends "+<commit sha>"
            if (plus > 0)
                informational = informational[..plus];
            return informational.Length > 0 ? informational : "0.0.0";
        }
    }

    public static Version NumericVersion(string version)
    {
        var digits = new string(version.TakeWhile(c => char.IsDigit(c) || c == '.').ToArray()).TrimEnd('.');
        return Version.TryParse(digits, out var v) ? v : new Version(0, 0, 0);
    }

    /// <summary>The running build is a developer build (not cut from a release tag).</summary>
    public static bool IsDeveloperBuild(string version) => version.Contains("-dev", StringComparison.Ordinal);

    public string UpdateFolder => Path.Combine(new Storage.AppPaths().Root, "updates");

    /// <summary>Latest release from GitHub, or null when the API cannot be reached.</summary>
    public async Task<ReleaseInfo?> CheckAsync(CancellationToken ct)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("AiMouseDictation", RunningVersion));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await client.GetAsync($"https://api.github.com/repos/{repository}/releases/latest", ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"GitHub: HTTP {(int)response.StatusCode}");
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;
        var tag = root.TryGetProperty("tag_name", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : "";
        var match = TagPattern.Match(tag);
        if (!match.Success)
            return null;                                     // the latest release is not a Windows one
        var asset = root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array
            ? assets.EnumerateArray().FirstOrDefault(a => a.TryGetProperty("name", out var n) && n.GetString() == AssetName)
            : default;
        if (asset.ValueKind != JsonValueKind.Object)
            return null;                                     // release without the exe yet
        // The setup is optional: a copy installed for everyone updates through it (see ChooseAsset).
        var setup = assets.ValueKind == JsonValueKind.Array
            ? assets.EnumerateArray().FirstOrDefault(a => a.TryGetProperty("name", out var sn) && sn.GetString() is { } sname && sname.StartsWith(SetupAssetPrefix, StringComparison.Ordinal) && sname.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            : default;
        ReleaseAsset? setupAsset = null;
        if (setup.ValueKind == JsonValueKind.Object)
        {
            var setupDigest = setup.TryGetProperty("digest", out var sd) && sd.ValueKind == JsonValueKind.String ? sd.GetString() : null;
            setupAsset = new ReleaseAsset(
                setup.TryGetProperty("name", out var sn2) && sn2.ValueKind == JsonValueKind.String ? sn2.GetString() ?? "" : "",
                setup.TryGetProperty("browser_download_url", out var su) && su.ValueKind == JsonValueKind.String ? su.GetString() ?? "" : "",
                setup.TryGetProperty("size", out var ss) && ss.ValueKind == JsonValueKind.Number && ss.TryGetInt64(out var ssize) ? ssize : 0,
                setupDigest is { Length: > 7 } && setupDigest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? setupDigest[7..] : null);
        }
        string? digest = asset.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
        return new ReleaseInfo(
            new Version(int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value), int.Parse(match.Groups[3].Value)),
            tag,
            root.TryGetProperty("published_at", out var p) && p.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(p.GetString(), out var published) ? published : DateTimeOffset.Now,
            root.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() ?? "" : "",
            root.TryGetProperty("html_url", out var h) && h.ValueKind == JsonValueKind.String ? h.GetString() ?? "" : "",
            AssetName,
            asset.TryGetProperty("browser_download_url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() ?? "" : "",
            asset.TryGetProperty("size", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt64(out var size) ? size : 0,
            digest is { Length: > 7 } && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..] : null,
            setupAsset);
    }

    /// <summary>Reads the setup's own record of where this copy was installed from.</summary>
    public static InstallMode DetectInstallMode()
    {
        if (Environment.ProcessPath is not { } exe || Path.GetDirectoryName(exe) is not { } folder)
            return InstallMode.Portable;
        foreach (var (hive, mode) in new[] { (Registry.LocalMachine, InstallMode.PerMachine), (Registry.CurrentUser, InstallMode.PerUser) })
        {
            try
            {
                using var key = hive.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Uninstall\{UninstallKeyName}");
                if (key?.GetValue("InstallLocation") is string location && SameFolder(location, folder))
                    return mode;
            }
            catch { }
        }
        return InstallMode.Portable;
    }

    private static bool SameFolder(string a, string b) =>
        string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>What the update downloads: a copy in Program Files is replaced by the setup (Windows asks for
    /// permission once); every other copy replaces its own exe without a prompt.</summary>
    public static ReleaseAsset ChooseAsset(ReleaseInfo release) =>
        release.Setup is { } setup && DetectInstallMode() == InstallMode.PerMachine ? setup : release.Exe;

    public static string Describe(InstallMode mode) => mode switch
    {
        InstallMode.PerMachine => T("установлена для всех пользователей"),
        InstallMode.PerUser => T("установлена"),
        _ => T("портативная версия"),
    };

    /// <summary>True when the release is newer than the running build.</summary>
    public bool IsNewer(ReleaseInfo release) => release.Version > NumericVersion(CurrentVersion);

    /// <summary>Downloads the release exe into the updates folder, checking its size and (when GitHub
    /// publishes one) its SHA-256. Returns the path of the downloaded file.</summary>
    public async Task<string> DownloadAsync(ReleaseInfo release, IProgress<double>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(UpdateFolder);
        // Leftovers of earlier updates (the file that installed us cannot delete itself while running).
        foreach (var stale in Directory.EnumerateFiles(UpdateFolder))
        {
            try { File.Delete(stale); } catch { }
        }
        var asset = ChooseAsset(release);
        var path = Path.Combine(UpdateFolder, asset.Name);
        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(20) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("AiMouseDictation", RunningVersion));
        using var response = await client.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"GitHub: HTTP {(int)response.StatusCode}");
        var total = response.Content.Headers.ContentLength ?? asset.Size;
        await using (var source = await response.Content.ReadAsStreamAsync(ct))
        await using (var target = new FileStream(path + ".part", FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
        {
            var buffer = new byte[1 << 16];
            long done = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, ct)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), ct);
                done += read;
                progress?.Report(total > 0 ? Math.Min(1.0, done / (double)total) : 0);
            }
        }
        var size = new FileInfo(path + ".part").Length;
        if (asset.Size > 0 && size != asset.Size)
        {
            File.Delete(path + ".part");
            throw new InvalidDataException(T("Скачан неполный файл ({0:N0} из {1:N0} байт)", size, release.AssetSize));
        }
        if (asset.Sha256 is { } expected)
        {
            await using var stream = File.OpenRead(path + ".part");
            var actual = await System.Security.Cryptography.SHA256.HashDataAsync(stream, ct);
            if (!Convert.ToHexString(actual).Equals(expected, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(path + ".part");
                throw new InvalidDataException(T("Контрольная сумма скачанного файла не совпала"));
            }
        }
        File.Move(path + ".part", path, overwrite: true);
        return path;
    }

    /// <summary>Starts the downloaded file and returns; the caller must then exit. The exe runs with
    /// <c>--apply-update</c>; the setup runs silently into the same folder (it closes the running copy itself,
    /// asks Windows for permission and restarts the program).</summary>
    public static Process LaunchInstaller(string downloadedFile, bool startAfter = true)
    {
        // Tests set AIMOUSE_UPDATE_NO_START=1 so the sandbox copy is replaced but not launched.
        startAfter &= Environment.GetEnvironmentVariable("AIMOUSE_UPDATE_NO_START") != "1";
        var info = new ProcessStartInfo(downloadedFile)
        {
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(downloadedFile) ?? "",
        };
        if (Path.GetFileName(downloadedFile).StartsWith(SetupAssetPrefix, StringComparison.Ordinal))
            info.Arguments = "/SILENT /NORESTART /ALLUSERS" + (startAfter ? "" : " /START=0");
        else
            info.Arguments = $"--apply-update \"{Environment.ProcessPath}\" {Environment.ProcessId}{(startAfter ? "" : " --no-start")}";
        return Process.Start(info) ?? throw new InvalidOperationException(T("не удалось запустить обновлённый файл"));
    }

    /// <summary>Runs in the freshly downloaded exe: waits for the old process, replaces its file with this
    /// one and starts it. Exit code 0 on success.</summary>
    public static int ApplySelfUpdate(string[] args)
    {
        AppLog.Init(new Storage.AppPaths().LogFile);
        void Log(string line) => AppLog.Info("update: " + line);
        try
        {
            // args is the full command line: [exe, --apply-update, target, oldPid, (--no-start)]
            var target = args.Length > 2 ? args[2] : "";
            _ = int.TryParse(args.Length > 3 ? args[3] : "0", out var oldPid);
            var start = !args.Contains("--no-start");
            var self = Environment.ProcessPath ?? "";
            if (target.Length == 0 || !File.Exists(target) || !File.Exists(self))
            {
                Log($"nothing to do: target={target} self={self}");
                return 2;
            }
            if (string.Equals(Path.GetFullPath(target), Path.GetFullPath(self), StringComparison.OrdinalIgnoreCase))
            {
                Log("target is this file; nothing to copy");
                return 0;
            }
            try
            {
                using var old = Process.GetProcessById(oldPid);
                if (!old.WaitForExit(20000))
                    Log("the old process did not exit in 20 s; trying to replace anyway");
            }
            catch (ArgumentException)
            {
            }
            Exception? last = null;
            for (var attempt = 1; attempt <= 40; attempt++)
            {
                try
                {
                    File.Copy(self, target, overwrite: true);
                    last = null;
                    break;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    last = e;
                    Thread.Sleep(500);
                }
            }
            if (last is not null)
            {
                Log($"replace failed: {last.Message}");
                return 3;
            }
            if (new FileInfo(target).Length != new FileInfo(self).Length)
            {
                Log("size mismatch after copy");
                return 4;
            }
            Log($"installed {self} -> {target}");
            if (start)
                Process.Start(new ProcessStartInfo(target) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(target) ?? "" });
            return 0;
        }
        catch (Exception e)
        {
            Log($"failed: {e}");
            return 1;
        }
    }
}
