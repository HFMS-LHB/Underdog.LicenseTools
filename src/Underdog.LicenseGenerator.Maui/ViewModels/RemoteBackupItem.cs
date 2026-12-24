using Underdog.LicenseGenerator.Maui.Services;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

public sealed class RemoteBackupItem
{
    public RemoteBackupItem(WebDavBackupEntry entry)
    {
        Entry = entry;
        FileName = entry.FileName;
        IsV2Workspace = entry.FileName.StartsWith("license-workspace-", StringComparison.OrdinalIgnoreCase);
        FormatBadgeText = IsV2Workspace ? "v2 工作区" : "v1 仅密钥";
        TimeText = entry.LastModified is { } time
            ? time.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
            : "时间未知";
    }

    public WebDavBackupEntry Entry { get; }

    public string FileName { get; }

    public bool IsV2Workspace { get; }

    public string FormatBadgeText { get; }

    public string TimeText { get; }
}
