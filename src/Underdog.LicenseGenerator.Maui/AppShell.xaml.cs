using Microsoft.Maui.Controls.Shapes;

using Underdog.LicenseGenerator.Maui.Services;
using Underdog.LicenseGenerator.Maui.Views;

using MauiPath = Microsoft.Maui.Controls.Shapes.Path;

namespace Underdog.LicenseGenerator.Maui;

public partial class AppShell : Shell
{
    private readonly AppUpdateCoordinator _updateCoordinator;
    private readonly List<DrawerItemRef> _androidDrawerItems = [];
    private VerticalStackLayout? _androidDrawerRoot;
    private string _activeRoute = "license";

    // 统一 24x24 线性矢量图标（Phosphor 风格，1.75px 描边，跨平台零二进制依赖）
    private const string IconLicense = "M6.5,3.5 H14.5 L19,8 V19.5 A1.5,1.5 0 0 1 17.5,21 H6.5 A1.5,1.5 0 0 1 5,19.5 V5 A1.5,1.5 0 0 1 6.5,3.5 Z M14,3.5 V8.5 H19 M8.75,14 L11,16.25 L15.5,11.75";
    private const string IconLedger = "M4.5,6.5 H19.5 M4.5,12 H19.5 M4.5,17.5 H13.5 M16,17.5 L17.75,19.25 L20.5,16";
    private const string IconVerify = "M12,3 L19.5,6 V11.5 C19.5,16.2 16.3,19.8 12,21 C7.7,19.8 4.5,16.2 4.5,11.5 V6 L12,3 Z M9,12.25 L11.25,14.5 L15.5,10";
    private const string IconDirectory = "M9.5,4.5 A3.25,3.25 0 1 0 9.5,11 A3.25,3.25 0 1 0 9.5,4.5 Z M3.5,19.5 C3.5,16.2 6.2,14 9.5,14 C12.8,14 15.5,16.2 15.5,19.5 M15,5.3 A2.6,2.6 0 0 1 15,10.3 M16.8,14.4 C19,15 20.5,16.9 20.5,19.5";
    private const string IconKeys = "M15,4.5 A4.5,4.5 0 1 0 15,13.5 A4.5,4.5 0 1 0 15,4.5 Z M11.8,12.2 L4.5,19.5 H7.5 V17 H9.5";
    private const string IconBackup = "M7,17.5 C4.5,17.5 3,15.8 3,13.5 C3,11.5 4.4,9.8 6.4,9.5 C7.1,6.5 9.7,4.5 12.8,4.5 C16.3,4.5 19.1,7.1 19.4,10.5 C20.9,11.1 21.8,12.5 21.8,14.1 C21.8,16 20.2,17.5 18.2,17.5 H7 Z M12,15 V10.5 M9.8,12.7 L12,10.5 L14.2,12.7";
    private const string IconSettings = "M4,7 H9 M13,7 H20 M11,5 A2,2 0 1 0 11,9 A2,2 0 1 0 11,5 Z M4,12 H15 M19,12 H20 M17,10 A2,2 0 1 0 17,14 A2,2 0 1 0 17,10 Z M4,17 H7 M11,17 H20 M9,15 A2,2 0 1 0 9,19 A2,2 0 1 0 9,15 Z";

