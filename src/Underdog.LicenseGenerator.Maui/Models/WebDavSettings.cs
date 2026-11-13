namespace Underdog.LicenseGenerator.Maui.Models;

/// <summary>
/// WebDAV 备份配置。密码当前与私钥同级：明文保存在本机应用数据目录，
/// 仅建议使用权限受限的 WebDAV 账号。
/// </summary>
public sealed class WebDavSettings
{
    /// <summary>备份目录 URL，例如 https://dav.example.com/backup/。</summary>
    public string ServerUrl { get; set; } = string.Empty;

    public string UserName { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public bool AutoBackupEnabled { get; set; }

    public DateTimeOffset? LastBackupUtc { get; set; }

    public string? LastBackupFileName { get; set; }
}
