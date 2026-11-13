using System.Collections.ObjectModel;
using System.Linq;

using CommunityToolkit.Mvvm.ComponentModel;

using Underdog.LicenseGenerator.Maui.Services;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

public sealed record ThemeOption(string Value, string Label);

public sealed partial class SettingsViewModel : ObservableObject
{
    public SettingsViewModel()
    {
        ThemeOptions = new ObservableCollection<ThemeOption>
        {
            new(ThemeService.System, "跟随系统"),
            new(ThemeService.Light, "浅色"),
            new(ThemeService.Dark, "深色"),
        };

        var current = ThemeService.Load();
        SelectedTheme = ThemeOptions.FirstOrDefault(option => option.Value == current) ?? ThemeOptions[0];
    }

    public ObservableCollection<ThemeOption> ThemeOptions { get; }

    [ObservableProperty]
    public partial ThemeOption SelectedTheme { get; set; }

    partial void OnSelectedThemeChanged(ThemeOption value)
    {
        ThemeService.Save(value.Value);
        ThemeService.Apply(value.Value);
    }
}
