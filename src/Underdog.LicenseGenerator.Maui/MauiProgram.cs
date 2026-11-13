using Microsoft.Extensions.Logging;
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
}
