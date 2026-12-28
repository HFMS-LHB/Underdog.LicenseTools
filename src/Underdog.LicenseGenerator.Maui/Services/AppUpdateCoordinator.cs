using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Maui.ApplicationModel;

using Underdog.LicenseGenerator.Core.Updates;

namespace Underdog.LicenseGenerator.Maui.Services;

public enum UpdateStatusTone
{
    Neutral,
    Info,
    Success,
    Error,
}

/// <summary>
/// 应用内更新状态协调器（单例）：
/// 统一维护检查状态、可用新版本、下载进度与本机更新配置，供启动静默检查与设置页共享。
/// </summary>
public sealed partial class AppUpdateCoordinator : ObservableObject
{
    private readonly IAppUpdateService _updateService;
    private readonly IAppUpdateSettingsStore _settingsStore;
    private readonly IAppUpdateInstaller _installer;

    private CancellationTokenSource? _downloadCts;
    private int _startupCheckTriggered;
    private bool _settingsLoaded;

    public AppUpdateCoordinator(
        IAppUpdateService updateService,
        IAppUpdateSettingsStore settingsStore,
        IAppUpdateInstaller installer)
    {
        _updateService = updateService;
        _settingsStore = settingsStore;
        _installer = installer;
    }

    [ObservableProperty]
    public partial bool AutoCheckOnStartup { get; set; } = true;