    public AppShell(
        LicensePage licensePage,
        LedgerPage ledgerPage,
        DirectoryPage directoryPage,
        KeysPage keysPage,
        ToolsPage toolsPage,
        BackupPage backupPage,
        SettingsPage settingsPage,
        AppUpdateCoordinator updateCoordinator)
    {
        _updateCoordinator = updateCoordinator;
        InitializeComponent();
        Loaded += OnShellLoaded;

        if (OperatingSystem.IsWindows())
        {
            // Windows 桌面端常驻侧边导航（7 个清晰一级入口，“备份与恢复”独立置入“设置”前一项）
            FlyoutBehavior = FlyoutBehavior.Locked;
            SetNavBarIsVisible(licensePage, false);
            SetNavBarIsVisible(ledgerPage, false);
            SetNavBarIsVisible(directoryPage, false);
            SetNavBarIsVisible(keysPage, false);
            SetNavBarIsVisible(toolsPage, false);
            SetNavBarIsVisible(backupPage, false);
            SetNavBarIsVisible(settingsPage, false);

            Items.Add(CreateFlyoutItem("授权签发", "license", "\uE8A5", licensePage));
            Items.Add(CreateFlyoutItem("签发台账", "ledger", "\uE81C", ledgerPage));
            Items.Add(CreateFlyoutItem("客户与方案", "directory", "\uE77B", directoryPage));
            Items.Add(CreateFlyoutItem("密钥管理", "keys", "\uE8D7", keysPage));
            Items.Add(CreateFlyoutItem("辅助工具", "tools", "\uE90F", toolsPage));
            Items.Add(CreateFlyoutItem("备份与恢复", "backup", "\uE753", backupPage));
            Items.Add(CreateFlyoutItem("设置", "settings", "\uE713", settingsPage));
        }
        else
        {
            // Android 移动端：Material 3 分组侧边抽屉（支持左边缘右滑），释放底部空间给主操作栏
            FlyoutBehavior = FlyoutBehavior.Flyout;
            FlyoutBackdrop = new SolidColorBrush(Color.FromArgb("#66000000"));

            Items.Add(CreateFlyoutItem("授权签发", "license", string.Empty, licensePage));
            Items.Add(CreateFlyoutItem("签发台账", "ledger", string.Empty, ledgerPage));
            Items.Add(CreateFlyoutItem("授权校验与反解", "tools", string.Empty, toolsPage));
            Items.Add(CreateFlyoutItem("客户与方案", "directory", string.Empty, directoryPage));
            Items.Add(CreateFlyoutItem("密钥管理", "keys", string.Empty, keysPage));
            Items.Add(CreateFlyoutItem("备份与恢复", "backup", string.Empty, backupPage));
            Items.Add(CreateFlyoutItem("设置", "settings", string.Empty, settingsPage));

            FlyoutContent = BuildAndroidDrawerContent();
            Navigated += OnAndroidShellNavigated;
            if (Application.Current != null)
            {
                Application.Current.RequestedThemeChanged += OnAppThemeChanged;
            }

            UpdateAndroidDrawerVisuals();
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
#if ANDROID
        MainActivity.SyncSystemBars();
#endif
        _ = _updateCoordinator.TryStartupCheckAsync();
    }

    private void OnAndroidShellNavigated(object? sender, ShellNavigatedEventArgs e)
    {
        var route = ExtractRouteName(e.Current?.Location?.OriginalString);
        if (!string.IsNullOrEmpty(route))
        {
            _activeRoute = route;
            UpdateAndroidDrawerVisuals();
        }
#if ANDROID
        MainActivity.SyncSystemBars();
#endif
    }

    private void OnAppThemeChanged(object? sender, AppThemeChangedEventArgs e)
    {
        UpdateAndroidDrawerVisuals();
#if ANDROID
        MainActivity.SyncSystemBars();
#endif
    }

    private View BuildAndroidDrawerContent()
    {
        var stack = new VerticalStackLayout
        {
            Padding = new Thickness(0, 6, 0, 24),
            Spacing = 2,
            VerticalOptions = LayoutOptions.Fill,
        };
        _androidDrawerRoot = stack;

        AddDrawerSection(stack, "核心作业", isFirst: true,
            ("license", "授权签发", IconLicense),
            ("ledger", "签发台账", IconLedger),
            ("tools", "授权校验与反解", IconVerify));

        AddDrawerSection(stack, "基础配置", isFirst: false,
            ("directory", "客户与方案", IconDirectory),
            ("keys", "密钥管理", IconKeys));

        AddDrawerSection(stack, "系统与数据", isFirst: false,
            ("backup", "备份与恢复", IconBackup),
            ("settings", "设置", IconSettings));

        return stack;
    }

    private void AddDrawerSection(
        VerticalStackLayout parent,
        string sectionTitle,
        bool isFirst,
        params (string Route, string Title, string IconData)[] entries)
    {
        if (!isFirst)
        {
            var divider = new BoxView
            {
                HeightRequest = 1,
                Margin = new Thickness(16, 10, 16, 6),
            };
            parent.Add(divider);
        }

        var header = new Label
        {
            Text = sectionTitle,
            FontSize = 11.5,
            FontAttributes = FontAttributes.Bold,
            Margin = new Thickness(24, isFirst ? 6 : 4, 16, 4),
        };
        header.SetAppThemeColor(
            Label.TextColorProperty,
            LookupColor("TextMutedLight", Color.FromArgb("#64748B")),
            LookupColor("TextMutedDark", Color.FromArgb("#94A3B8")));
        parent.Add(header);

        foreach (var (route, title, iconData) in entries)
        {
            parent.Add(CreateAndroidDrawerRow(route, title, iconData));
        }
    }

    private View CreateAndroidDrawerRow(string route, string title, string iconData)
    {
        var iconPath = new MauiPath
        {
            Data = ParseGeometry(iconData),
            Aspect = Stretch.Uniform,
            WidthRequest = 20,
            HeightRequest = 20,
            StrokeThickness = 1.75,
            StrokeLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Center,
        };

        var label = new Label
        {
            Text = title,
            FontSize = 14.5,
            VerticalOptions = LayoutOptions.Center,
        };

        var rowContent = new HorizontalStackLayout
        {
            Spacing = 14,
            VerticalOptions = LayoutOptions.Center,
            Children = { iconPath, label },
        };

        var container = new Border
        {
            HeightRequest = 48,
            Margin = new Thickness(12, 2),
            Padding = new Thickness(14, 0),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(12) },
            BackgroundColor = Colors.Transparent,
            Content = rowContent,
        };

        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) =>
        {
            FlyoutIsPresented = false;
            if (!string.Equals(_activeRoute, route, StringComparison.OrdinalIgnoreCase))
            {
                _activeRoute = route;
                UpdateAndroidDrawerVisuals();
                await GoToAsync($"//{route}");
            }
        };
        container.GestureRecognizers.Add(tap);

