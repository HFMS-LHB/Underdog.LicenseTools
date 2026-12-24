using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.ApplicationModel;

using Underdog.LicenseGenerator.Maui.Services;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly IWebDavSettingsStore _webDavSettingsStore;

    public SettingsViewModel(IWebDavSettingsStore webDavSettingsStore)
    {
        _webDavSettingsStore = webDavSettingsStore;
        CurrentTheme = ThemeService.Load();
        WebDavSummaryText = "未配置";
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

    public bool ShowToolsCard => !OperatingSystem.IsWindows();

    public string VersionText => "v" + AppInfo.Current.VersionString;

    public string BuildText => "Build " + AppInfo.Current.BuildString;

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
}
