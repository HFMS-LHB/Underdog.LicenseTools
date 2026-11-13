using Underdog.LicenseGenerator.Maui.Models;

namespace Underdog.LicenseGenerator.Maui.Services;

/// <summary>
/// WebDAV 备份文件内容。文件名形如 license-keys-android-20261113-173005.json。
/// </summary>
public sealed class KeyBackupDocument
{
    public string App { get; set; } = "码上授权";

    /// <summary>备份来源平台：windows / android。</summary>
    public string Source { get; set; } = string.Empty;

    public DateTimeOffset ExportedAtUtc { get; set; }

    public List<KeyRecord> Records { get; set; } = new();
}

public sealed record WebDavBackupResult(
    bool Success,
    string Message,
    string? FileName = null,
    Uri? RemoteUri = null);

public sealed record WebDavBackupEntry(string FileName, Uri Uri, DateTimeOffset? LastModified);

public sealed record WebDavTestResult(bool Success, string Message);

public sealed record WebDavListResult(
    bool Success,
    string Message,
    IReadOnlyList<WebDavBackupEntry> Entries);

public sealed record WebDavDownloadResult(
    bool Success,
    string Message,
    KeyBackupDocument? Document = null);
