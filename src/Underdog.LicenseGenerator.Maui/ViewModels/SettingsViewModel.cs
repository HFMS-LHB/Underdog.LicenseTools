using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Underdog.LicenseGenerator.Maui.Services;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly IWebDavSettingsStore _webDavSettingsStore;

    public SettingsViewModel(IWebDavSettingsStore webDavSettingsStore)
    {
        _webDavSettingsStore = webDavSettingsStore;
        CurrentTheme = ThemeService.Load();
        WebDavSummaryText = "密钥记录保存在本机；可备份到 WebDAV 或从云端合并恢复。";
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

    public bool ShowAboutCard => !OperatingSystem.IsWindows();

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

    public async Task RefreshSummaryAsync()
    {
        try
        {
            var settings = await _webDavSettingsStore.LoadAsync();
            if (!WebDavBackupService.IsConfigured(settings))
            {
                WebDavSummaryText = "尚未配置 WebDAV 服务器；点击进入设置地址与凭据。";
                return;
            }

            var autoText = settings.AutoBackupEnabled ? "自动备份已开启" : "手动备份";
            var lastText = settings.LastBackupUtc is { } time
                ? $"上次备份：{time.ToLocalTime():yyyy-MM-dd HH:mm}"
                : "尚未执行过备份";
            WebDavSummaryText = $"已配置 WebDAV · {autoText} · {lastText}";
        }
        catch (Exception)
        {
            WebDavSummaryText = "密钥记录保存在本机；可备份到 WebDAV 或从云端合并恢复。";
        }
    }
}
