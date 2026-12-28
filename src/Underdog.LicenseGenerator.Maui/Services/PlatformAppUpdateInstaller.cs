using System.Diagnostics;

using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Storage;

using Underdog.LicenseGenerator.Core.Updates;

namespace Underdog.LicenseGenerator.Maui.Services;

public enum AppUpdateInstallStatus
{
    Launched,
    PermissionRequired,
    Failed,
}

public sealed record AppUpdateInstallResult(
    AppUpdateInstallStatus Status,
    string? Message = null);

public enum StartupUpdatePromptAction
{
    UpdateNow,
    IgnoreVersion,
    Later,
}

public interface IAppUpdateInstaller
{
    string PlatformKey { get; }

    Task<AppUpdateInstallResult> InstallAsync(string installerFilePath);

    Task OpenReleasePageAsync(string? releaseUrl);

    Task<StartupUpdatePromptAction> ShowStartupUpdatePromptAsync(AppUpdateReleaseInfo release);
}

/// <summary>
/// 平台安装器与原生更新弹窗适配：
/// - Windows：通过 ShellExecute 唤起系统 App Installer 打开本地 .msix；原生 WinUI ContentDialog 三按钮弹窗。
/// - Android：检查未知来源安装权限后通过专用 FileProvider 唤起系统 APK 安装器；原生 AlertDialog 三按钮弹窗。
/// </summary>
public sealed class PlatformAppUpdateInstaller : IAppUpdateInstaller
{
    public string PlatformKey => OperatingSystem.IsWindows()
        ? AppUpdatePlatform.WindowsX64
        : AppUpdatePlatform.AndroidArm64;

    public async Task<AppUpdateInstallResult> InstallAsync(string installerFilePath)
    {
        if (string.IsNullOrWhiteSpace(installerFilePath) || !File.Exists(installerFilePath))
        {
            return new AppUpdateInstallResult(AppUpdateInstallStatus.Failed, "安装包不存在，请重新下载");
        }

#if WINDOWS
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = installerFilePath,
                UseShellExecute = true,
            };
            Process.Start(startInfo);
            return new AppUpdateInstallResult(AppUpdateInstallStatus.Launched, "已打开安装程序，请按提示更新");
        }
        catch (Exception)
        {
            try
            {
                var opened = await Launcher.Default.OpenAsync(new OpenFileRequest(
                    "安装更新",
                    new ReadOnlyFile(installerFilePath)));
                return opened
                    ? new AppUpdateInstallResult(AppUpdateInstallStatus.Launched, "已打开安装程序，请按提示更新")
                    : new AppUpdateInstallResult(AppUpdateInstallStatus.Failed, "无法唤起安装程序，请打开发布页");
            }
            catch (Exception)
            {
                return new AppUpdateInstallResult(AppUpdateInstallStatus.Failed, "无法唤起安装程序，请打开发布页");
            }
        }
#elif ANDROID
        await Task.CompletedTask;
        try
        {
            var context = Android.App.Application.Context;
            if (OperatingSystem.IsAndroidVersionAtLeast(26)
                && context.PackageManager != null
                && !context.PackageManager.CanRequestPackageInstalls())
            {
                var settingsIntent = new Android.Content.Intent(
                    Android.Provider.Settings.ActionManageUnknownAppSources,
                    Android.Net.Uri.Parse($"package:{context.PackageName}"));
                settingsIntent.AddFlags(Android.Content.ActivityFlags.NewTask);
                context.StartActivity(settingsIntent);

                return new AppUpdateInstallResult(
                    AppUpdateInstallStatus.PermissionRequired,
                    "请允许安装未知应用后返回再点安装");
            }

            var javaFile = new Java.IO.File(installerFilePath);
            var authority = $"{context.PackageName}.updateFileProvider";
            var contentUri = AndroidX.Core.Content.FileProvider.GetUriForFile(context, authority, javaFile);

            var intent = new Android.Content.Intent(Android.Content.Intent.ActionView);
            intent.SetDataAndType(contentUri, "application/vnd.android.package-archive");
            intent.AddFlags(Android.Content.ActivityFlags.GrantReadUriPermission);
            intent.AddFlags(Android.Content.ActivityFlags.NewTask);
            context.StartActivity(intent);

            return new AppUpdateInstallResult(AppUpdateInstallStatus.Launched, "已打开系统安装器");
        }
        catch (Exception)
        {
            return new AppUpdateInstallResult(AppUpdateInstallStatus.Failed, "无法唤起安装器，请打开发布页");
        }
#else
        await Task.CompletedTask;
        return new AppUpdateInstallResult(AppUpdateInstallStatus.Failed, "当前平台不支持内置安装");
