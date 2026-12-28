namespace Underdog.LicenseGenerator.Maui.Services;

/// <summary>
/// 外观主题：跟随系统 / 浅色 / 深色。保存在应用私有目录的 theme.txt。
/// </summary>
public static class ThemeService
{
    public const string System = "system";
    public const string Light = "light";
    public const string Dark = "dark";

    private static string SettingsPath => Path.Combine(FileSystem.AppDataDirectory, "theme.txt");

    public static string Load()
    {
        try
        {
            return File.Exists(SettingsPath) ? File.ReadAllText(SettingsPath).Trim() : System;
        }
        catch (Exception)
        {
            return System;
        }
    }

    public static void Save(string value)
    {
        try
        {
            var directory = Path.GetDirectoryName(SettingsPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(SettingsPath, value);
        }
        catch (Exception)
        {
            // 主题保存失败不影响使用。
        }
    }

    public static void Apply(string value)
    {
        if (Application.Current is not { } app)
        {
            return;
        }

        app.UserAppTheme = value switch
        {
            Light => AppTheme.Light,
            Dark => AppTheme.Dark,
            _ => AppTheme.Unspecified,
        };

#if ANDROID
        MainActivity.SyncSystemBars();
#endif
    }
}
