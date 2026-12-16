using Underdog.LicenseGenerator.Maui.Views;

namespace Underdog.LicenseGenerator.Maui;

public partial class AppShell : Shell
{
    public AppShell(
        LicensePage licensePage,
        KeysPage keysPage,
        MachineCodePage machineCodePage,
        SettingsPage settingsPage,
        AboutPage aboutPage)
    {
        InitializeComponent();

        if (OperatingSystem.IsWindows())
        {
            // Windows 桌面端采用常驻侧边导航，减少切页点击成本。
            FlyoutBehavior = FlyoutBehavior.Locked;
            Items.Add(CreateFlyoutItem("授权签发", "license", licensePage));
            Items.Add(CreateFlyoutItem("密钥管理", "keys", keysPage));
            Items.Add(CreateFlyoutItem("本机机器码", "machine", machineCodePage));
            Items.Add(CreateFlyoutItem("设置", "settings", settingsPage));
            Items.Add(CreateFlyoutItem("关于", "about", aboutPage));
        }
        else
        {
            // Android 移动端采用底部主导航，单手高频切换；“关于”由设置页进入。
            FlyoutBehavior = FlyoutBehavior.Disabled;
            var tabBar = new TabBar();
            tabBar.Items.Add(CreateShellSection("授权", "license", licensePage));
            tabBar.Items.Add(CreateShellSection("密钥", "keys", keysPage));
            tabBar.Items.Add(CreateShellSection("设置", "settings", settingsPage));
            Items.Add(tabBar);
        }
    }

    public static Task NavigateToSectionAsync(string route)
    {
        if (Current == null)
        {
            return Task.CompletedTask;
        }

        return Current.GoToAsync($"//{route}");
    }

    private static FlyoutItem CreateFlyoutItem(string title, string route, Page page)
    {
        var item = new FlyoutItem
        {
            Title = title,
            Route = route + "_root",
        };
        item.Items.Add(CreateShellSection(title, route, page));
        return item;
    }

    private static Tab CreateShellSection(string title, string route, Page page)
    {
        var tab = new Tab { Title = title };
        tab.Items.Add(new ShellContent
        {
            Title = title,
            Route = route,
            Content = page,
        });
        return tab;
    }
}
