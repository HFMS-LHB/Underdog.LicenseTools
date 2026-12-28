using Underdog.LicenseGenerator.Maui.Services;
using Underdog.LicenseGenerator.Maui.Views;

namespace Underdog.LicenseGenerator.Maui;

public partial class AppShell : Shell
{
    private readonly AppUpdateCoordinator _updateCoordinator;

    public AppShell(
        LicensePage licensePage,
        LedgerPage ledgerPage,
        DirectoryPage directoryPage,
        KeysPage keysPage,
        ToolsPage toolsPage,
        SettingsPage settingsPage,
        AppUpdateCoordinator updateCoordinator)
    {
        _updateCoordinator = updateCoordinator;
        InitializeComponent();
        Loaded += OnShellLoaded;

        if (OperatingSystem.IsWindows())
        {
            // Windows 桌面端常驻侧边导航（6 个清晰一级入口，“关于”已并入设置）
            FlyoutBehavior = FlyoutBehavior.Locked;
            SetNavBarIsVisible(licensePage, false);
            SetNavBarIsVisible(ledgerPage, false);
            SetNavBarIsVisible(directoryPage, false);
            SetNavBarIsVisible(keysPage, false);
            SetNavBarIsVisible(toolsPage, false);
            SetNavBarIsVisible(settingsPage, false);

            Items.Add(CreateFlyoutItem("授权签发", "license", "\uE8A5", licensePage));
            Items.Add(CreateFlyoutItem("签发台账", "ledger", "\uE81C", ledgerPage));
            Items.Add(CreateFlyoutItem("客户与方案", "directory", "\uE77B", directoryPage));
            Items.Add(CreateFlyoutItem("密钥管理", "keys", "\uE8D7", keysPage));
            Items.Add(CreateFlyoutItem("辅助工具", "tools", "\uE90F", toolsPage));
            Items.Add(CreateFlyoutItem("设置", "settings", "\uE713", settingsPage));
        }
        else
        {
            // Android 移动端底部主导航；外部校验与备份由设置页进入。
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

    private void OnShellLoaded(object? sender, EventArgs e)
    {
        Loaded -= OnShellLoaded;
        _ = _updateCoordinator.TryStartupCheckAsync();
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
