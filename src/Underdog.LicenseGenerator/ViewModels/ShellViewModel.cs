using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Underdog.LicenseGenerator.Services;
using Underdog.LicenseGenerator.Views.Pages;

using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace Underdog.LicenseGenerator.ViewModels
{
    /// <summary>
    /// 应用外壳：导航项和两个页面的 ViewModel。
    /// </summary>
    public partial class ShellViewModel : ObservableObject
    {
        public ShellViewModel(IDialogService dialogs, LicenseWorkspace workspace)
        {
            MachineCode = new MachineCodeViewModel(dialogs, workspace);
            License = new LicenseViewModel(dialogs, workspace);

            NavigationItems = new ObservableCollection<NavigationViewItem>
            {
                new()
                {
                    Content = "机器码",
                    Icon = new SymbolIcon { Symbol = SymbolRegular.Fingerprint24 },
                    TargetPageType = typeof(MachineCodePage),
                },
                new()
                {
                    Content = "授权文件",
                    Icon = new SymbolIcon { Symbol = SymbolRegular.Key24 },
                    TargetPageType = typeof(LicensePage),
                },
            };

            NavigationFooter = new ObservableCollection<NavigationViewItem>
            {
                new()
                {
                    Content = "关于",
                    Icon = new SymbolIcon { Symbol = SymbolRegular.Info24 },
                    TargetPageType = typeof(AboutPage),
                },
            };
        }

        public string ApplicationTitle => "Underdog 离线授权工具";

        public string VersionText
            => "v" + (typeof(ShellViewModel).Assembly.GetName().Version?.ToString(3) ?? "1.0.0");

        public SymbolRegular ThemeIcon
            => ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Dark
                ? SymbolRegular.WeatherSunny24
                : SymbolRegular.WeatherMoon24;

        public MachineCodeViewModel MachineCode { get; }

        public LicenseViewModel License { get; }

        public ObservableCollection<NavigationViewItem> NavigationItems { get; }

        public ObservableCollection<NavigationViewItem> NavigationFooter { get; }

        [RelayCommand]
        private void ToggleTheme()
        {
            var current = ApplicationThemeManager.GetAppTheme();
            var next = current == ApplicationTheme.Dark ? ApplicationTheme.Light : ApplicationTheme.Dark;
            ApplicationThemeManager.Apply(next);
            OnPropertyChanged(nameof(ThemeIcon));
        }
    }
}
