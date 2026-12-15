using Microsoft.Extensions.Logging;
using Microsoft.Maui.Handlers;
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

        builder.Services.AddSingleton<IFileService, MauiFileService>();
        builder.Services.AddSingleton<IKeyStore, KeyStoreService>();
        builder.Services.AddSingleton<IWebDavBackupService, WebDavBackupService>();
        builder.Services.AddSingleton<IWebDavSettingsStore, WebDavSettingsStore>();
        builder.Services.AddSingleton<IBackupCoordinator, BackupCoordinator>();
        builder.Services.AddSingleton<LicenseWorkspace>();
        builder.Services.AddSingleton<LicenseViewModel>();
        builder.Services.AddSingleton<KeysViewModel>();
        builder.Services.AddSingleton<MachineCodeViewModel>();
        builder.Services.AddSingleton<SettingsViewModel>();
        builder.Services.AddSingleton<BackupViewModel>();
        builder.Services.AddSingleton<AboutViewModel>();

        builder.Services.AddSingleton<LicensePage>();
        builder.Services.AddSingleton<KeysPage>();
        builder.Services.AddSingleton<MachineCodePage>();
        builder.Services.AddSingleton<SettingsPage>();
        builder.Services.AddTransient<BackupPage>();
        builder.Services.AddSingleton<AboutPage>();
        builder.Services.AddSingleton<AppShell>();

#if DEBUG
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }

    private static void ConfigurePlatformHandlers()
    {
#if WINDOWS
        // 修复 WinUI 3 TextBox（MAUI Editor）在程序化绑定含纯 LF (\n) 的多行文本（如 PEM 公私钥）时，
        // 首次赋值仅渲染首行（直到切页重建可视树才完整显示）的已知布局/换行问题。
        EditorHandler.Mapper.AppendToMapping("FixMultilineRefresh", (handler, view) =>
        {
            var box = handler.PlatformView;
            box.AcceptsReturn = true;
            box.TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap;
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
#endif
    }
}
