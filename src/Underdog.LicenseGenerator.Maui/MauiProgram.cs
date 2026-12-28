using Microsoft.Extensions.Logging;
using Microsoft.Maui.Handlers;
using Underdog.LicenseGenerator.Core.Security;
using Underdog.LicenseGenerator.Core.Storage;
using Underdog.LicenseGenerator.Core.Updates;
using Underdog.LicenseGenerator.Maui.Services;
using Underdog.LicenseGenerator.Maui.ViewModels;
using Underdog.LicenseGenerator.Maui.Views;

namespace Underdog.LicenseGenerator.Maui;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        // 旧版本把数据写在 %LOCALAPPDATA%\User Name\...，启动时迁移到修正后的目录。
        AppDataMigration.EnsureMigrated();

        ConfigurePlatformHandlers();

        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
            });

        var dbPath = Path.Combine(FileSystem.AppDataDirectory, "license_workspace.db");
        builder.Services.AddSingleton(_ => new WorkspaceDatabase(dbPath));
        builder.Services.AddSingleton<ISecretProtector>(_ => PlatformSecretProtectorFactory.Create());
        builder.Services.AddSingleton<IKeyRepository, SqliteKeyRepository>();
        builder.Services.AddSingleton<IProductProfileRepository, SqliteProductProfileRepository>();
        builder.Services.AddSingleton<ICustomerRepository, SqliteCustomerRepository>();
        builder.Services.AddSingleton<ILedgerRepository, SqliteLedgerRepository>();
        builder.Services.AddSingleton<IPreferenceStore, SqlitePreferenceStore>();
        builder.Services.AddSingleton(sp => new LegacyDataMigrator(
            FileSystem.AppDataDirectory,
            sp.GetRequiredService<IKeyRepository>(),
            sp.GetRequiredService<IPreferenceStore>()));
        builder.Services.AddSingleton<WorkspaceInitializer>();

        builder.Services.AddSingleton<IFileService, MauiFileService>();
        builder.Services.AddSingleton<IKeyStore, KeyStoreService>();
        builder.Services.AddSingleton<IProductProfileStore, ProductProfileStoreService>();
        builder.Services.AddSingleton<ICustomerStore, CustomerStoreService>();
        builder.Services.AddSingleton<ILedgerStore, LedgerStoreService>();
        builder.Services.AddSingleton<IWebDavBackupService, WebDavBackupService>();
        builder.Services.AddSingleton<IWebDavSettingsStore, WebDavSettingsStore>();
        builder.Services.AddSingleton<IBackupCoordinator, BackupCoordinator>();
        builder.Services.AddSingleton<IAppUpdateSettingsStore>(
            _ => new AppUpdateSettingsStore(Path.Combine(FileSystem.AppDataDirectory, "update-settings.json")));
        builder.Services.AddSingleton<IAppUpdateService>(
            _ => new AppUpdateService(Path.Combine(FileSystem.CacheDirectory, "updates")));
        builder.Services.AddSingleton<IAppUpdateInstaller, PlatformAppUpdateInstaller>();
        builder.Services.AddSingleton<AppUpdateCoordinator>();
        builder.Services.AddSingleton<LicenseWorkspace>();
        builder.Services.AddSingleton<LicenseViewModel>();
        builder.Services.AddSingleton<LedgerViewModel>();
        builder.Services.AddSingleton<DirectoryViewModel>();
        builder.Services.AddSingleton<KeysViewModel>();
        builder.Services.AddSingleton<MachineCodeViewModel>();
        builder.Services.AddSingleton<ToolsViewModel>();
        builder.Services.AddSingleton<SettingsViewModel>();
        builder.Services.AddSingleton<BackupViewModel>();

        builder.Services.AddSingleton<LicensePage>();
        builder.Services.AddSingleton<LedgerPage>();
        builder.Services.AddSingleton<DirectoryPage>();
        builder.Services.AddSingleton<KeysPage>();
        builder.Services.AddSingleton<ToolsPage>();
        builder.Services.AddSingleton<SettingsPage>();
        builder.Services.AddSingleton<BackupPage>();
        builder.Services.AddSingleton<AppShell>();

