using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Storage;

namespace Underdog.LicenseGenerator.Maui.Services;

/// <summary>
/// 把旧版 MAUI 生成的 Windows 清单占位符（PublisherDisplayName = "User Name"）
/// 留下的应用数据迁移到修正后的目录。仅 Windows 需要；Android 使用应用私有目录，
/// 不受发布者名称影响。
/// </summary>
internal static class AppDataMigration
{
    private const string LegacyPublisher = "User Name";

    public static void EnsureMigrated()
    {
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                return;
            }

            var current = FileSystem.AppDataDirectory;
            var legacy = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                LegacyPublisher,
                AppInfo.Current.PackageName,
                "Data");

            if (string.Equals(
                    Path.GetFullPath(current),
                    Path.GetFullPath(legacy),
                    StringComparison.OrdinalIgnoreCase)
                || Directory.Exists(current)
                || !Directory.Exists(legacy))
            {
                return;
            }

            Directory.CreateDirectory(current);
            foreach (var source in Directory.EnumerateFiles(legacy))
            {
                var destination = Path.Combine(current, Path.GetFileName(source));
                if (!File.Exists(destination))
                {
                    File.Copy(source, destination);
                }
            }
        }
        catch
        {
            // 迁移是尽力而为：失败不影响启动，用户仍可从旧目录手工拷贝。
        }
    }
}