    [ObservableProperty]
    public partial string ProxyPrefix { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? IgnoredVersion { get; set; }

    [ObservableProperty]
    public partial DateTimeOffset? LastCheckedUtc { get; set; }

    [ObservableProperty]
    public partial bool IsChecking { get; set; }

    [ObservableProperty]
    public partial bool IsDownloading { get; set; }

    [ObservableProperty]
    public partial double DownloadProgress { get; set; }

    [ObservableProperty]
    public partial string DownloadProgressText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial UpdateStatusTone StatusTone { get; set; } = UpdateStatusTone.Neutral;

    [ObservableProperty]
    public partial bool ShowOpenReleaseFallback { get; set; }

    [ObservableProperty]
    public partial AppUpdateReleaseInfo? AvailableRelease { get; set; }

    [ObservableProperty]
    public partial string? CachedInstallerPath { get; set; }

    public string CurrentVersionString => AppInfo.Current.VersionString;

    public async Task EnsureSettingsLoadedAsync()
    {
        if (_settingsLoaded)
        {
            return;
        }

        var settings = await _settingsStore.LoadAsync();
        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            AutoCheckOnStartup = settings.AutoCheckOnStartup;
            ProxyPrefix = settings.ProxyPrefix;
            IgnoredVersion = settings.IgnoredVersion;
            LastCheckedUtc = settings.LastCheckedUtc;
            _settingsLoaded = true;
        });
    }

    public async Task<bool> SavePreferencesAsync(bool autoCheckOnStartup, string? proxyPrefix)
    {
        if (!AppUpdateUrlHelper.TryNormalizeProxyPrefix(proxyPrefix, out var normalizedProxy, out var error))
        {
            SetStatus(error ?? "加速前缀格式无效", UpdateStatusTone.Error, showFallback: false);
            return false;
        }

        var current = await _settingsStore.LoadAsync();
        current.AutoCheckOnStartup = autoCheckOnStartup;
        current.ProxyPrefix = normalizedProxy;
        await _settingsStore.SaveAsync(current);

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            AutoCheckOnStartup = autoCheckOnStartup;
            ProxyPrefix = normalizedProxy;
            if (StatusTone == UpdateStatusTone.Error && AvailableRelease == null)
            {
                StatusText = string.Empty;
                StatusTone = UpdateStatusTone.Neutral;
                ShowOpenReleaseFallback = false;
            }
            _settingsLoaded = true;
        });

        return true;
    }

    /// <summary>
    /// 启动静默检查（仅首次进入生效；24 小时节流；离线/失败静默忽略；发现未忽略新版本时弹出三按钮确认框）。
    /// </summary>
    public async Task TryStartupCheckAsync()
    {
        if (Interlocked.Exchange(ref _startupCheckTriggered, 1) != 0)
        {
            return;
        }

        try
        {
            await EnsureSettingsLoadedAsync();

            var settings = await _settingsStore.LoadAsync();
            var now = DateTimeOffset.UtcNow;
            if (!AppUpdateParser.ShouldAutoCheck(settings, now))
            {
                // 即使本次跳过网络检查，也静默清理与当前版本或更旧版本对应的过期安装包缓存。
                CleanupAlreadyInstalledCache();
                return;
            }

            var result = await _updateService.CheckForUpdateAsync(
                CurrentVersionString,
                _installer.PlatformKey,
                settings.ProxyPrefix);

            if (result.Status == AppUpdateCheckStatus.Failed)
            {
                // 离线或网络异常静默忽略，不打扰用户，也不写入节流时间。
                return;
            }

            settings.LastCheckedUtc = DateTimeOffset.UtcNow;
            await _settingsStore.SaveAsync(settings);

            await MainThread.InvokeOnMainThreadAsync(() => LastCheckedUtc = settings.LastCheckedUtc);

            if (!result.IsUpdateAvailable || result.LatestRelease == null)
            {
                _updateService.CleanupObsoleteCache();
                return;
            }

            var release = result.LatestRelease;
            var cachedPath = await _updateService.TryGetVerifiedCachedInstallerAsync(release);
            _updateService.CleanupObsoleteCache(keepFileName: cachedPath != null ? release.Asset.FileName : null);

            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                AvailableRelease = release;
                CachedInstallerPath = cachedPath;
                SetStatus(
                    cachedPath != null ? $"已就绪 v{release.VersionText}" : $"发现新版本 v{release.VersionText}",
                    UpdateStatusTone.Info,
                    showFallback: false);
            });

            if (AppUpdateParser.IsVersionIgnored(settings, release.Version))
            {
                return;
            }

            var action = await _installer.ShowStartupUpdatePromptAsync(release);
            if (action == StartupUpdatePromptAction.IgnoreVersion)
            {
                await IgnoreAvailableVersionAsync();
            }
            else if (action == StartupUpdatePromptAction.UpdateNow)
            {
                await MainThread.InvokeOnMainThreadAsync(() => AppShell.NavigateToSectionAsync("settings"));
                await DownloadAndInstallAsync();
            }
        }
        catch (Exception)
        {
            // 启动静默检查不向用户抛出异常。
        }
    }

    public async Task CheckManuallyAsync()
    {
        if (IsChecking || IsDownloading)
        {
            return;
        }

        await EnsureSettingsLoadedAsync();
        if (!await SavePreferencesAsync(AutoCheckOnStartup, ProxyPrefix))
        {
            return;
        }

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            IsChecking = true;
            ShowOpenReleaseFallback = false;
            SetStatus("正在检查更新…", UpdateStatusTone.Neutral, showFallback: false);
        });

        try
        {
            var result = await _updateService.CheckForUpdateAsync(
                CurrentVersionString,
                _installer.PlatformKey,
                ProxyPrefix);

            if (result.Status == AppUpdateCheckStatus.Failed)
            {
                SetStatus(result.ErrorMessage ?? "检查更新失败，请重试", UpdateStatusTone.Error, showFallback: true);
                return;
            }

            var settings = await _settingsStore.LoadAsync();
            settings.LastCheckedUtc = DateTimeOffset.UtcNow;
            await _settingsStore.SaveAsync(settings);
            await MainThread.InvokeOnMainThreadAsync(() => LastCheckedUtc = settings.LastCheckedUtc);

            if (result.Status == AppUpdateCheckStatus.NoPlatformAsset)
            {
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    AvailableRelease = null;
                    CachedInstallerPath = null;
                });
                SetStatus(result.ErrorMessage ?? "未找到当前平台安装包", UpdateStatusTone.Error, showFallback: true);
                return;
            }

            if (!result.IsUpdateAvailable || result.LatestRelease == null)
            {
                _updateService.CleanupObsoleteCache();
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    AvailableRelease = null;
                    CachedInstallerPath = null;
                });
                SetStatus("已是最新版本", UpdateStatusTone.Success, showFallback: false);
                return;
            }

            var release = result.LatestRelease;
            var cachedPath = await _updateService.TryGetVerifiedCachedInstallerAsync(release);
            _updateService.CleanupObsoleteCache(keepFileName: cachedPath != null ? release.Asset.FileName : null);

            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                AvailableRelease = release;
                CachedInstallerPath = cachedPath;
            });

            var statusMsg = cachedPath != null
                ? $"已下载 v{release.VersionText}，可安装"
                : result.UsedDirectFallback
                    ? $"发现新版本 v{release.VersionText}（已直连）"
                    : $"发现新版本 v{release.VersionText}";
            SetStatus(statusMsg, UpdateStatusTone.Info, showFallback: false);
        }
        catch (Exception)
        {
            SetStatus("检查更新失败，请检查网络", UpdateStatusTone.Error, showFallback: true);
        }
        finally
        {
            await MainThread.InvokeOnMainThreadAsync(() => IsChecking = false);
        }
    }

    public async Task DownloadAndInstallAsync()
    {
        if (IsDownloading || AvailableRelease == null)
        {
            return;
        }

        await EnsureSettingsLoadedAsync();
        if (!await SavePreferencesAsync(AutoCheckOnStartup, ProxyPrefix))
        {
            return;
        }

        var release = AvailableRelease;

        // 用户主动安装时清除“忽略此版本”标记。
        if (string.Equals(IgnoredVersion, release.VersionText, StringComparison.OrdinalIgnoreCase))
        {
            await SetIgnoredVersionAsync(null);
        }

        // 若本地已有通过完整性校验的同版本安装包，直接唤起安装，避免重复下载。
        var verifiedCached = await _updateService.TryGetVerifiedCachedInstallerAsync(release);
        if (verifiedCached != null)
        {
            await MainThread.InvokeOnMainThreadAsync(() => CachedInstallerPath = verifiedCached);
            await LaunchInstallerAsync(verifiedCached);
            return;
        }

        var cts = new CancellationTokenSource();
        _downloadCts = cts;

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            IsDownloading = true;
            DownloadProgress = 0;
            DownloadProgressText = "准备下载…";
            SetStatus($"正在下载 v{release.VersionText}…", UpdateStatusTone.Neutral, showFallback: false);
        });

        try
        {
            var progress = new Progress<AppUpdateDownloadProgress>(p =>
            {
                var fraction = p.Fraction ?? 0;
                var text = FormatProgressText(p);
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    DownloadProgress = fraction;
                    DownloadProgressText = text;
                });
            });

            var downloadResult = await _updateService.DownloadUpdateAsync(
                release,
                ProxyPrefix,
                progress,
                cts.Token);

            if (downloadResult.WasCancelled)
            {
                SetStatus("已取消下载", UpdateStatusTone.Neutral, showFallback: false);
                return;
            }

            if (!downloadResult.Succeeded || string.IsNullOrWhiteSpace(downloadResult.FilePath))
            {
                SetStatus(downloadResult.ErrorMessage ?? "下载失败，请重试", UpdateStatusTone.Error, showFallback: true);
                return;
            }

            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                CachedInstallerPath = downloadResult.FilePath;
                DownloadProgress = 1.0;
                DownloadProgressText = "校验通过";
            });

            await LaunchInstallerAsync(downloadResult.FilePath);
        }
        catch (OperationCanceledException)
        {
            SetStatus("已取消下载", UpdateStatusTone.Neutral, showFallback: false);
        }
        catch (Exception)
        {
            SetStatus("下载安装包失败，请重试", UpdateStatusTone.Error, showFallback: true);
        }
        finally
        {
            if (ReferenceEquals(_downloadCts, cts))
            {
                _downloadCts = null;
            }

            cts.Dispose();
            await MainThread.InvokeOnMainThreadAsync(() => IsDownloading = false);
        }
    }

    public void CancelDownload()
    {
        try
        {
            _downloadCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public async Task IgnoreAvailableVersionAsync()
    {
        if (AvailableRelease == null)
        {
            return;
        }

        var targetVersion = AvailableRelease.VersionText;
        await SetIgnoredVersionAsync(targetVersion);
        SetStatus($"已忽略 v{targetVersion}", UpdateStatusTone.Neutral, showFallback: false);
    }

    public Task OpenReleasePageAsync()
        => _installer.OpenReleasePageAsync(AvailableRelease?.ReleaseUrl ?? AppUpdateConstants.DefaultReleasesPageUrl);

    private async Task LaunchInstallerAsync(string installerPath)
    {
        var installResult = await _installer.InstallAsync(installerPath);
        switch (installResult.Status)
        {
            case AppUpdateInstallStatus.Launched:
                SetStatus(installResult.Message ?? "已打开安装程序", UpdateStatusTone.Success, showFallback: true);
                break;
            case AppUpdateInstallStatus.PermissionRequired:
                SetStatus(installResult.Message ?? "请允许安装未知应用后返回重试", UpdateStatusTone.Info, showFallback: false);
                break;
            default:
                SetStatus(installResult.Message ?? "唤起安装失败，请打开发布页", UpdateStatusTone.Error, showFallback: true);
                break;
        }
    }

    private async Task SetIgnoredVersionAsync(string? version)
    {
        var settings = await _settingsStore.LoadAsync();
        settings.IgnoredVersion = version;
        await _settingsStore.SaveAsync(settings);
        await MainThread.InvokeOnMainThreadAsync(() => IgnoredVersion = version);
    }

    private void CleanupAlreadyInstalledCache()
    {
        if (!SemanticVersion.TryParse(CurrentVersionString, out var current))
        {
            return;
        }

        // 清理文件名中版本 <= 当前版本的缓存包（或临时 .part 文件）
        try
        {
            var dir = Path.Combine(FileSystem.CacheDirectory, "updates");
            if (!Directory.Exists(dir))
            {
                return;
            }

            foreach (var file in Directory.EnumerateFiles(dir))
            {
                var name = Path.GetFileName(file);
                if (name.EndsWith(".part", StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(file);
                    continue;
                }

                // UnderdogLicenseTools-<version>-...
                var prefix = "UnderdogLicenseTools-";
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    var rest = name[prefix.Length..];
                    var nextDash = rest.IndexOf('-');
                    if (nextDash > 0 && SemanticVersion.TryParse(rest[..nextDash], out var pkgVer) && pkgVer <= current)
                    {
                        File.Delete(file);
                    }
                }
            }
        }
        catch (Exception)
        {
            // 清理缓存失败不影响启动。
        }
    }

    private void SetStatus(string text, UpdateStatusTone tone, bool showFallback)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            StatusText = text;
            StatusTone = tone;
            ShowOpenReleaseFallback = showFallback;
        });
    }

    private static string FormatProgressText(AppUpdateDownloadProgress progress)
    {
        var receivedMb = progress.BytesReceived / (1024.0 * 1024.0);
        if (progress.TotalBytes is > 0)
        {
            var totalMb = progress.TotalBytes.Value / (1024.0 * 1024.0);
            var percent = (int)Math.Round((progress.Fraction ?? 0) * 100);
            return $"{percent}% · {receivedMb:F1} / {totalMb:F1} MB";
        }

        return $"已下载 {receivedMb:F1} MB";
    }
}
