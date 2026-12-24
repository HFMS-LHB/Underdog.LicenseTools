using Underdog.LicenseGenerator.Core.Models;
using Underdog.LicenseGenerator.Maui.Models;

namespace Underdog.LicenseGenerator.Maui.Services;

public interface IWebDavBackupService
{
    /// <summary>把密钥记录上传为一份新备份，文件名包含来源平台和时间。</summary>
    Task<WebDavBackupResult> BackupAsync(
        WebDavSettings settings,
        IReadOnlyList<KeyRecord> records,
        CancellationToken cancellationToken = default);

    /// <summary>测试地址/凭据是否可用（PROPFIND 探测目录）。</summary>
    Task<WebDavTestResult> TestConnectionAsync(
        WebDavSettings settings,
        CancellationToken cancellationToken = default);

    /// <summary>列出 WebDAV 备份目录里的备份文件（按时间倒序）。</summary>
    Task<WebDavListResult> ListBackupsAsync(
        WebDavSettings settings,
        CancellationToken cancellationToken = default);

    /// <summary>下载并解析指定备份文件。</summary>
    Task<WebDavDownloadResult> DownloadBackupAsync(
        WebDavSettings settings,
        WebDavBackupEntry entry,
        CancellationToken cancellationToken = default);
}
