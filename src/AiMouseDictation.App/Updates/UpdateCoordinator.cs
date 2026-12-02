using System.IO;
using AiMouseDictation.Core;
using System.Net.Http;
using System.Windows;
using AiMouseDictation.Core.Updates;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.App.Updates;

public enum UpdateStatus { Idle, Checking, UpToDate, Available, Downloading, ReadyToInstall, Failed }

/// <summary>Checks for a newer release, downloads it on request and swaps the running exe for it.
/// State changes raise <see cref="Changed"/> on the UI thread so the About page and the tray can refresh.</summary>
public sealed class UpdateCoordinator(UpdateService service, Action beforeRestart, Action? beforeForcedExit = null)
{
    public UpdateService Service { get; } = service;
    public UpdateStatus Status { get; private set; } = UpdateStatus.Idle;
    public ReleaseInfo? Release { get; private set; }
    public string Message { get; private set; } = "";
    public double Progress { get; private set; }
    public string DownloadedPath { get; private set; } = "";
    public DateTimeOffset? LastCheck { get; private set; }
    /// <summary>Set when a newer release was found by the automatic check (the tray shows a balloon once).</summary>
    public bool Announced { get; set; }

    public event Action? Changed;

    /// <summary>The first release whose exe understands `--apply-update`.</summary>
    public static readonly Version FirstSelfInstallingVersion = new(0, 1, 4);

    private void Set(UpdateStatus status, string message = "")
    {
        Status = status;
        Message = message;
        LastCheck = status is UpdateStatus.UpToDate or UpdateStatus.Available or UpdateStatus.Failed ? DateTimeOffset.Now : LastCheck;
        Application.Current.Dispatcher.BeginInvoke(() => Changed?.Invoke());
    }

    public string CurrentVersion => Service.CurrentVersion;
    public bool IsDeveloperBuild => UpdateService.IsDeveloperBuild(Service.CurrentVersion);

    public async Task CheckAsync(bool automatic, CancellationToken ct = default)
    {
        if (Status is UpdateStatus.Checking or UpdateStatus.Downloading or UpdateStatus.ReadyToInstall)
            return;
        Set(UpdateStatus.Checking, automatic ? "" : T("Проверяю…"));
        try
        {
            var release = await service.CheckAsync(ct);
            if (release is null)
            {
                Set(UpdateStatus.UpToDate, T("Релиз для Windows не найден — проверьте страницу проекта."));
                return;
            }
            if (!service.IsNewer(release))
            {
                Release = release;
                Set(UpdateStatus.UpToDate, T("У вас последняя версия ({0}).", release.Tag));
                return;
            }
            Release = release;
            Set(UpdateStatus.Available, T("Доступна версия {0} ({1}).", release.Version, release.Tag));
            AppLog.Info($"update available: {release.Tag} (running {Service.CurrentVersion})");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            AppLog.Warn($"update check failed: {e.Message}");
            Set(UpdateStatus.Failed, T("Не удалось проверить обновления: ") + (e.InnerException?.Message ?? e.Message));
        }
    }

    public async Task DownloadAsync(CancellationToken ct = default)
    {
        if (Release is null)
            return;
        Set(UpdateStatus.Downloading, T("Скачиваю…"));
        Progress = 0;
        try
        {
            DownloadedPath = await service.DownloadAsync(Release, new Progress<double>(p =>
            {
                Progress = p;
                Application.Current.Dispatcher.BeginInvoke(() => Changed?.Invoke());
            }), ct);
            // A copy in Program Files is updated by the setup: Windows will ask for permission.
            Set(UpdateStatus.ReadyToInstall, Path.GetFileName(DownloadedPath).StartsWith(UpdateService.SetupAssetPrefix, StringComparison.Ordinal)
                ? T("Скачано. Обновление выполнит установщик — Windows запросит разрешение.")
                : T("Скачано. Перезапустите программу, чтобы применить обновление."));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidDataException or IOException or InvalidOperationException)
        {
            AppLog.Warn($"update download failed: {e.Message}");
            Set(UpdateStatus.Failed, T("Не удалось скачать обновление: ") + e.Message);
        }
    }

    /// <summary>Hands over to the downloaded exe: it waits for this process to exit, replaces the file and starts the new version.</summary>
    public bool InstallAndRestart()
    {
        if (Status != UpdateStatus.ReadyToInstall || DownloadedPath.Length == 0 || !File.Exists(DownloadedPath))
            return false;
        if (Release is { } release && release.Version < FirstSelfInstallingVersion)
        {
            // A release older than the updater cannot install itself: it would just start as a second copy.
            Set(UpdateStatus.Failed, T("Версию {0} нужно установить вручную: скачайте файл по ссылке «Открыть страницу релиза» и замените им программу.", release.Version));
            return false;
        }
        try
        {
            UpdateService.LaunchInstaller(DownloadedPath);
            beforeRestart();
            // The installer replaces the file only once this process is gone. Should the shutdown hang,
            // the process is ended a few seconds later anyway: one copy before the update, one after it, never two.
            Task.Run(() =>
            {
                Thread.Sleep(4000);
                try { beforeForcedExit?.Invoke(); } catch { }
                Environment.Exit(0);
            });
            Application.Current.Shutdown();
            return true;
        }
        catch (Exception e)
        {
            AppLog.Error("update install failed", e);
            Set(UpdateStatus.Failed, T("Не удалось запустить обновление: ") + e.Message);
            return false;
        }
    }
}
