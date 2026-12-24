using Underdog.LicenseGenerator.Maui.Views;

namespace Underdog.LicenseGenerator.Maui;

public partial class AppShell : Shell
{
    public AppShell(
        LicensePage licensePage,
        LedgerPage ledgerPage,
        DirectoryPage directoryPage,
        KeysPage keysPage,
        MachineCodePage machineCodePage,
        SettingsPage settingsPage,
        AboutPage aboutPage)
    {
        InitializeComponent();

        if (OperatingSystem.IsWindows())
        {
            // Windows 桌面端采用常驻侧边导航 + WinUI 原生单层选中态与 Fluent 图标；
            // 一级页面隐藏默认大号 Shell NavBar，改用紧凑一致的页面顶栏。
            FlyoutBehavior = FlyoutBehavior.Locked;
            SetNavBarIsVisible(licensePage, false);
            SetNavBarIsVisible(ledgerPage, false);
            SetNavBarIsVisible(directoryPage, false);
            SetNavBarIsVisible(keysPage, false);
            SetNavBarIsVisible(machineCodePage, false);
            SetNavBarIsVisible(settingsPage, false);
            SetNavBarIsVisible(aboutPage, false);

            Items.Add(CreateFlyoutItem("授权签发", "license", "\uE8A5", licensePage));
            Items.Add(CreateFlyoutItem("签发台账", "ledger", "\uE81C", ledgerPage));
            Items.Add(CreateFlyoutItem("客户与方案", "directory", "\uE77B", directoryPage));
            Items.Add(CreateFlyoutItem("密钥管理", "keys", "\uE8D7", keysPage));
            Items.Add(CreateFlyoutItem("本机机器码", "machine", "\uE7F4", machineCodePage));
            Items.Add(CreateFlyoutItem("设置", "settings", "\uE713", settingsPage));
            Items.Add(CreateFlyoutItem("关于", "about", "\uE946", aboutPage));
        }
        else
        {
            // Android 移动端采用底部主导航，单手高频切换；“关于”由设置页进入。
            FlyoutBehavior = FlyoutBehavior.Disabled;
            var tabBar = new TabBar();
            tabBar.Items.Add(CreateShellSection("授权", "license", licensePage));
            tabBar.Items.Add(CreateShellSection("台账", "ledger", ledgerPage));
            tabBar.Items.Add(CreateShellSection("档案", "directory", directoryPage));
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

    private static FlyoutItem CreateFlyoutItem(string title, string route, string glyph, Page page)
    {
        var item = new FlyoutItem
        {
            Title = title,
            Route = route + "_root",
            StyleId = glyph,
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