        _androidDrawerItems.Add(new DrawerItemRef(route, container, iconPath, label));
        return container;
    }

    private void UpdateAndroidDrawerVisuals()
    {
        if (_androidDrawerItems.Count == 0)
        {
            return;
        }

        var isDark = (Application.Current?.RequestedTheme ?? AppTheme.Light) == AppTheme.Dark;
        var surfaceBg = isDark
            ? LookupColor("SurfaceDark", Color.FromArgb("#131C2E"))
            : LookupColor("SurfaceLight", Color.FromArgb("#FFFFFF"));
        FlyoutBackgroundColor = surfaceBg;
        if (_androidDrawerRoot != null)
        {
            _androidDrawerRoot.BackgroundColor = surfaceBg;
        }

        var activeBg = isDark
            ? LookupColor("BrandTintDark", Color.FromArgb("#0C2A45"))
            : LookupColor("BrandTintLight", Color.FromArgb("#E0F2FE"));
        var activeFg = isDark
            ? LookupColor("BrandPrimaryDark", Color.FromArgb("#38BDF8"))
            : LookupColor("BrandTintTextLight", Color.FromArgb("#075985"));
        var normalText = isDark
            ? LookupColor("TextPrimaryDark", Color.FromArgb("#F8FAFC"))
            : LookupColor("TextPrimaryLight", Color.FromArgb("#0F172A"));
        var normalIcon = isDark
            ? LookupColor("TextSecondaryDark", Color.FromArgb("#CBD5E1"))
            : LookupColor("TextSecondaryLight", Color.FromArgb("#475569"));

        foreach (var item in _androidDrawerItems)
        {
            var isSelected = string.Equals(item.Route, _activeRoute, StringComparison.OrdinalIgnoreCase);
            item.Container.BackgroundColor = isSelected ? activeBg : Colors.Transparent;
            item.Icon.Stroke = new SolidColorBrush(isSelected ? activeFg : normalIcon);
            item.Label.TextColor = isSelected ? activeFg : normalText;
            item.Label.FontAttributes = isSelected ? FontAttributes.Bold : FontAttributes.None;
        }
    }

    private static string ExtractRouteName(string? location)
    {
        if (string.IsNullOrWhiteSpace(location))
        {
            return string.Empty;
        }

        var segments = location.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var i = segments.Length - 1; i >= 0; i--)
        {
            var seg = segments[i];
            if (seg.StartsWith("IMPL_", StringComparison.OrdinalIgnoreCase)
                || seg.EndsWith("_root", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return seg;
        }

        return string.Empty;
    }

    private static Geometry? ParseGeometry(string pathData)
    {
        return (Geometry?)new PathGeometryConverter().ConvertFromInvariantString(pathData);
    }

    private static Color LookupColor(string key, Color fallback)
    {
        if (Application.Current?.Resources.TryGetValue(key, out var value) == true && value is Color color)
        {
            return color;
        }

        return fallback;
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

    private sealed record DrawerItemRef(string Route, Border Container, MauiPath Icon, Label Label);
}
