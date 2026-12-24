using Underdog.LicenseGenerator.Core.Models;
using Underdog.LicenseGenerator.Core.Services;
using Underdog.LicenseGenerator.Maui.Models;

namespace Underdog.LicenseGenerator.Maui.Services;

public interface IWebDavBackupService
{
    /// <summary>兼容旧版 v1：仅上传密钥记录。</summary>
    Task<WebDavBackupResult> BackupAsync(
        WebDavSettings settings,
        IReadOnlyList<KeyRecord> records,
        CancellationToken cancellationToken = default);

    /// <summary>v2 全量工作区备份（支持 AES-256-GCM 口令加密与保留份数自动清理）。</summary>
    Task<WebDavBackupResult> BackupWorkspaceAsync(
        WebDavSettings settings,
        WorkspaceBackupDocumentV2 document,
        CancellationToken cancellationToken = default);

    /// <summary>测试地址/凭据是否可用（PROPFIND 探测目录）。</summary>
    Task<WebDavTestResult> TestConnectionAsync(
        WebDavSettings settings,
        CancellationToken cancellationToken = default);

    /// <summary>列出 WebDAV 备份目录里的 v2 与旧版 v1 备份文件（按时间倒序）。</summary>
    Task<WebDavListResult> ListBackupsAsync(
        WebDavSettings settings,
        CancellationToken cancellationToken = default);

    /// <summary>下载并解析旧版 v1 备份文件。</summary>
    Task<WebDavDownloadResult> DownloadBackupAsync(
        WebDavSettings settings,
        WebDavBackupEntry entry,
        CancellationToken cancellationToken = default);

    /// <summary>下载云端备份原始 JSON 并识别其版本与加密状态（兼容 v1 与 v2）。</summary>
    Task<WebDavRawDownloadResult> DownloadRawBackupAsync(
        WebDavSettings settings,
        WebDavBackupEntry entry,
        CancellationToken cancellationToken = default);

    /// <summary>删除指定的云端备份文件。</summary>
    Task<WebDavOperationResult> DeleteBackupAsync(
        WebDavSettings settings,
        WebDavBackupEntry entry,
        CancellationToken cancellationToken = default);
}
