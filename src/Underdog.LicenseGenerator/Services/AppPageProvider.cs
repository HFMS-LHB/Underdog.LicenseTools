using System;

using Underdog.LicenseGenerator.Services;
using Underdog.LicenseGenerator.ViewModels;
using Underdog.LicenseGenerator.Views.Pages;

using Wpf.Ui.Abstractions;

namespace Underdog.LicenseGenerator.Services
{
    /// <summary>
    /// 为 WPF UI 的 NavigationView 提供页面实例，并注入对应的 ViewModel。
    /// </summary>
    public sealed class AppPageProvider : INavigationViewPageProvider
    {
        private readonly ShellViewModel _shell;

        public AppPageProvider(ShellViewModel shell)
        {
            _shell = shell;
        }

        public object? GetPage(Type pageType)
        {
            if (pageType == typeof(MachineCodePage))
            {
                return new MachineCodePage { DataContext = _shell.MachineCode };
            }

            if (pageType == typeof(LicensePage))
            {
                return new LicensePage { DataContext = _shell.License };
            }

            if (pageType == typeof(AboutPage))
            {
                return new AboutPage { DataContext = _shell };
            }

            return null;
        }
    }
}
