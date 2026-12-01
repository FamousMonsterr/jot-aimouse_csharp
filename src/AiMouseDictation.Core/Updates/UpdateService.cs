using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AiMouseDictation.Core.Updates;

/// <summary>A GitHub release that carries the Windows exe.</summary>
public sealed record ReleaseInfo(Version Version, string Tag, DateTimeOffset Published, string Notes, string PageUrl, string AssetName, string AssetUrl, long AssetSize, string? Sha256)
{
    public override string ToString() => Tag;
}

/// <summary>Update checks and downloads from the project's GitHub releases, plus the self-install
/// step a freshly downloaded exe runs with `--apply-update`.</summary>
public sealed class UpdateService(string repository, string currentVersion)
{
    public const string Repository = "FamousMonsterr/jot-aimouse_csharp";
    public const string AssetName = "AiMouseDictation.exe";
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
            digest is { Length: > 7 } && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..] : null);
    }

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
        var path = Path.Combine(UpdateFolder, AssetName);
        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(20) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("AiMouseDictation", RunningVersion));
        using var response = await client.GetAsync(release.AssetUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"GitHub: HTTP {(int)response.StatusCode}");
        var total = response.Content.Headers.ContentLength ?? release.AssetSize;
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
        if (release.AssetSize > 0 && size != release.AssetSize)
        {
            File.Delete(path + ".part");
            throw new InvalidDataException($"Скачан неполный файл ({size:N0} из {release.AssetSize:N0} байт)");
        }
        if (release.Sha256 is { } expected)
        {
            await using var stream = File.OpenRead(path + ".part");
            var actual = await System.Security.Cryptography.SHA256.HashDataAsync(stream, ct);
            if (!Convert.ToHexString(actual).Equals(expected, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(path + ".part");
                throw new InvalidDataException("Контрольная сумма скачанного файла не совпала");
            }
        }
        File.Move(path + ".part", path, overwrite: true);
        return path;
    }

    /// <summary>Starts the downloaded exe as the installer and returns; the caller must then exit.</summary>
    public static Process LaunchInstaller(string downloadedExe, bool startAfter = true)
    {
        var target = Environment.ProcessPath ?? "";
        // Tests set AIMOUSE_UPDATE_NO_START=1 so the sandbox copy is replaced but not launched.
        startAfter &= Environment.GetEnvironmentVariable("AIMOUSE_UPDATE_NO_START") != "1";
        var info = new ProcessStartInfo(downloadedExe)
        {
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(downloadedExe) ?? "",
            Arguments = $"--apply-update \"{target}\" {Environment.ProcessId}{(startAfter ? "" : " --no-start")}",
        };
        return Process.Start(info) ?? throw new InvalidOperationException("не удалось запустить обновлённый файл");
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
