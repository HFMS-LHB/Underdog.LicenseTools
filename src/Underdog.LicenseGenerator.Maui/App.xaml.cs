using Microsoft.Extensions.DependencyInjection;

using Underdog.LicenseGenerator.Maui.Services;

namespace Underdog.LicenseGenerator.Maui;

public partial class App : Application
{
    private readonly IServiceProvider _services;

    public App(IServiceProvider services)
    {
        _services = services;
        InitializeComponent();
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        // 启动时应用上次选择的主题（跟随系统 / 浅色 / 深色）。
        ThemeService.Apply(ThemeService.Load());
        var window = new Window(_services.GetRequiredService<AppShell>())
        {
            Title = "码上授权",
        };

        if (OperatingSystem.IsWindows())
        {
            window.Width = 1280;
            window.Height = 840;
            window.MinimumWidth = 860;
            window.MinimumHeight = 620;
        }

        return window;
    }
}
