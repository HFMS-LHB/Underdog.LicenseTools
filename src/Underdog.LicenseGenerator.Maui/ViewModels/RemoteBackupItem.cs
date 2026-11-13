using Underdog.LicenseGenerator.Maui.Services;

namespace Underdog.LicenseGenerator.Maui.ViewModels;

public sealed class RemoteBackupItem
{
    public RemoteBackupItem(WebDavBackupEntry entry)
    {
        Entry = entry;
        FileName = entry.FileName;
        TimeText = entry.LastModified is { } time
            ? time.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
            : "时间未知";
    }

    public WebDavBackupEntry Entry { get; }

    public string FileName { get; }

    public string TimeText { get; }
}
