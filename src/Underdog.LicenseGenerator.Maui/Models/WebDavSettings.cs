namespace Underdog.LicenseGenerator.Maui.Models;

/// <summary>
/// WebDAV 备份配置。密码与备份加密口令均在落盘时由平台安全存储（Windows DPAPI / Android Keystore）透明加密。
/// </summary>
public sealed class WebDavSettings
{
    public const string DefaultBackupFolder = "UnderdogLicense";

    /// <summary>WebDAV 服务器地址，例如 https://dav.example.com/dav/。</summary>
    public string ServerUrl { get; set; } = string.Empty;

    /// <summary>备份文件夹（支持多级相对路径），为空时默认使用 UnderdogLicense。</summary>
    public string BackupFolder { get; set; } = string.Empty;

    public string UserName { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public bool AutoBackupEnabled { get; set; }

    /// <summary>v2 全量备份是否包含签发台账（默认 true）。</summary>
    public bool IncludeLedgerInBackup { get; set; } = true;

    /// <summary>是否使用口令对云端 v2 备份进行 PBKDF2-SHA256 + AES-256-GCM 端到端加密。</summary>
    public bool EncryptBackup { get; set; }

    /// <summary>云端备份加密口令（内存中明文，落盘时由 ISecretProtector 加密）。</summary>
    public string BackupPassphrase { get; set; } = string.Empty;

    /// <summary>云端最多保留的备份份数（0 表示不自动清理，默认保留最近 30 份）。</summary>
    public int MaxRetainedBackups { get; set; } = 30;

    public DateTimeOffset? LastBackupUtc { get; set; }

    public string? LastBackupFileName { get; set; }
}
