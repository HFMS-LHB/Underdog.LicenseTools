namespace Underdog.LicenseGenerator.Maui.Models;

/// <summary>
/// WebDAV 备份配置。密码当前与私钥同级：明文保存在本机应用数据目录，
/// 仅建议使用权限受限的 WebDAV 账号。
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

    public DateTimeOffset? LastBackupUtc { get; set; }

    public string? LastBackupFileName { get; set; }
}
