using System.ComponentModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.ApplicationModel;

using Underdog.LicenseGenerator.Core.Updates;
using Underdog.LicenseGenerator.Maui.Services;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly IWebDavSettingsStore _webDavSettingsStore;
    private readonly AppUpdateCoordinator _updateCoordinator;
    private bool _isSyncingCoordinator;

    public SettingsViewModel(
        IWebDavSettingsStore webDavSettingsStore,
        AppUpdateCoordinator updateCoordinator)
    {
        _webDavSettingsStore = webDavSettingsStore;
        _updateCoordinator = updateCoordinator;
        CurrentTheme = ThemeService.Load();
        WebDavSummaryText = "未配置";

        _updateCoordinator.PropertyChanged += OnUpdateCoordinatorPropertyChanged;
        SyncFromCoordinator();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSystemTheme))]
    [NotifyPropertyChangedFor(nameof(IsLightTheme))]
    [NotifyPropertyChangedFor(nameof(IsDarkTheme))]
    public partial string CurrentTheme { get; set; }

    public bool IsSystemTheme => CurrentTheme == ThemeService.System;

    public bool IsLightTheme => CurrentTheme == ThemeService.Light;

    public bool IsDarkTheme => CurrentTheme == ThemeService.Dark;

    [ObservableProperty]
    public partial string WebDavSummaryText { get; set; }

    // Android 与 Windows 均已在侧边菜单提供独立的“授权校验与反解 / 辅助工具”入口
    public bool ShowToolsCard => false;

    public string VersionText => "v" + AppInfo.Current.VersionString;

    public string BuildText => "Build " + AppInfo.Current.BuildString;

    // ── 应用更新状态 ────────────────────────────────────────────

    [ObservableProperty]
    public partial bool AutoCheckOnStartup { get; set; } = true;

    [ObservableProperty]
    public partial string UpdateProxyPrefix { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ProxySavedHint { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReleaseNotesToggleText))]
    public partial bool IsReleaseNotesExpanded { get; set; }

    public bool IsCheckingUpdate => _updateCoordinator.IsChecking;

    public bool IsDownloadingUpdate => _updateCoordinator.IsDownloading;

    public bool CanCheckForUpdate => !_updateCoordinator.IsChecking && !_updateCoordinator.IsDownloading;

    public string CheckUpdateButtonText => _updateCoordinator.IsChecking ? "检查中…" : "检查更新";

    public double UpdateDownloadProgress => _updateCoordinator.DownloadProgress;

    public string UpdateDownloadProgressText => _updateCoordinator.DownloadProgressText;

    public string UpdateStatusText => _updateCoordinator.StatusText;

    public bool HasUpdateStatus => !string.IsNullOrWhiteSpace(_updateCoordinator.StatusText);

    public bool IsUpdateStatusError => _updateCoordinator.StatusTone == UpdateStatusTone.Error;

    public bool IsUpdateStatusSuccess => _updateCoordinator.StatusTone == UpdateStatusTone.Success;

    public bool IsUpdateStatusInfo => _updateCoordinator.StatusTone == UpdateStatusTone.Info;

    public bool IsUpdateStatusNeutral => _updateCoordinator.StatusTone == UpdateStatusTone.Neutral;

    public bool ShowOpenReleasePage =>
        _updateCoordinator.ShowOpenReleaseFallback || _updateCoordinator.AvailableRelease != null;

    public bool HasAvailableUpdate => _updateCoordinator.AvailableRelease != null && !_updateCoordinator.IsDownloading;

    public string AvailableVersionTitle => _updateCoordinator.AvailableRelease is { } rel
        ? $"v{rel.VersionText}" + (rel.Asset.Size > 0 ? $" · {rel.Asset.Size / (1024.0 * 1024.0):F1} MB" : string.Empty)
        : string.Empty;

    public string PrimaryInstallButtonText => !string.IsNullOrWhiteSpace(_updateCoordinator.CachedInstallerPath)
        ? "立即安装"
        : "下载并安装";

    public bool CanIgnoreAvailableUpdate =>
        _updateCoordinator.AvailableRelease is { } rel
        && !string.Equals(_updateCoordinator.IgnoredVersion, rel.VersionText, StringComparison.OrdinalIgnoreCase);

    public bool HasReleaseNotes => !string.IsNullOrWhiteSpace(_updateCoordinator.AvailableRelease?.Notes);

    public string ReleaseNotesText => _updateCoordinator.AvailableRelease?.Notes ?? string.Empty;

    public string ReleaseNotesToggleText => IsReleaseNotesExpanded ? "收起说明" : "更新说明";

    partial void OnAutoCheckOnStartupChanged(bool value)
    {
        if (_isSyncingCoordinator)
        {
            return;
        }

        _ = PersistAutoCheckAsync(value);
    }

    partial void OnUpdateProxyPrefixChanged(string value)
    {
        if (!string.IsNullOrEmpty(ProxySavedHint))
        {
            ProxySavedHint = string.Empty;
        }
    }

    [RelayCommand]
    private void SelectTheme(string? theme)
    {
        var resolved = theme switch
        {
            ThemeService.Light => ThemeService.Light,
            ThemeService.Dark => ThemeService.Dark,
            _ => ThemeService.System,
        };

        CurrentTheme = resolved;
        ThemeService.Save(resolved);
        ThemeService.Apply(resolved);
    }

    [RelayCommand]
    private async Task CheckForUpdateAsync()
    {
        ProxySavedHint = string.Empty;
        _updateCoordinator.AutoCheckOnStartup = AutoCheckOnStartup;
        _updateCoordinator.ProxyPrefix = UpdateProxyPrefix;
        await _updateCoordinator.CheckManuallyAsync();
        SyncFromCoordinator();
    }

    [RelayCommand]
    private async Task DownloadAndInstallUpdateAsync()
    {
        ProxySavedHint = string.Empty;
        _updateCoordinator.AutoCheckOnStartup = AutoCheckOnStartup;
        _updateCoordinator.ProxyPrefix = UpdateProxyPrefix;
        await _updateCoordinator.DownloadAndInstallAsync();
    }

    [RelayCommand]
    private void CancelUpdateDownload()
    {
        _updateCoordinator.CancelDownload();
    }

    [RelayCommand]
    private Task IgnoreAvailableUpdateAsync()
        => _updateCoordinator.IgnoreAvailableVersionAsync();

    [RelayCommand]
    private Task OpenReleasePageAsync()
        => _updateCoordinator.OpenReleasePageAsync();

    [RelayCommand]
    private async Task SaveProxyPrefixAsync()
    {
        var saved = await _updateCoordinator.SavePreferencesAsync(AutoCheckOnStartup, UpdateProxyPrefix);
        if (saved)
        {
            SyncFromCoordinator();
            ProxySavedHint = "已保存";
        }
        else
        {
            ProxySavedHint = string.Empty;
        }
    }

    [RelayCommand]
    private void ToggleReleaseNotes()
    {
        IsReleaseNotesExpanded = !IsReleaseNotesExpanded;
    }

    public async Task RefreshSummaryAsync()
    {
        await _updateCoordinator.EnsureSettingsLoadedAsync();
        SyncFromCoordinator();

        try
        {
            var settings = await _webDavSettingsStore.LoadAsync();
            if (!WebDavBackupService.IsConfigured(settings))
            {
                WebDavSummaryText = "未配置";
                return;
            }

            var autoText = settings.AutoBackupEnabled ? "自动备份" : "手动备份";
            var lastText = settings.LastBackupUtc is { } time
                ? $"上次 {time.ToLocalTime():MM-dd HH:mm}"
                : "尚未备份";
            WebDavSummaryText = $"{autoText} · {lastText}";
        }
        catch (Exception)
        {
            WebDavSummaryText = "未配置";
        }
    }

    private async Task PersistAutoCheckAsync(bool enabled)
    {
        await _updateCoordinator.SavePreferencesAsync(enabled, _updateCoordinator.ProxyPrefix);
    }

    private void SyncFromCoordinator()
    {
        _isSyncingCoordinator = true;
        try
        {
            AutoCheckOnStartup = _updateCoordinator.AutoCheckOnStartup;
            UpdateProxyPrefix = _updateCoordinator.ProxyPrefix;
        }
        finally
        {
            _isSyncingCoordinator = false;
        }

        NotifyAllUpdateProperties();
    }

    private void OnUpdateCoordinatorPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppUpdateCoordinator.AutoCheckOnStartup) or nameof(AppUpdateCoordinator.ProxyPrefix))
        {
            _isSyncingCoordinator = true;
            try
            {
                AutoCheckOnStartup = _updateCoordinator.AutoCheckOnStartup;
                UpdateProxyPrefix = _updateCoordinator.ProxyPrefix;
            }
            finally
            {
                _isSyncingCoordinator = false;
            }
        }

        NotifyAllUpdateProperties();
    }

    private void NotifyAllUpdateProperties()
    {
        OnPropertyChanged(nameof(IsCheckingUpdate));
        OnPropertyChanged(nameof(IsDownloadingUpdate));
        OnPropertyChanged(nameof(CanCheckForUpdate));
        OnPropertyChanged(nameof(CheckUpdateButtonText));
        OnPropertyChanged(nameof(UpdateDownloadProgress));
        OnPropertyChanged(nameof(UpdateDownloadProgressText));
        OnPropertyChanged(nameof(UpdateStatusText));
        OnPropertyChanged(nameof(HasUpdateStatus));
        OnPropertyChanged(nameof(IsUpdateStatusError));
        OnPropertyChanged(nameof(IsUpdateStatusSuccess));
        OnPropertyChanged(nameof(IsUpdateStatusInfo));
        OnPropertyChanged(nameof(IsUpdateStatusNeutral));
        OnPropertyChanged(nameof(ShowOpenReleasePage));
        OnPropertyChanged(nameof(HasAvailableUpdate));
        OnPropertyChanged(nameof(AvailableVersionTitle));
        OnPropertyChanged(nameof(PrimaryInstallButtonText));
        OnPropertyChanged(nameof(CanIgnoreAvailableUpdate));
        OnPropertyChanged(nameof(HasReleaseNotes));
        OnPropertyChanged(nameof(ReleaseNotesText));
    }
}
