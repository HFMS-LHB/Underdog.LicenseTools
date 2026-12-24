namespace Underdog.LicenseGenerator.Maui.Services;

public interface IBackupCoordinator
{
    /// <summary>
    /// 若用户开启自动备份且配置完整，就把当前密钥记录上传一份新备份。
    /// 未开启或未配置时返回 null；开启但执行失败时返回 <see cref="WebDavBackupResult.Success"/> == false 供调用方提示。
    /// </summary>
    Task<WebDavBackupResult?> AutoBackupIfEnabledAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// 密钥变化后的自动备份，供密钥页在保存/删除后调用。
/// </summary>
public sealed class BackupCoordinator : IBackupCoordinator
{
    private readonly IWebDavBackupService _backup;
    private readonly IWebDavSettingsStore _settingsStore;
    private readonly IKeyStore _keyStore;

    public BackupCoordinator(
        IWebDavBackupService backup,
        IWebDavSettingsStore settingsStore,
        IKeyStore keyStore)
    {
        _backup = backup;
        _settingsStore = settingsStore;
        _keyStore = keyStore;
    }

    public async Task<WebDavBackupResult?> AutoBackupIfEnabledAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var settings = await _settingsStore.LoadAsync();
            if (!settings.AutoBackupEnabled || !WebDavBackupService.IsConfigured(settings))
            {
                return null;
            }

            var records = await _keyStore.LoadAsync();
            if (records.Count == 0)
            {
                return null;
            }

            var result = await _backup.BackupAsync(settings, records, cancellationToken);
            if (result.Success)
            {
                settings.LastBackupUtc = DateTimeOffset.UtcNow;
                settings.LastBackupFileName = result.FileName;
                try
                {
                    await _settingsStore.SaveAsync(settings);
                }
                catch
                {
                    // 元数据记录失败不影响本次云端上传成功。
                }
            }

            return result;
        }
        catch (Exception ex)
        {
            return new WebDavBackupResult(false, "自动备份异常：" + ex.Message);
        }
    }
}
