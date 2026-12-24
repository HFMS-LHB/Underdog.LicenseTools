using Underdog.LicenseGenerator.Core.Services;
using Underdog.LicenseGenerator.Core.Storage;

namespace Underdog.LicenseGenerator.Maui.Services;

public interface IBackupCoordinator
{
    /// <summary>
    /// 若用户开启自动备份且配置完整，就将当前工作区打包为 v2 备份上传（受加密口令与台账包含开关控制）。
    /// 未开启或未配置时返回 null；开启但执行失败时返回 <see cref="WebDavBackupResult.Success"/> == false 供调用方提示。
    /// </summary>
    Task<WebDavBackupResult?> AutoBackupIfEnabledAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// 工作区变更后的自动备份协同器（密钥、产品方案、客户档案或签发台账变更均可触发）。
/// </summary>
public sealed class BackupCoordinator : IBackupCoordinator
{
    private readonly WorkspaceInitializer _initializer;
    private readonly IWebDavBackupService _backup;
    private readonly IWebDavSettingsStore _settingsStore;
    private readonly IKeyRepository _keyRepository;
    private readonly IProductProfileRepository _profileRepository;
    private readonly ICustomerRepository _customerRepository;
    private readonly ILedgerRepository _ledgerRepository;

    public BackupCoordinator(
        WorkspaceInitializer initializer,
        IWebDavBackupService backup,
        IWebDavSettingsStore settingsStore,
        IKeyRepository keyRepository,
        IProductProfileRepository profileRepository,
        ICustomerRepository customerRepository,
        ILedgerRepository ledgerRepository)
    {
        _initializer = initializer;
        _backup = backup;
        _settingsStore = settingsStore;
        _keyRepository = keyRepository;
        _profileRepository = profileRepository;
        _customerRepository = customerRepository;
        _ledgerRepository = ledgerRepository;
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

            await _initializer.EnsureInitializedAsync(cancellationToken);

            var keys = (await _keyRepository.LoadAllAsync(includeDeleted: true, cancellationToken)).ToList();
            var profiles = (await _profileRepository.LoadAllAsync(includeDeleted: true, cancellationToken)).ToList();
            var customers = (await _customerRepository.LoadAllAsync(includeDeleted: true, cancellationToken)).ToList();
            var batches = settings.IncludeLedgerInBackup
                ? (await _ledgerRepository.LoadBatchesAsync(includeDeleted: true, cancellationToken)).ToList()
                : new();
            var records = settings.IncludeLedgerInBackup
                ? (await _ledgerRepository.LoadRecordsAsync(new LedgerQuery(IncludeDeleted: true), cancellationToken)).ToList()
                : new();

            if (keys.Count == 0 && profiles.Count == 0 && customers.Count == 0 && records.Count == 0)
            {
                return null;
            }

            var doc = new WorkspaceBackupDocumentV2
            {
                IncludesLedger = settings.IncludeLedgerInBackup,
                Snapshot = new WorkspaceSnapshot
                {
                    Keys = keys,
                    ProductProfiles = profiles,
                    Customers = customers,
                    Batches = batches,
                    Records = records
                }
            };

            var result = await _backup.BackupWorkspaceAsync(settings, doc, cancellationToken);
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