#if DEBUG
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }

    private static void ConfigurePlatformHandlers()
    {
#if ANDROID
        AndroidInputPolish.Configure();
#elif WINDOWS
        // 统一 WinUI 3 原生控件的圆角、布局取整与撑满行为，避免高 DPI 下边框裁切或 ComboBox 撑破列宽。
        ButtonHandler.Mapper.AppendToMapping("FluentPolish", (handler, _) =>
        {
            var button = handler.PlatformView;
            button.UseLayoutRounding = true;
            button.MinWidth = 0;
        });

        EntryHandler.Mapper.AppendToMapping("FluentPolish", (handler, _) =>
        {
            var box = handler.PlatformView;
            box.UseLayoutRounding = true;
            box.MinWidth = 0;
            box.CornerRadius = new Microsoft.UI.Xaml.CornerRadius(6);
            box.MinHeight = 36;
            box.Padding = new Microsoft.UI.Xaml.Thickness(10, 7, 10, 6);
            box.VerticalContentAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center;
        });

        PickerHandler.Mapper.AppendToMapping("FluentPolish", (handler, _) =>
        {
            var combo = handler.PlatformView;
            combo.UseLayoutRounding = true;
            combo.MinWidth = 0;
            combo.HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch;
            combo.CornerRadius = new Microsoft.UI.Xaml.CornerRadius(6);
            combo.MinHeight = 36;
            combo.Padding = new Microsoft.UI.Xaml.Thickness(10, 6, 10, 6);
        });

        DatePickerHandler.Mapper.AppendToMapping("FluentPolish", (handler, _) =>
        {
            var picker = handler.PlatformView;
            picker.UseLayoutRounding = true;
            picker.MinWidth = 0;
            picker.HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch;
            picker.CornerRadius = new Microsoft.UI.Xaml.CornerRadius(6);
            picker.MinHeight = 36;
        });

        // 修复 WinUI 3 TextBox（MAUI Editor）在程序化绑定含纯 LF (\n) 的多行文本（如 PEM 公私钥）时，
        // 首次赋值仅渲染首行（直到切页重建可视树才完整显示）的已知布局/换行问题。
        EditorHandler.Mapper.AppendToMapping("FixMultilineRefresh", (handler, _) =>
        {
            var box = handler.PlatformView;
            box.AcceptsReturn = true;
            box.TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap;
            box.CornerRadius = new Microsoft.UI.Xaml.CornerRadius(6);
            box.Padding = new Microsoft.UI.Xaml.Thickness(10, 8, 10, 8);
            Microsoft.UI.Xaml.Controls.ScrollViewer.SetVerticalScrollBarVisibility(
                box,
                Microsoft.UI.Xaml.Controls.ScrollBarVisibility.Auto);
        });

        EditorHandler.Mapper.AppendToMapping(nameof(IEditor.Text), (handler, view) =>
        {
            var box = handler.PlatformView;
            var text = view.Text;
            if (!string.IsNullOrEmpty(text) && text.Contains('\n', StringComparison.Ordinal))
            {
                var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal)
                    .Replace("\r", "\n", StringComparison.Ordinal)
                    .Replace("\n", "\r\n", StringComparison.Ordinal);
                if (!string.Equals(box.Text, normalized, StringComparison.Ordinal))
                {
                    box.Text = normalized;
                }
            }

            box.InvalidateMeasure();
            box.UpdateLayout();
            box.DispatcherQueue?.TryEnqueue(() =>
            {
                if (box.FocusState == Microsoft.UI.Xaml.FocusState.Unfocused)
                {
                    box.SelectionStart = 0;
                    box.SelectionLength = 0;
                }

                box.InvalidateMeasure();
                box.UpdateLayout();
            });
        });

        // 统一 Windows 窗口标题栏配色，消除默认透底灰带，保持单层一体化顶栏。
        WindowHandler.Mapper.AppendToMapping("FluentTitleBar", (handler, _) =>
        {
            var nativeWindow = handler.PlatformView;
            ApplyWindowsTitleBarTheme(nativeWindow);
            nativeWindow.Activated += (_, _) => ApplyWindowsTitleBarTheme(nativeWindow);
            if (Application.Current != null)
            {
                Application.Current.RequestedThemeChanged += (_, _) => ApplyWindowsTitleBarTheme(nativeWindow);
            }
        });
#endif
    }

#if WINDOWS
    private static void ApplyWindowsTitleBarTheme(Microsoft.UI.Xaml.Window nativeWindow)
    {
        try
        {
            var isDark = (Application.Current?.RequestedTheme ?? AppTheme.Light) == AppTheme.Dark;
            var bg = isDark
                ? Windows.UI.Color.FromArgb(255, 19, 28, 46)
                : Windows.UI.Color.FromArgb(255, 255, 255, 255);
            var fg = isDark
                ? Windows.UI.Color.FromArgb(255, 248, 250, 252)
                : Windows.UI.Color.FromArgb(255, 15, 23, 42);
            var muted = isDark
                ? Windows.UI.Color.FromArgb(255, 148, 163, 184)
                : Windows.UI.Color.FromArgb(255, 100, 116, 139);
            var hoverBg = isDark
                ? Windows.UI.Color.FromArgb(255, 30, 41, 59)
                : Windows.UI.Color.FromArgb(255, 241, 245, 249);

            var appWindow = nativeWindow.AppWindow;
            if (appWindow != null && Microsoft.UI.Windowing.AppWindowTitleBar.IsCustomizationSupported())
            {
                var titleBar = appWindow.TitleBar;
                titleBar.BackgroundColor = bg;
                titleBar.InactiveBackgroundColor = bg;
                titleBar.ForegroundColor = fg;
                titleBar.InactiveForegroundColor = muted;
                titleBar.ButtonBackgroundColor = bg;
                titleBar.ButtonInactiveBackgroundColor = bg;
                titleBar.ButtonForegroundColor = fg;
                titleBar.ButtonInactiveForegroundColor = muted;
                titleBar.ButtonHoverBackgroundColor = hoverBg;
                titleBar.ButtonHoverForegroundColor = fg;
            }

            // 为 MAUI WindowRootView 的顶栏拖拽区域着纯色，消除浅灰/透底条。
            if (nativeWindow.Content is Microsoft.UI.Xaml.FrameworkElement root)
            {
                var brush = new Microsoft.UI.Xaml.Media.SolidColorBrush(bg);
                if (root is Microsoft.UI.Xaml.Controls.Panel rootPanel)
                {
                    rootPanel.Background = brush;
                }

                if (root.FindName("AppTitleBar") is Microsoft.UI.Xaml.Controls.Panel titleBarPanel)
                {
                    titleBarPanel.Background = brush;
                }
            }
        }
        catch
        {
            // 不支持自定义标题栏的系统静默回退默认外观。
        }
    }
#endif
}