#endif
    }

    public async Task OpenReleasePageAsync(string? releaseUrl)
    {
        var target = AppUpdateUrlHelper.IsTrustedGitHubReleaseUrl(releaseUrl)
            ? releaseUrl!
            : AppUpdateConstants.DefaultReleasesPageUrl;
        if (Uri.TryCreate(target, UriKind.Absolute, out var uri))
        {
            await Launcher.Default.OpenAsync(uri);
        }
    }

    public Task<StartupUpdatePromptAction> ShowStartupUpdatePromptAsync(AppUpdateReleaseInfo release)
    {
        var title = $"发现新版本 v{release.VersionText}";
        var message = BuildPromptMessage(release);

        return MainThread.InvokeOnMainThreadAsync(async () =>
        {
#if WINDOWS
            var mauiWindow = Application.Current?.Windows.FirstOrDefault();
            if (mauiWindow?.Handler?.PlatformView is Microsoft.UI.Xaml.Window nativeWindow
                && nativeWindow.Content is Microsoft.UI.Xaml.FrameworkElement root
                && root.XamlRoot != null)
            {
                var scroll = new Microsoft.UI.Xaml.Controls.ScrollViewer
                {
                    MaxHeight = 260,
                    Content = new Microsoft.UI.Xaml.Controls.TextBlock
                    {
                        Text = message,
                        TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
                        IsTextSelectionEnabled = true,
                    },
                };

                var dialog = new Microsoft.UI.Xaml.Controls.ContentDialog
                {
                    XamlRoot = root.XamlRoot,
                    Title = title,
                    Content = scroll,
                    PrimaryButtonText = "立即更新",
                    SecondaryButtonText = "忽略此版本",
                    CloseButtonText = "稍后",
                    DefaultButton = Microsoft.UI.Xaml.Controls.ContentDialogButton.Primary,
                    RequestedTheme = (Application.Current?.RequestedTheme ?? AppTheme.Light) == AppTheme.Dark
                        ? Microsoft.UI.Xaml.ElementTheme.Dark
                        : Microsoft.UI.Xaml.ElementTheme.Light,
                };

                var result = await dialog.ShowAsync();
                return result switch
                {
                    Microsoft.UI.Xaml.Controls.ContentDialogResult.Primary => StartupUpdatePromptAction.UpdateNow,
                    Microsoft.UI.Xaml.Controls.ContentDialogResult.Secondary => StartupUpdatePromptAction.IgnoreVersion,
                    _ => StartupUpdatePromptAction.Later,
                };
            }
#elif ANDROID
            var activity = Platform.CurrentActivity;
            if (activity != null && !activity.IsFinishing && !activity.IsDestroyed)
            {
                var tcs = new TaskCompletionSource<StartupUpdatePromptAction>();
                var builder = new AndroidX.AppCompat.App.AlertDialog.Builder(activity);
                builder.SetTitle(title);
                builder.SetMessage(message);
                builder.SetCancelable(true);
                builder.SetPositiveButton("立即更新", (_, _) => tcs.TrySetResult(StartupUpdatePromptAction.UpdateNow));
                builder.SetNeutralButton("忽略此版本", (_, _) => tcs.TrySetResult(StartupUpdatePromptAction.IgnoreVersion));
                builder.SetNegativeButton("稍后", (_, _) => tcs.TrySetResult(StartupUpdatePromptAction.Later));
                builder.SetOnCancelListener(new DialogCancelListener(() => tcs.TrySetResult(StartupUpdatePromptAction.Later)));
                builder.Show();
                return await tcs.Task;
            }
#endif
            var page = Shell.Current ?? Application.Current?.Windows.FirstOrDefault()?.Page;
            if (page == null)
            {
                return StartupUpdatePromptAction.Later;
            }

            var accepted = await page.DisplayAlertAsync(title, message, "立即更新", "稍后");
            return accepted ? StartupUpdatePromptAction.UpdateNow : StartupUpdatePromptAction.Later;
        });
    }

    private static string BuildPromptMessage(AppUpdateReleaseInfo release)
    {
        var formatted = FormatReleaseNotes(release.Notes, maxLength: 600);
        return string.IsNullOrWhiteSpace(formatted)
            ? $"已发布 v{release.VersionText}，可立即下载更新。"
            : formatted;
    }

    internal static string FormatReleaseNotes(string? rawNotes, int maxLength = 800)
    {
        if (string.IsNullOrWhiteSpace(rawNotes))
        {
            return string.Empty;
        }

        var lines = rawNotes.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\r", "\n", StringComparison.Ordinal)
            .Split('\n');

        var cleaned = new List<string>(lines.Length);
        var previousBlank = true;
        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                if (!previousBlank)
                {
                    cleaned.Add(string.Empty);
                    previousBlank = true;
                }

                continue;
            }

            // 过滤 GitHub 自动附带的原始对比链接行（如 **Full Changelog**: https://...）
            var plainCheck = line.Replace("*", string.Empty, StringComparison.Ordinal).Trim();
            if (plainCheck.StartsWith("Full Changelog:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            line = StripMarkdownInline(line);
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            cleaned.Add(line);
            previousBlank = false;
        }

        while (cleaned.Count > 0 && string.IsNullOrEmpty(cleaned[^1]))
        {
            cleaned.RemoveAt(cleaned.Count - 1);
        }

        if (cleaned.Count == 0)
        {
            return string.Empty;
        }

        var result = string.Join('\n', cleaned);
        if (result.Length > maxLength)
        {
            result = result[..maxLength].TrimEnd() + "\n…";
        }

        return result;
    }

    private static string StripMarkdownInline(string line)
    {
        // 去掉 Markdown 标题前缀（# / ## / ###）
        var idx = 0;
        while (idx < line.Length && line[idx] == '#')
        {
            idx++;
        }

        if (idx > 0 && idx < line.Length && line[idx] == ' ')
        {
            line = line[(idx + 1)..].Trim();
        }

        // 列表项统一改为圆点
        if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal))
        {
            line = "• " + line[2..].Trim();
        }

        // 剥离 [text](url) -> text
        line = System.Text.RegularExpressions.Regex.Replace(line, @"\[([^\]]+)\]\((https?://[^)]+)\)", "$1");
        // 剥离粗体、斜体与行内代码符号
        line = line.Replace("**", string.Empty, StringComparison.Ordinal)
            .Replace("__", string.Empty, StringComparison.Ordinal)
            .Replace("`", string.Empty, StringComparison.Ordinal);

        return line.Trim();
    }

#if ANDROID
    private sealed class DialogCancelListener(Action onCancel)
        : Java.Lang.Object, Android.Content.IDialogInterfaceOnCancelListener
    {
        public void OnCancel(Android.Content.IDialogInterface? dialog) => onCancel();
    }
#endif
}
