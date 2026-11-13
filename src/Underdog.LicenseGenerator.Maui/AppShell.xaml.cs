using Underdog.LicenseGenerator.Maui.Views;

namespace Underdog.LicenseGenerator.Maui;

public partial class AppShell : Shell
{
    public AppShell(LicensePage licensePage, KeysPage keysPage, MachineCodePage machineCodePage, SettingsPage settingsPage, AboutPage aboutPage)
    {
        InitializeComponent();

        Items.Add(CreateItem("授权文件", "license", licensePage));
        Items.Add(CreateItem("密钥管理", "keys", keysPage));

        // 机器码采集依赖 Windows WMI/注册表；Android 端只做授权签发。
        if (OperatingSystem.IsWindows())
        {
            Items.Add(CreateItem("机器码", "machine", machineCodePage));
        }

        Items.Add(CreateItem("设置", "settings", settingsPage));
        Items.Add(CreateItem("关于", "about", aboutPage));
    }

    private static FlyoutItem CreateItem(string title, string route, Page page)
    {
        var tab = new Tab { Title = title };
        tab.Items.Add(new ShellContent
        {
            Title = title,
            Route = route,
            Content = page,
        });

        var item = new FlyoutItem { Title = title };
        item.Items.Add(tab);
        return item;
    }
}
